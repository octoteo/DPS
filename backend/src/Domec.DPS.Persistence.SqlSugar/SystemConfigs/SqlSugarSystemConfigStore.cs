using System.Collections.Concurrent;
using Domec.DPS.Application.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.SystemConfigs;

[SugarTable("system_configs")]
internal sealed class SystemConfigEntity
{
    [SugarColumn(ColumnName = "code", IsPrimaryKey = true)]
    public string Code { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "name")]
    public string Name { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "value", IsNullable = true)]
    public string? Value { get; set; }

    [SugarColumn(ColumnName = "group_code", IsNullable = true)]
    public string? GroupCode { get; set; }

    [SugarColumn(ColumnName = "is_system")]
    public bool IsSystem { get; set; }

    [SugarColumn(ColumnName = "order_no")]
    public int OrderNo { get; set; }

    [SugarColumn(ColumnName = "remark", IsNullable = true)]
    public string? Remark { get; set; }

    [SugarColumn(ColumnName = "version")]
    public long Version { get; set; }

    [SugarColumn(ColumnName = "updated_by", IsNullable = true)]
    public string? UpdatedBy { get; set; }

    [SugarColumn(ColumnName = "updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;
}

/// <summary>
/// 系统参数存储（SqlSugar）。写操作仅在 Single Writer 命令执行器内发生；
/// 写入后使读取缓存失效（同进程写透，DataRoot 独占锁保证单实例）。
/// </summary>
internal sealed class SqlSugarSystemConfigStore(ISqlSugarClient client) : ISystemConfigStore, ISystemConfigReader
{
    private readonly ConcurrentDictionary<string, string?> valueCache = new(StringComparer.Ordinal);

    public async ValueTask<SystemConfigRecord?> FindAsync(string code, CancellationToken cancellationToken)
    {
        var entity = await client.Queryable<SystemConfigEntity>()
            .FirstAsync(item => item.Code == code, cancellationToken)
            .ConfigureAwait(false);
        return entity is null ? null : ToRecord(entity);
    }

    public async ValueTask<SystemConfigPage> ReadPageAsync(
        int page,
        int pageSize,
        string? groupCode,
        string? search,
        CancellationToken cancellationToken)
    {
        var query = client.Queryable<SystemConfigEntity>();
        if (!string.IsNullOrWhiteSpace(groupCode))
        {
            query = query.Where(item => item.GroupCode == groupCode);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim()}%";
            query = query.Where(item =>
                SqlFunc.Contains(item.Code, pattern) || SqlFunc.Contains(item.Name, pattern));
        }

        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var entities = await query
            .OrderBy(item => item.GroupCode)
            .OrderBy(item => item.OrderNo)
            .OrderBy(item => item.Code)
            .ToPageListAsync(page, pageSize, cancellationToken)
            .ConfigureAwait(false);
        return new SystemConfigPage(entities.Select(ToRecord).ToArray(), page, pageSize, total);
    }

    public async ValueTask<SystemConfigRecord> CreateAsync(
        SystemConfigRecord record,
        CancellationToken cancellationToken)
    {
        var entity = new SystemConfigEntity
        {
            Code = record.Code,
            Name = record.Name,
            Value = record.Value,
            GroupCode = record.GroupCode,
            IsSystem = record.IsSystem,
            OrderNo = record.OrderNo,
            Remark = record.Remark,
            Version = 1,
            UpdatedBy = record.UpdatedBy,
            UpdatedAt = record.UpdatedAt.ToString("O"),
        };
        await client.Insertable(entity)
            .ExecuteCommandAsync(cancellationToken)
            .ConfigureAwait(false);
        Invalidate(record.Code);
        return ToRecord(entity);
    }

    public async ValueTask<SystemConfigRecord> UpdateAsync(
        string code,
        string name,
        string value,
        string? groupCode,
        int orderNo,
        string? remark,
        string updatedBy,
        long expectedVersion,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var updated = await client.Updateable<SystemConfigEntity>()
            .SetColumns(item => new SystemConfigEntity
            {
                Name = name,
                Value = value,
                GroupCode = groupCode,
                OrderNo = orderNo,
                Remark = remark,
                Version = expectedVersion + 1,
                UpdatedBy = updatedBy,
                UpdatedAt = now,
            })
            .Where(item => item.Code == code && item.Version == expectedVersion)
            .ExecuteCommandAsync(cancellationToken)
            .ConfigureAwait(false);
        if (updated != 1)
        {
            throw new InvalidOperationException(
                $"SystemConfig '{code}' update did not match expected version {expectedVersion}.");
        }
        Invalidate(code);
        var entity = await client.Queryable<SystemConfigEntity>()
            .FirstAsync(item => item.Code == code, cancellationToken)
            .ConfigureAwait(false);
        return ToRecord(entity!);
    }

    public async ValueTask<bool> DeleteAsync(string code, CancellationToken cancellationToken)
    {
        var deleted = await client.Deleteable<SystemConfigEntity>()
            .Where(item => item.Code == code)
            .ExecuteCommandAsync(cancellationToken)
            .ConfigureAwait(false);
        Invalidate(code);
        return deleted == 1;
    }

    public async ValueTask<string?> GetValueAsync(string code, CancellationToken cancellationToken)
    {
        if (valueCache.TryGetValue(code, out var cached))
        {
            return cached;
        }
        var value = await client.Queryable<SystemConfigEntity>()
            .Where(item => item.Code == code)
            .Select(item => item.Value)
            .FirstAsync(cancellationToken)
            .ConfigureAwait(false);
        valueCache[code] = value;
        return value;
    }

    public async ValueTask<T?> GetValueAsync<T>(string code, CancellationToken cancellationToken)
        where T : struct
    {
        var value = await GetValueAsync(code, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        try
        {
            var converter = System.ComponentModel.TypeDescriptor.GetConverter(typeof(T));
            if (converter != null && converter.CanConvertFrom(typeof(string)) &&
                converter.ConvertFromInvariantString(value) is T typed)
            {
                return typed;
            }
            return (T?)Convert.ChangeType(value, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return null;
        }
        catch (InvalidCastException)
        {
            return null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private void Invalidate(string code) => valueCache.TryRemove(code, out _);

    private static SystemConfigRecord ToRecord(SystemConfigEntity entity) => new(
        entity.Code,
        entity.Name,
        entity.Value,
        entity.GroupCode,
        entity.IsSystem,
        entity.OrderNo,
        entity.Remark,
        entity.Version,
        entity.UpdatedBy,
        DateTimeOffset.Parse(entity.UpdatedAt, System.Globalization.CultureInfo.InvariantCulture));
}
