using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Communication.Runtime.Tests.Fakes;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging.Abstractions;
using DeviceRuntimeState = Domec.DPS.Communication.Runtime.Runtime.DeviceRuntimeState;

namespace Domec.DPS.Communication.Runtime.Tests.Runtime;

public sealed class DeviceRuntimeTests : IAsyncLifetime
{
    private readonly FakeProtocolDriver _driver = new();
    private readonly DeviceRuntimeOptions _options = new()
    {
        QueueCapacity = 8,
        ReconnectMinMs = 1,
        ReconnectMaxMs = 4,
        MaxConsecutiveReconnects = 2,
        SyncTimeoutMs = 2000,
    };
    private DeviceRuntime _runtime = null!;
    private readonly ConcurrentQueue<DeviceRuntimeStateChange> _transitions = new();
    private Task _collector = null!;

    public async Task InitializeAsync()
    {
        var timing = new TimingProfile(null, null, null, 200, 1, 4);
        _runtime = CreateRuntime(timing);
        StartCollector(_runtime);
        _runtime.Enable();
        await _runtime.StartAsync();
        await WaitForStateAsync(DeviceRuntimeState.Ready);
    }

    public async Task DisposeAsync()
    {
        await _runtime.StopAsync();
        _runtime.Dispose();
    }

    private DeviceRuntime CreateRuntime(TimingProfile? timing = null, DeviceRuntimeOptions? options = null)
    {
        var bindings = _driver.Compile(TestKit.ConveyorFakeBinding(), ConveyorProfile.Descriptor)
            with { DeviceId = TestKit.ConveyorId };
        var connectionOptions = new ProtocolConnectionOptions(
            TestKit.ConveyorId,
            TestKit.ConnectionProfile(),
            timing ?? new TimingProfile(null, null, null, 200, 1, 4));
        return new DeviceRuntime(
            bindings,
            _driver,
            connectionOptions,
            NullLogger.Instance,
            TimeProvider.System,
            options ?? _options);
    }

    private void StartCollector(DeviceRuntime runtime) =>
        _collector = Task.Run(async () =>
        {
            await foreach (var change in runtime.StateChanges.ReadAllAsync())
            {
                _transitions.Enqueue(change);
            }
        });

    private static async Task WaitForStateAsync(DeviceRuntimeState target, DeviceRuntime runtime, TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(30));
        while (runtime.State != target)
        {
            await Task.Delay(10, cts.Token);
        }
    }

    private Task WaitForStateAsync(DeviceRuntimeState target, TimeSpan? timeout = null) =>
        WaitForStateAsync(target, _runtime, timeout);

    private async Task<List<DeviceRuntimeState>> WaitForTransitionsAsync(int count)
    {
        await TestKit.WaitForAsync(
            () => _transitions.Count >= count,
            context: $"等待 {count} 次状态转移（当前 {_transitions.Count}）");
        return _transitions.Take(count).Select(change => change.To).ToList();
    }

    private DeviceCommandWork WriteWork(object value, DeviceIoPriority priority = DeviceIoPriority.P1Control) =>
        new(
            Guid.NewGuid(),
            DeviceCommandKind.Write,
            priority,
            point: _runtime.Bindings.Points["Station3028.BoxLength"],
            operation: null,
            value,
            correlationId: null,
            DateTimeOffset.UtcNow);

    // ---- 文档 #22：启动路径逐转移 ----

    [Fact]
    public async Task StartupFollowsDocumentedTransitions()
    {
        // InitializeAsync 已完成 Enable→Start→Ready；校验完整序列。
        var transitions = await WaitForTransitionsAsync(4);
        Assert.Equal(
        [
            DeviceRuntimeState.Stopped,      // Disabled→Stopped (Enable)
            DeviceRuntimeState.Connecting,   // Stopped→Connecting (Start)
            DeviceRuntimeState.Synchronizing,// Connecting→Synchronizing (Connected)
            DeviceRuntimeState.Ready,        // Synchronizing→Ready (必需状态加载)
        ], transitions);
        Assert.Equal(1, _runtime.CurrentEpoch);
    }

    [Fact]
    public async Task ReadyTransitionsToDegradedOnBadQualityAndRecovers()
    {
        var connection = _driver.Connections.Single();

        connection.PublishNotification("Watchdog.LocalHeartbeat", false, DeviceQuality.Bad);
        await WaitForStateAsync(DeviceRuntimeState.Degraded);

        connection.PublishNotification("Watchdog.LocalHeartbeat", true, DeviceQuality.Good);
        await WaitForStateAsync(DeviceRuntimeState.Ready);
    }

    [Fact]
    public async Task ConnectionLostReconnectsAndIncrementsEpoch()
    {
        var firstConnection = _driver.Connections.Single();
        var firstEpoch = _runtime.CurrentEpoch;

        firstConnection.SimulateConnectionLost("测试注入断连");

        // 先等 Epoch 递增（断连瞬间 State 可能仍为 Ready，直接等 Ready 会假通过）。
        await TestKit.WaitForAsync(
            () => _runtime.CurrentEpoch == firstEpoch + 1,
            context: "重建连接后 Epoch 递增");
        await WaitForStateAsync(DeviceRuntimeState.Ready);

        Assert.True(_runtime.CurrentEpoch > firstEpoch, "重建连接后 Epoch 必须递增（文档 #23）");
        Assert.Equal(2, _driver.Connections.Count);
    }

    [Fact]
    public async Task ReconnectBackoffFollowsExponentialSequence()
    {
        var options = new DeviceRuntimeOptions { ReconnectMinMs = 100, ReconnectMaxMs = 400 };

        Assert.Equal(TimeSpan.FromMilliseconds(100), DeviceRuntime.ComputeBackoff(1, options));
        Assert.Equal(TimeSpan.FromMilliseconds(200), DeviceRuntime.ComputeBackoff(2, options));
        Assert.Equal(TimeSpan.FromMilliseconds(400), DeviceRuntime.ComputeBackoff(3, options));
        Assert.Equal(TimeSpan.FromMilliseconds(400), DeviceRuntime.ComputeBackoff(10, options));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task RetryThresholdTransitionsToFaultedAndAuthorizedRetryRecovers()
    {
        // 触发真实断连，随后注入 2 次建连失败（= MaxConsecutiveReconnects）→ Faulted。
        _driver.QueueConnectFailures(2);
        _driver.Connections.Single().SimulateConnectionLost("触发重连");
        await WaitForStateAsync(DeviceRuntimeState.Faulted);

        // Faulted 后入队被拒绝（Disconnected）。
        await Assert.ThrowsAsync<DeviceCommandNotDispatchedException>(
            () => _runtime.ExecuteCommandAsync(WriteWork(1), TimeSpan.FromMilliseconds(100), CancellationToken.None));

        // 授权重试 → Connecting → Ready（文档 #22 Authorized Retry）。
        _runtime.RequestAuthorizedRetry();
        await WaitForStateAsync(DeviceRuntimeState.Ready);
    }

    [Fact]
    public async Task DriverContractErrorTransitionsStraightToFaulted()
    {
        // 契约错误（非 DeviceIoException）直接 Faulted，需授权重试（文档 #22 Contract Error）。
        _driver.QueueContractErrors(1);
        _driver.Connections.Single().SimulateConnectionLost("触发重连");
        await WaitForStateAsync(DeviceRuntimeState.Faulted);

        _runtime.RequestAuthorizedRetry();
        await WaitForStateAsync(DeviceRuntimeState.Ready);
    }

    [Fact]
    public async Task StopFollowsStoppingThenStoppedAndDisableReturnsToDisabled()
    {
        await _runtime.StopAsync();
        await WaitForStateAsync(DeviceRuntimeState.Stopped);

        _runtime.Disable();
        Assert.Equal(DeviceRuntimeState.Disabled, _runtime.State);
        await Task.CompletedTask;
    }

    // ---- Epoch：旧会话通知丢弃（文档 #23） ----

    [Fact]
    public async Task StaleEpochNotificationsAreDropped()
    {
        var connection = _driver.Connections.Single();

        // 清空同步阶段积压的变更后再注入。
        while (_runtime.Changes.TryRead(out _))
        {
        }

        // 当前会话通知：进入 Changes 流。
        await _runtime.ApplyNotificationAsync(1, Notification("Station3028.BoxLength", 3.14));
        var accepted = await ReadSingleChangeAsync();
        Assert.Equal(3.14, accepted!.Value);

        // 旧 Epoch（< 当前 1）通知：直接丢弃。
        await _runtime.ApplyNotificationAsync(0, Notification("Station3028.BoxLength", 9.99));
        Assert.False(_runtime.Changes.TryRead(out _), "旧 Epoch 通知必须被丢弃");
    }

    // ---- 队列：背压 + 容量错误（文档 #36） ----

    [Fact]
    public async Task QueueSaturationBackpressuresThenThrowsCapacityError()
    {
        var options = new DeviceRuntimeOptions
        {
            QueueCapacity = 1,
            ReconnectMinMs = 1,
            ReconnectMaxMs = 2,
            MaxConsecutiveReconnects = 5,
            SyncTimeoutMs = 1000,
        };
        // Keep the in-flight write blocked well beyond the enqueue timeout so the
        // capacity assertion cannot race with the command execution timeout.
        var timing = new TimingProfile(null, null, null, 5000, 1, 2);
        using var runtime = CreateRuntime(timing, options);
        runtime.Enable();
        await runtime.StartAsync();
        await WaitForStateAsync(DeviceRuntimeState.Ready, runtime);

        var connection = _driver.Connections.Last();
        connection.BlockWrites = true;

        var inFlight = runtime.ExecuteCommandAsync(WriteWork(1), TimeSpan.FromSeconds(2), CancellationToken.None);
        await TestKit.WaitForAsync(() => connection.Writes.Count == 1, context: "第一条命令进入发送");

        var backpressured = runtime.ExecuteCommandAsync(WriteWork(2), TimeSpan.FromSeconds(2), CancellationToken.None);
        Assert.False(backpressured.IsCompleted, "容量已满：第二条命令应背压等待");
        Assert.Equal(1, runtime.QueueDepth);

        await Assert.ThrowsAsync<DeviceQueueCapacityExceededException>(
            () => runtime.ExecuteCommandAsync(WriteWork(3), TimeSpan.FromMilliseconds(100), CancellationToken.None));

        // 解除挂起：第一条完成 → 第二条入队执行。
        connection.ReleaseWrites();
        var firstOutcome = await inFlight;
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, firstOutcome.Status);
        var secondOutcome = await backpressured;
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, secondOutcome.Status);

        await runtime.StopAsync();
        runtime.Dispose();
    }

    // ---- Unknown 收敛（文档 #53） ----

    [Fact]
    public async Task InFlightWriteTimeoutConvergesToUnknown()
    {
        var connection = _driver.Connections.Single();
        connection.BlockWrites = true;

        var outcome = await _runtime.ExecuteCommandAsync(WriteWork(42), TimeSpan.FromSeconds(2), CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.Unknown, outcome.Status);
        connection.ReleaseWrites();
    }

    [Fact]
    public async Task WriteAfterConnectionLostDuringSendConvergesToUnknown()
    {
        var connection = _driver.Connections.Single();
        connection.BlockWrites = true;

        var pending = _runtime.ExecuteCommandAsync(WriteWork(7), TimeSpan.FromSeconds(2), CancellationToken.None);
        await TestKit.WaitForAsync(() => connection.Writes.Count == 1);

        connection.SimulateConnectionLost("发送中断连");
        var outcome = await pending;

        Assert.Equal(DeviceTransportStatus.Unknown, outcome.Status);
        await WaitForStateAsync(DeviceRuntimeState.Ready);
    }

    // ---- 优先级：P0 抢占 P1 ----

    [Fact]
    public async Task HigherPriorityWorkIsDequeuedFirst()
    {
        var connection = _driver.Connections.Single();
        connection.BlockWrites = true;

        // P4 先入队并占住执行器（在途挂起），随后 P1、P0 排队；释放后 P0 必须先于 P1 执行。
        var diagnostic = _runtime.ExecuteCommandAsync(
            WriteWork(4, DeviceIoPriority.P4Diagnostic), TimeSpan.FromSeconds(2), CancellationToken.None);
        await TestKit.WaitForAsync(() => connection.Writes.Count == 1, context: "P4 命令进入发送");

        var control = _runtime.ExecuteCommandAsync(
            WriteWork(1, DeviceIoPriority.P1Control), TimeSpan.FromSeconds(2), CancellationToken.None);
        var system = _runtime.ExecuteCommandAsync(
            WriteWork(0, DeviceIoPriority.P0System), TimeSpan.FromSeconds(2), CancellationToken.None);
        await TestKit.WaitForAsync(() => _runtime.QueueDepth == 2, context: "两条命令已入队");

        connection.ReleaseWrites();
        await Task.WhenAll(diagnostic, control, system);

        var writeOrder = connection.Writes.Select(write => (int)write.Value!).ToArray();
        Assert.Equal([4, 0, 1], writeOrder);
    }

    [Fact]
    public async Task CaptureHealth_TracksLatencyAndHeartbeatOnCommandExecution()
    {
        var initialHealth = _runtime.CaptureHealth();
        Assert.Equal(DeviceRuntimeState.Ready, initialHealth.State);
        Assert.NotNull(initialHealth.LastHeartbeatUtc);

        var outcome = await _runtime.ExecuteCommandAsync(WriteWork(42), TimeSpan.FromSeconds(2), CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, outcome.Status);

        var updatedHealth = _runtime.CaptureHealth();
        Assert.True(updatedHealth.LatencyMs > 0, "命令执行后往返延迟必须大于 0");
        Assert.NotNull(updatedHealth.LastHeartbeatUtc);
    }

    [Fact]
    public async Task WhenFaulted_WithBackgroundRecovery_AutoProbesAfterInterval()
    {
        // 配置：连续重试 1 次失败即进入 Faulted，自愈探测间隔 50ms
        var customOptions = new DeviceRuntimeOptions
        {
            QueueCapacity = 8,
            ReconnectMinMs = 1,
            ReconnectMaxMs = 2,
            MaxConsecutiveReconnects = 1,
            EnableBackgroundFaultRecovery = true,
            FaultedProbeIntervalMs = 50,
            SyncTimeoutMs = 2000,
        };

        var runtime = CreateRuntime(options: customOptions);
        var transitions = new ConcurrentQueue<DeviceRuntimeStateChange>();
        var collectorCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await foreach (var change in runtime.StateChanges.ReadAllAsync(collectorCts.Token))
                {
                    transitions.Enqueue(change);
                }
            }
            catch (OperationCanceledException) { }
        });

        runtime.Enable();
        await runtime.StartAsync();
        await TestKit.WaitForAsync(() => runtime.State == DeviceRuntimeState.Ready, context: "首次建连就绪");

        // 注入下一次建连失败，并模拟当前连接丢失
        _driver.QueueConnectFailures(1);
        _driver.Connections.Last().SimulateConnectionLost("模拟网络中断");

        await TestKit.WaitForAsync(() => runtime.State == DeviceRuntimeState.Faulted, context: "断网后重试超限进入 Faulted");
        Assert.Equal(DeviceRuntimeState.Faulted, runtime.State);

        // 自愈探测应在 50ms 后自动触发并成功回到 Ready
        await TestKit.WaitForAsync(() => runtime.State == DeviceRuntimeState.Ready, timeout: TimeSpan.FromSeconds(3), context: "自愈探测自动恢复通信");
        Assert.Equal(DeviceRuntimeState.Ready, runtime.State);

        collectorCts.Cancel();
        await runtime.StopAsync();
        runtime.Dispose();
    }

    [Fact]
    public async Task WhenFaulted_RequestAuthorizedRetry_ImmediatelyAwakens()
    {
        // 配置：连续重试 1 次失败即进入 Faulted，自愈探测关闭（保持死锁状态等待唤醒）
        var customOptions = new DeviceRuntimeOptions
        {
            QueueCapacity = 8,
            ReconnectMinMs = 1,
            ReconnectMaxMs = 2,
            MaxConsecutiveReconnects = 1,
            EnableBackgroundFaultRecovery = false,
            SyncTimeoutMs = 2000,
        };

        var runtime = CreateRuntime(options: customOptions);
        runtime.Enable();
        await runtime.StartAsync();
        await TestKit.WaitForAsync(() => runtime.State == DeviceRuntimeState.Ready, context: "首次建连就绪");

        _driver.QueueConnectFailures(1);
        _driver.Connections.Last().SimulateConnectionLost("模拟网络中断");

        await TestKit.WaitForAsync(() => runtime.State == DeviceRuntimeState.Faulted, context: "进入 Faulted");

        // 此时后台自愈已关闭，设备保持 Faulted
        await Task.Delay(100);
        Assert.Equal(DeviceRuntimeState.Faulted, runtime.State);

        // 显式触发授权重试唤醒
        runtime.RequestAuthorizedRetry();
        await TestKit.WaitForAsync(() => runtime.State == DeviceRuntimeState.Ready, timeout: TimeSpan.FromSeconds(3), context: "授权重试后立即恢复通信");
        Assert.Equal(DeviceRuntimeState.Ready, runtime.State);

        await runtime.StopAsync();
        runtime.Dispose();
    }

    private static ProtocolNotification Notification(string pointKey, object? value) => new(
        pointKey,
        value,
        DeviceQuality.Good,
        ConnectionEpoch: 1,
        SourceTimestamp: DateTimeOffset.UtcNow,
        ReceivedAt: DateTimeOffset.UtcNow);

    private async Task<DeviceChange?> ReadSingleChangeAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        return await _runtime.Changes.ReadAsync(cts.Token);
    }
}
