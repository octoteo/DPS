using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Health;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.Runtime.Runtime;

/// <summary>
/// Device Runtime（文档 #21/#22）：每台设备一个实例，负责生命周期、连接/重连、请求调度、超时、
/// Cancellation、Connection Epoch、观察计划与状态更新。
///
/// 状态机（文档 #22）：
/// Disabled→Stopped(Enable)；Stopped→Connecting(Start)；Connecting→Synchronizing(Connected)；
/// Synchronizing→Ready(必需状态加载)；Ready→Degraded(部分质量异常)；Degraded→Ready(质量恢复)；
/// Connecting/Synchronizing/Ready/Degraded→Reconnecting(失败/连接丢失)；Reconnecting→Connecting(重试)；
/// Reconnecting→Faulted(重试超限/契约错误)；Faulted→Connecting(授权重试)；
/// Ready/Degraded/Reconnecting/Faulted/Connecting/Synchronizing→Stopping(Stop)；Stopping→Stopped；Stopped→Disabled(Disable)。
///
/// 安全边界：本类型不实现任何安全功能（急停/安全门属于安全 PLC / 安全回路，文档 #36）。
/// </summary>
internal sealed class DeviceRuntime : IDisposable
{
    private const int DefaultRequestTimeoutMs = 5000;
    private const int StateChangeCapacity = 256;
    private const int ChangeStreamCapacity = 1024;

    private readonly CompiledDeviceBindings _bindings;
    private readonly ConnectionRuntime _connectionRuntime;
    private readonly bool _ownsConnectionRuntime;
    private readonly ProtocolConnectionOptions _connectionOptions;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly DeviceRuntimeOptions _options;
    private readonly Domec.DPS.Communication.Runtime.Auditing.IDeviceWriteAuditSink? _auditSink;

    private readonly object _stateGate = new();
    private readonly Channel<DeviceRuntimeStateChange> _stateChanges;
    private readonly Channel<DeviceChange> _changes;
    private readonly DeviceCommandQueue _queue;

    private int _stateValue = (int)DeviceRuntimeState.Disabled;
    private long _epoch;
    private long _version;
    private long _connectedSinceTicks;
    private long _lastHeartbeatTicks;
    private int _reconnectCount;
    private int _consecutiveFailures;
    private double _latencyMs;
    private TaskCompletionSource _readySignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _authorizedRetrySignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _runCts;
    private Task? _runLoop;
    private string? _lastError;

    public DeviceRuntime(
        CompiledDeviceBindings bindings,
        IProtocolDriver driver,
        ProtocolConnectionOptions connectionOptions,
        ILogger logger,
        TimeProvider timeProvider,
        DeviceRuntimeOptions options,
        Domec.DPS.Communication.Runtime.Auditing.IDeviceWriteAuditSink? auditSink = null)
    {
        _bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
        ArgumentNullException.ThrowIfNull(driver);
        _connectionOptions = connectionOptions ?? throw new ArgumentNullException(nameof(connectionOptions));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _auditSink = auditSink;
        _connectionRuntime = new ConnectionRuntime(
            $"{bindings.DeviceId.Value}.{driver.ProtocolId}",
            driver,
            connectionOptions,
            options,
            timeProvider,
            logger);
        _ownsConnectionRuntime = true;

        _stateChanges = Channel.CreateBounded<DeviceRuntimeStateChange>(
            new BoundedChannelOptions(StateChangeCapacity) { FullMode = BoundedChannelFullMode.DropOldest });
        _changes = Channel.CreateBounded<DeviceChange>(
            new BoundedChannelOptions(ChangeStreamCapacity) { FullMode = BoundedChannelFullMode.DropOldest });
        _queue = new DeviceCommandQueue(DeviceId, options);
    }

    internal DeviceRuntime(
        CompiledDeviceBindings bindings,
        ConnectionRuntime connectionRuntime,
        ProtocolConnectionOptions connectionOptions,
        ILogger logger,
        TimeProvider timeProvider,
        DeviceRuntimeOptions options,
        Domec.DPS.Communication.Runtime.Auditing.IDeviceWriteAuditSink? auditSink = null)
    {
        _bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
        _connectionRuntime = connectionRuntime ?? throw new ArgumentNullException(nameof(connectionRuntime));
        _connectionOptions = connectionOptions ?? throw new ArgumentNullException(nameof(connectionOptions));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _auditSink = auditSink;
        _ownsConnectionRuntime = false;

        _stateChanges = Channel.CreateBounded<DeviceRuntimeStateChange>(
            new BoundedChannelOptions(StateChangeCapacity) { FullMode = BoundedChannelFullMode.DropOldest });
        _changes = Channel.CreateBounded<DeviceChange>(
            new BoundedChannelOptions(ChangeStreamCapacity) { FullMode = BoundedChannelFullMode.DropOldest });
        _queue = new DeviceCommandQueue(DeviceId, options);
    }

    public DeviceId DeviceId => _bindings.DeviceId;

    public CompiledDeviceBindings Bindings => _bindings;

    /// <summary>当前状态。</summary>
    public DeviceRuntimeState State => (DeviceRuntimeState)Volatile.Read(ref _stateValue);

    /// <summary>设备级 Connection Epoch：每次成功重建连接递增（文档 #23）。</summary>
    public long CurrentEpoch => Volatile.Read(ref _epoch);

    /// <summary>最近一次错误描述（健康观测）。</summary>
    public string? LastError => Volatile.Read(ref _lastError);

    /// <summary>状态转移流（可观测）。</summary>
    public ChannelReader<DeviceRuntimeStateChange> StateChanges => _stateChanges.Reader;

    /// <summary>设备值变化流（由 DeviceRuntimeHost 聚合进 DeviceStateStore）。</summary>
    public ChannelReader<DeviceChange> Changes => _changes.Reader;

    /// <summary>命令排队深度（健康观测）。</summary>
    public int QueueDepth => _queue.Depth;

    /// <summary>累计重连次数（健康观测）。</summary>
    public int ReconnectCount => Volatile.Read(ref _reconnectCount);

    /// <summary>连续通信失败次数（健康观测）。</summary>
    public int ConsecutiveFailures => Volatile.Read(ref _consecutiveFailures);

    /// <summary>最后一次交互通信往返延迟（毫秒）。</summary>
    public double LatencyMs => Volatile.Read(ref _latencyMs);

    /// <summary>最后一次成功通信时间戳（Utc）。</summary>
    public DateTimeOffset? LastHeartbeatUtc
    {
        get
        {
            var ticks = Volatile.Read(ref _lastHeartbeatTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    private int RequestTimeoutMs => _connectionOptions.Timing.RequestTimeoutMs ?? DefaultRequestTimeoutMs;

    /// <summary>Disabled→Stopped。</summary>
    public void Enable()
    {
        if (!TryTransition(DeviceRuntimeState.Stopped, "Enable", DeviceRuntimeState.Disabled))
        {
            throw new InvalidOperationException($"设备 {DeviceId} 状态 {State} 不允许 Enable（需 Disabled）");
        }
    }

    /// <summary>Stopped→Connecting，启动后台运行循环。</summary>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (!TryTransition(DeviceRuntimeState.Connecting, "Start", DeviceRuntimeState.Stopped))
        {
            throw new InvalidOperationException($"设备 {DeviceId} 状态 {State} 不允许 Start（需 Stopped）");
        }

        _runCts = new CancellationTokenSource();
        _runLoop = RunLoopAsync(_runCts.Token);
        return Task.CompletedTask;
    }

    /// <summary>任意运行态→Stopping→Stopped；未发送的排队命令以 ConnectionLost 收敛。</summary>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (State is DeviceRuntimeState.Stopped or DeviceRuntimeState.Disabled)
        {
            return;
        }

        TryTransition(
            DeviceRuntimeState.Stopping,
            "Stop",
            DeviceRuntimeState.Ready,
            DeviceRuntimeState.Degraded,
            DeviceRuntimeState.Reconnecting,
            DeviceRuntimeState.Faulted,
            DeviceRuntimeState.Connecting,
            DeviceRuntimeState.Synchronizing);

        _runCts?.Cancel();
        var loop = _runLoop;
        if (loop is not null)
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            }
            catch (TimeoutException)
            {
                CommunicationRuntimeLog.StopTimedOut(_logger, DeviceId.Value);
            }
        }

        _queue.CompletePending();
        if (_ownsConnectionRuntime)
        {
            await _connectionRuntime.DisposeAsync();
        }

        TryTransition(DeviceRuntimeState.Stopped, "停止完成", DeviceRuntimeState.Stopping);
        _changes.Writer.TryComplete();
        _stateChanges.Writer.TryComplete();
    }

    /// <summary>Stopped→Disabled。</summary>
    public void Disable()
    {
        if (!TryTransition(DeviceRuntimeState.Disabled, "Disable", DeviceRuntimeState.Stopped))
        {
            throw new InvalidOperationException($"设备 {DeviceId} 状态 {State} 不允许 Disable（需 Stopped）");
        }
    }

    /// <summary>Faulted→Connecting 的授权入口：现场确认后允许重试（文档 #22 Authorized Retry）。</summary>
    public void RequestAuthorizedRetry()
    {
        _connectionRuntime.RequestAuthorizedRetry();
        _authorizedRetrySignal.TrySetResult();
    }

    /// <summary>等待进入 Ready/Degraded；超时返回 false（后台继续重连，不阻塞启动，文档 #42）。</summary>
    public async Task<bool> WaitForReadyAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var deadline = _timeProvider.GetUtcNow() + timeout;
        while (true)
        {
            if (State is DeviceRuntimeState.Ready or DeviceRuntimeState.Degraded)
            {
                return true;
            }

            var remaining = deadline - _timeProvider.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                return false;
            }

            var signal = Volatile.Read(ref _readySignal);
            try
            {
                await signal.Task.WaitAsync(remaining, cancellationToken);
            }
            catch (TimeoutException)
            {
                return State is DeviceRuntimeState.Ready or DeviceRuntimeState.Degraded;
            }

            // 信号命中后重查状态：可能又离开了 Ready/Degraded。
        }
    }

    /// <summary>
    /// 提交命令到本设备的有界优先级队列并等待执行结果。
    /// 入队等待超时抛 <see cref="DeviceQueueCapacityExceededException"/>；
    /// 设备未在运行态（Disabled/Stopped/Faulted/Stopping）抛
    /// <see cref="DeviceCommandNotDispatchedException"/>（Disconnected）。
    /// 安全边界：急停/安全门不进入本队列（文档 #36）。
    /// </summary>
    public async Task<CommandOutcome> ExecuteCommandAsync(
        DeviceCommandWork work,
        TimeSpan enqueueTimeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);

        var state = State;
        if (state is DeviceRuntimeState.Disabled
            or DeviceRuntimeState.Stopped
            or DeviceRuntimeState.Faulted
            or DeviceRuntimeState.Stopping)
        {
            throw new DeviceCommandNotDispatchedException(
                DeviceIoFaultKind.Disconnected,
                $"设备 {DeviceId} 当前状态 {state}，不接受命令 {work.CommandId}");
        }

        await _queue.EnqueueAsync(work, enqueueTimeout, cancellationToken);
        return await work.Completion.Task.WaitAsync(cancellationToken);
    }

    /// <summary>通过与写/调用相同的 Runtime 与 Scheduler 执行 RequireFresh 读取。</summary>
    public async Task<FreshDeviceRead> ExecuteFreshReadAsync(
        CompiledPointBinding binding,
        DeviceIoOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(options);

        var work = new DeviceCommandWork(
            Guid.NewGuid(),
            DeviceCommandKind.Read,
            options.RequestClass switch
            {
                DeviceIoRequestClass.Recovery => DeviceIoPriority.P0System,
                DeviceIoRequestClass.ProductionCommand => DeviceIoPriority.P1Control,
                DeviceIoRequestClass.Observation => DeviceIoPriority.P3Observation,
                _ => DeviceIoPriority.P2ConfirmRead,
            },
            binding,
            operation: null,
            value: null,
            correlationId: null,
            _timeProvider.GetUtcNow(),
            timeout: options.Timeout,
            requestClass: options.RequestClass ?? DeviceIoRequestClass.FreshRead);

        var outcome = await ExecuteCommandAsync(work, TimeSpan.FromSeconds(5), cancellationToken);
        if (outcome.Status != DeviceTransportStatus.ProtocolSucceeded)
        {
            throw new DeviceIoException(
                outcome.Status == DeviceTransportStatus.ProtocolRejected
                    ? DeviceIoFaultKind.ProtocolError
                    : DeviceIoFaultKind.Unknown,
                outcome.Detail ?? $"设备 {DeviceId} 点位 {binding.PointKey} Fresh Read 失败",
                outcome.ProtocolStatus);
        }

        var receivedAt = _timeProvider.GetUtcNow();
        var epoch = CurrentEpoch;
        var version = await ApplyNotificationAsync(epoch, new ProtocolNotification(
            binding.PointKey,
            outcome.Value,
            outcome.Quality,
            epoch,
            outcome.SourceTimestamp,
            receivedAt,
            outcome.ProtocolStatus));

        return new FreshDeviceRead(
            outcome.Value,
            outcome.Quality,
            outcome.SourceTimestamp,
            receivedAt,
            epoch,
            version,
            outcome.ProtocolStatus);
    }

    /// <summary>健康快照（文档 #48 的结构子集，HealthCheck 注册留后续任务）。</summary>
    public DeviceRuntimeHealthEntry CaptureHealth()
    {
        var ticks = Volatile.Read(ref _connectedSinceTicks);
        var heartbeatTicks = Volatile.Read(ref _lastHeartbeatTicks);
        return new DeviceRuntimeHealthEntry(
            DeviceId,
            _bindings.ProtocolId,
            State,
            Volatile.Read(ref _epoch),
            _queue.Depth,
            Volatile.Read(ref _lastError),
            ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero),
            Volatile.Read(ref _reconnectCount),
            Volatile.Read(ref _consecutiveFailures),
            heartbeatTicks == 0 ? (ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero)) : new DateTimeOffset(heartbeatTicks, TimeSpan.Zero),
            Volatile.Read(ref _latencyMs));
    }

    /// <inheritdoc />
    public void Dispose() => _runCts?.Dispose();

    /// <summary>
    /// 应用一条协议通知：校验会话 Epoch（旧 Epoch 直接丢弃，文档 #23），
    /// 驱动 Ready↔Degraded 质量转移，并发布统一 <see cref="DeviceChange"/>。
    /// </summary>
    internal ValueTask<long> ApplyNotificationAsync(long sessionEpoch, ProtocolNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        Volatile.Write(ref _lastHeartbeatTicks, _timeProvider.GetUtcNow().UtcTicks);

        var currentEpoch = Volatile.Read(ref _epoch);
        if (sessionEpoch != currentEpoch)
        {
            CommunicationRuntimeLog.StaleNotificationDropped(_logger, DeviceId.Value, sessionEpoch, currentEpoch);
            return ValueTask.FromResult(Volatile.Read(ref _version));
        }

        if (notification.Quality == DeviceQuality.Bad)
        {
            TryTransition(DeviceRuntimeState.Degraded, $"点位 {notification.PointKey} 质量 Bad", DeviceRuntimeState.Ready);
        }
        else
        {
            TryTransition(DeviceRuntimeState.Ready, "质量恢复", DeviceRuntimeState.Degraded);
        }

        var version = Interlocked.Increment(ref _version);
        var change = new DeviceChange(
            DeviceId,
            new DevicePointKey(_bindings.DeviceProfileId, notification.PointKey),
            notification.Value,
            notification.Quality,
            notification.Quality == DeviceQuality.Good ? DeviceFreshness.Fresh : DeviceFreshness.Unknown,
            notification.SourceTimestamp,
            _timeProvider.GetUtcNow(),
            sessionEpoch,
            version);

        _changes.Writer.TryWrite(change);
        return ValueTask.FromResult(version);
    }

    /// <summary>指数退避序列：min·2^(attempt-1)，封顶 max（文档 #22 Reconnecting）。</summary>
    internal static TimeSpan ComputeBackoff(int attempt, DeviceRuntimeOptions options)
    {
        var factor = Math.Pow(2, Math.Max(0, attempt - 1));
        var milliseconds = Math.Min(options.ReconnectMinMs * factor, options.ReconnectMaxMs);
        return TimeSpan.FromMilliseconds(Math.Max(1, milliseconds));
    }

    private async Task RunLoopAsync(CancellationToken runToken)
    {
        var consecutiveFailures = 0;
        while (!runToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await _connectionRuntime.AcquireAsync(DeviceId, runToken);
                if (connection is null)
                {
                    throw new DeviceIoException(
                        DeviceIoFaultKind.ConnectionFailed,
                        $"ConnectionRuntime {_connectionRuntime.ConnectionId} 返回空 lease");
                }

                var epoch = Interlocked.Increment(ref _epoch);
                Volatile.Write(ref _connectedSinceTicks, _timeProvider.GetUtcNow().UtcTicks);
                CommunicationRuntimeLog.ConnectionEstablished(_logger, DeviceId.Value, epoch);

                if (!TryTransition(DeviceRuntimeState.Synchronizing, $"已连接（epoch {epoch}）", DeviceRuntimeState.Connecting))
                {
                    throw new DeviceIoException(DeviceIoFaultKind.Disconnected, $"意外状态 {State}，终止会话");
                }

                var (total, bad) = await SynchronizeAsync(connection, epoch, runToken);
                // 平滑降级为 Degraded，不切断物理会话

                consecutiveFailures = 0;
                Volatile.Write(ref _consecutiveFailures, 0);
                Volatile.Write(ref _lastHeartbeatTicks, _timeProvider.GetUtcNow().UtcTicks);

                if (bad > 0)
                {
                    CommunicationRuntimeLog.SyncDegraded(_logger, DeviceId.Value, bad, total);
                }

                if (!TryTransition(
                        bad == 0 ? DeviceRuntimeState.Ready : DeviceRuntimeState.Degraded,
                        bad == 0 ? "必需状态已同步" : $"部分点位质量异常（{bad}/{total}）",
                        DeviceRuntimeState.Synchronizing))
                {
                    throw new DeviceIoException(DeviceIoFaultKind.Disconnected, $"意外状态 {State}，终止会话");
                }

                // 正常返回 = 会话结束（连接丢失）；停止路径以 OperationCanceledException 离开。
                await RunSessionAsync(connection, epoch, runToken);
                throw new DeviceIoException(DeviceIoFaultKind.Disconnected, "连接已结束");
            }
            catch (OperationCanceledException) when (runToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                if (runToken.IsCancellationRequested)
                {
                    break;
                }

                Volatile.Write(ref _lastError, exception.Message);
                var handling = await HandleSessionFailureAsync(exception, consecutiveFailures, runToken);
                if (!handling.Continue)
                {
                    break;
                }

                consecutiveFailures = handling.NewFailureCount;
            }
        }
    }

    private sealed record FailureHandling(bool Continue, int NewFailureCount);

    /// <summary>会话失败处理：退避重连、重试超限/契约错误进入 Faulted（需授权重试）。</summary>
    private async Task<FailureHandling> HandleSessionFailureAsync(
        Exception exception,
        int consecutiveFailures,
        CancellationToken runToken)
    {
        if (exception is not DeviceIoException)
        {
            // Driver 契约错误：直接 Faulted，需授权重试（文档 #22 Contract Error）。
            Interlocked.Increment(ref _reconnectCount);
            Volatile.Write(ref _consecutiveFailures, consecutiveFailures + 1);
            TryTransition(
                DeviceRuntimeState.Reconnecting,
                exception.Message,
                DeviceRuntimeState.Connecting,
                DeviceRuntimeState.Synchronizing,
                DeviceRuntimeState.Ready,
                DeviceRuntimeState.Degraded);
            TryTransition(DeviceRuntimeState.Faulted, "驱动契约错误", DeviceRuntimeState.Reconnecting);
            CommunicationRuntimeLog.DeviceFaulted(_logger, DeviceId.Value, exception.Message);
            await WaitForAuthorizedRetryOrStopAsync(runToken);
            var retry = !runToken.IsCancellationRequested &&
                TryTransition(DeviceRuntimeState.Connecting, "授权重试/自愈探测", DeviceRuntimeState.Faulted);
            return new FailureHandling(retry, 0);
        }

        if (!TryTransition(
                DeviceRuntimeState.Reconnecting,
                exception.Message,
                DeviceRuntimeState.Connecting,
                DeviceRuntimeState.Synchronizing,
                DeviceRuntimeState.Ready,
                DeviceRuntimeState.Degraded))
        {
            return new FailureHandling(false, consecutiveFailures);
        }

        var failures = consecutiveFailures + 1;
        Interlocked.Increment(ref _reconnectCount);
        Volatile.Write(ref _consecutiveFailures, failures);
        if (failures >= _options.MaxConsecutiveReconnects)
        {
            TryTransition(DeviceRuntimeState.Faulted, "连续重连失败达到阈值", DeviceRuntimeState.Reconnecting);
            CommunicationRuntimeLog.DeviceFaulted(_logger, DeviceId.Value, exception.Message);
            await WaitForAuthorizedRetryOrStopAsync(runToken);
            var retry = !runToken.IsCancellationRequested &&
                TryTransition(DeviceRuntimeState.Connecting, "授权重试/自愈探测", DeviceRuntimeState.Faulted);
            return new FailureHandling(retry, 0);
        }

        var delay = ComputeBackoff(failures, _options);
        CommunicationRuntimeLog.ReconnectScheduled(
            _logger, DeviceId.Value, failures, (int)delay.TotalMilliseconds);
        try
        {
            await Task.Delay(delay, runToken);
        }
        catch (OperationCanceledException)
        {
            return new FailureHandling(false, failures);
        }

        var resumed = TryTransition(DeviceRuntimeState.Connecting, "重试", DeviceRuntimeState.Reconnecting);
        return new FailureHandling(resumed, failures);
    }

    /// <summary>
    /// 运行一个连接会话：观察流 + 命令执行器 + 连接监视，直至连接丢失或运行取消。
    /// 连接丢失时抛 <see cref="DeviceIoException"/>（Disconnected）交由运行循环处理。
    /// </summary>
    private async Task RunSessionAsync(IProtocolConnection connection, long epoch, CancellationToken runToken)
    {
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(runToken);
        var sessionToken = sessionCts.Token;
        var connectionLost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = new List<Task>();

        tasks.Add(Task.Run(() => MonitorConnectionAsync(connection, connectionLost, sessionToken), sessionToken));

        var observePoints = _bindings.Points.Values
            .Where(binding => binding.Definition.Access == DeviceAccess.ReadObserve)
            .ToArray();
        if (observePoints.Length > 0 && _connectionRuntime.Capabilities.HasFlag(ProtocolCapabilities.Observe))
        {
            tasks.Add(Task.Run(
                () => ObserveAsync(connection, epoch, observePoints, connectionLost, sessionToken), sessionToken));
        }

        tasks.Add(Task.Run(() => ProcessCommandsAsync(connection, epoch, connectionLost, sessionToken), sessionToken));

        var cancellation = Task.Delay(Timeout.InfiniteTimeSpan, sessionToken);
        try
        {
            var completed = await Task.WhenAny(connectionLost.Task, cancellation);
            if (completed == connectionLost.Task && !runToken.IsCancellationRequested)
            {
                var reason = Volatile.Read(ref _lastError);
                CommunicationRuntimeLog.ConnectionLost(_logger, DeviceId.Value, epoch, string.IsNullOrWhiteSpace(reason) ? "连接事件流报告丢失" : reason);
            }
        }
        finally
        {
            await sessionCts.CancelAsync();

            try
            {
                await connection.CloseAsync(CancellationToken.None);
            }
            catch (Exception exception)
            {
                Volatile.Write(ref _lastError, exception.Message);
            }

            try
            {
                await Task.WhenAll(tasks);
            }
            catch (OperationCanceledException)
            {
                // 会话取消属正常停机路径。
            }
        }

        if (runToken.IsCancellationRequested)
        {
            return;
        }

        if (connectionLost.Task.IsCompleted)
        {
            var detail = Volatile.Read(ref _lastError);
            var message = !string.IsNullOrWhiteSpace(detail) && detail != "连接丢失"
                ? detail
                : "连接丢失";
            throw new DeviceIoException(DeviceIoFaultKind.Disconnected, message);
        }
    }

    private async Task MonitorConnectionAsync(
        IProtocolConnection connection,
        TaskCompletionSource connectionLost,
        CancellationToken sessionToken)
    {
        try
        {
            await foreach (var connectionEvent in connection.ConnectionEvents.ReadAllAsync(sessionToken))
            {
                Volatile.Write(ref _lastError, connectionEvent.Reason);
                connectionLost.TrySetResult();
            }

            // 事件通道 Complete（含对端正常关闭）同样意味着会话结束。
            connectionLost.TrySetResult();
        }
        catch (OperationCanceledException)
        {
            // 会话取消：正常停机路径。
        }
        catch (Exception exception)
        {
            Volatile.Write(ref _lastError, exception.Message);
            connectionLost.TrySetResult();
        }
    }

    private async Task ObserveAsync(
        IProtocolConnection connection,
        long epoch,
        IReadOnlyCollection<CompiledPointBinding> bindings,
        TaskCompletionSource connectionLost,
        CancellationToken sessionToken)
    {
        try
        {
            await foreach (var notification in connection.StartObservationAsync(bindings, sessionToken))
            {
                await ApplyNotificationAsync(epoch, notification);
            }
        }
        catch (OperationCanceledException)
        {
            // 会话取消：正常停机路径。
        }
        catch (Exception exception)
        {
            Volatile.Write(ref _lastError, exception.Message);
            connectionLost.TrySetResult();
        }
    }

    private async Task ProcessCommandsAsync(
        IProtocolConnection connection,
        long epoch,
        TaskCompletionSource connectionLost,
        CancellationToken sessionToken)
    {
        while (!sessionToken.IsCancellationRequested)
        {
            DeviceCommandWork work;
            try
            {
                work = await _queue.DequeueAsync(sessionToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ChannelClosedException)
            {
                break;
            }

            var (outcome, fatal) = await ExecuteWorkAsync(connection, work, sessionToken);
            work.Completion.TrySetResult(outcome);
            CommunicationRuntimeLog.CommandCompleted(
                _logger, DeviceId.Value, work.CommandId, work.Priority.ToString(), outcome.Status.ToString());
            if (work.Kind is DeviceCommandKind.Write or DeviceCommandKind.Invoke)
            {
                await RecordWriteAuditAsync(work, outcome);
            }

            if (fatal)
            {
                connectionLost.TrySetResult();
                return;
            }
        }
    }

    /// <summary>
    /// 写操作审计下沉（文档 #47）：在本队列消费任务上下文调用（非协议回调线程，文档 #30）。
    /// 审计失败仅记录日志，不影响命令执行结果与设备会话。
    /// </summary>
    private async Task RecordWriteAuditAsync(DeviceCommandWork work, CommandOutcome outcome)
    {
        if (_auditSink is null)
        {
            return;
        }

        var completedAt = _timeProvider.GetUtcNow();
        var entry = new Domec.DPS.Communication.Abstractions.Auditing.DeviceWriteAuditEntry(
            DeviceId.Value,
            work.Point?.PointKey ?? work.Operation?.OperationKey ?? string.Empty,
            work.Kind == DeviceCommandKind.Write ? "Write" : "Invoke",
            SummarizeValue(work.Value),
            _bindings.ProtocolId,
            work.CorrelationId,
            work.CommandId.ToString("D"),
            work.User,
            work.EnqueuedAt,
            completedAt,
            (int)Math.Max(0, (completedAt - work.EnqueuedAt).TotalMilliseconds),
            outcome.Status.ToString(),
            outcome.ProtocolStatus);

        try
        {
            await _auditSink.RecordAsync(entry, CancellationToken.None);
        }
        catch (Exception exception)
        {
            CommunicationRuntimeLog.WriteAuditFailed(_logger, DeviceId.Value, work.CommandId, exception);
        }
    }

    /// <summary>值摘要（截断防泄漏；不序列化敏感凭证，文档 #47）。</summary>
    private static string SummarizeValue(object? value)
    {
        const int MaxLength = 256;
        var summary = value switch
        {
            null => "null",
            string text => text,
            _ => value.ToString() ?? value.GetType().Name,
        };
        return summary.Length <= MaxLength ? summary : summary[..MaxLength];
    }

    /// <summary>
    /// 执行单条命令。已发送（Sending）后连接丢失或超时且无法确认结果 →
    /// <see cref="DeviceTransportStatus.Unknown"/>（文档 #53，绝不猜测成功或失败）。
    /// </summary>
    private async Task<(CommandOutcome Outcome, bool Fatal)> ExecuteWorkAsync(
        IProtocolConnection connection,
        DeviceCommandWork work,
        CancellationToken sessionToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
        timeoutSource.CancelAfter(work.Timeout ?? TimeSpan.FromMilliseconds(RequestTimeoutMs));
        var startedAt = _timeProvider.GetUtcNow();
        var sw = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            var result = work.Kind switch
            {
                DeviceCommandKind.Read when connection is IConnectionRuntimeLease lease =>
                    await lease.ReadPointAsync(work.Point!, work.RequestClass, timeoutSource.Token),
                DeviceCommandKind.Read => await connection.ReadPointAsync(work.Point!, timeoutSource.Token),
                DeviceCommandKind.Write when connection is IConnectionRuntimeLease lease =>
                    await lease.WritePointAsync(work.Point!, work.Value, work.RequestClass, timeoutSource.Token),
                DeviceCommandKind.Write => await connection.WritePointAsync(work.Point!, work.Value, timeoutSource.Token),
                DeviceCommandKind.Invoke when connection is IConnectionRuntimeLease lease =>
                    await lease.InvokeOperationAsync(work.Operation!, work.Value, work.RequestClass, timeoutSource.Token),
                DeviceCommandKind.Invoke => await connection.InvokeOperationAsync(work.Operation!, work.Value, timeoutSource.Token),
                _ => throw new DeviceIoException(DeviceIoFaultKind.ConfigurationError, $"未知命令种类 {work.Kind}"),
            };

            var elapsedMs = Math.Max(0.1, (_timeProvider.GetUtcNow() - startedAt).TotalMilliseconds);
            Volatile.Write(ref _latencyMs, elapsedMs);
            Volatile.Write(ref _lastHeartbeatTicks, _timeProvider.GetUtcNow().UtcTicks);

            sw.Stop();
            Volatile.Write(ref _latencyMs, sw.Elapsed.TotalMilliseconds);
            return (MapOperationResult(result), false);
        }
        catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
        {
            return (UnknownOutcome("会话结束，命令在途结果不可知"), true);
        }
        catch (DeviceIoException exception) when (exception.FaultKind
            is DeviceIoFaultKind.Disconnected
            or DeviceIoFaultKind.ConnectionFailed)
        {
            return (UnknownOutcome($"发送后连接丢失：{exception.Message}"), true);
        }
        catch (Exception exception)
        {
            // 超时或其他异常：发送已开始，设备是否执行不可知 → Unknown。
            return (UnknownOutcome($"发送后异常，结果不可知：{exception.Message}"), false);
        }
    }

    private static CommandOutcome MapOperationResult(ProtocolOperationResult result) => result.TransportStatus switch
    {
        DeviceTransportStatus.ProtocolSucceeded => new CommandOutcome(
            DeviceTransportStatus.ProtocolSucceeded,
            result.Value,
            result.ProtocolStatus,
            Quality: result.Quality,
            SourceTimestamp: result.SourceTimestamp,
            FaultKind: result.FaultKind),
        DeviceTransportStatus.ProtocolRejected => new CommandOutcome(
            DeviceTransportStatus.ProtocolRejected, null, result.ProtocolStatus, FaultKind: result.FaultKind),
        _ => new CommandOutcome(
            DeviceTransportStatus.Unknown, result.Value, result.ProtocolStatus, "发送后未能确认结果"),
    };

    private static CommandOutcome UnknownOutcome(string detail) => new(DeviceTransportStatus.Unknown, Detail: detail);

    /// <summary>同步必需状态：读取全部可读点位一次，返回（总数, Bad 数）。</summary>
    private async Task<(int Total, int Bad)> SynchronizeAsync(
        IProtocolConnection connection,
        long epoch,
        CancellationToken runToken)
    {
        var readable = _bindings.Points.Values
            .Where(binding => binding.Definition.Access != DeviceAccess.WriteOnly)
            .ToArray();
        if (readable.Length == 0 || !_connectionRuntime.Capabilities.HasFlag(ProtocolCapabilities.Read))
        {
            return (0, 0);
        }

        using var syncSource = CancellationTokenSource.CreateLinkedTokenSource(runToken);
        var syncTimeoutMs = Math.Max(_options.SyncTimeoutMs, readable.Length * 25);
        syncSource.CancelAfter(TimeSpan.FromMilliseconds(syncTimeoutMs));

        var bad = 0;
        foreach (var binding in readable)
        {
            ProtocolOperationResult? result = null;
            try
            {
                result = await connection.ReadPointAsync(binding, syncSource.Token);
            }
            catch (OperationCanceledException)
            {
                bad += readable.Length - (Array.IndexOf(readable, binding) + 1) + 1;
                break;
            }
            catch (DeviceIoException)
            {
                bad++;
                continue;
            }

            var quality = result.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                ? result.Quality
                : DeviceQuality.Bad;
            if (quality == DeviceQuality.Bad)
            {
                bad++;
                continue;
            }

            await ApplyNotificationAsync(epoch, new ProtocolNotification(
                binding.PointKey,
                result.Value,
                quality,
                epoch,
                result.SourceTimestamp,
                _timeProvider.GetUtcNow(),
                result.ProtocolStatus));
        }

        return (readable.Length, bad);
    }

    private async Task WaitForAuthorizedRetryOrStopAsync(CancellationToken runToken)
    {
        // 单次等待：授权信号到达、自愈超时（或运行取消）即返回，由调用方执行 Faulted→Connecting 转移。
        while (State == DeviceRuntimeState.Faulted && !runToken.IsCancellationRequested)
        {
            var signal = Volatile.Read(ref _authorizedRetrySignal);
            if (signal.Task.IsCompleted)
            {
                Volatile.Write(ref _authorizedRetrySignal, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
                return;
            }

            try
            {
                if (_options.EnableBackgroundFaultRecovery && _options.FaultedProbeIntervalMs > 0)
                {
                    using var timeoutCts = new CancellationTokenSource(_options.FaultedProbeIntervalMs);
                    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(runToken, timeoutCts.Token);
                    await signal.Task.WaitAsync(linkedCts.Token);
                }
                else
                {
                    await signal.Task.WaitAsync(runToken);
                }

                Volatile.Write(ref _authorizedRetrySignal, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
                return;
            }
            catch (OperationCanceledException) when (!runToken.IsCancellationRequested)
            {
                // 超时触发低频自愈探测
                CommunicationRuntimeLog.DeviceProbeScheduled(_logger, DeviceId.Value, _options.FaultedProbeIntervalMs);
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>状态转移：仅当当前状态在 allowedFrom 中才允许；记录状态通道 + 日志；维护 Ready 信号。</summary>
    private bool TryTransition(DeviceRuntimeState to, string reason, params DeviceRuntimeState[] allowedFrom)
    {
        DeviceRuntimeState from;
        lock (_stateGate)
        {
            from = (DeviceRuntimeState)Volatile.Read(ref _stateValue);
            if (from == to || !allowedFrom.Contains(from))
            {
                return false;
            }

            Volatile.Write(ref _stateValue, (int)to);

            if (to is DeviceRuntimeState.Ready or DeviceRuntimeState.Degraded)
            {
                _readySignal.TrySetResult();
            }
            else if (from is DeviceRuntimeState.Ready or DeviceRuntimeState.Degraded)
            {
                _readySignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            if (to is DeviceRuntimeState.Reconnecting or DeviceRuntimeState.Faulted)
            {
                DrainChangesQueue();
                if (to == DeviceRuntimeState.Faulted)
                {
                    // 进入 Faulted 时清空信号，防止授权重试信号陈旧触发；排队命令确定性失败（不关闭入队口）。
                    _authorizedRetrySignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _queue.DrainPending();
                }
            }
        }

        var change = new DeviceRuntimeStateChange(DeviceId, from, to, _timeProvider.GetUtcNow(), reason, Volatile.Read(ref _epoch));
        _stateChanges.Writer.TryWrite(change);
        CommunicationRuntimeLog.StateTransition(_logger, DeviceId.Value, from.ToString(), to.ToString(), reason);
        return true;
    }
    private void DrainChangesQueue()
    {
        while (_changes.Reader.TryRead(out _)) { }
    }

}

internal sealed record FreshDeviceRead(
    object? Value,
    DeviceQuality Quality,
    DateTimeOffset? SourceTimestamp,
    DateTimeOffset ReceivedAt,
    long ConnectionEpoch,
    long Version,
    string? ProtocolStatus);
