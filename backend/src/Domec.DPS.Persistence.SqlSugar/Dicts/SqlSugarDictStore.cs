using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Domec.DPS.Application.Dicts;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Persistence.SqlSugar.Commands;
using Domec.DPS.Persistence.SqlSugar.Materials;
using Domec.DPS.Persistence.SqlSugar.Pallets;
using Domec.DPS.Persistence.SqlSugar.Devices;
using Domec.DPS.Communication.Abstractions.Bindings;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Dicts;

/// <summary>
/// 生产级数据字典存储与并发快照缓存实现。
/// 严格遵循单事实源乐观锁、写命令防 ABA 实例世代隔离、原子三方比对防污染与 Tombstone 删除保护。
/// </summary>
internal sealed class SqlSugarDictStore(ISqlSugarClient client) : IDictStore
{
    private sealed class TypeCacheState
    {
        public Guid? TypeInstanceId { get; set; }
        public long WatermarkVersion { get; set; }
        public IReadOnlyList<DictDataRecord>? CachedItems { get; set; }
        public bool IsDeleted { get; set; }
    }

    private readonly ConcurrentDictionary<string, TypeCacheState> cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> keyLocks = new(StringComparer.Ordinal);

    private object GetLock(string typeCode) =>
        keyLocks.GetOrAdd(typeCode, _ => new object());

    public async Task<DictTypesPage> GetTypesAsync(
        int page,
        int pageSize,
        string? keyword,
        CancellationToken cancellationToken)
    {
        RefAsync<int> totalCount = 0;
        var query = client.Queryable<SysDictTypeEntity>();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var trimmed = keyword.Trim();
            query = query.Where(item => item.Code.Contains(trimmed) || item.Name.Contains(trimmed));
        }

        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var entities = await query
            .OrderBy(item => item.OrderNo)
            .OrderBy(item => item.Code)
            .ToPageListAsync(page, pageSize, cancellationToken)
            .ConfigureAwait(false);

        var items = entities.Select(ToTypeRecord).ToList();
        return new DictTypesPage(items, page, pageSize, total);
    }

    public async Task<DictTypeRecord?> FindTypeAsync(string code, CancellationToken cancellationToken)
    {
        var entity = await client.Queryable<SysDictTypeEntity>()
            .FirstAsync(item => item.Code == code, cancellationToken)
            .ConfigureAwait(false);
        return entity is null ? null : ToTypeRecord(entity);
    }

    public async Task<DictSnapshotRecord> GetSnapshotAsync(string typeCode, CancellationToken cancellationToken)
    {
        var lockObj = GetLock(typeCode);
        Guid? capturedInstanceId = null;
        long capturedWatermark = 0;

        lock (lockObj)
        {
            if (cache.TryGetValue(typeCode, out var state))
            {
                if (state.IsDeleted)
                {
                    throw new DomainRuleException("DictTypeNotFound", $"Dict type '{typeCode}' was deleted.");
                }

                if (state.CachedItems is not null && state.TypeInstanceId.HasValue)
                {
                    return new DictSnapshotRecord(
                        typeCode,
                        state.TypeInstanceId.Value,
                        state.WatermarkVersion,
                        state.CachedItems);
                }

                capturedInstanceId = state.TypeInstanceId;
                capturedWatermark = state.WatermarkVersion;
            }
        }

        // 缓存未命中，从 SQLite WAL 读取最新持久化事实
        var typeEntity = await client.Queryable<SysDictTypeEntity>()
            .FirstAsync(item => item.Code == typeCode, cancellationToken)
            .ConfigureAwait(false);

        if (typeEntity is null)
        {
            throw new DomainRuleException("DictTypeNotFound", $"Dict type '{typeCode}' was not found.");
        }

        var dbInstanceId = Guid.Parse(typeEntity.TypeInstanceId);
        var dbVersion = typeEntity.Version;

        var dataEntities = await client.Queryable<SysDictDataEntity>()
            .Where(item => item.TypeCode == typeCode)
            .OrderBy(item => item.OrderNo)
            .OrderBy(item => item.Value)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var items = dataEntities.Select(entity => ToDataRecord(entity, dbInstanceId)).ToList();

        // 原子防污染比对（三方比对）：
        // 只有当前锁内状态实例与捕获时一致，且数据库实例未发生重建，且数据库版本不落后于当前水位时，才回填缓存
        lock (lockObj)
        {
            var currentState = cache.GetOrAdd(typeCode, _ => new TypeCacheState());
            if (currentState.IsDeleted)
            {
                throw new DomainRuleException("DictTypeNotFound", $"Dict type '{typeCode}' was deleted.");
            }

            var matchesInstance = !currentState.TypeInstanceId.HasValue || currentState.TypeInstanceId.Value == dbInstanceId;
            var matchesCaptured = !capturedInstanceId.HasValue || capturedInstanceId.Value == dbInstanceId;
            var isFresherOrEqual = dbVersion >= currentState.WatermarkVersion;

            if (matchesInstance && matchesCaptured && isFresherOrEqual)
            {
                currentState.TypeInstanceId = dbInstanceId;
                currentState.WatermarkVersion = dbVersion;
                currentState.CachedItems = items;
            }
        }

        return new DictSnapshotRecord(
            typeCode,
            dbInstanceId,
            dbVersion,
            items);
    }

    public async Task<DictDataRecord?> FindDataAsync(Guid id, CancellationToken cancellationToken)
    {
        var idStr = id.ToString("D");
        var entity = await client.Queryable<SysDictDataEntity>()
            .FirstAsync(item => item.Id == idStr, cancellationToken)
            .ConfigureAwait(false);
        if (entity is null)
        {
            return null;
        }

        var type = await client.Queryable<SysDictTypeEntity>()
            .FirstAsync(item => item.Code == entity.TypeCode, cancellationToken)
            .ConfigureAwait(false);
        var typeInstanceId = type is null ? Guid.Empty : Guid.Parse(type.TypeInstanceId);
        return ToDataRecord(entity, typeInstanceId);
    }

    public async Task<DictDataRecord?> FindDataByValueAsync(string typeCode, string value, CancellationToken cancellationToken)
    {
        var entity = await client.Queryable<SysDictDataEntity>()
            .FirstAsync(item => item.TypeCode == typeCode && item.Value == value, cancellationToken)
            .ConfigureAwait(false);
        if (entity is null)
        {
            return null;
        }

        var type = await client.Queryable<SysDictTypeEntity>()
            .FirstAsync(item => item.Code == entity.TypeCode, cancellationToken)
            .ConfigureAwait(false);
        var typeInstanceId = type is null ? Guid.Empty : Guid.Parse(type.TypeInstanceId);
        return ToDataRecord(entity, typeInstanceId);
    }

    public async Task<int> CountMaterialReferencesAsync(string value, CancellationToken cancellationToken)
    {
        return await client.Queryable<MaterialEntity>()
            .CountAsync(material => material.UnitOfMeasure == value, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<int> CountPalletAreaReferencesAsync(string value, CancellationToken cancellationToken)
    {
        return await client.Queryable<PalletEntity>()
            .CountAsync(pallet => pallet.Area == value, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<int> CountDeviceTypeReferencesAsync(string value, CancellationToken cancellationToken)
    {
        var draftDevices = await client.Queryable<DeviceLedgerEntity>()
            .Where(device => device.DeviceType == value)
            .Select(device => device.DeviceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var referencingDeviceIds = new HashSet<string>(draftDevices, StringComparer.OrdinalIgnoreCase);

        var activeRows = await client.Queryable<DeviceLedgerEntity>()
            .Where(device => device.ActiveRevision != null)
            .Select(device => new { device.DeviceId, device.ActiveRevision })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (activeRows.Count > 0)
        {
            var activeKeys = activeRows
                .Select(r => ($"{r.DeviceId}/profile", (long)r.ActiveRevision!.Value))
                .ToHashSet();

            var profileAssets = await client.Queryable<DeviceConfigAssetEntity>()
                .Where(asset => asset.Kind == "Profile")
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (var asset in profileAssets)
            {
                if (activeKeys.Contains((asset.AssetKey, asset.Version)))
                {
                    try
                    {
                        var entry = JsonSerializer.Deserialize<DeviceLedgerEntry>(asset.ContentJson, SerializerOptions);
                        if (entry is not null && string.Equals(entry.DeviceType, value, StringComparison.OrdinalIgnoreCase))
                        {
                            referencingDeviceIds.Add(entry.DeviceId.Value);
                        }
                    }
                    catch
                    {
                        referencingDeviceIds.Add($"corrupted_asset_{asset.AssetId}");
                    }
                }
            }
        }

        return referencingDeviceIds.Count;
    }

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public async Task<DictTypeRecord> SaveTypeAsync(
        string typeCode,
        string typeName,
        bool isClosed,
        string? remark,
        Guid? typeInstanceId,
        string actorUserId,
        long? expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        var existing = await client.Queryable<SysDictTypeEntity>()
            .FirstAsync(item => item.Code == typeCode, cancellationToken)
            .ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        SysDictTypeEntity entityToSave;
        long finalVersion;
        Guid instanceId;
        string action;

        if (existing is null)
        {
            if (expectedVersion is not null)
            {
                throw new DomainRuleException("DictTypeNotFound", $"Dict type '{typeCode}' was not found; omit expectedVersion to create it.");
            }

            instanceId = typeInstanceId.HasValue && typeInstanceId.Value != Guid.Empty
                ? typeInstanceId.Value
                : Guid.NewGuid();
            finalVersion = 1;
            action = "CreateType";

            entityToSave = new SysDictTypeEntity
            {
                Code = typeCode,
                Name = typeName,
                IsSystem = false,
                IsClosed = isClosed,
                OrderNo = 0,
                Remark = remark,
                TypeInstanceId = instanceId.ToString("D"),
                Version = finalVersion,
                UpdatedBy = actorUserId,
                UpdatedAt = now.ToString("O")
            };
        }
        else
        {
            if (expectedVersion is null)
            {
                throw new DomainRuleException("ExpectedVersionRequired", $"expectedVersion is required to update Dict type '{typeCode}'.");
            }
            if (existing.Version != expectedVersion.Value)
            {
                throw new DomainRuleException("DictTypeVersionConflict", $"Expected Dict type version {expectedVersion.Value}, but current version is {existing.Version}.");
            }
            if (typeInstanceId.HasValue &&
                typeInstanceId.Value != Guid.Empty &&
                typeInstanceId.Value != Guid.Parse(existing.TypeInstanceId))
            {
                throw new DomainRuleException("TypeInstanceMismatch", $"Provided TypeInstanceId '{typeInstanceId}' does not match existing instance '{existing.TypeInstanceId}'.");
            }

            instanceId = Guid.Parse(existing.TypeInstanceId);
            finalVersion = expectedVersion.Value + 1;
            action = "UpdateType";

            entityToSave = new SysDictTypeEntity
            {
                Code = existing.Code,
                Name = typeName,
                IsSystem = existing.IsSystem,
                IsClosed = isClosed,
                OrderNo = existing.OrderNo,
                Remark = remark,
                TypeInstanceId = existing.TypeInstanceId,
                Version = finalVersion,
                UpdatedBy = actorUserId,
                UpdatedAt = now.ToString("O")
            };
        }

        var outbox = CreateOutboxEvent(typeCode, instanceId, finalVersion, action, now, cursor);

        var tran = await client.Ado.UseTranAsync(async () =>
        {
            if (existing is null)
            {
                await client.Insertable(entityToSave).ExecuteCommandAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var affected = await client.Updateable<SysDictTypeEntity>()
                    .SetColumns(item => new SysDictTypeEntity
                    {
                        Name = entityToSave.Name,
                        IsClosed = entityToSave.IsClosed,
                        Remark = entityToSave.Remark,
                        Version = entityToSave.Version,
                        UpdatedBy = entityToSave.UpdatedBy,
                        UpdatedAt = entityToSave.UpdatedAt
                    })
                    .Where(item => item.Code == entityToSave.Code && item.Version == expectedVersion!.Value)
                    .ExecuteCommandAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (affected != 1)
                {
                    throw new DomainRuleException("DictTypeVersionConflict", $"Dict type '{entityToSave.Code}' update failed due to version conflict.");
                }
            }

            await client.Insertable(outbox).ExecuteCommandAsync(cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

        if (!tran.IsSuccess)
        {
            if (tran.ErrorException is DomainRuleException domainEx)
            {
                throw domainEx;
            }
            throw new InvalidOperationException($"Failed to save dict type '{typeCode}': {tran.ErrorMessage}", tran.ErrorException);
        }

        PublishUpdate(typeCode, instanceId, finalVersion);
        return ToTypeRecord(entityToSave);
    }

    public async Task DeleteTypeAsync(
        string typeCode,
        Guid typeInstanceId,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        var existing = await client.Queryable<SysDictTypeEntity>()
            .FirstAsync(item => item.Code == typeCode, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            throw new DomainRuleException("DictTypeNotFound", $"Dict type '{typeCode}' was not found.");
        }
        if (existing.Version != expectedVersion)
        {
            throw new DomainRuleException("DictTypeVersionConflict", $"Expected Dict type version {expectedVersion}, but current version is {existing.Version}.");
        }
        if (Guid.Parse(existing.TypeInstanceId) != typeInstanceId)
        {
            throw new DomainRuleException("TypeInstanceMismatch", $"Provided TypeInstanceId '{typeInstanceId}' does not match existing instance '{existing.TypeInstanceId}'.");
        }
        if (existing.IsSystem)
        {
            throw new DomainRuleException("SystemDictTypeCannotBeDeleted", $"Built-in Dict type '{typeCode}' cannot be deleted.");
        }

        var now = DateTimeOffset.UtcNow;
        var outbox = CreateOutboxEvent(typeCode, typeInstanceId, expectedVersion + 1, "DeleteType", now, cursor);

        var tran = await client.Ado.UseTranAsync(async () =>
        {
            await client.Deleteable<SysDictDataEntity>()
                .Where(item => item.TypeCode == typeCode)
                .ExecuteCommandAsync(cancellationToken)
                .ConfigureAwait(false);

            var affected = await client.Deleteable<SysDictTypeEntity>()
                .Where(item => item.Code == typeCode && item.Version == expectedVersion)
                .ExecuteCommandAsync(cancellationToken)
                .ConfigureAwait(false);

            if (affected != 1)
            {
                throw new DomainRuleException("DictTypeVersionConflict", $"Dict type '{typeCode}' delete failed due to version conflict.");
            }

            await client.Insertable(outbox).ExecuteCommandAsync(cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

        if (!tran.IsSuccess)
        {
            if (tran.ErrorException is DomainRuleException domainEx)
            {
                throw domainEx;
            }
            throw new InvalidOperationException($"Failed to delete dict type '{typeCode}': {tran.ErrorMessage}", tran.ErrorException);
        }

        PublishDelete(typeCode, typeInstanceId);
    }

    public async Task<DictDataRecord> SaveDataAsync(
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
        CancellationToken cancellationToken)
    {
        var type = await client.Queryable<SysDictTypeEntity>()
            .FirstAsync(item => item.Code == typeCode, cancellationToken)
            .ConfigureAwait(false);

        if (type is null)
        {
            throw new DomainRuleException("DictTypeNotFound", $"Dict type '{typeCode}' was not found.");
        }
        var actualTypeInstanceId = Guid.Parse(type.TypeInstanceId);
        if (actualTypeInstanceId != typeInstanceId)
        {
            throw new DomainRuleException("TypeInstanceMismatch", $"Provided TypeInstanceId '{typeInstanceId}' does not match existing type instance '{type.TypeInstanceId}'.");
        }

        SysDictDataEntity? existingData = null;
        if (dataId.HasValue && dataId.Value != Guid.Empty)
        {
            var dataIdStr = dataId.Value.ToString("D");
            existingData = await client.Queryable<SysDictDataEntity>()
                .FirstAsync(item => item.Id == dataIdStr, cancellationToken)
                .ConfigureAwait(false);
        }
        if (existingData is null)
        {
            existingData = await client.Queryable<SysDictDataEntity>()
                .FirstAsync(item => item.TypeCode == typeCode && item.Value == value, cancellationToken)
                .ConfigureAwait(false);
        }

        var now = DateTimeOffset.UtcNow;
        var nowString = now.ToString("O");
        SysDictDataEntity dataToSave;
        long finalDataVersion;
        long newTypeVersion = type.Version + 1;
        string action;

        if (existingData is null)
        {
            if (type.IsClosed)
            {
                throw new DomainRuleException("DictTypeIsClosed", $"Dict type '{typeCode}' is closed; adding new items is prohibited.");
            }
            if (expectedVersion is not null)
            {
                throw new DomainRuleException("DictDataNotFound", $"Dict item was not found; omit expectedVersion to create it.");
            }

            finalDataVersion = 1;
            action = "CreateData";
            var finalDataId = dataId.HasValue && dataId.Value != Guid.Empty
                ? dataId.Value
                : Guid.NewGuid();

            dataToSave = new SysDictDataEntity
            {
                Id = finalDataId.ToString("D"),
                TypeCode = typeCode,
                Label = label,
                Value = value,
                IsEnabled = isEnabled,
                IsSystem = false,
                IsCore = false,
                OrderNo = sortOrder,
                Remark = remark,
                Version = finalDataVersion,
                UpdatedBy = actorUserId,
                UpdatedAt = nowString
            };
        }
        else
        {
            if (expectedVersion is null)
            {
                throw new DomainRuleException("ExpectedVersionRequired", $"expectedVersion is required to update Dict item '{value}'.");
            }
            if (existingData.Version != expectedVersion.Value)
            {
                throw new DomainRuleException("DictDataVersionConflict", $"Expected Dict item version {expectedVersion.Value}, but current version is {existingData.Version}.");
            }
            if (existingData.IsCore && !isEnabled)
            {
                throw new DomainRuleException("CoreDictItemCannotBeDisabled", $"Core dict item '{value}' cannot be disabled.");
            }

            finalDataVersion = expectedVersion.Value + 1;
            action = "UpdateData";

            dataToSave = new SysDictDataEntity
            {
                Id = existingData.Id,
                TypeCode = existingData.TypeCode,
                Label = label,
                Value = existingData.Value,
                IsEnabled = isEnabled,
                IsSystem = existingData.IsSystem,
                IsCore = existingData.IsCore,
                OrderNo = sortOrder,
                Remark = remark,
                Version = finalDataVersion,
                UpdatedBy = actorUserId,
                UpdatedAt = nowString
            };
        }

        var outbox = CreateOutboxEvent(typeCode, actualTypeInstanceId, newTypeVersion, action, now, cursor);

        var tran = await client.Ado.UseTranAsync(async () =>
        {
            if (existingData is null)
            {
                await client.Insertable(dataToSave).ExecuteCommandAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var affected = await client.Updateable<SysDictDataEntity>()
                    .SetColumns(item => new SysDictDataEntity
                    {
                        Label = dataToSave.Label,
                        IsEnabled = dataToSave.IsEnabled,
                        OrderNo = dataToSave.OrderNo,
                        Remark = dataToSave.Remark,
                        Version = dataToSave.Version,
                        UpdatedBy = dataToSave.UpdatedBy,
                        UpdatedAt = nowString
                    })
                    .Where(item => item.Id == existingData.Id && item.Version == existingData.Version)
                    .ExecuteCommandAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (affected != 1)
                {
                    throw new DomainRuleException("DictDataVersionConflict", $"Dict item '{dataToSave.Value}' update failed due to version conflict.");
                }
            }

            var typeAffected = await client.Updateable<SysDictTypeEntity>()
                .SetColumns(item => new SysDictTypeEntity
                {
                    Version = newTypeVersion,
                    UpdatedAt = nowString,
                    UpdatedBy = actorUserId
                })
                .Where(item => item.Code == typeCode && item.Version == type.Version)
                .ExecuteCommandAsync(cancellationToken)
                .ConfigureAwait(false);

            if (typeAffected != 1)
            {
                throw new DomainRuleException("DictTypeVersionConflict", $"Dict type '{typeCode}' watermark update failed due to concurrent modification.");
            }

            await client.Insertable(outbox).ExecuteCommandAsync(cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

        if (!tran.IsSuccess)
        {
            if (tran.ErrorException is DomainRuleException domainEx)
            {
                throw domainEx;
            }
            throw new InvalidOperationException($"Failed to save dict data '{value}': {tran.ErrorMessage}", tran.ErrorException);
        }

        PublishUpdate(typeCode, actualTypeInstanceId, newTypeVersion);
        return ToDataRecord(dataToSave, actualTypeInstanceId);
    }

    public async Task DeleteDataAsync(
        string typeCode,
        Guid typeInstanceId,
        Guid? dataId,
        string value,
        long expectedVersion,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        var type = await client.Queryable<SysDictTypeEntity>()
            .FirstAsync(item => item.Code == typeCode, cancellationToken)
            .ConfigureAwait(false);

        if (type is null)
        {
            throw new DomainRuleException("DictTypeNotFound", $"Dict type '{typeCode}' was not found.");
        }
        var actualTypeInstanceId = Guid.Parse(type.TypeInstanceId);
        if (actualTypeInstanceId != typeInstanceId)
        {
            throw new DomainRuleException("TypeInstanceMismatch", $"Provided TypeInstanceId '{typeInstanceId}' does not match existing type instance '{type.TypeInstanceId}'.");
        }
        if (type.IsClosed)
        {
            throw new DomainRuleException("DictTypeIsClosed", $"Dict type '{typeCode}' is closed; deleting items is prohibited.");
        }

        SysDictDataEntity? existingData = null;
        if (dataId.HasValue && dataId.Value != Guid.Empty)
        {
            var dataIdStr = dataId.Value.ToString("D");
            existingData = await client.Queryable<SysDictDataEntity>()
                .FirstAsync(item => item.Id == dataIdStr, cancellationToken)
                .ConfigureAwait(false);
        }
        if (existingData is null)
        {
            existingData = await client.Queryable<SysDictDataEntity>()
                .FirstAsync(item => item.TypeCode == typeCode && item.Value == value, cancellationToken)
                .ConfigureAwait(false);
        }

        if (existingData is null)
        {
            throw new DomainRuleException("DictDataNotFound", $"Dict item was not found.");
        }
        if (existingData.Version != expectedVersion)
        {
            throw new DomainRuleException("DictDataVersionConflict", $"Expected Dict item version {expectedVersion}, but current version is {existingData.Version}.");
        }
        if (existingData.IsSystem)
        {
            throw new DomainRuleException("SystemDictItemCannotBeDeleted", $"Built-in Dict item '{existingData.Value}' cannot be deleted.");
        }

        if (string.Equals(typeCode, "UnitOfMeasure", StringComparison.OrdinalIgnoreCase))
        {
            var refCount = await CountMaterialReferencesAsync(existingData.Value, cancellationToken).ConfigureAwait(false);
            if (refCount > 0)
            {
                throw new DomainRuleException(
                    "DictItemReferencedByMaterial",
                    $"Cannot delete unit of measure '{existingData.Value}' because it is referenced by {refCount} material(s).");
            }
        }

        if (string.Equals(typeCode, "PalletArea", StringComparison.OrdinalIgnoreCase))
        {
            var refCount = await CountPalletAreaReferencesAsync(existingData.Value, cancellationToken).ConfigureAwait(false);
            if (refCount > 0)
            {
                throw new DomainRuleException(
                    "DictItemReferencedByPallet",
                    $"Cannot delete pallet area '{existingData.Value}' because it is referenced by {refCount} pallet(s).");
            }
        }

        if (string.Equals(typeCode, "DeviceType", StringComparison.OrdinalIgnoreCase))
        {
            var refCount = await CountDeviceTypeReferencesAsync(existingData.Value, cancellationToken).ConfigureAwait(false);
            if (refCount > 0)
            {
                throw new DomainRuleException(
                    "DictItemReferencedByDevice",
                    $"Cannot delete device type '{existingData.Value}' because it is referenced by {refCount} device(s).");
            }
        }

        var now = DateTimeOffset.UtcNow;
        var nowString = now.ToString("O");
        long newTypeVersion = type.Version + 1;
        var outbox = CreateOutboxEvent(typeCode, actualTypeInstanceId, newTypeVersion, "DeleteData", now, cursor);

        var tran = await client.Ado.UseTranAsync(async () =>
        {
            if (string.Equals(typeCode, "PalletArea", StringComparison.OrdinalIgnoreCase))
            {
                var refCount = await CountPalletAreaReferencesAsync(existingData.Value, cancellationToken).ConfigureAwait(false);
                if (refCount > 0)
                {
                    throw new DomainRuleException(
                        "DictItemReferencedByPallet",
                        $"Cannot delete pallet area '{existingData.Value}' because it is referenced by {refCount} pallet(s).");
                }
            }

            if (string.Equals(typeCode, "DeviceType", StringComparison.OrdinalIgnoreCase))
            {
                var refCount = await CountDeviceTypeReferencesAsync(existingData.Value, cancellationToken).ConfigureAwait(false);
                if (refCount > 0)
                {
                    throw new DomainRuleException(
                        "DictItemReferencedByDevice",
                        $"Cannot delete device type '{existingData.Value}' because it is referenced by {refCount} device(s).");
                }
            }

            var affected = await client.Deleteable<SysDictDataEntity>()
                .Where(item => item.Id == existingData.Id && item.Version == expectedVersion)
                .ExecuteCommandAsync(cancellationToken)
                .ConfigureAwait(false);

            if (affected != 1)
            {
                throw new DomainRuleException("DictDataVersionConflict", $"Dict item '{existingData.Value}' delete failed due to version conflict.");
            }

            var typeAffected = await client.Updateable<SysDictTypeEntity>()
                .SetColumns(item => new SysDictTypeEntity
                {
                    Version = newTypeVersion,
                    UpdatedAt = nowString
                })
                .Where(item => item.Code == typeCode && item.Version == type.Version)
                .ExecuteCommandAsync(cancellationToken)
                .ConfigureAwait(false);

            if (typeAffected != 1)
            {
                throw new DomainRuleException("DictTypeVersionConflict", $"Dict type '{typeCode}' watermark update failed due to concurrent modification.");
            }

            await client.Insertable(outbox).ExecuteCommandAsync(cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

        if (!tran.IsSuccess)
        {
            if (tran.ErrorException is DomainRuleException domainEx)
            {
                throw domainEx;
            }
            throw new InvalidOperationException($"Failed to delete dict data '{existingData.Value}': {tran.ErrorMessage}", tran.ErrorException);
        }

        PublishUpdate(typeCode, actualTypeInstanceId, newTypeVersion);
    }

    private static OutboxEventEntity CreateOutboxEvent(
        string typeCode,
        Guid typeInstanceId,
        long version,
        string action,
        DateTimeOffset occurredAt,
        RuntimeEventCursor cursor) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = typeCode,
        AggregateType = "DictType",
        EventType = "SystemDictUpdated",
        PayloadJson = JsonSerializer.Serialize(new
        {
            typeCode,
            typeInstanceId,
            version,
            action
        }, SerializerOptions),
        OccurredAt = occurredAt.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };

    private void PublishUpdate(string typeCode, Guid typeInstanceId, long version)
    {
        lock (GetLock(typeCode))
        {
            var state = cache.GetOrAdd(typeCode, _ => new TypeCacheState());
            state.CachedItems = null;
            state.TypeInstanceId = typeInstanceId;
            state.WatermarkVersion = Math.Max(state.WatermarkVersion, version);
            state.IsDeleted = false;
        }
    }

    private void PublishDelete(string typeCode, Guid typeInstanceId)
    {
        lock (GetLock(typeCode))
        {
            var state = cache.GetOrAdd(typeCode, _ => new TypeCacheState());
            state.CachedItems = null;
            state.TypeInstanceId = typeInstanceId;
            state.IsDeleted = true;
        }
    }

    public void ClearCache()
    {
        cache.Clear();
    }

    private static DictTypeRecord ToTypeRecord(SysDictTypeEntity entity) => new(
        entity.Code,
        entity.Name,
        entity.IsSystem,
        entity.IsClosed,
        entity.OrderNo,
        entity.Remark,
        Guid.Parse(entity.TypeInstanceId),
        entity.Version,
        entity.UpdatedBy,
        ParseDateTimeOffset(entity.UpdatedAt));

    private static DictDataRecord ToDataRecord(SysDictDataEntity entity, Guid typeInstanceId) => new(
        Guid.Parse(entity.Id),
        entity.TypeCode,
        typeInstanceId,
        entity.Label,
        entity.Value,
        entity.IsEnabled,
        entity.IsSystem,
        entity.IsCore,
        entity.OrderNo,
        entity.Remark,
        entity.Version,
        entity.UpdatedBy,
        ParseDateTimeOffset(entity.UpdatedAt));

    private static DateTimeOffset ParseDateTimeOffset(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var result))
        {
            return DateTimeOffset.UtcNow;
        }
        return result;
    }
}
