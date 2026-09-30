using Domec.DPS.Application.Runtime;

namespace Domec.DPS.Application.Dicts;

/// <summary>字典类型领域记录。</summary>
public sealed record DictTypeRecord(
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

/// <summary>字典数据项领域记录。</summary>
public sealed record DictDataRecord(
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

/// <summary>字典快照领域记录。</summary>
public sealed record DictSnapshotRecord(
    string TypeCode,
    Guid TypeInstanceId,
    long WatermarkVersion,
    IReadOnlyList<DictDataRecord> Items);

/// <summary>字典类型分页查询结果。</summary>
public sealed record DictTypesPage(
    IReadOnlyList<DictTypeRecord> Items,
    int Page,
    int PageSize,
    int TotalCount);

/// <summary>
/// 数据字典存储契约（定义在 Application 层，不依赖上层 Contracts 或 Persistence）。
/// </summary>
public interface IDictStore
{
    /// <summary>分页查询字典类型列表。</summary>
    Task<DictTypesPage> GetTypesAsync(
        int page,
        int pageSize,
        string? keyword,
        CancellationToken cancellationToken);

    /// <summary>按编码查找单个字典类型。</summary>
    Task<DictTypeRecord?> FindTypeAsync(
        string code,
        CancellationToken cancellationToken);

    /// <summary>获取指定类型的全量字典明细快照（带读写并发缓存与原子世代水位防护）。</summary>
    Task<DictSnapshotRecord> GetSnapshotAsync(
        string typeCode,
        CancellationToken cancellationToken);

    /// <summary>按 Id 查找单个字典数据项。</summary>
    Task<DictDataRecord?> FindDataAsync(
        Guid id,
        CancellationToken cancellationToken);

    /// <summary>按 TypeCode 与 Value 查找单个字典数据项。</summary>
    Task<DictDataRecord?> FindDataByValueAsync(
        string typeCode,
        string value,
        CancellationToken cancellationToken);

    /// <summary>统计指定单位值在物料表中的引用次数（用于 UnitOfMeasure 删除时的强校验）。</summary>
    Task<int> CountMaterialReferencesAsync(
        string value,
        CancellationToken cancellationToken);

    /// <summary>统计指定区域值在托盘基础资料表中的引用次数（用于 PalletArea 删除时的强校验）。</summary>
    Task<int> CountPalletAreaReferencesAsync(
        string value,
        CancellationToken cancellationToken);

    /// <summary>统计指定设备类型值在设备台账草稿与活动资产快照中的并集引用次数（用于 DeviceType 删除时的双重校验）。</summary>
    Task<int> CountDeviceTypeReferencesAsync(
        string value,
        CancellationToken cancellationToken);

    /// <summary>保存（新增或更新）字典类型，原子写入 outbox 事件并更新快照缓存。</summary>
    Task<DictTypeRecord> SaveTypeAsync(
        string typeCode,
        string typeName,
        bool isClosed,
        string? remark,
        Guid? typeInstanceId,
        string actorUserId,
        long? expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    /// <summary>删除字典类型及其所有关联数据项，原子写入 outbox 事件并标记 Tombstone。</summary>
    Task DeleteTypeAsync(
        string typeCode,
        Guid typeInstanceId,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    /// <summary>保存（新增或更新）字典数据项，原子推进类型版本水位、写入 outbox 并更新快照缓存。</summary>
    Task<DictDataRecord> SaveDataAsync(
        string typeCode,
        Guid typeInstanceId,
        Guid? dataId,
        string label,
        string value,
        int sortOrder,
        bool isEnabled,
        string? remark,
        string? cssClass,
        string? listClass,
        string actorUserId,
        long? expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    /// <summary>删除字典数据项，原子推进类型版本水位、写入 outbox 并更新快照缓存。</summary>
    Task DeleteDataAsync(
        string typeCode,
        Guid typeInstanceId,
        Guid? dataId,
        string value,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    /// <summary>清空所有内存快照缓存（重连或系统重置时调用）。</summary>
    void ClearCache();
}
