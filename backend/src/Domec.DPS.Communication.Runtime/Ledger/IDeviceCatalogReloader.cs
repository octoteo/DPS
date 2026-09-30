using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Runtime.Ledger;

/// <summary>候选重载与阶段结果。</summary>
public sealed record CatalogReloadResult(
    bool Succeeded,
    string? FailureReason,
    IReadOnlyList<string> FailedDevices,
    CandidateActivationIdentity Identity)
{
    public static CatalogReloadResult Success(CandidateActivationIdentity identity) =>
        new(true, null, [], identity);

    public static CatalogReloadResult Failed(
        CandidateActivationIdentity identity,
        string reason,
        IReadOnlyList<string>? failedDevices = null) =>
        new(false, reason, failedDevices ?? [], identity);
}

/// <summary>
/// 设备目录重载端口（四阶段确定性激活协议）：
/// 1. PrepareCandidateAsync: 读取候选资产、编译校验与沙箱探测，绝不激活运行图；
/// 2. SuspendOperationsAsync / ResumeOperationsAsync: 对受影响设备建立/解除业务切换门禁；
/// 3. ApplyAndPublishAsync: 持久化决策后由 Host 执行受控 ColdSwitch，发布新图并校验一致；
/// 4. AbortCandidateAsync: 放弃并释放候选沙箱资源；
/// 5. ReloadAsync: 兼容/便捷接口。
/// </summary>
public interface IDeviceCatalogReloader
{
    /// <summary>准备候选：专门读取候选资产并执行编译与沙箱就绪探测，绝不激活运行图。</summary>
    Task<CatalogReloadResult> PrepareCandidateAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken);

    /// <summary>对受影响设备建立切换门禁，暂停接收新操作。</summary>
    Task SuspendOperationsAsync(
        string deviceId,
        CancellationToken cancellationToken);

    /// <summary>持久化决策后发布运行图，确认实际运行图与持久化配置指纹一致。</summary>
    Task<CatalogReloadResult> ApplyAndPublishAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken);

    /// <summary>放弃候选沙箱资源并解除门禁。</summary>
    Task AbortCandidateAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken);

    /// <summary>解除设备操作门禁。</summary>
    Task ResumeOperationsAsync(
        string deviceId,
        CancellationToken cancellationToken);

    /// <summary>查询指定设备是否已被切换门禁挂起。</summary>
    bool IsOperationSuspended(string deviceId);

    /// <summary>兼容旧接口重载。</summary>
    Task ReloadAsync(CancellationToken cancellationToken);
}
