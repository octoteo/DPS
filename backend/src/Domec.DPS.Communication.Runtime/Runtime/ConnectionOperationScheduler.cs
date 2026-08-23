using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;

namespace Domec.DPS.Communication.Runtime.Runtime;

/// <summary>
/// 连接级有界公平 Scheduler。类别采用加权轮转，同一类别内按 Logical Device 轮转，
/// 因而 Observation 不能饿死 Production Command，单设备也不能独占连接。
/// </summary>
internal sealed class ConnectionOperationScheduler : IDisposable
{
    private static readonly DeviceIoRequestClass[] Schedule =
    [
        DeviceIoRequestClass.Recovery,
        DeviceIoRequestClass.ProductionCommand,
        DeviceIoRequestClass.Recovery,
        DeviceIoRequestClass.FreshRead,
        DeviceIoRequestClass.ProductionCommand,
        DeviceIoRequestClass.Observation,
        DeviceIoRequestClass.Recovery,
        DeviceIoRequestClass.ProductionCommand,
        DeviceIoRequestClass.FreshRead,
    ];

    private readonly object _gate = new();
    private readonly int _capacityPerClass;
    private readonly Dictionary<DeviceIoRequestClass, Dictionary<DeviceId, Queue<ScheduledConnectionOperation>>> _queues = [];
    private readonly Dictionary<DeviceIoRequestClass, Queue<DeviceId>> _deviceRotations = [];
    private readonly Dictionary<DeviceIoRequestClass, int> _depths = [];
    private readonly SemaphoreSlim _available = new(0);
    private int _scheduleCursor;
    private bool _completed;

    public ConnectionOperationScheduler(int capacityPerClass)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacityPerClass, 1);

        _capacityPerClass = capacityPerClass;
        foreach (var requestClass in Enum.GetValues<DeviceIoRequestClass>())
        {
            _queues[requestClass] = [];
            _deviceRotations[requestClass] = new Queue<DeviceId>();
            _depths[requestClass] = 0;
        }
    }

    public int Depth
    {
        get
        {
            lock (_gate)
            {
                return _depths.Values.Sum();
            }
        }
    }

    public async ValueTask<ProtocolOperationResult> ScheduleAsync(
        DeviceId deviceId,
        DeviceIoRequestClass requestClass,
        Func<IProtocolConnection, CancellationToken, ValueTask<ProtocolOperationResult>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var work = new ScheduledConnectionOperation(deviceId, requestClass, operation, cancellationToken);
        lock (_gate)
        {
            if (_completed)
            {
                throw new DeviceIoException(DeviceIoFaultKind.Disconnected, "ConnectionRuntime Scheduler 已停止");
            }

            if (_depths[requestClass] >= _capacityPerClass)
            {
                throw new DeviceQueueCapacityExceededException(
                    deviceId,
                    _depths[requestClass],
                    $"连接级 {requestClass} 队列已满，拒绝 Logical Device {deviceId} 的请求");
            }

            var deviceQueues = _queues[requestClass];
            if (!deviceQueues.TryGetValue(deviceId, out var queue))
            {
                queue = new Queue<ScheduledConnectionOperation>();
                deviceQueues[deviceId] = queue;
            }

            if (queue.Count == 0)
            {
                _deviceRotations[requestClass].Enqueue(deviceId);
            }

            queue.Enqueue(work);
            _depths[requestClass]++;
        }

        _available.Release();
        return await work.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RunAsync(IProtocolConnection connection, CancellationToken sessionToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        while (!sessionToken.IsCancellationRequested)
        {
            await _available.WaitAsync(sessionToken).ConfigureAwait(false);
            var work = DequeueFair();
            if (work is null)
            {
                continue;
            }

            if (work.CallerCancellation.IsCancellationRequested)
            {
                work.Completion.TrySetCanceled(work.CallerCancellation);
                continue;
            }

            if (connection.State != ProtocolConnectionState.Connected)
            {
                work.Completion.TrySetException(new DeviceIoException(
                    DeviceIoFaultKind.Disconnected,
                    "物理连接会话已关闭，排队操作未派发"));
                continue;
            }

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                sessionToken,
                work.CallerCancellation);
            try
            {
                var result = await work.Operation(connection, linked.Token).ConfigureAwait(false);
                work.Completion.TrySetResult(result);
            }
            catch (OperationCanceledException) when (work.CallerCancellation.IsCancellationRequested)
            {
                work.Completion.TrySetCanceled(work.CallerCancellation);
            }
            catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
            {
                work.Completion.TrySetException(new DeviceIoException(
                    DeviceIoFaultKind.Disconnected,
                    "物理连接会话结束，已派发操作结果未知"));
            }
            catch (Exception exception)
            {
                work.Completion.TrySetException(exception);
            }
        }
    }

    public void Complete(string reason)
    {
        List<ScheduledConnectionOperation> pending;
        lock (_gate)
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            pending = DrainPendingLocked();
        }

        foreach (var work in pending)
        {
            work.Completion.TrySetException(new DeviceIoException(DeviceIoFaultKind.Disconnected, reason));
        }
    }

    public void FailPending(string reason)
    {
        List<ScheduledConnectionOperation> pending;
        lock (_gate)
        {
            pending = DrainPendingLocked();
        }

        foreach (var work in pending)
        {
            work.Completion.TrySetException(new DeviceIoException(DeviceIoFaultKind.Disconnected, reason));
        }
    }

    public void Dispose() => _available.Dispose();

    private ScheduledConnectionOperation? DequeueFair()
    {
        lock (_gate)
        {
            for (var offset = 0; offset < Schedule.Length; offset++)
            {
                var index = (_scheduleCursor + offset) % Schedule.Length;
                var requestClass = Schedule[index];
                var rotations = _deviceRotations[requestClass];
                while (rotations.Count > 0)
                {
                    var deviceId = rotations.Dequeue();
                    var queue = _queues[requestClass][deviceId];
                    if (queue.Count == 0)
                    {
                        continue;
                    }

                    var work = queue.Dequeue();
                    _depths[requestClass]--;
                    if (queue.Count > 0)
                    {
                        rotations.Enqueue(deviceId);
                    }
                    else
                    {
                        _queues[requestClass].Remove(deviceId);
                    }

                    _scheduleCursor = (index + 1) % Schedule.Length;
                    return work;
                }
            }

            return null;
        }
    }

    private List<ScheduledConnectionOperation> DrainPendingLocked()
    {
        var pending = new List<ScheduledConnectionOperation>();
        foreach (var requestClass in Enum.GetValues<DeviceIoRequestClass>())
        {
            foreach (var queue in _queues[requestClass].Values)
            {
                pending.AddRange(queue);
                queue.Clear();
            }

            _queues[requestClass].Clear();
            _depths[requestClass] = 0;
            _deviceRotations[requestClass].Clear();
        }

        return pending;
    }

    private sealed class ScheduledConnectionOperation(
        DeviceId deviceId,
        DeviceIoRequestClass requestClass,
        Func<IProtocolConnection, CancellationToken, ValueTask<ProtocolOperationResult>> operation,
        CancellationToken callerCancellation)
    {
        public DeviceId DeviceId { get; } = deviceId;

        public DeviceIoRequestClass RequestClass { get; } = requestClass;

        public Func<IProtocolConnection, CancellationToken, ValueTask<ProtocolOperationResult>> Operation { get; } = operation;

        public CancellationToken CallerCancellation { get; } = callerCancellation;

        public TaskCompletionSource<ProtocolOperationResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
