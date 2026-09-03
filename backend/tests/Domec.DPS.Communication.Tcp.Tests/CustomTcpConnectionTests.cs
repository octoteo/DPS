using System.Text;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Tcp.Codecs;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Tcp.Tests;

/// <summary>
/// CustomTcpConnection/Driver 集成测试（in-proc 对端 TestTcpDeviceServer，文档 #58.2）：
/// 连续帧、粘包、非法帧、超时、迟到/重复响应孤儿、异常 Response、断线重连 Epoch+1、主动推送。
/// </summary>
public sealed class CustomTcpConnectionTests
{
    private static async Task<IProtocolConnection> ConnectAsync(
        TestTcpDeviceServer server,
        int requestTimeoutMs = 3000,
        IReadOnlyDictionary<string, string?>? extraOptions = null)
    {
        var driver = TcpTestKit.CreateDriver();
        var options = TcpTestKit.ConnectionOptions(server.Port, requestTimeoutMs: requestTimeoutMs, extraOptions: extraOptions);
        return await driver.ConnectAsync(options, CancellationToken.None);
    }

    private static CompiledDeviceBindings Bindings() => TcpTestKit.CompileBindings();

    [Fact]
    public async Task 正常读点_自增关联id与应答配对_值类型转换()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.FrameHandler = (frame, ct) => frame.Session.ReplyValueAsync(frame, "12.5", ct);

        await using var connection = await ConnectAsync(server);
        var result = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
        Assert.Equal(12.5, result.Value);
        Assert.Equal(DeviceQuality.Good, result.Quality);
    }

    [Fact]
    public async Task 正常写点_服务器收到write帧_回显请求值()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.FrameHandler = (frame, ct) =>
        {
            received.TrySetResult(frame.Text);
            return frame.Session.ReplyValueAsync(frame, "0", ct);
        };

        await using var connection = await ConnectAsync(server);
        var result = await connection.WritePointAsync(Bindings().Points["Speed"], 3.75, CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
        Assert.Equal(3.75, result.Value);
        var request = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("\"cmd\":\"write\"", request);
        Assert.Contains("\"source\":\"speed\"", request);
        Assert.Contains("3.75", request);
    }

    [Fact]
    public async Task 操作调用_command来自OperationBinding()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.FrameHandler = (frame, ct) =>
        {
            received.TrySetResult(frame.Text);
            return frame.Session.ReplyValueAsync(frame, "true", ct);
        };

        await using var connection = await ConnectAsync(server);
        var result = await connection.InvokeOperationAsync(Bindings().Operations["Command.Start"], null, CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
        var request = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("\"cmd\":\"do.start\"", request);
    }

    [Fact]
    public async Task 并发请求_粘包连续应答_逐帧正确配对()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        // 脚本：收集 3 个请求后一次性粘包发送 3 条应答（字节级拼接）。
        var pending = new List<TestDeviceFrame>();
        var flushGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.FrameHandler = async (frame, ct) =>
        {
            lock (pending)
            {
                pending.Add(frame);
                if (pending.Count < 3)
                {
                    return;
                }
            }

            await flushGate.Task;
            var ids = pending.Select(f => f.TryGetId() ?? -1).OrderBy(id => id).ToArray();
            await frame.Session.SendFramesAsync(
                ct,
                $"{{\"cmd\":\"read\",\"id\":{ids[0]},\"payload\":{{\"value\":1}}}}",
                $"{{\"cmd\":\"read\",\"id\":{ids[1]},\"payload\":{{\"value\":2}}}}",
                $"{{\"cmd\":\"read\",\"id\":{ids[2]},\"payload\":{{\"value\":3}}}}");
        };

        await using var connection = await ConnectAsync(server);
        var binding = Bindings().Points["Speed"];
        var task1 = connection.ReadPointAsync(binding, CancellationToken.None).AsTask();
        var task2 = connection.ReadPointAsync(binding, CancellationToken.None).AsTask();
        var task3 = connection.ReadPointAsync(binding, CancellationToken.None).AsTask();

        await TcpTestKit.WaitForAsync(() =>
        {
            lock (pending)
            {
                return pending.Count >= 3;
            }
        }, context: "收集 3 个请求");
        flushGate.TrySetResult();

        var results = await Task.WhenAll(task1, task2, task3);
        // 三个并发请求各自配对到自己的应答（值集合完整即证明 id 关联正确）。
        Assert.Equal([1.0, 2.0, 3.0], results.Select(r => (double)r.Value!).Order().ToArray());
        Assert.All(results, r => Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, r.TransportStatus));
    }

    [Fact]
    public async Task 不应答_超时返回TimedOut()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        // FrameHandler 为 null：静默吞帧（不应答脚本）。

        await using var connection = await ConnectAsync(server, requestTimeoutMs: 300);
        var result = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.TimedOut, result.TransportStatus);
        Assert.Contains("300", result.ProtocolStatus);
    }

    [Fact]
    public async Task 超时后迟到响应_孤儿丢弃_后续请求不受影响()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        var respondSlowly = true;
        server.FrameHandler = async (frame, ct) =>
        {
            if (respondSlowly)
            {
                await Task.Delay(600, ct);
                await frame.Session.ReplyValueAsync(frame, "999", ct);
                return;
            }

            await frame.Session.ReplyValueAsync(frame, "7", ct);
        };

        await using var connection = await ConnectAsync(server, requestTimeoutMs: 200);
        var first = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.TimedOut, first.TransportStatus);

        // 等待迟到响应（id 已解除登记）作为孤儿被消化。
        await Task.Delay(700);

        respondSlowly = false;
        var second = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, second.TransportStatus);
        Assert.Equal(7.0, second.Value);
    }

    [Fact]
    public async Task 重复发送同一响应_第二次孤儿丢弃()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.FrameHandler = async (frame, ct) =>
        {
            var line = $"{{\"cmd\":\"read\",\"id\":{frame.TryGetId()},\"payload\":{{\"value\":5}}}}";
            // 同一响应发两次（粘包一次写出）。
            await frame.Session.SendFramesAsync(ct, line, line);
        };

        await using var connection = await ConnectAsync(server);
        var first = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, first.TransportStatus);
        Assert.Equal(5.0, first.Value);

        // 重复帧已被孤儿丢弃：后续请求仍正常。
        var second = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, second.TransportStatus);
    }

    [Fact]
    public async Task 异常Response_error字段_返回ProtocolRejected并保留原文()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.FrameHandler = (frame, ct) =>
            frame.Session.SendFrameAsync($"{{\"cmd\":\"do.start\",\"id\":{frame.TryGetId()},\"error\":\"E42_BUSY\"}}", ct);

        await using var connection = await ConnectAsync(server);
        var result = await connection.InvokeOperationAsync(Bindings().Operations["Command.Start"], null, CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolRejected, result.TransportStatus);
        Assert.Equal("E42_BUSY", result.ProtocolStatus);
        Assert.Equal(DeviceIoFaultKind.RemoteRejected, result.FaultKind);
    }

    [Fact]
    public async Task 非法帧_解码失败_接收循环存活_后续正常帧继续处理()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.FrameHandler = async (frame, ct) =>
        {
            if (frame.TryGetId() == 1)
            {
                // 非法帧（非 JSON）：该请求得不到合法应答。
                await frame.Session.SendRawAsync(Encoding.UTF8.GetBytes("<<<garbage>>>\n"), ct);
                return;
            }

            await frame.Session.ReplyValueAsync(frame, "11", ct);
        };

        await using var connection = await ConnectAsync(server, requestTimeoutMs: 400);
        var first = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.TimedOut, first.TransportStatus);

        var second = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, second.TransportStatus);
        Assert.Equal(11.0, second.Value);
    }

    [Fact]
    public async Task 超长帧_按上限丢弃_正常帧继续处理()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.FrameHandler = async (frame, ct) =>
        {
            if (frame.TryGetId() == 1)
            {
                var oversized = Encoding.UTF8.GetBytes(new string('x', 200) + "\n");
                await frame.Session.SendRawAsync(oversized, ct);
                return;
            }

            await frame.Session.ReplyValueAsync(frame, "21", ct);
        };

        await using var connection = await ConnectAsync(
            server,
            requestTimeoutMs: 400,
            extraOptions: new Dictionary<string, string?> { ["maxFrameBytes"] = "64" });
        var first = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.TimedOut, first.TransportStatus);

        var second = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, second.TransportStatus);
        Assert.Equal(21.0, second.Value);
    }

    [Fact]
    public async Task 挂起请求时设备断连_返回ConnectionLost并发事件()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.FrameHandler = (frame, _) =>
        {
            frame.Session.Disconnect();
            return Task.CompletedTask;
        };

        await using var connection = await ConnectAsync(server);
        var readTask = connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None).AsTask();
        var result = await readTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(DeviceTransportStatus.ConnectionLost, result.TransportStatus);

        var connectionEvent = await connection.ConnectionEvents.ReadAsync(CancellationToken.None);
        Assert.Contains("连接丢失", connectionEvent.Reason);
        await TcpTestKit.WaitForAsync(() => connection.State != ProtocolConnectionState.Connected, context: "连接状态离开 Connected");
    }

    [Fact]
    public async Task 断线重连_新连接Epoch递增()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.FrameHandler = (frame, ct) => frame.Session.ReplyValueAsync(frame, "1", ct);

        var driver = TcpTestKit.CreateDriver();
        var options = TcpTestKit.ConnectionOptions(server.Port);
        await using var first = await driver.ConnectAsync(options, CancellationToken.None);
        var firstEpoch = first.CurrentEpoch;
        await first.CloseAsync(CancellationToken.None);

        await using var second = await driver.ConnectAsync(options, CancellationToken.None);
        Assert.Equal(firstEpoch + 1, second.CurrentEpoch);

        // 新连接可正常工作（重连后语义恢复）。
        var result = await second.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
    }

    [Fact]
    public async Task 主动推送无id帧_StartObservation收到匹配Source的notification()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        await using var connection = await ConnectAsync(server);
        using var observeCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var notifications = new List<ProtocolNotification>();
        var firstPush = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observeTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var notification in connection.StartObservationAsync([Bindings().Points["Status.Running"]], observeCts.Token))
                {
                    notifications.Add(notification);
                    firstPush.TrySetResult();
                }
            }
            catch (OperationCanceledException)
            {
                // 订阅取消：观察流正常结束。
            }
        });

        await server.WaitForConnectionAsync(1);
        var deviceSession = server.Sessions[0];
        // 周期重发推送直至订阅方收到（订阅登记与推送到达存在时序竞争，避免固定 Sleep）。
        using var resendCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var resendTask = Task.Run(async () =>
        {
            while (!firstPush.Task.IsCompleted && !resendCts.IsCancellationRequested)
            {
                await deviceSession.SendFrameAsync("{\"cmd\":\"status.running\",\"payload\":{\"value\":true}}", resendCts.Token);
                await Task.Delay(100, resendCts.Token);
            }
        });
        await firstPush.Task.WaitAsync(TimeSpan.FromSeconds(8));
        resendCts.Cancel();
        try
        {
            await resendTask;
        }
        catch (OperationCanceledException)
        {
        }

        observeCts.Cancel();
        await observeTask;

        // 重发期间可能收到多条：至少一条且全部 PointKey/值正确。
        Assert.NotEmpty(notifications);
        var push = notifications[0];
        Assert.Equal("Status.Running", push.PointKey);
        // 推送值与读应答同一物化约定（文档 #28）：转换为点位逻辑类型（bool），不得停留 JsonElement。
        Assert.IsType<bool>(push.Value);
        Assert.True((bool)push.Value!, "推送值应为 true");
        Assert.Equal(connection.CurrentEpoch, push.ConnectionEpoch);
        Assert.Equal(DeviceQuality.Good, push.Quality);
        Assert.All(notifications, n => Assert.Equal("Status.Running", n.PointKey));
    }

    [Fact]
    public async Task 推送无匹配Source订阅_丢弃不崩溃()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.FrameHandler = (frame, ct) => frame.Session.ReplyValueAsync(frame, "1", ct);
        await using var connection = await ConnectAsync(server);

        using var observeCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var observeTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var _ in connection.StartObservationAsync([Bindings().Points["Status.Running"]], observeCts.Token))
                {
                }
            }
            catch (OperationCanceledException)
            {
                // 订阅取消：观察流正常结束。
            }
        });

        await server.WaitForConnectionAsync(1);
        await Task.Delay(200);
        var deviceSession = server.Sessions[0];
        // cmd 不匹配任何 Source（unknown.source）：应被丢弃。
        await deviceSession.SendFrameAsync("{\"cmd\":\"unknown.source\",\"payload\":{\"value\":1}}", CancellationToken.None);
        await Task.Delay(300);

        // 连接仍可正常请求（未因无订阅推送崩溃）。
        var result = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
        observeCts.Cancel();
        await observeTask;
    }

    [Fact]
    public async Task 连接关闭_观察流结束()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        await using var connection = await ConnectAsync(server);

        var observeTask = Task.Run(async () =>
        {
            var count = 0;
            await foreach (var _ in connection.StartObservationAsync([Bindings().Points["Status.Running"]], CancellationToken.None))
            {
                count++;
            }

            return count;
        });

        await Task.Delay(200);
        await connection.CloseAsync(CancellationToken.None);
        var count = await observeTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task 关闭后原语_返回ConnectionLost()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.FrameHandler = (frame, ct) => frame.Session.ReplyValueAsync(frame, "1", ct);
        await using var connection = await ConnectAsync(server);
        await connection.CloseAsync(CancellationToken.None);

        var result = await connection.ReadPointAsync(Bindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ConnectionLost, result.TransportStatus);
    }
}
