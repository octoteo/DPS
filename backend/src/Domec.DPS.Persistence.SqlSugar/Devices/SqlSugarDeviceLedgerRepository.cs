using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Domain.Common;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Devices;

/// <summary>
/// 设备台账仓储（迁移 0006/0023，文档 #7/#44）：
/// - SaveDraft：新建（revision=1）或按 ExpectedVersion CAS 覆盖草稿（revision 递增）；
/// - 四阶段确定性激活协议：
///   1. StageCandidateAsync: Prepared 阶段与 staged_* 写入不可变资产表；
///   2. CommitDecisionAsync: CommitDecided 阶段原子更新 active_revision 与 configuration_sha256；
///   3. ConfirmCommitAsync: None 阶段清空 staged_*；
///   4. AbortPreparedAsync: 决策前取消/失败清理 Prepared；
/// - GetActiveRevisionAsync: 直接返回当前持久化的 ActiveRevision，不受草稿修改影响。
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

        if (query.Enabled.HasValue)
        {
            queryable = queryable.Where(entity => entity.Enabled == query.Enabled.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var trimmed = query.Keyword.Trim();
            queryable = queryable.Where(entity => entity.DeviceId.Contains(trimmed) || entity.Name.Contains(trimmed));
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

    public ValueTask StageCandidateAsync(
        CandidateActivationIdentity identity,
        long expectedVersion,
        IReadOnlyList<DeviceConfigAsset> assets,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = database.Ado.UseTran(() =>
        {
            var now = DateTimeOffset.UtcNow.ToString("O");
            var updated = database.Updateable<DeviceLedgerEntity>()
                .SetColumns(row => new DeviceLedgerEntity
                {
                    Revision = identity.CandidateRevision,
                    StagedRevision = identity.CandidateRevision,
                    StagedSha256 = identity.ConfigurationSha256,
                    StagedActivationId = identity.ActivationId,
                    ActivationPhase = "Prepared",
                    UpdatedAtUtc = now,
                })
                .Where(row => row.DeviceId == identity.DeviceId
                           && row.Revision == expectedVersion
                           && (row.ActivationPhase == "None" || row.ActivationPhase == null || row.ActivationPhase == ""))
                .ExecuteCommand();
            if (updated != 1)
                throw VersionConflict(identity.DeviceId, expectedVersion);

            foreach (var asset in assets)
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
                : result.ErrorException ?? new InvalidOperationException("Device ledger stage candidate transaction failed.");
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask CommitDecisionAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow.ToString("O");
        var updated = database.Updateable<DeviceLedgerEntity>()
            .SetColumns(row => new DeviceLedgerEntity
            {
                ActiveRevision = identity.CandidateRevision,
                ConfigurationSha256 = identity.ConfigurationSha256,
                ActivationPhase = "CommitDecided",
                UpdatedAtUtc = now,
            })
            .Where(row => row.DeviceId == identity.DeviceId
                       && row.StagedActivationId == identity.ActivationId
                       && row.StagedRevision == identity.CandidateRevision
                       && row.ActivationPhase == "Prepared")
            .ExecuteCommand();

        if (updated != 1)
        {
            throw new DomainRuleException("DeviceActivationPhaseConflict",
                $"Device '{identity.DeviceId}' is not in Prepared phase with activation '{identity.ActivationId}'.");
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask ConfirmCommitAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow.ToString("O");
        var updated = database.Updateable<DeviceLedgerEntity>()
            .SetColumns(row => new DeviceLedgerEntity
            {
                StagedRevision = null,
                StagedSha256 = null,
                StagedActivationId = null,
                ActivationPhase = "None",
                UpdatedAtUtc = now,
            })
            .Where(row => row.DeviceId == identity.DeviceId
                       && row.StagedActivationId == identity.ActivationId
                       && row.ActivationPhase == "CommitDecided")
            .ExecuteCommand();

        if (updated != 1)
        {
            throw new DomainRuleException("DeviceActivationPhaseConflict",
                $"Device '{identity.DeviceId}' is not in CommitDecided phase with activation '{identity.ActivationId}'.");
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask AbortPreparedAsync(
        string deviceId,
        string activationId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = database.Ado.UseTran(() =>
        {
            var now = DateTimeOffset.UtcNow.ToString("O");
            var ledger = database.Queryable<DeviceLedgerEntity>()
                .First(row => row.DeviceId == deviceId
                           && row.StagedActivationId == activationId
                           && row.ActivationPhase == "Prepared");

            if (ledger == null)
            {
                return;
            }

            var stagedRev = ledger.StagedRevision;

            // 如果版本已自增且未成为 active_revision，恢复原版本
            long revertedRevision = ledger.Revision;
            if (stagedRev.HasValue && ledger.Revision == stagedRev.Value && ledger.ActiveRevision != stagedRev.Value)
            {
                revertedRevision = Math.Max(1, stagedRev.Value - 1);
            }

            database.Updateable<DeviceLedgerEntity>()
                .SetColumns(row => new DeviceLedgerEntity
                {
                    Revision = (int)revertedRevision,
                    StagedRevision = null,
                    StagedSha256 = null,
                    StagedActivationId = null,
                    ActivationPhase = "None",
                    UpdatedAtUtc = now,
                })
                .Where(row => row.DeviceId == deviceId
                           && row.StagedActivationId == activationId
                           && row.ActivationPhase == "Prepared")
                .ExecuteCommand();

            // 清理孤立的临时候选资产，防止唯一索引冲突与脏资产残留
            if (stagedRev.HasValue && (ledger.ActiveRevision == null || ledger.ActiveRevision.Value != stagedRev.Value))
            {
                var keys = new[]
                {
                    $"{deviceId}/profile",
                    $"{deviceId}/binding",
                    $"{deviceId}/connection",
                    $"{deviceId}/timing",
                };

                database.Deleteable<DeviceConfigAssetEntity>()
                    .Where(a => a.Version == stagedRev.Value && keys.Contains(a.AssetKey))
                    .ExecuteCommand();
            }
        });

        if (!result.IsSuccess)
        {
            throw result.ErrorException ?? new InvalidOperationException("Failed to abort prepared candidate.");
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<IReadOnlyList<DeviceLedgerDraft>> GetPendingActivationsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rows = database.Queryable<DeviceLedgerEntity>()
            .Where(row => row.ActivationPhase != null && row.ActivationPhase != "None" && row.ActivationPhase != "")
            .ToList();
        return ValueTask.FromResult<IReadOnlyList<DeviceLedgerDraft>>(
            rows.Select(row => row.ToDraft()).ToArray());
    }

    public async ValueTask ActivateAsync(
        string deviceId,
        long expectedVersion,
        string configurationSha256,
        IReadOnlyList<DeviceConfigAsset> activationAssets,
        CancellationToken cancellationToken)
    {
        var identity = new CandidateActivationIdentity(
            deviceId,
            Guid.NewGuid().ToString("D"),
            (int)(expectedVersion + 1),
            configurationSha256);

        await StageCandidateAsync(identity, expectedVersion, activationAssets, cancellationToken);
        await CommitDecisionAsync(identity, cancellationToken);
        await ConfirmCommitAsync(identity, cancellationToken);
    }

    public ValueTask<int?> GetActiveRevisionAsync(string deviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<DeviceLedgerEntity>()
            .Where(row => row.DeviceId == deviceId)
            .First();
        return ValueTask.FromResult(entity?.ActiveRevision);
    }

    public ValueTask DiscardDraftAsync(string deviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = database.Ado.UseTran(() =>
        {
            var entity = database.Queryable<DeviceLedgerEntity>()
                .Where(row => row.DeviceId == deviceId)
                .First();
            if (entity is null)
            {
                throw new DomainRuleException("DeviceNotFound", $"Device '{deviceId}' does not exist in ledger.");
            }

            var now = DateTimeOffset.UtcNow.ToString("O");

            if (!entity.ActiveRevision.HasValue)
            {
                // 未激活设备放弃草稿：重置草稿变更为初始状态，清理临时资产
                entity.TimingProfile = string.Empty;
                entity.StagedRevision = null;
                entity.StagedSha256 = null;
                entity.StagedActivationId = null;
                entity.ActivationPhase = "None";
                entity.UpdatedAtUtc = now;
                database.Updateable(entity).ExecuteCommand();

                var tempKeys = new[]
                {
                    $"{deviceId}/profile",
                    $"{deviceId}/connection",
                    $"{deviceId}/binding",
                    $"{deviceId}/timing"
                };
                database.Deleteable<DeviceConfigAssetEntity>()
                    .Where(a => tempKeys.Contains(a.AssetKey) && a.Version > 0)
                    .ExecuteCommand();

                return;
            }

            var activeRev = entity.ActiveRevision.Value;

            var assets = database.Queryable<DeviceConfigAssetEntity>()
                .Where(a => a.Version == activeRev &&
                            (a.AssetKey == $"{deviceId}/profile" ||
                             a.AssetKey == $"{deviceId}/connection" ||
                             a.AssetKey == $"{deviceId}/binding" ||
                             a.AssetKey == $"{deviceId}/timing"))
                .ToList();

            var profileAsset = assets.FirstOrDefault(a => a.Kind == "Profile");
            var connAsset = assets.FirstOrDefault(a => a.Kind == "ConnectionProfile");
            var bindingAsset = assets.FirstOrDefault(a => a.Kind == "BindingProfile");
            var timingAsset = assets.FirstOrDefault(a => a.Kind == "TimingProfile");

            if (profileAsset is not null)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(profileAsset.ContentJson);
                var root = doc.RootElement;
                if (root.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    entity.Name = nameProp.GetString() ?? entity.Name;
                }

                if (root.TryGetProperty("deviceType", out var typeProp) && typeProp.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    entity.DeviceType = typeProp.GetString() ?? entity.DeviceType;
                }

                if (root.TryGetProperty("deviceProfile", out var profProp) && profProp.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    entity.DeviceProfile = profProp.GetString() ?? entity.DeviceProfile;
                }

                if (root.TryGetProperty("protocol", out var protoProp) && protoProp.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    entity.Protocol = protoProp.GetString() ?? entity.Protocol;
                }

                if (root.TryGetProperty("enabled", out var enabledProp) && (enabledProp.ValueKind == System.Text.Json.JsonValueKind.True || enabledProp.ValueKind == System.Text.Json.JsonValueKind.False))
                {
                    entity.Enabled = enabledProp.GetBoolean();
                }

                if (root.TryGetProperty("criticality", out var critProp))
                {
                    entity.Criticality = critProp.ToString();
                }

                entity.ConfigurationSha256 = profileAsset.Sha256;
            }

            if (connAsset is not null)
            {
                entity.ConnectionProfile = connAsset.ContentJson;
            }

            if (bindingAsset is not null)
            {
                entity.BindingProfile = bindingAsset.ContentJson;
            }

            entity.TimingProfile = timingAsset?.ContentJson ?? string.Empty;

            entity.Revision = activeRev;
            entity.StagedRevision = null;
            entity.StagedSha256 = null;
            entity.StagedActivationId = null;
            entity.ActivationPhase = "None";
            entity.UpdatedAtUtc = now;
            database.Updateable(entity).ExecuteCommand();

            // 清理大于当前激活版本的临时候选资产
            var keys = new[]
            {
                $"{deviceId}/profile",
                $"{deviceId}/binding",
                $"{deviceId}/connection",
                $"{deviceId}/timing",
            };

            database.Deleteable<DeviceConfigAssetEntity>()
                .Where(a => a.Version > activeRev && keys.Contains(a.AssetKey))
                .ExecuteCommand();
        });

        if (!result.IsSuccess)
        {
            throw result.ErrorException is DomainRuleException domainRule
                ? domainRule
                : result.ErrorException ?? new InvalidOperationException("Device ledger discard draft transaction failed.");
        }

        return ValueTask.CompletedTask;
    }

    private static DomainRuleException VersionConflict(string deviceId, long expectedVersion) =>
        new("DeviceVersionConflict",
            $"Device ledger entry '{deviceId}' no longer has expected revision {expectedVersion}.");

    private static bool IsUniqueConstraint(Exception exception) =>
        exception.ToString().Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase);
}
