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
    DateTimeOffset UpdatedAtUtc);

/// <summary>设备台账查询（分页 + 可选过滤）。</summary>
public sealed record DeviceLedgerQuery(int Page, int PageSize, string? DeviceType, string? Protocol);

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
/// 激活（Revision N+1 + ConfigurationSha256 + 不可变资产快照）、分页查询与激活版读取。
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
    /// 激活当前草稿：ExpectedVersion CAS on revision → Revision N+1、ActiveRevision 同步、
    /// ConfigurationSha256 写入，并把激活配置作为不可变资产落库（文档 #45 激活快照）。
    /// </summary>
    ValueTask ActivateAsync(
        string deviceId,
        long expectedVersion,
        string configurationSha256,
        IReadOnlyList<DeviceConfigAsset> activationAssets,
        CancellationToken cancellationToken);

    /// <summary>读取当前激活 Revision（未激活返回 null；用于设备运行定义投影）。</summary>
    ValueTask<int?> GetActiveRevisionAsync(string deviceId, CancellationToken cancellationToken);
}
