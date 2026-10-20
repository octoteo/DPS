namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// PLC 模态报警弹窗状态快照。
/// </summary>
public sealed record PlcDialogState(
    string Area,
    bool IsRequested,
    string DialogCode,
    string DialogType,
    string DialogMessage,
    DateTimeOffset RequestedAt);

/// <summary>
/// PLC 模态报警弹窗生命周期协调契约。
/// </summary>
public interface IPlcDialogCoordinator
{
    /// <summary>
    /// 获取指定工区当前活动模态弹窗状态。
    /// </summary>
    PlcDialogState? GetCurrentDialog(string area);

    /// <summary>
    /// 尝试进入按钮脉冲下发流程（包含 300ms 快速点击防抖及工区排他锁）。
    /// </summary>
    bool TryBeginPulse(string area);

    /// <summary>
    /// 结束按钮脉冲下发流程并释放工区排他锁。
    /// </summary>
    void EndPulse(string area);

    /// <summary>
    /// 操作员响应完成回调。
    /// </summary>
    void CompleteOperatorResponse(string area, bool confirmed);

    /// <summary>
    /// 手动评估指定工区的弹窗请求信号跳变（支持单元测试与直接驱动）。
    /// </summary>
    Task EvaluateZoneDialogAsync(string area, bool isRequested, CancellationToken ct);
}
