using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;

namespace Domec.DPS.Communication.Runtime.Runtime;

/// <summary>命令种类。</summary>
internal enum DeviceCommandKind
{
    /// <summary>要求访问设备的 Fresh Read。</summary>
    Read = 0,

    /// <summary>写点位。</summary>
    Write = 1,

    /// <summary>调用操作。</summary>
    Invoke = 2,
}

/// <summary>命令执行结果（Unknown 必须是一等结果，文档 #53）。</summary>
internal sealed record CommandOutcome(
    DeviceTransportStatus Status,
    object? Value = null,
    string? ProtocolStatus = null,
    string? Detail = null,
    Domec.DPS.Domain.Devices.DeviceQuality Quality = Domec.DPS.Domain.Devices.DeviceQuality.Unknown,
    DateTimeOffset? SourceTimestamp = null,
    DeviceIoFaultKind? FaultKind = null);

/// <summary>单条设备命令工作项。</summary>
internal sealed class DeviceCommandWork(
    Guid commandId,
    DeviceCommandKind kind,
    DeviceIoPriority priority,
    CompiledPointBinding? point,
    CompiledOperationBinding? operation,
    object? value,
    string? correlationId,
    DateTimeOffset enqueuedAt,
    string? user = null,
    TimeSpan? timeout = null,
    DeviceIoRequestClass? requestClass = null)
{
    public Guid CommandId { get; } = commandId;

    public DeviceCommandKind Kind { get; } = kind;

    public DeviceIoPriority Priority { get; } = priority;

    public CompiledPointBinding? Point { get; } = point;

    public CompiledOperationBinding? Operation { get; } = operation;

    public object? Value { get; } = value;

    public string? CorrelationId { get; } = correlationId;

    public DateTimeOffset EnqueuedAt { get; } = enqueuedAt;

    /// <summary>发起用户（审计用，文档 #47；来自 DeviceIoContext.User）。</summary>
    public string? User { get; } = user;

    public TimeSpan? Timeout { get; } = timeout;

    public DeviceIoRequestClass RequestClass { get; } = requestClass ?? priority switch
    {
        DeviceIoPriority.P0System => DeviceIoRequestClass.Recovery,
        DeviceIoPriority.P2ConfirmRead => DeviceIoRequestClass.FreshRead,
        DeviceIoPriority.P3Observation => DeviceIoRequestClass.Observation,
        _ => DeviceIoRequestClass.ProductionCommand,
    };

    public TaskCompletionSource<CommandOutcome> Completion { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}

/// <summary>
/// 每设备有界优先级命令队列（文档 #36）。
///
/// 实现选择（简单可靠优先）：P0~P4 各一条有界 Channel（等容量）+ 优先级读取器：
/// - 每条通道天然保证同优先级 FIFO 与有界背压（BoundedChannelFullMode.Wait）；
/// - 读取器始终先按 TryRead 扫低编号（高优先级）通道；全空时以每通道一个持久
///   <c>WaitToReadAsync</c> 任务（不消费元素）+ Task.WhenAny 唤醒，避免轮询与预取——
///   预取会把元素偷出通道从而破坏容量边界语义，故不可用 ReadAsync 预读；
/// - 入队用 WaitToWriteAsync 背压等待，超过时限抛 <see cref="DeviceQueueCapacityExceededException"/>。
///
/// 安全边界（文档 #36）：Emergency Stop / 安全门 / 安全停止不得进入本软件队列实现安全功能，
/// 必须继续属于安全 PLC / 安全回路边界；本队列只服务非安全的软件级 I/O 优先级调度。
/// </summary>
internal sealed class DeviceCommandQueue
{
    private readonly DeviceId _deviceId;
    private readonly Channel<DeviceCommandWork>[] _channels;
    private readonly Task<bool>?[] _waitTasks = new Task<bool>?[5];
    private readonly bool[] _closed = new bool[5];
    private readonly object _readGate = new();

    public DeviceCommandQueue(DeviceId deviceId, DeviceRuntimeOptions options)
    {
        _deviceId = deviceId;
        _channels = Enumerable.Range(0, 5)
            .Select(_ => Channel.CreateBounded<DeviceCommandWork>(new BoundedChannelOptions(options.QueueCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                AllowSynchronousContinuations = false,
            }))
            .ToArray();
    }

    /// <summary>当前总深度（用于健康观测与背压断言）。</summary>
    public int Depth
    {
        get
        {
            var depth = 0;
            foreach (var channel in _channels)
            {
                depth += channel.Reader.Count;
            }

            return depth;
        }
    }

    /// <summary>
    /// 按优先级入队；队列满时最多等待 <paramref name="waitTimeout"/>，超时抛
    /// <see cref="DeviceQueueCapacityExceededException"/>（背压 + 明确容量错误）。
    /// </summary>
    public async Task EnqueueAsync(DeviceCommandWork work, TimeSpan waitTimeout, CancellationToken cancellationToken)
    {
        var channel = _channels[(int)work.Priority];
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(waitTimeout);

        while (true)
        {
            bool writable;
            try
            {
                writable = await channel.Writer.WaitToWriteAsync(timeoutSource.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new DeviceQueueCapacityExceededException(
                    _deviceId,
                    channel.Reader.Count,
                    $"设备 {_deviceId} 命令队列（优先级 {work.Priority}）已满，等待 {waitTimeout.TotalMilliseconds:0}ms 未能入队（命令 {work.CommandId}）");
            }

            if (!writable)
            {
                throw new DeviceQueueCapacityExceededException(
                    _deviceId,
                    channel.Reader.Count,
                    $"设备 {_deviceId} 命令通道（优先级 {work.Priority}）已关闭，拒绝命令 {work.CommandId}");
            }

            if (channel.Writer.TryWrite(work))
            {
                return;
            }

            // WaitToWriteAsync 与 TryWrite 之间存在极小竞争窗口：重试即可。
        }
    }

    /// <summary>
    /// 按严格优先级出队（P0 → P4）；同优先级 FIFO。
    /// </summary>
    public async ValueTask<DeviceCommandWork> DequeueAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Task<bool>[] waits;
            lock (_readGate)
            {
                // 先按优先级 TryRead（WaitToReadAsync 不消费元素，容量语义由通道自身保证）。
                for (var index = 0; index < 5; index++)
                {
                    if (_channels[index].Reader.TryRead(out var work))
                    {
                        return work;
                    }
                }

                for (var index = 0; index < 5; index++)
                {
                    if (_closed[index])
                    {
                        continue;
                    }

                    if (_channels[index].Reader.Completion.IsCompleted)
                    {
                        _closed[index] = true;
                        _waitTasks[index] = null;
                        continue;
                    }

                    if (_waitTasks[index] is null || _waitTasks[index]!.IsCompleted)
                    {
                        _waitTasks[index] = _channels[index].Reader.WaitToReadAsync(cancellationToken).AsTask();
                    }
                }

                waits = _waitTasks.Where(task => task is not null).Select(task => task!).ToArray();
                if (waits.Length == 0)
                {
                    throw new ChannelClosedException("设备命令队列已全部关闭");
                }
            }

            await Task.WhenAny(waits).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

            // 某通道可读（或取消/关闭）：回到循环按优先级重扫。
        }
    }

    /// <summary>
    /// 关闭全部入队口并清空剩余命令（以 ConnectionLost 完成）——用于停机时的确定性收敛，
    /// 保证等待结果的调用方不会悬挂。
    /// </summary>
    public void CompletePending()
    {
        lock (_readGate)
        {
            foreach (var channel in _channels)
            {
                channel.Writer.TryComplete();
            }

            DrainChannelsLocked("设备停止，命令未发送");
        }
    }

    /// <summary>
    /// 仅清空当前排队命令（以 ConnectionLost 完成），不关闭入队口——
    /// 用于进入 Faulted：后续授权重试成功后队列可继续使用。
    /// </summary>
    public void DrainPending() => DrainChannelsLocked("设备故障，命令未发送");

    private void DrainChannelsLocked(string detail)
    {
        foreach (var channel in _channels)
        {
            while (channel.Reader.TryRead(out var work))
            {
                work.Completion.TrySetResult(new CommandOutcome(DeviceTransportStatus.ConnectionLost, Detail: detail));
            }
        }
    }
}
