namespace Domec.DPS.Contracts.System;

/// <summary>
/// 新增或更新字典类型。
/// 新建时 TypeInstanceId 为 null（系统自动生成）；更新时 TypeInstanceId 必传用于防 ABA 校验。
/// </summary>
public sealed record DictTypeSavePayload(
    string Code,
    string Name,
    bool IsClosed,
    int OrderNo,
    string? Remark,
    Guid? TypeInstanceId = null);

/// <summary>
/// 删除字典类型。
/// 必须携带 TypeInstanceId 验证实例一致性，且外层信封必须携带 ExpectedVersion。
/// </summary>
public sealed record DictTypeDeletePayload(
    string Code,
    Guid TypeInstanceId);

/// <summary>
/// 新增或更新字典数据项。
/// 新建时 Id 为 null；更新时必须提供 Id。无论增改，均必须携带所属字典类型的 TypeInstanceId。
/// </summary>
public sealed record DictDataSavePayload(
    Guid? Id,
    string TypeCode,
    Guid TypeInstanceId,
    string Label,
    string Value,
    bool IsEnabled,
    int OrderNo,
    string? Remark,
    string? CssClass = null,
    string? ListClass = null);

/// <summary>
/// 删除字典数据项。
/// 必须提供明细 Id、所属 TypeCode 及所属类型 TypeInstanceId，且外层信封必须携带 ExpectedVersion。
/// </summary>
public sealed record DictDataDeletePayload(
    Guid Id,
    string TypeCode,
    Guid TypeInstanceId,
    string? Value = null);

/// <summary>
/// 字典类型查询响应。
/// </summary>
public sealed record DictTypeResponse(
    string Code,
    string Name,
    bool IsSystem,
    bool IsClosed,
    int OrderNo,
    string? Remark,
    Guid TypeInstanceId,
    long Version,
    string? UpdatedBy,
    DateTimeOffset UpdatedAt);

/// <summary>
/// 字典类型分页查询响应。
/// </summary>
public sealed record DictTypesResponse(
    IReadOnlyList<DictTypeResponse> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>
/// 字典数据项查询响应。
/// </summary>
public sealed record DictDataResponse(
    Guid Id,
    string TypeCode,
    Guid TypeInstanceId,
    string Label,
    string Value,
    bool IsEnabled,
    bool IsSystem,
    bool IsCore,
    int OrderNo,
    string? Remark,
    long Version,
    string? UpdatedBy,
    DateTimeOffset UpdatedAt);

/// <summary>
/// 字典快照查询响应（包含所属类型版本与全部数据项列表）。
/// </summary>
public sealed record DictSnapshotResponse(
    string TypeCode,
    Guid TypeInstanceId,
    long TypeVersion,
    IReadOnlyList<DictDataResponse> Items);

/// <summary>
/// 字典变更实时事件载荷（SignalR Realtime Envelope 内部 Data）。
/// </summary>
public sealed record SystemDictUpdated(
    string TypeCode,
    Guid TypeInstanceId,
    long Version,
    string Action,
    DateTimeOffset OccurredAt);

/// <summary>
/// 工业触控一体机退出全屏 Kiosk 响应载荷。
/// </summary>
public sealed record ExitKioskResponse(
    bool Success,
    string Message);

/// <summary>
/// 宸ヤ笟瑙︽帶涓€浣撴満鍞よ捣灞忓箷瑙︽懜閿洏鍝嶅簲杞借嵎銆?/// </summary>
public sealed record OpenKeyboardResponse(
    bool Success,
    string Message);
