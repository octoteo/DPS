using System.Collections.Concurrent;
using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Runtime.Tests.Fakes;

/// <summary>
/// 可编程假驱动：支持连接失败脚本、故障注入（写挂起/断连/质量 Bad）与交互记录。
/// </summary>
internal sealed class FakeProtocolDriver : IProtocolDriver
{
    public const string DriverProtocolId = "Fake";

    private readonly ConcurrentQueue<int> _pendingConnectFailures = new();
    private readonly ConcurrentDictionary<DeviceId, ConcurrentQueue<int>> _perDeviceFailures = new();
    private readonly ConcurrentQueue<string> _pendingContractErrors = new();
    private readonly object _gate = new();
    private int _epochCounter;

    public string ProtocolId => DriverProtocolId;

    public ProtocolCapabilities Capabilities { get; set; } =
        ProtocolCapabilities.Read | ProtocolCapabilities.Write |
        ProtocolCapabilities.Observe | ProtocolCapabilities.Invoke |
        ProtocolCapabilities.Quality | ProtocolCapabilities.SourceTimestamp;

    public List<FakeProtocolConnection> Connections { get; } = [];

    public int ConnectAttempts { get; private set; }

    public Task? ConnectGate { get; set; }

    /// <summary>注入建连失败脚本；指定 device 时仅影响该设备。</summary>
    public void QueueConnectFailures(int count, DeviceId? device = null)
    {
        ConcurrentQueue<int> queue;
        if (device is { } target)
        {
            queue = _perDeviceFailures.GetOrAdd(target, _ => new ConcurrentQueue<int>());
        }
        else
        {
            queue = _pendingConnectFailures;
        }

        for (var index = 0; index < count; index++)
        {
            queue.Enqueue(1);
        }
    }

    /// <summary>注入契约错误脚本：ConnectAsync 抛出非 DeviceIoException（文档 #22 Contract Error 路径）。</summary>
    public void QueueContractErrors(int count, string message = "驱动契约错误：非法状态转换")
    {
        for (var index = 0; index < count; index++)
        {
            _pendingContractErrors.Enqueue(message);
        }
    }

    public CompiledDeviceBindings Compile(BindingProfile profile, DeviceProfileDescriptor deviceProfile)
    {
        var pointDefinitions = deviceProfile.Points.ToDictionary(p => p.Key, StringComparer.Ordinal);
        var operationDefinitions = deviceProfile.Operations.ToDictionary(o => o.Key, StringComparer.Ordinal);

        return new CompiledDeviceBindings(
            new DeviceId("<compiler-backfill>"),
            DriverProtocolId,
            deviceProfile.ProfileId,
            profile.Points.ToDictionary(
                kv => kv.Key,
                kv => new CompiledPointBinding(kv.Key, pointDefinitions[kv.Key], kv.Value, kv.Value),
                StringComparer.Ordinal),
            profile.Operations.ToDictionary(
                kv => kv.Key,
                kv => new CompiledOperationBinding(kv.Key, operationDefinitions[kv.Key], kv.Value, kv.Value),
                StringComparer.Ordinal));
    }

    public async ValueTask<IProtocolConnection> ConnectAsync(
        ProtocolConnectionOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (ConnectGate is { } gate)
        {
            await gate.WaitAsync(cancellationToken);
        }

        ConnectAttempts++;
        if (_pendingContractErrors.TryDequeue(out var contractMessage))
        {
            throw new InvalidOperationException(contractMessage);
        }

        if (_perDeviceFailures.TryGetValue(options.DeviceId, out var deviceQueue) && deviceQueue.TryDequeue(out _))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConnectionFailed,
                $"脚本注入：设备 {options.DeviceId} 建连失败（定向，第 {ConnectAttempts} 次尝试）");
        }

        if (_pendingConnectFailures.TryDequeue(out _))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConnectionFailed,
                $"脚本注入：设备 {options.DeviceId} 建连失败（第 {ConnectAttempts} 次尝试）");
        }

        long epoch;
        lock (_gate)
        {
            epoch = ++_epochCounter;
        }

        var connection = new FakeProtocolConnection(options.DeviceId, epoch);
        Connections.Add(connection);
        return connection;
    }
}

/// <summary>
/// 可编程假连接：读值脚本、写挂起（超时/Unknown 注入）、通知推送与断连模拟。
/// </summary>
internal sealed class FakeProtocolConnection : IProtocolConnection
{
    private readonly Channel<ProtocolConnectionEvent> _events = Channel.CreateUnbounded<ProtocolConnectionEvent>();
    private readonly Channel<ProtocolNotification> _notifications = Channel.CreateUnbounded<ProtocolNotification>();
    private readonly object _gate = new();
    private bool _blockWrites;
    private TaskCompletionSource _writeGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public FakeProtocolConnection(DeviceId deviceId, long epoch)
    {
        DeviceId = deviceId;
        Epoch = epoch;
    }

    public DeviceId DeviceId { get; }

    public long Epoch { get; }

    public ProtocolConnectionState State { get; private set; } = ProtocolConnectionState.Connected;

    public long CurrentEpoch => Epoch;

    public ChannelReader<ProtocolConnectionEvent> ConnectionEvents => _events.Reader;

    /// <summary>写/调用是否挂起（模拟设备无响应，用于超时与 Unknown 注入）；置 true 会重新武装挂起门闩。</summary>
    public bool BlockWrites
    {
        get => _blockWrites;
        set
        {
            lock (_gate)
            {
                _blockWrites = value;
                if (value)
                {
                    _writeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }
            }
        }
    }

    /// <summary>解除写挂起：唤醒已在门闩上等待的写/调用。</summary>
    public void ReleaseWrites()
    {
        lock (_gate)
        {
            _blockWrites = false;
            _writeGate.TrySetResult();
        }
    }

    /// <summary>每次写操作抛出的异常（null = 正常成功）。</summary>
    public DeviceIoException? WriteFault { get; set; }

    /// <summary>调用操作的可编程返回值。</summary>
    public object? InvokeResponseValue { get; set; }

    /// <summary>按点位覆写读值。</summary>
    public Dictionary<string, ProtocolOperationResult> ScriptedReads { get; } = new(StringComparer.Ordinal);

    /// <summary>默认读值（未脚本点位）。</summary>
    public object? DefaultReadValue { get; set; }

    public ConcurrentQueue<(string PointKey, object? Value)> Writes { get; } = [];

    public ConcurrentQueue<(string OperationKey, object? Value)> Invocations { get; } = [];

    public int ObservationStarts => Volatile.Read(ref _observationStarts);

    private int _observationStarts;

    public async ValueTask<ProtocolOperationResult> ReadPointAsync(
        CompiledPointBinding binding,
        CancellationToken cancellationToken)
    {
        await Task.Yield();
        if (ScriptedReads.TryGetValue(binding.PointKey, out var scripted))
        {
            return scripted;
        }

        return new ProtocolOperationResult(
            DeviceTransportStatus.ProtocolSucceeded,
            DefaultReadValue,
            ProtocolStatus: null,
            SourceTimestamp: DateTimeOffset.UtcNow,
            Quality: DeviceQuality.Good);
    }

    public async ValueTask<ProtocolOperationResult> WritePointAsync(
        CompiledPointBinding binding,
        object? value,
        CancellationToken cancellationToken)
    {
        Writes.Enqueue((binding.PointKey, value));
        await AwaitWriteGateAsync(cancellationToken);
        if (WriteFault is not null)
        {
            throw WriteFault;
        }

        return new ProtocolOperationResult(
            DeviceTransportStatus.ProtocolSucceeded,
            value,
            SourceTimestamp: DateTimeOffset.UtcNow,
            Quality: DeviceQuality.Good);
    }

    public async ValueTask<ProtocolOperationResult> InvokeOperationAsync(
        CompiledOperationBinding binding,
        object? request,
        CancellationToken cancellationToken)
    {
        Invocations.Enqueue((binding.OperationKey, request));
        await AwaitWriteGateAsync(cancellationToken);
        if (WriteFault is not null)
        {
            throw WriteFault;
        }

        return new ProtocolOperationResult(
            DeviceTransportStatus.ProtocolSucceeded,
            InvokeResponseValue,
            SourceTimestamp: DateTimeOffset.UtcNow,
            Quality: DeviceQuality.Good);
    }

    public async IAsyncEnumerable<ProtocolNotification> StartObservationAsync(
        IReadOnlyCollection<CompiledPointBinding> bindings,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _observationStarts);
        await foreach (var notification in _notifications.Reader.ReadAllAsync(cancellationToken))
        {
            yield return notification;
        }
    }

    public ValueTask CloseAsync(CancellationToken cancellationToken)
    {
        MarkClosed("CloseAsync");
        return ValueTask.CompletedTask;
    }

    /// <summary>推送一条观察通知（Runtime 会话通道消费）。</summary>
    public void PublishNotification(
        string pointKey,
        object? value,
        DeviceQuality quality = DeviceQuality.Good,
        string? protocolStatus = null) =>
        _notifications.Writer.TryWrite(new ProtocolNotification(
            pointKey,
            value,
            quality,
            Epoch,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            protocolStatus));

    /// <summary>模拟连接丢失：通知事件流 + 释放挂起写 + 结束观察流。</summary>
    public void SimulateConnectionLost(string reason) =>
        MarkClosed($"连接丢失：{reason}");

    public ValueTask DisposeAsync() => default;

    private async Task AwaitWriteGateAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            TaskCompletionSource gate;
            lock (_gate)
            {
                if (!_blockWrites)
                {
                    return;
                }

                gate = _writeGate;
            }

            try
            {
                await gate.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Runtime 的命令超时/会话取消路径：向调用方传播取消。
                throw;
            }
        }
    }

    private void MarkClosed(string reason)
    {
        lock (_gate)
        {
            if (State == ProtocolConnectionState.Closed)
            {
                return;
            }

            State = ProtocolConnectionState.Closed;
            _writeGate.TrySetCanceled();
        }

        _events.Writer.TryWrite(new ProtocolConnectionEvent(DateTimeOffset.UtcNow, reason));
        _events.Writer.TryComplete();
        _notifications.Writer.TryComplete();
    }
}
