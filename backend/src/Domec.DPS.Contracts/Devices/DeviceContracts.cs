using System.Text.Json.Serialization;

namespace Domec.DPS.Contracts.Devices;

[JsonConverter(typeof(JsonStringEnumConverter<DeviceLedgerCriticality>))]
public enum DeviceLedgerCriticality { Normal, Critical }

/// <summary>设备台账条目投影（文档 #7）：描述现场安装的设备及其当前协议连接。</summary>
public sealed record DeviceLedgerItem(
    string DeviceId,
    string Name,
    string DeviceType,
    string DeviceProfile,
    string Protocol,
    string ConnectionProfile,
    string BindingProfile,
    string TimingProfile,
    bool Enabled,
    DeviceLedgerCriticality Criticality,
    int Revision,
    int? ActiveRevision,
    string? ConfigurationSha256,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>设备台账分页响应。</summary>
public sealed record DeviceLedgerPageResponse(
    IReadOnlyList<DeviceLedgerItem> Items,
    int Page,
    int PageSize,
    int Total);

