namespace Domec.DPS.Application.Commands;

/// <summary>系统参数事实（system_configs 表投影）。</summary>
public sealed record SystemConfigRecord(
    string Code,
    string Name,
    string? Value,
    string? GroupCode,
    bool IsSystem,
    int OrderNo,
    string? Remark,
    long Version,
    string? UpdatedBy,
    DateTimeOffset UpdatedAt);

/// <summary>系统参数分页查询结果。</summary>
public sealed record SystemConfigPage(
    IReadOnlyList<SystemConfigRecord> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>
/// 系统参数存储。写入经 Command 管道（Single Writer）；
/// 按 code 定位，创建后 code 不可变；更新以乐观版本推进。
/// </summary>
public interface ISystemConfigStore
{
    ValueTask<SystemConfigRecord?> FindAsync(string code, CancellationToken cancellationToken);

    ValueTask<SystemConfigPage> ReadPageAsync(
        int page,
        int pageSize,
        string? groupCode,
        string? search,
        CancellationToken cancellationToken);

    ValueTask<SystemConfigRecord> CreateAsync(
        SystemConfigRecord record,
        CancellationToken cancellationToken);

    /// <summary>按 code 更新值/名称/分组/排序/备注；expectedVersion 必须命中当前版本。</summary>
    ValueTask<SystemConfigRecord> UpdateAsync(
        string code,
        string name,
        string value,
        string? groupCode,
        int orderNo,
        string? remark,
        string updatedBy,
        long expectedVersion,
        CancellationToken cancellationToken);

    /// <summary>删除自定义参数（内置参数由调用方门禁拒绝）。</summary>
    ValueTask<bool> DeleteAsync(string code, CancellationToken cancellationToken);
}

/// <summary>
/// 系统参数读取器（消费方入口）：按编码读取并进程内缓存（写透失效；
/// DataRoot 独占锁保证单 Server 实例，缓存无跨实例一致性问题）。
/// 缺失或类型解析失败时返回 null——调用方必须 fail-closed 回落部署默认值。
/// </summary>
public interface ISystemConfigReader
{
    ValueTask<string?> GetValueAsync(string code, CancellationToken cancellationToken);

    /// <summary>类型化读取：值缺失或解析失败返回 null（不抛异常）。</summary>
    ValueTask<T?> GetValueAsync<T>(string code, CancellationToken cancellationToken)
        where T : struct;
}
