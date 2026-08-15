using Domec.DPS.Application.Devices;
using Domec.DPS.Domain.Common;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Devices;

/// <summary>
/// 设备台账仓储（迁移 0006，文档 #7/#44）：
/// - SaveDraft：新建（revision=1）或按 ExpectedVersion CAS 覆盖草稿（revision 递增）；
/// - Activate：CAS 校验 → Revision N+1、ActiveRevision 同步、ConfigurationSha256 写入，
///   同时把激活配置作为不可变资产落库（device_config_assets，文档 #45 激活快照）；
/// - LoadActive：读 enabled 且行内容即激活内容（revision == active_revision）的行。
/// </summary>
internal sealed class SqlSugarDeviceLedgerRepository(ISqlSugarClient database) : IDeviceLedgerRepository
{
    public ValueTask<DeviceLedgerPage> ReadPageAsync(DeviceLedgerQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var queryable = database.Queryable<DeviceLedgerEntity>();
        if (!string.IsNullOrWhiteSpace(query.DeviceType))
        {
            queryable = queryable.Where(entity => entity.DeviceType == query.DeviceType);
        }

        if (!string.IsNullOrWhiteSpace(query.Protocol))
        {
            queryable = queryable.Where(entity => entity.Protocol == query.Protocol);
        }

        var total = queryable.Count();
        var items = queryable
            .OrderBy(entity => entity.DeviceId, OrderByType.Asc)
            .ToPageList(query.Page, query.PageSize)
            .Select(entity => entity.ToDraft())
            .ToArray();
        return ValueTask.FromResult(new DeviceLedgerPage(items, query.Page, query.PageSize, total));
    }

    public ValueTask<DeviceLedgerDraft?> FindAsync(string deviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(database.Queryable<DeviceLedgerEntity>().InSingle(deviceId)?.ToDraft());
    }

    public ValueTask SaveDraftAsync(DeviceLedgerDraft draft, long? expectedVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = DeviceLedgerEntity.FromDraft(draft);
        try
        {
            if (expectedVersion is null)
            {
                database.Insertable(entity).ExecuteCommand();
            }
            else
            {
                var updated = database.Updateable(entity)
                    .Where(row => row.DeviceId == entity.DeviceId && row.Revision == expectedVersion.Value)
                    .ExecuteCommand();
                if (updated != 1)
                    throw VersionConflict(draft.DeviceId, expectedVersion.Value);
            }
        }
        catch (Exception exception) when (IsUniqueConstraint(exception))
        {
            throw new DomainRuleException("DeviceAlreadyExists",
                $"Device ledger entry '{draft.DeviceId}' already exists.");
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask ActivateAsync(
        string deviceId,
        long expectedVersion,
        string configurationSha256,
        IReadOnlyList<DeviceConfigAsset> activationAssets,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = database.Ado.UseTran(() =>
        {
            var nextRevision = (int)(expectedVersion + 1);
            var activatedAt = DateTimeOffset.UtcNow.ToString("O");
            var updated = database.Updateable<DeviceLedgerEntity>()
                .SetColumns(row => new DeviceLedgerEntity
                {
                    Revision = nextRevision,
                    ActiveRevision = nextRevision,
                    ConfigurationSha256 = configurationSha256,
                    UpdatedAtUtc = activatedAt,
                })
                .Where(row => row.DeviceId == deviceId && row.Revision == expectedVersion)
                .ExecuteCommand();
            if (updated != 1)
                throw VersionConflict(deviceId, expectedVersion);

            var now = DateTimeOffset.UtcNow.ToString("O");
            foreach (var asset in activationAssets)
            {
                database.Insertable(new DeviceConfigAssetEntity
                {
                    AssetId = Guid.NewGuid().ToString("D"),
                    Kind = asset.Kind,
                    AssetKey = asset.AssetKey,
                    Version = asset.Version,
                    ContentJson = asset.ContentJson,
                    Sha256 = asset.Sha256,
                    CreatedAtUtc = now,
                }).ExecuteCommand();
            }
        });
        if (!result.IsSuccess)
        {
            throw result.ErrorException is DomainRuleException domainRule
                ? domainRule
                : result.ErrorException ?? new InvalidOperationException("Device ledger activation transaction failed.");
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask<int?> GetActiveRevisionAsync(string deviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<DeviceLedgerEntity>()
            .Where(row => row.DeviceId == deviceId && row.ActiveRevision == row.Revision)
            .First();
        return ValueTask.FromResult(entity?.ActiveRevision);
    }

    private static DomainRuleException VersionConflict(string deviceId, long expectedVersion) =>
        new("DeviceVersionConflict",
            $"Device ledger entry '{deviceId}' no longer has expected revision {expectedVersion}.");

    private static bool IsUniqueConstraint(Exception exception) =>
        exception.ToString().Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase);
}
