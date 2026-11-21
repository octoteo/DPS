using System.Collections.Concurrent;
using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.Runtime.Runtime;

public enum ConnectionRuntimeState
{
    Stopped = 0,
    Connecting = 1,
    Operational = 2,
    Reconnecting = 3,
    Faulted = 4,
    Stopping = 5,
}

/// <summary>
/// 物理连接唯一所有者。Logical Device 只获取 lease；关闭 lease 不关闭共享 Session/Socket。
/// </summary>
internal sealed class ConnectionRuntime : IAsyncDisposable
{
    private static readonly Action<ILogger, string, Exception?> LogCloseFailed =
        LoggerMessage.Define<string>(
            LogLevel.Debug,
            new EventId(2101, nameof(LogCloseFailed)),
            "ConnectionRuntime {ConnectionId} close failed");

    private readonly IProtocolDriver _driver;
    private readonly ProtocolConnectionOptions _connectionOptions;
    private readonly DeviceRuntimeOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly ConnectionOperationScheduler _scheduler;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<long, ConnectionLease> _leases = new();
    private CancellationTokenSource? _runSource;
    private Task? _runTask;
    private ConnectionSession? _session;
    private TaskCompletionSource<ConnectionSession> _connectedSignal =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _authorizedRetrySignal =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _leaseSequence;
    private long _epoch;
    private int _state = (int)ConnectionRuntimeState.Stopped;
    private Exception? _lastConnectionError;
    private bool _disposed;

    public ConnectionRuntime(
        string connectionId,
        IProtocolDriver driver,
        ProtocolConnectionOptions connectionOptions,
        DeviceRuntimeOptions options,
        TimeProvider timeProvider,
        ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            throw new ArgumentException("ConnectionRuntime ID is required.", nameof(connectionId));
        }

        ConnectionId = connectionId;
        _driver = driver ?? throw new ArgumentNullException(nameof(driver));
        _connectionOptions = connectionOptions ?? throw new ArgumentNullException(nameof(connectionOptions));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _scheduler = new ConnectionOperationScheduler(options.QueueCapacity);
    }

    public string ConnectionId { get; }

    public string ProtocolId => _driver.ProtocolId;

    public ProtocolCapabilities Capabilities => _driver.Capabilities;

    public ConnectionRuntimeState State => (ConnectionRuntimeState)Volatile.Read(ref _state);

    public long CurrentEpoch => Volatile.Read(ref _epoch);

    public int QueueDepth => _scheduler.Depth;

    public int ObservationSubscriptionCount
    {
        get
        {
            lock (_gate)
            {
                return _session?.Observations.SubscriptionCount ?? 0;
            }
        }
    }

    public void RequestAuthorizedRetry()
    {
        lock (_gate)
        {
            _lastConnectionError = null;
            if (_connectedSignal.Task.IsCompleted)
            {
                _connectedSignal = new TaskCompletionSource<ConnectionSession>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
            }

            _authorizedRetrySignal.TrySetResult();
        }
    }

    public async ValueTask<IProtocolConnection> AcquireAsync(DeviceId logicalDevice, CancellationToken cancellationToken)
    {
        EnsureStarted();
        while (true)
        {
            ConnectionSession session;
            Task<ConnectionSession> wait;
            Exception? connectionError;
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_session is { Cancellation.IsCancellationRequested: false } active &&
                    active.Connection.State == ProtocolConnectionState.Connected)
                {
                    session = active;
                    wait = Task.FromResult(active);
                }
                else
                {
                    session = null!;
                    wait = _connectedSignal.Task;
                }

                connectionError = _lastConnectionError;
            }

            if (session is null)
            {
                if (connectionError is not null)
                {
                    throw connectionError;
                }

                session = await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            var leaseId = Interlocked.Increment(ref _leaseSequence);
            var lease = new ConnectionLease(this, leaseId, logicalDevice, session);
            lock (_gate)
            {
                if (!ReferenceEquals(_session, session) ||
                    session.Cancellation.IsCancellationRequested ||
                    session.Connection.State != ProtocolConnectionState.Connected)
                {
                    continue;
                }

                _leases[leaseId] = lease;
                return lease;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task? runTask;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Volatile.Write(ref _state, (int)ConnectionRuntimeState.Stopping);
            _runSource?.Cancel();
            _connectedSignal.TrySetException(new ObjectDisposedException(nameof(ConnectionRuntime)));
            runTask = _runTask;
        }

        _scheduler.Complete($"ConnectionRuntime {ConnectionId} 已停止");
        if (runTask is not null)
        {
            try
            {
                await runTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 正常停机。
            }
        }

        foreach (var lease in _leases.Values)
        {
            lease.OnConnectionLost("ConnectionRuntime stopped");
        }

        Volatile.Write(ref _state, (int)ConnectionRuntimeState.Stopped);
        _scheduler.Dispose();
        _runSource?.Dispose();
    }

    internal void Release(long leaseId) => _leases.TryRemove(leaseId, out _);

    internal ValueTask<ProtocolOperationResult> ScheduleAsync(
        DeviceId logicalDevice,
        DeviceIoRequestClass requestClass,
        long expectedEpoch,
        Func<IProtocolConnection, CancellationToken, ValueTask<ProtocolOperationResult>> operation,
        CancellationToken cancellationToken)
    {
        if (expectedEpoch != CurrentEpoch)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.Disconnected,
                $"旧 ConnectionEpoch {expectedEpoch} 不得进入当前 Epoch {CurrentEpoch}");
        }

        return _scheduler.ScheduleAsync(logicalDevice, requestClass, operation, cancellationToken);
    }

    private void EnsureStarted()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_runTask is not null)
            {
                return;
            }

            _runSource = new CancellationTokenSource();
            _runTask = Task.Run(() => RunAsync(_runSource.Token), CancellationToken.None);
        }
    }

    private async Task RunAsync(CancellationToken runToken)
    {
        var failureCount = 0;
        while (!runToken.IsCancellationRequested)
        {
            IProtocolConnection? connection = null;
            ConnectionSession? session = null;
            try
            {
                Volatile.Write(ref _state, (int)(failureCount == 0
                    ? ConnectionRuntimeState.Connecting
                    : ConnectionRuntimeState.Reconnecting));
                connection = await _driver.ConnectAsync(_connectionOptions, runToken).ConfigureAwait(false);
                var epoch = Interlocked.Increment(ref _epoch);
                var sessionSource = CancellationTokenSource.CreateLinkedTokenSource(runToken);
                var observations = new ConnectionObservationHub(
                    connection,
                    epoch,
                    _scheduler,
                    _timeProvider,
                    sessionSource.Token);
                session = new ConnectionSession(connection, epoch, sessionSource, observations);
                lock (_gate)
                {
                    _session = session;
                    _lastConnectionError = null;
                    Volatile.Write(ref _state, (int)ConnectionRuntimeState.Operational);
                    _connectedSignal.TrySetResult(session);
                }

                failureCount = 0;
                var schedulerTask = _scheduler.RunAsync(connection, sessionSource.Token);
                var lost = await WaitForConnectionLossAsync(connection, sessionSource.Token).ConfigureAwait(false);
                sessionSource.Cancel();
                NotifySessionLost(session, lost);
                try
                {
                    await schedulerTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // 连接世代结束。
                }

                _scheduler.FailPending(
                    $"ConnectionRuntime {ConnectionId} 的 Epoch {epoch} 已结束，排队请求不得跨 Epoch 重放");

                throw new DeviceIoException(DeviceIoFaultKind.Disconnected, lost);
            }
            catch (OperationCanceledException) when (runToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                var hadOperationalSession = session is not null;
                failureCount = hadOperationalSession ? 0 : failureCount + 1;
                var terminalFailure = !hadOperationalSession &&
                    (exception is not DeviceIoException || failureCount >= _options.MaxConsecutiveReconnects);
                lock (_gate)
                {
                    if (ReferenceEquals(_session, session))
                    {
                        _session = null;
                    }

                    if (hadOperationalSession)
                    {
                        _lastConnectionError = null;
                        _connectedSignal = new TaskCompletionSource<ConnectionSession>(
                            TaskCreationOptions.RunContinuationsAsynchronously);
                    }
                    else
                    {
                        _lastConnectionError = exception;
                        _connectedSignal.TrySetException(exception);
                    }
                }

                Volatile.Write(ref _state, (int)(terminalFailure
                    ? ConnectionRuntimeState.Faulted
                    : ConnectionRuntimeState.Reconnecting));

                if (terminalFailure)
                {
                    try
                    {
                        if (_options.EnableBackgroundFaultRecovery && _options.FaultedProbeIntervalMs > 0)
                        {
                            using var timeoutCts = new CancellationTokenSource(_options.FaultedProbeIntervalMs);
                            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(runToken, timeoutCts.Token);
                            await _authorizedRetrySignal.Task.WaitAsync(linkedCts.Token).ConfigureAwait(false);
                        }
                        else
                        {
                            await _authorizedRetrySignal.Task.WaitAsync(runToken).ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException) when (runToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        // 超时周期自愈探测
                    }

                    lock (_gate)
                    {
                        _authorizedRetrySignal = new TaskCompletionSource(
                            TaskCreationOptions.RunContinuationsAsynchronously);
                    }

                    failureCount = 0;
                }

                lock (_gate)
                {
                    // The completed signal belongs to this physical connection attempt.  Keeping it
                    // published during backoff lets the same logical caller observe and count one
                    // failure repeatedly.  Rearm before the next attempt so new Acquire calls wait
                    // for fresh evidence instead of replaying a stale failure.
                    _lastConnectionError = null;
                    if (_connectedSignal.Task.IsCompleted)
                    {
                        _connectedSignal = new TaskCompletionSource<ConnectionSession>(
                            TaskCreationOptions.RunContinuationsAsynchronously);
                    }
                }

                var delay = DeviceRuntime.ComputeBackoff(Math.Max(1, failureCount), _options);
                await Task.Delay(delay, _timeProvider, runToken).ConfigureAwait(false);
            }
            finally
            {
                if (session is not null)
                {
                    await session.Observations.DisposeAsync().ConfigureAwait(false);
                }

                if (connection is not null)
                {
                    try
                    {
                        await connection.CloseAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception exception)
                    {
                        LogCloseFailed(_logger, ConnectionId, exception);
                    }

                    await connection.DisposeAsync().ConfigureAwait(false);
                }

                session?.Cancellation.Dispose();
            }
        }
    }

    private static async Task<string> WaitForConnectionLossAsync(
        IProtocolConnection connection,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var connectionEvent in connection.ConnectionEvents.ReadAllAsync(cancellationToken))
            {
                return connectionEvent.Reason;
            }

            return "连接事件流结束";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return "ConnectionRuntime stopping";
        }
    }

    private void NotifySessionLost(ConnectionSession session, string reason)
    {
        foreach (var lease in _leases.Values.Where(lease => lease.CurrentEpoch == session.Epoch))
        {
            lease.OnConnectionLost(reason);
        }
    }

    private sealed record ConnectionSession(
        IProtocolConnection Connection,
        long Epoch,
        CancellationTokenSource Cancellation,
        ConnectionObservationHub Observations);

    private sealed class ConnectionLease : IProtocolConnection, IConnectionRuntimeLease
    {
        private readonly ConnectionRuntime _owner;
        private readonly long _leaseId;
        private readonly DeviceId _logicalDevice;
        private readonly ConnectionSession _session;
        private readonly Channel<ProtocolConnectionEvent> _events = Channel.CreateUnbounded<ProtocolConnectionEvent>();
        private int _closed;

        public ConnectionLease(
            ConnectionRuntime owner,
            long leaseId,
            DeviceId logicalDevice,
            ConnectionSession session)
        {
            _owner = owner;
            _leaseId = leaseId;
            _logicalDevice = logicalDevice;
            _session = session;
        }

        public ProtocolConnectionState State => Volatile.Read(ref _closed) == 0 &&
            !_session.Cancellation.IsCancellationRequested &&
            _session.Connection.State == ProtocolConnectionState.Connected
            ? ProtocolConnectionState.Connected
            : ProtocolConnectionState.Closed;

        public long CurrentEpoch => _session.Epoch;

        public ChannelReader<ProtocolConnectionEvent> ConnectionEvents => _events.Reader;

        public ValueTask<ProtocolOperationResult> ReadPointAsync(
            CompiledPointBinding binding,
            CancellationToken cancellationToken) =>
            ReadPointAsync(binding, DeviceIoRequestClass.FreshRead, cancellationToken);

        public ValueTask<ProtocolOperationResult> ReadPointAsync(
            CompiledPointBinding binding,
            DeviceIoRequestClass requestClass,
            CancellationToken cancellationToken) =>
            _owner.ScheduleAsync(
                _logicalDevice,
                requestClass,
                CurrentEpoch,
                (connection, token) => connection.ReadPointAsync(binding, token),
                cancellationToken);

        public ValueTask<ProtocolOperationResult> WritePointAsync(
            CompiledPointBinding binding,
            object? value,
            CancellationToken cancellationToken) =>
            WritePointAsync(binding, value, DeviceIoPriority.P1Control, cancellationToken);

        public ValueTask<ProtocolOperationResult> WritePointAsync(
            CompiledPointBinding binding,
            object? value,
            DeviceIoPriority priority,
            CancellationToken cancellationToken) =>
            WritePointAsync(binding, value, MapPriority(priority), cancellationToken);

        public ValueTask<ProtocolOperationResult> WritePointAsync(
            CompiledPointBinding binding,
            object? value,
            DeviceIoRequestClass requestClass,
            CancellationToken cancellationToken) =>
            _owner.ScheduleAsync(
                _logicalDevice,
                requestClass,
                CurrentEpoch,
                (connection, token) => connection.WritePointAsync(binding, value, token),
                cancellationToken);

        public ValueTask<ProtocolOperationResult> InvokeOperationAsync(
            CompiledOperationBinding binding,
            object? request,
            CancellationToken cancellationToken) =>
            InvokeOperationAsync(binding, request, DeviceIoPriority.P1Control, cancellationToken);

        public ValueTask<ProtocolOperationResult> InvokeOperationAsync(
            CompiledOperationBinding binding,
            object? request,
            DeviceIoPriority priority,
            CancellationToken cancellationToken) =>
            InvokeOperationAsync(binding, request, MapPriority(priority), cancellationToken);

        public ValueTask<ProtocolOperationResult> InvokeOperationAsync(
            CompiledOperationBinding binding,
            object? request,
            DeviceIoRequestClass requestClass,
            CancellationToken cancellationToken) =>
            _owner.ScheduleAsync(
                _logicalDevice,
                requestClass,
                CurrentEpoch,
                (connection, token) => connection.InvokeOperationAsync(binding, request, token),
                cancellationToken);

        public async IAsyncEnumerable<ProtocolNotification> StartObservationAsync(
            IReadOnlyCollection<CompiledPointBinding> bindings,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _session.Cancellation.Token);
            await foreach (var notification in _session.Observations.ObserveAsync(
                _logicalDevice,
                bindings,
                linked.Token))
            {
                yield return notification;
            }
        }

        public ValueTask CloseAsync(CancellationToken cancellationToken)
        {
            Close();
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Close();
            return ValueTask.CompletedTask;
        }

        public void OnConnectionLost(string reason)
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0)
            {
                return;
            }

            _events.Writer.TryWrite(new ProtocolConnectionEvent(_owner._timeProvider.GetUtcNow(), reason));
            _events.Writer.TryComplete();
            _owner.Release(_leaseId);
        }

        private void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0)
            {
                return;
            }

            _events.Writer.TryComplete();
            _owner.Release(_leaseId);
        }

        private static DeviceIoRequestClass MapPriority(DeviceIoPriority priority) => priority switch
        {
            DeviceIoPriority.P0System => DeviceIoRequestClass.Recovery,
            DeviceIoPriority.P2ConfirmRead => DeviceIoRequestClass.FreshRead,
            DeviceIoPriority.P3Observation => DeviceIoRequestClass.Observation,
            _ => DeviceIoRequestClass.ProductionCommand,
        };
    }
}

internal interface IConnectionRuntimeLease
{
    ValueTask<ProtocolOperationResult> ReadPointAsync(
        CompiledPointBinding binding,
        DeviceIoRequestClass requestClass,
        CancellationToken cancellationToken);

    ValueTask<ProtocolOperationResult> WritePointAsync(
        CompiledPointBinding binding,
        object? value,
        DeviceIoRequestClass requestClass,
        CancellationToken cancellationToken);

    ValueTask<ProtocolOperationResult> InvokeOperationAsync(
        CompiledOperationBinding binding,
        object? request,
        DeviceIoRequestClass requestClass,
        CancellationToken cancellationToken);
}
