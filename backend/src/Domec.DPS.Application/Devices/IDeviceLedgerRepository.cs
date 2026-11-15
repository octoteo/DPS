using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Application.Devices;

/// <summary>
/// 设备台账草稿（Application 层模型，字段与 Communication 的 DeviceLedgerEntry 对齐）：
/// Connection/Binding/Timing 三段 Profile 以原始 JSON 文本保存（激活前不反序列化校验协议语义）。
/// </summary>
public sealed record DeviceLedgerDraft(
    string DeviceId,
    string Name,
    string DeviceType,
    string DeviceProfile,
    string Protocol,
    string ConnectionProfileJson,
    string BindingProfileJson,
    string? TimingProfileJson,
    bool Enabled,
    string Criticality,
    int Revision,
    int? ActiveRevision,
    string? ConfigurationSha256,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    int? StagedRevision = null,
    string? StagedSha256 = null,
    string? StagedActivationId = null,
    string ActivationPhase = "None");

/// <summary>设备台账查询（分页 + 可选过滤与搜索）。</summary>
public sealed record DeviceLedgerQuery(
    int Page,
    int PageSize,
    string? DeviceType = null,
    string? Protocol = null,
    string? Keyword = null,
    bool? Enabled = null);

/// <summary>设备台账分页结果。</summary>
public sealed record DeviceLedgerPage(IReadOnlyList<DeviceLedgerDraft> Items, int Page, int PageSize, int Total);

/// <summary>激活快照资产（写入 device_config_assets 的不可变版本化内容，文档 #44/#45）。</summary>
public sealed record DeviceConfigAsset(
    string AssetKey,
    string Kind,
    long Version,
    string ContentJson,
    string Sha256);

/// <summary>
/// 设备台账仓储端口（文档 #7/#44）：草稿保存（ExpectedVersion CAS on revision）、
/// 四阶段确定性激活（Stage -> CommitDecision -> ConfirmCommit）、分页查询与激活版读取。
/// </summary>
public interface IDeviceLedgerRepository
{
    /// <summary>分页查询台账。</summary>
    ValueTask<DeviceLedgerPage> ReadPageAsync(DeviceLedgerQuery query, CancellationToken cancellationToken);

    /// <summary>按 DeviceId 读取台账条目（含草稿与激活信息）。</summary>
    ValueTask<DeviceLedgerDraft?> FindAsync(string deviceId, CancellationToken cancellationToken);

    /// <summary>保存草稿：新建（expectedVersion 为 null）或更新（expectedVersion 必须等于当前 revision）。</summary>
    ValueTask SaveDraftAsync(DeviceLedgerDraft draft, long? expectedVersion, CancellationToken cancellationToken);

    /// <summary>
    /// 阶段 1：准备候选（Prepared）。CAS 保存不可变资产并持久化 staged_* 标记与 Prepared 阶段。
    /// active_revision 保持不变。
    /// </summary>
    ValueTask StageCandidateAsync(
        CandidateActivationIdentity identity,
        long expectedVersion,
        IReadOnlyList<DeviceConfigAsset> assets,
        CancellationToken cancellationToken);

    /// <summary>
    /// 阶段 2：持久化决策（CommitDecided）。原子更新 active_revision 与 configuration_sha256，置 activation_phase 为 CommitDecided。
    /// staged_* 暂不清理。
    /// </summary>
    ValueTask CommitDecisionAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken);

    /// <summary>
    /// 阶段 4：完成确认（None）。原子清空 staged_* 并置 activation_phase 为 None。
    /// </summary>
    ValueTask ConfirmCommitAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken);

    /// <summary>
    /// 决策前取消或失败时放弃候选：清理 matching activationId 且仍为 Prepared 的阶段记录。
    /// </summary>
    ValueTask AbortPreparedAsync(
        string deviceId,
        string activationId,
        CancellationToken cancellationToken);

    /// <summary>
    /// 查询处于非 None 阶段的未决激活记录（用于启动分流恢复）。
    /// </summary>
    ValueTask<IReadOnlyList<DeviceLedgerDraft>> GetPendingActivationsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 激活当前草稿快捷方法（测试/兼容用）：内部走完 Stage -> CommitDecision -> ConfirmCommit。
    /// </summary>
    ValueTask ActivateAsync(
        string deviceId,
        long expectedVersion,
        string configurationSha256,
        IReadOnlyList<DeviceConfigAsset> activationAssets,
        CancellationToken cancellationToken);

    /// <summary>读取当前激活 Revision（未激活返回 null；用于设备运行定义投影）。</summary>
    ValueTask<int?> GetActiveRevisionAsync(string deviceId, CancellationToken cancellationToken);

    /// <summary>
    /// 放弃未生效草稿：若设备已有运行激活版本（active_revision != null），从不可变配置资产覆盖回退草稿并重置阶段；若未激活过则重置或清理草稿。
    /// </summary>
    ValueTask DiscardDraftAsync(string deviceId, CancellationToken cancellationToken);
}
