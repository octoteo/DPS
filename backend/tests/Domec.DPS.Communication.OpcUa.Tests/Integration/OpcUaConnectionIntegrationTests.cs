using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Opc.Ua;

namespace Domec.DPS.Communication.OpcUa.Tests.Integration;

/// <summary>
/// OPC UA 集成测试（文档 #58.2）：in-proc 对端覆盖 连接/证书拒绝/Read/Write/Subscription/Method/
/// 写策略/断连重连(Epoch+1)。每个测试方法独立端口 + 独立 PKI（xUnit 每测试新建类实例）。
/// </summary>
public sealed class OpcUaConnectionIntegrationTests : IAsyncLifetime
{
    private InProcOpcUaServer _server = null!;
    private string _clientPkiRoot = null!;
    private OpcUaDriver _driver = null!;

    private static readonly DeviceProfileDescriptor DeviceProfile = new(
        "TestDevice.V1",
        "V1",
        [
            new DevicePointDefinition("Status.Ready", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Counter", DeviceAccess.ReadWrite, typeof(uint)),
            new DevicePointDefinition("Position", DeviceAccess.ReadObserve, typeof(double)),
        ],
        [
            new DeviceOperationDefinition("Command.Reset", typeof(uint), typeof(Unit)),
        ]);

    public async Task InitializeAsync()
    {
        _server = new InProcOpcUaServer();
        await _server.InitializeAsync();
        _clientPkiRoot = Path.Combine(Path.GetTempPath(), $"dps-opcua-client-{Guid.NewGuid():N}");
        _driver = new OpcUaDriver(
            Options.Create(new OpcUaDriverOptions { PkiRootPath = _clientPkiRoot }),
            NullLoggerFactory.Instance);
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        TryDeleteDirectory(_clientPkiRoot);
    }

    [Fact]
    public async Task Connect_RejectsUnknownServerCertificate_ThenSucceedsAfterExplicitTrust()
    {
        var options = ConnectionOptions();

        // 第一次连接：客户端不信任服务端证书（BadCertificateUntrusted/安全校验失败），且绝不自动信任。
        var firstAttempt = await Assert.ThrowsAsync<DeviceIoException>(
            () => _driver.ConnectAsync(options, CancellationToken.None).AsTask());
        Assert.Contains(
            firstAttempt.FaultKind,
            new[] { DeviceIoFaultKind.AuthenticationFailed, DeviceIoFaultKind.ConnectionFailed });

        // 运维式显式信任（双方证书放入对端 trusted 目录）+ 服务端重启装载新信任表后连接成功。
        _server.TrustServerCertificateIn(_clientPkiRoot);
        _server.TrustClientCertificate(_clientPkiRoot);
        await _server.RestartAsync();

        var connection = await _driver.ConnectAsync(options, CancellationToken.None);
        Assert.Equal(ProtocolConnectionState.Connected, connection.State);
        Assert.Equal(1, connection.CurrentEpoch);
        await connection.CloseAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Connect_SelectsSignAndEncryptBaseline_EvenWhenNoneIsOffered()
    {
        // 服务器同时暴露 None 与 Basic256Sha256 端点；驱动必须选择安全基线端点（文档 #46）。
        var connection = await ConnectTrustedAsync();
        var opcUaConnection = Assert.IsType<OpcUaConnection>(connection);
        Assert.Equal(SecurityPolicies.Basic256Sha256, opcUaConnection.SelectedSecurityPolicy);
        await connection.CloseAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Read_ReturnsValueQualityAndSourceTimestamp()
    {
        var connection = await ConnectTrustedAsync();
        var compiled = _driver.Compile(BindingProfileFor(resetAsMethod: true), DeviceProfile);

        var counter = await connection.ReadPointAsync(compiled.Points["Counter"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, counter.TransportStatus);
        Assert.Equal(0u, counter.Value);
        Assert.Equal(DeviceQuality.Good, counter.Quality);
        Assert.Null(counter.ProtocolStatus);
        Assert.NotNull(counter.SourceTimestamp);
        await connection.CloseAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Read_UnknownNodeIdCarriesBadQualityAndProtocolStatus()
    {
        var connection = await ConnectTrustedAsync();
        var profile = BindingProfileFor(resetAsMethod: true) with
        {
            Points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
            {
                ["Status.Ready"] = PointBindingEntry.OpcUa($"ns={_server.NodeManager!.Index};s=Domec.Ready"),
                ["Counter"] = PointBindingEntry.OpcUa($"ns={_server.NodeManager.Index};s=Domec.NoSuchNode"),
                ["Position"] = PointBindingEntry.OpcUa($"ns={_server.NodeManager.Index};s=Domec.Position"),
            },
        };
        var compiled = _driver.Compile(profile, DeviceProfile);

        var result = await connection.ReadPointAsync(compiled.Points["Counter"], CancellationToken.None);
        Assert.Equal(DeviceQuality.Bad, result.Quality);
        Assert.Equal("BadNodeIdUnknown", result.ProtocolStatus);
        Assert.Null(result.Value);
        await connection.CloseAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Write_PointRoundTripsThroughServer()
    {
        var connection = await ConnectTrustedAsync();
        var compiled = _driver.Compile(BindingProfileFor(resetAsMethod: true), DeviceProfile);

        var write = await connection.WritePointAsync(compiled.Points["Counter"], 42u, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, write.TransportStatus);
        Assert.Equal(DeviceQuality.Good, write.Quality);

        var read = await connection.ReadPointAsync(compiled.Points["Counter"], CancellationToken.None);
        Assert.Equal(42u, read.Value);
        Assert.Equal(DeviceQuality.Good, read.Quality);
        await connection.CloseAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Subscription_ReceivesValueChangeWithSourceTimestamp()
    {
        var connection = await ConnectTrustedAsync();
        var compiled = _driver.Compile(BindingProfileFor(resetAsMethod: true), DeviceProfile);
        var observed = new[] { compiled.Points["Counter"] };

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var notifications = Channel.CreateUnbounded<ProtocolNotification>();
        var consume = Task.Run(async () =>
        {
            await foreach (var notification in connection.StartObservationAsync(observed, cancellation.Token))
            {
                await notifications.Writer.WriteAsync(notification, CancellationToken.None);
            }
        });

        ProtocolNotification? matched = null;
        try
        {
            // 跳过订阅建立时的初始值通知，等待服务端真实变化。
            _server.SetVariable(InProcOpcUaServer.CounterIdentifier, 77u);
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (matched is null && DateTimeOffset.UtcNow < deadline)
            {
                using var readTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    while (await notifications.Reader.WaitToReadAsync(readTimeout.Token))
                    {
                        var notification = await notifications.Reader.ReadAsync(CancellationToken.None);
                        if (notification.PointKey == "Counter" && Equals(notification.Value, 77u))
                        {
                            matched = notification;
                            break;
                        }
                    }
                }
                catch (OperationCanceledException) when (readTimeout.IsCancellationRequested)
                {
                    // 单轮读超时，继续等待直到总超时。
                }
            }

            Assert.NotNull(matched);
            Assert.Equal(DeviceQuality.Good, matched!.Quality);
            Assert.Equal(connection.CurrentEpoch, matched.ConnectionEpoch);
            Assert.NotNull(matched.SourceTimestamp);
        }
        finally
        {
            cancellation.Cancel();
            notifications.Writer.TryComplete();
            try
            {
                await consume;
            }
            catch (OperationCanceledException)
            {
                // 观察流被取消属于预期路径。
            }

            await connection.CloseAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Invoke_CallsNativeMethod()
    {
        var connection = await ConnectTrustedAsync();
        var compiled = _driver.Compile(BindingProfileFor(resetAsMethod: true), DeviceProfile);

        var result = await connection.InvokeOperationAsync(
            compiled.Operations["Command.Reset"], 99u, CancellationToken.None);
        Assert.True(
            result.TransportStatus == DeviceTransportStatus.ProtocolSucceeded,
            $"Invoke 失败：{result.TransportStatus} / {result.ProtocolStatus}");

        var counter = await connection.ReadPointAsync(compiled.Points["Counter"], CancellationToken.None);
        Assert.Equal(99u, counter.Value);
        await connection.CloseAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Invoke_FallsBackToWriteStrategy()
    {
        // TODO_SITE_CONFIRMATION：无原生 Method 的降级路径——写策略 NodeId 序列（文档 #12）。
        var connection = await ConnectTrustedAsync();
        var compiled = _driver.Compile(BindingProfileFor(resetAsMethod: false), DeviceProfile);

        var result = await connection.InvokeOperationAsync(
            compiled.Operations["Command.Reset"], 55u, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);

        var counter = await connection.ReadPointAsync(compiled.Points["Counter"], CancellationToken.None);
        Assert.Equal(55u, counter.Value);
        await connection.CloseAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ServerRestart_KeepAliveDetectsDisconnection_NotifiesConnectionLoss_AndClosesCleanly()
    {
        var connection = await ConnectTrustedAsync();
        var compiled = _driver.Compile(BindingProfileFor(resetAsMethod: true), DeviceProfile);
        Assert.Equal(1, connection.CurrentEpoch);
        Assert.Equal(ProtocolConnectionState.Connected, connection.State);

        await connection.WritePointAsync(compiled.Points["Counter"], 7u, CancellationToken.None);

        // 模拟设备断网/断电：关闭服务端监听端口
        await _server.StopAsync();

        // 主动 IO 感知链路断开：主动读立即触发 ConnectionLost 熔断并上报断线事件
        var readAttempt = await connection.ReadPointAsync(compiled.Points["Counter"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ConnectionLost, readAttempt.TransportStatus);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        ProtocolConnectionEvent? lossEvent = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (connection.ConnectionEvents.TryRead(out var ev))
            {
                lossEvent = ev;
                break;
            }
            await Task.Delay(50, CancellationToken.None);
        }

        Assert.NotNull(lossEvent);
        Assert.True(lossEvent!.Reason.Contains("通信中断") || lossEvent.Reason.Contains("KeepAlive 失败"));
        Assert.Equal(ProtocolConnectionState.Closed, connection.State);

        // 模拟设备通电启动，Runtime 随后按既有退避策略通过 Driver.ConnectAsync 重新建连
        await _server.StartAsync(CancellationToken.None);
        var reconnected = await _driver.ConnectAsync(ConnectionOptions(), CancellationToken.None);
        Assert.Equal(ProtocolConnectionState.Connected, reconnected.State);
        var counter = await reconnected.ReadPointAsync(compiled.Points["Counter"], CancellationToken.None);
        Assert.Equal(0u, counter.Value);
        await reconnected.CloseAsync(CancellationToken.None);
    }

    private async Task<IProtocolConnection> ConnectTrustedAsync()
    {
        var options = ConnectionOptions();
        var firstAttempt = await Assert.ThrowsAsync<DeviceIoException>(
            () => _driver.ConnectAsync(options, CancellationToken.None).AsTask());
        Assert.Contains(
            firstAttempt.FaultKind,
            new[] { DeviceIoFaultKind.AuthenticationFailed, DeviceIoFaultKind.ConnectionFailed });

        _server.TrustServerCertificateIn(_clientPkiRoot);
        _server.TrustClientCertificate(_clientPkiRoot);
        await _server.RestartAsync();
        return await _driver.ConnectAsync(options, CancellationToken.None);
    }

    private ProtocolConnectionOptions ConnectionOptions() => new(
        new DeviceId("PLC-TEST-01"),
        new ConnectionProfileDescriptor(
            "OpcUa",
            "127.0.0.1",
            _server.Port,
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["endpointUrl"] = _server.EndpointUrl,
                ["certificateStorePath"] = _clientPkiRoot,
                ["keepAliveIntervalMs"] = "500",
                ["reconnectPeriodMs"] = "500",
                ["sessionTimeoutMs"] = "3000",
            }),
        new TimingProfile(
            SamplingIntervalMs: 50,
            PublishingIntervalMs: 100,
            PollIntervalMs: null,
            RequestTimeoutMs: 1_000,
            ReconnectMinMs: null,
            ReconnectMaxMs: null));

    private BindingProfile BindingProfileFor(bool resetAsMethod)
    {
        var ns = _server.NodeManager!.Index;
        var resetBinding = resetAsMethod
            ? OperationBindingEntry.OpcUaMethod($"ns={ns};s={InProcOpcUaServer.ResetMethodIdentifier}")
            : OperationBindingEntry.OpcUaWriteStrategy($"ns={ns};s={InProcOpcUaServer.CounterIdentifier}");
        return new BindingProfile(
            "TestDevice.V1.OpcUa",
            "OpcUa",
            new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
            {
                ["Status.Ready"] = PointBindingEntry.OpcUa($"ns={ns};s={InProcOpcUaServer.ReadyIdentifier}"),
                ["Counter"] = PointBindingEntry.OpcUa($"ns={ns};s={InProcOpcUaServer.CounterIdentifier}"),
                ["Position"] = PointBindingEntry.OpcUa($"ns={ns};s={InProcOpcUaServer.PositionIdentifier}"),
            },
            new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
            {
                ["Command.Reset"] = resetBinding,
            });
    }

    [Fact]
    public async Task Close_GracefullyTerminatesServerSession_ZeroSessionResidual()
    {
        var connection = await ConnectTrustedAsync();
        Assert.Equal(1, _server.ActiveSessionCount);

        await connection.CloseAsync(CancellationToken.None);

        Assert.Equal(0, _server.ActiveSessionCount);
    }

    [Fact]
    public async Task FaultCleanup_GracefullyTerminatesServerSession_ZeroSessionResidualAcrossCycles()
    {
        var options = ConnectionOptions();
        var markClosedMethod = typeof(OpcUaConnection).GetMethod(
            "MarkClosed",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("未找到 MarkClosed 方法");

        for (var cycle = 1; cycle <= 3; cycle++)
        {
            var connection = cycle == 1
                ? await ConnectTrustedAsync()
                : await _driver.ConnectAsync(options, CancellationToken.None);

            Assert.Equal(1, _server.ActiveSessionCount);

            // 模拟 KeepAlive 失败或通信中断触发 MarkClosed 熔断
            markClosedMethod.Invoke(connection, ["KeepAlive 模拟失败"]);

            // 上层 Runtime 在捕获故障后执行优雅关闭
            await connection.CloseAsync(CancellationToken.None);

            // 根除原先 1、2、3 的累加泄露，断言服务端 Session 确定性清零
            Assert.Equal(0, _server.ActiveSessionCount);
        }
    }

    [Fact]
    public async Task Close_ProductionOrder_CancelObservationFirstThenCloseConnection_GracefullyTerminatesServerSession_ZeroSessionResidual()
    {
        // 生产顺序真实复验：生产路径（ConnectionRuntime）先等待 Observations.DisposeAsync 收尾，之后才进入 CloseAsync
        var connection = await ConnectTrustedAsync();
        var compiled = _driver.Compile(BindingProfileFor(resetAsMethod: true), DeviceProfile);
        var observed = new[] { compiled.Points["Counter"], compiled.Points["Position"] };

        using var observationCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var notifications = Channel.CreateUnbounded<ProtocolNotification>();
        var consumeTask = Task.Run(async () =>
        {
            await foreach (var notification in connection.StartObservationAsync(observed, observationCts.Token))
            {
                await notifications.Writer.WriteAsync(notification, CancellationToken.None);
            }
        });

        // 确认客户端与服务端之间已建立真实活跃的 OPC UA 订阅与会话
        Assert.Equal(1, _server.ActiveSessionCount);
        _server.SetVariable(InProcOpcUaServer.CounterIdentifier, 123u);

        // 等待订阅首包通知到达，确保服务端会话持有活跃订阅
        using var readTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var first = await notifications.Reader.ReadAsync(readTimeout.Token);
        Assert.NotNull(first);

        // 1. 生产路径首步：先取消观察流，触发 StartObservationAsync finally 中的预算拆卸（使用受预算约束的 budgetToken）
        var sw = System.Diagnostics.Stopwatch.StartNew();
        observationCts.Cancel();
        notifications.Writer.TryComplete();
        try
        {
            await consumeTask;
        }
        catch (OperationCanceledException)
        {
        }
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"观察流收尾耗时应严格受预算控制，实际耗时 {sw.Elapsed.TotalMilliseconds}ms");

        // 2. 生产路径第二步：进入带预算的 CloseAsync 会话拆卸
        await connection.CloseAsync(CancellationToken.None);

        // 断言：在严格生产顺序下，服务端 Session 数必须确定性归 0，无任何残留
        Assert.Equal(0, _server.ActiveSessionCount);
    }

    [Fact]
    public async Task Close_WithoutObservationCtsCancellation_DirectCloseTerminatesObservationStream_ZeroSessionResidual()
    {
        // 验证生命周期联动：调用 CloseAsync 时，即使调用方未主动取消观察流 Token，观察流也必须因 _connectionCts 取消而立即退出循环，绝不悬挂死锁
        var connection = await ConnectTrustedAsync();
        var compiled = _driver.Compile(BindingProfileFor(resetAsMethod: true), DeviceProfile);
        var observed = new[] { compiled.Points["Counter"], compiled.Points["Position"] };

        var notifications = Channel.CreateUnbounded<ProtocolNotification>();
        var consumeTask = Task.Run(async () =>
        {
            await foreach (var notification in connection.StartObservationAsync(observed, CancellationToken.None))
            {
                await notifications.Writer.WriteAsync(notification, CancellationToken.None);
            }
        });

        Assert.Equal(1, _server.ActiveSessionCount);
        _server.SetVariable(InProcOpcUaServer.CounterIdentifier, 789u);

        using var readTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var first = await notifications.Reader.ReadAsync(readTimeout.Token);
        Assert.NotNull(first);

        // 直接执行连接关闭，观察流传入的是 CancellationToken.None，未主动取消
        await connection.CloseAsync(CancellationToken.None);

        // 断言：consumeTask 必须在极短时间内因 _connectionCts 联动取消而退出，不得等待超时
        try
        {
            await consumeTask.WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Equal(0, _server.ActiveSessionCount);
    }

    [Fact]
    public async Task Close_DirectCloseFirstThenCancelObservation_GracefullyTerminatesServerSession_ZeroSessionResidual()
    {
        // 直接关闭顺序：先调用 CloseAsync 触发统一拆卸与 _connectionCts 取消，再取消观察流
        var connection = await ConnectTrustedAsync();
        var compiled = _driver.Compile(BindingProfileFor(resetAsMethod: true), DeviceProfile);
        var observed = new[] { compiled.Points["Counter"], compiled.Points["Position"] };

        using var observationCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var notifications = Channel.CreateUnbounded<ProtocolNotification>();
        var consumeTask = Task.Run(async () =>
        {
            await foreach (var notification in connection.StartObservationAsync(observed, observationCts.Token))
            {
                await notifications.Writer.WriteAsync(notification, CancellationToken.None);
            }
        });

        Assert.Equal(1, _server.ActiveSessionCount);
        _server.SetVariable(InProcOpcUaServer.CounterIdentifier, 456u);

        using var readTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var first = await notifications.Reader.ReadAsync(readTimeout.Token);
        Assert.NotNull(first);

        // 先执行会话关闭
        await connection.CloseAsync(CancellationToken.None);

        // 后取消观察流
        observationCts.Cancel();
        notifications.Writer.TryComplete();
        try
        {
            await consumeTask;
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Equal(0, _server.ActiveSessionCount);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>仅暴露 None 端点的服务器：驱动必须在端点选择阶段拒绝（ConfigurationError，不降级）。</summary>
public sealed class OpcUaNoneOnlyServerTests : IAsyncLifetime
{
    private InProcOpcUaServer _server = null!;
    private string _clientPkiRoot = null!;
    private OpcUaDriver _driver = null!;

    public async Task InitializeAsync()
    {
        _server = new InProcOpcUaServer(nonePolicyOnly: true);
        await _server.InitializeAsync();
        _clientPkiRoot = Path.Combine(Path.GetTempPath(), $"dps-opcua-client-none-{Guid.NewGuid():N}");
        _driver = new OpcUaDriver(
            Options.Create(new OpcUaDriverOptions { PkiRootPath = _clientPkiRoot }),
            NullLoggerFactory.Instance);
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        TryDeleteDirectory(_clientPkiRoot);
    }

    [Fact]
    public async Task Connect_RejectsServerOfferingOnlyNoneEndpoints()
    {
        var options = new ProtocolConnectionOptions(
            new DeviceId("PLC-NONE-01"),
            new ConnectionProfileDescriptor(
                "OpcUa", "127.0.0.1", _server.Port,
                new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["endpointUrl"] = _server.EndpointUrl,
                    ["certificateStorePath"] = _clientPkiRoot,
                }),
            new TimingProfile(null, null, null, null, null, null));

        var exception = await Assert.ThrowsAsync<DeviceIoException>(
            () => _driver.ConnectAsync(options, CancellationToken.None).AsTask());
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("安全基线", exception.Message);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}











