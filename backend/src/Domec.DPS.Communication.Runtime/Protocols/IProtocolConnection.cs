using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Io;

namespace Domec.DPS.Communication.Runtime.Protocols;

/// <summary>协议连接生命周期状态。</summary>
public enum ProtocolConnectionState
{
    /// <summary>尚未建立。</summary>
    Disconnected = 0,

    /// <summary>建连中。</summary>
    Connecting = 1,

    /// <summary>已建立，可执行协议原语。</summary>
    Connected = 2,

    /// <summary>已关闭，不可再使用。</summary>
    Closed = 3,
}

/// <summary>连接事件（当前仅连接丢失；保留扩展位）。</summary>
public sealed record ProtocolConnectionEvent(
    DateTimeOffset Timestamp,
    string Reason);

/// <summary>
/// 协议连接（文档 #13）：Driver 建立连接后交由 DeviceRuntime 驱动的协议原语面。
/// 实现（Session/Socket/TcpSession）必须：
/// 1. 通过 <see cref="ConnectionEvents"/> 通道通知连接丢失/重建；
/// 2. <see cref="CurrentEpoch"/> 在重建 Session 后递增，标记所有通知（文档 #23）；
/// 3. 所有原语尊重 CancellationToken——Runtime 以超时表达 Unknown 收敛（文档 #53）。
/// </summary>
public interface IProtocolConnection : IAsyncDisposable
{
    /// <summary>当前连接状态。</summary>
    ProtocolConnectionState State { get; }

    /// <summary>连接会话纪元：每次成功重建连接递增（由 Driver 侧维护；Runtime 另维护设备级 Epoch）。</summary>
    long CurrentEpoch { get; }

    /// <summary>连接事件流（连接丢失等）；连接关闭时该通道 Complete。</summary>
    ChannelReader<ProtocolConnectionEvent> ConnectionEvents { get; }

    /// <summary>读取单个点。</summary>
    ValueTask<ProtocolOperationResult> ReadPointAsync(
        CompiledPointBinding binding,
        CancellationToken cancellationToken);

    /// <summary>写入单个点。写成功（ProtocolSucceeded）不等于机械动作完成（文档 #33）。</summary>
    ValueTask<ProtocolOperationResult> WritePointAsync(
        CompiledPointBinding binding,
        object? value,
        CancellationToken cancellationToken);

    /// <summary>调用操作（Trigger/Reset/...）。</summary>
    ValueTask<ProtocolOperationResult> InvokeOperationAsync(
        CompiledOperationBinding binding,
        object? request,
        CancellationToken cancellationToken);

    /// <summary>
    /// 启动观察流（文档 #12）：Driver 自行决定原生 Subscription（OPC UA）或受控周期读（Modbus），
    /// 产出统一的 <see cref="ProtocolNotification"/> 流；连接丢失/取消时流结束。
    /// </summary>
    IAsyncEnumerable<ProtocolNotification> StartObservationAsync(
        IReadOnlyCollection<CompiledPointBinding> bindings,
        CancellationToken cancellationToken);

    /// <summary>关闭连接（幂等）；关闭后所有原语返回 ConnectionLost 结果或抛 <see cref="DeviceIoException"/>。</summary>
    ValueTask CloseAsync(CancellationToken cancellationToken);
}

/// <summary>
/// 标记由 Runtime 统一调度轮询的观察连接。Driver 仍保留直接观察实现，供协议级测试与独立使用；
/// 进入 ConnectionRuntime 后，所有轮询读必须经过连接级 Scheduler。
/// </summary>
public interface IRuntimePolledObservationConnection
{
    /// <summary>Runtime 执行相邻观察轮询周期的最小间隔。</summary>
    TimeSpan ObservationPollInterval { get; }
}
