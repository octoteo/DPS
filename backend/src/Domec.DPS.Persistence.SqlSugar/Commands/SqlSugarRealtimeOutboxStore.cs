using System.Globalization;
using System.Text.Json;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Commands;

internal sealed class SqlSugarRealtimeOutboxStore(ISqlSugarClient database) : IRealtimeOutboxStore
{
    private const int MaximumErrorLength = 2_048;
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public ValueTask<int> SupersedeOtherEpochsAsync(
        string currentServerEpoch,
        DateTimeOffset supersededAt,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var affected = database.Ado.ExecuteCommand(
            """
            UPDATE outbox_events
            SET published_at = @publishedAt,
                attempts = attempts + 1,
                last_error = @reason
            WHERE published_at IS NULL
              AND (server_epoch IS NULL OR server_epoch <> @serverEpoch);
            """,
            new SugarParameter("@publishedAt", supersededAt.ToString("O")),
            new SugarParameter("@reason", "SupersededByServerEpochChange; clients must resynchronize from Snapshot."),
            new SugarParameter("@serverEpoch", currentServerEpoch));
        return ValueTask.FromResult(affected);
    }

    public ValueTask<IReadOnlyList<PendingRealtimeNotification>> GetPendingAsync(
        string serverEpoch,
        int batchSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

        var entities = database.Queryable<OutboxEventEntity>()
            .Where(entity =>
                entity.PublishedAt == null &&
                entity.ServerEpoch == serverEpoch &&
                entity.SnapshotVersion != null &&
                entity.StreamSequence != null)
            .OrderBy(entity => entity.StreamSequence, OrderByType.Asc)
            .Take(batchSize)
            .ToList();

        IReadOnlyList<PendingRealtimeNotification> pending = entities.Select(entity =>
        {
            try
            {
                return ToPending(entity);
            }
            catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
            {
                throw new InvalidDataException(
                    $"Outbox event '{entity.EventId}' violates the durable realtime payload invariant.",
                    exception);
            }
        }).ToArray();
        return ValueTask.FromResult(pending);
    }

    public ValueTask MarkPublishedAsync(
        Guid eventId,
        DateTimeOffset publishedAt,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var affected = database.Ado.ExecuteCommand(
            """
            UPDATE outbox_events
            SET published_at = @publishedAt,
                last_error = NULL
            WHERE event_id = @eventId
              AND published_at IS NULL;
            """,
            new SugarParameter("@publishedAt", publishedAt.ToString("O")),
            new SugarParameter("@eventId", eventId.ToString("D")));
        if (affected != 1)
        {
            throw new InvalidOperationException($"Outbox event '{eventId}' could not be marked as published.");
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask MarkFailedAsync(Guid eventId, string failureDetail, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalizedError = failureDetail.Length <= MaximumErrorLength
            ? failureDetail
            : failureDetail[..MaximumErrorLength];
        var affected = database.Ado.ExecuteCommand(
            """
            UPDATE outbox_events
            SET attempts = attempts + 1,
                last_error = @error
            WHERE event_id = @eventId
              AND published_at IS NULL;
            """,
            new SugarParameter("@error", normalizedError),
            new SugarParameter("@eventId", eventId.ToString("D")));
        if (affected != 1)
        {
            throw new InvalidOperationException($"Outbox event '{eventId}' could not be marked as failed.");
        }

        return ValueTask.CompletedTask;
    }

    private static PendingRealtimeNotification ToPending(OutboxEventEntity entity)
    {
        if (!Guid.TryParse(entity.EventId, out var eventId) ||
            entity.SnapshotVersion is null ||
            entity.StreamSequence is null)
        {
            throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an invalid identity or cursor.");
        }
        var occurredAt = DateTimeOffset.Parse(entity.OccurredAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        RealtimeNotification notification = entity.EventType switch
        {
            "RecipeVersionChanged" => ToRecipeNotification(entity, occurredAt),
            "BatchChanged" => ToBatchNotification(entity, occurredAt),
            "PalletStationChanged" => ToPalletStationNotification(entity, occurredAt),
            "BarcodeLabelChanged" => ToBarcodeLabelNotification(entity, occurredAt),
            "RecoveryCaseChanged" => ToRecoveryCaseNotification(entity, occurredAt),
            "ControlLeaseChanged" => ToControlLeaseNotification(entity, occurredAt),
            "SystemDictUpdated" => ToSystemDictUpdatedNotification(entity, occurredAt),
            "BomChanged" => ToBomChangedNotification(entity, occurredAt),
            _ when string.Equals(entity.AggregateType, "ProductionCommand", StringComparison.Ordinal) =>
                ToCommandNotification(entity, occurredAt),
            _ => throw new InvalidOperationException(
                $"Outbox event '{entity.EventId}' has unsupported type '{entity.EventType}'."),
        };
        return new PendingRealtimeNotification(eventId, notification, entity.Attempts);
    }

    private static CommandStateNotification ToCommandNotification(
        OutboxEventEntity entity,
        DateTimeOffset occurredAt)
    {
        var payload = JsonSerializer.Deserialize<CommandOutboxPayload>(entity.PayloadJson, SerializerOptions)
            ?? throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an empty payload.");
        if (!Guid.TryParse(payload.CommandId, out var commandId) ||
            !Enum.TryParse<ProductionCommandStatus>(payload.Status, ignoreCase: false, out var status) ||
            entity.SnapshotVersion is null ||
            entity.StreamSequence is null)
        {
            throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an invalid command payload or cursor.");
        }

        return new CommandStateNotification(
            commandId,
            payload.CommandType,
            status,
            payload.Version,
            occurredAt,
            payload.CorrelationId,
            payload.FailureCode,
            payload.FailureDetail,
            entity.SnapshotVersion.Value,
            entity.StreamSequence.Value);
    }

    private static RecipeVersionNotification ToRecipeNotification(
        OutboxEventEntity entity,
        DateTimeOffset occurredAt)
    {
        var payload = JsonSerializer.Deserialize<RecipeOutboxPayload>(entity.PayloadJson, SerializerOptions)
            ?? throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an empty payload.");
        if (!Guid.TryParse(payload.RecipeVersionId, out var recipeVersionId) ||
            !Guid.TryParse(payload.RecipeId, out var recipeId) ||
            !Enum.TryParse<RecipeLifecycle>(payload.Lifecycle, ignoreCase: false, out var lifecycle) ||
            !Enum.TryParse<ProductionEligibilityStatus>(
                payload.ProductionEligibility,
                ignoreCase: false,
                out var productionEligibility) ||
            entity.SnapshotVersion is null ||
            entity.StreamSequence is null)
        {
            throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an invalid Recipe payload or cursor.");
        }
        return new RecipeVersionNotification(
            recipeVersionId,
            recipeId,
            payload.Revision,
            payload.Version,
            lifecycle,
            productionEligibility,
            payload.ContentHash,
            occurredAt,
            entity.SnapshotVersion.Value,
            entity.StreamSequence.Value);
    }

    private static BatchNotification ToBatchNotification(
        OutboxEventEntity entity,
        DateTimeOffset occurredAt)
    {
        var payload = JsonSerializer.Deserialize<BatchOutboxPayload>(entity.PayloadJson, SerializerOptions)
            ?? throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an empty payload.");
        if (!Guid.TryParse(payload.BatchId, out var batchId) ||
            !Enum.TryParse<BatchStatus>(payload.Status, ignoreCase: false, out var status) ||
            entity.SnapshotVersion is null ||
            entity.StreamSequence is null)
        {
            throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an invalid Batch payload or cursor.");
        }
        return new BatchNotification(
            batchId,
            payload.Version,
            status,
            payload.ActualQuantity,
            occurredAt,
            entity.SnapshotVersion.Value,
            entity.StreamSequence.Value);
    }

    private static PalletStationNotification ToPalletStationNotification(
        OutboxEventEntity entity,
        DateTimeOffset occurredAt)
    {
        var payload = JsonSerializer.Deserialize<PalletStationOutboxPayload>(entity.PayloadJson, SerializerOptions)
            ?? throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an empty payload.");
        if (!Enum.TryParse<PalletStationState>(payload.State, ignoreCase: false, out var state) ||
            (payload.PalletCycleId is not null && !Guid.TryParse(payload.PalletCycleId, out _)) ||
            entity.SnapshotVersion is null ||
            entity.StreamSequence is null)
        {
            throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an invalid Pallet payload or cursor.");
        }
        return new PalletStationNotification(
            payload.PalletStationId,
            payload.StateVersion,
            state,
            payload.PalletCycleId is null ? null : Guid.Parse(payload.PalletCycleId),
            payload.TotalPlacedCount,
            occurredAt,
            entity.SnapshotVersion.Value,
            entity.StreamSequence.Value);
    }

    private sealed record CommandOutboxPayload(
        string CommandId,
        string CommandType,
        string Status,
        long Version,
        string CorrelationId,
        string? FailureCode,
        string? FailureDetail);

    private sealed record RecipeOutboxPayload(
        string RecipeVersionId,
        string RecipeId,
        long Revision,
        long Version,
        string Lifecycle,
        string ProductionEligibility,
        string? ContentHash);

    private sealed record BatchOutboxPayload(
        string BatchId,
        long Version,
        string Status,
        int ActualQuantity);

    private sealed record PalletStationOutboxPayload(
        string PalletStationId,
        long StateVersion,
        string State,
        string? PalletCycleId,
        int TotalPlacedCount);

    private static BarcodeLabelNotification ToBarcodeLabelNotification(
        OutboxEventEntity entity,
        DateTimeOffset occurredAt)
    {
        var payload = JsonSerializer.Deserialize<BarcodeLabelOutboxPayload>(entity.PayloadJson, SerializerOptions)
            ?? throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an empty payload.");
        var status = string.IsNullOrWhiteSpace(payload.Status)
            ? LabelStatus.InProgress
            : Enum.Parse<LabelStatus>(payload.Status, ignoreCase: false);
        var stageText = payload.LineStage ?? payload.Stage;
        if (string.IsNullOrWhiteSpace(payload.Barcode) ||
            string.IsNullOrWhiteSpace(stageText) ||
            !Enum.TryParse<LinePassStage>(stageText, ignoreCase: false, out var lineStage) ||
            (payload.Verdict is not null && !Enum.TryParse<WeightVerdict>(payload.Verdict, ignoreCase: false, out _)) ||
            (payload.Route is not null && !Enum.TryParse<PalletRoute>(payload.Route, ignoreCase: false, out _)) ||
            (payload.BlockedReason is not null && !Enum.TryParse<LabelBlockReason>(payload.BlockedReason, ignoreCase: false, out _)) ||
            entity.SnapshotVersion is null ||
            entity.StreamSequence is null)
        {
            throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an invalid BarcodeLabel payload or cursor.");
        }
        return new BarcodeLabelNotification(
            payload.Barcode,
            payload.Version,
            status,
            lineStage,
            payload.Verdict is null ? null : Enum.Parse<WeightVerdict>(payload.Verdict, ignoreCase: false),
            payload.Route is null ? null : Enum.Parse<PalletRoute>(payload.Route, ignoreCase: false),
            payload.BlockedReason is null ? null : Enum.Parse<LabelBlockReason>(payload.BlockedReason, ignoreCase: false),
            occurredAt,
            entity.SnapshotVersion.Value,
            entity.StreamSequence.Value);
    }

    private sealed record BarcodeLabelOutboxPayload(
        string Barcode,
        long Version,
        string? Status,
        string? LineStage,
        string? Stage,
        string? Verdict,
        string? Route,
        string? BlockedReason);

    private static RecoveryCaseNotification ToRecoveryCaseNotification(
        OutboxEventEntity entity,
        DateTimeOffset occurredAt)
    {
        var payload = JsonSerializer.Deserialize<RecoveryCaseOutboxPayload>(entity.PayloadJson, SerializerOptions)
            ?? throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an empty payload.");
        if (payload.CaseId == Guid.Empty ||
            !Enum.TryParse<RecoveryTargetKind>(payload.TargetKind, ignoreCase: false, out var targetKind) ||
            !Enum.TryParse<RecoveryCaseStatus>(payload.Status, ignoreCase: false, out var status) ||
            (payload.Verdict is not null && !Enum.TryParse<RecoveryVerdict>(payload.Verdict, ignoreCase: false, out _)) ||
            entity.SnapshotVersion is null ||
            entity.StreamSequence is null)
        {
            throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an invalid RecoveryCase payload or cursor.");
        }
        return new RecoveryCaseNotification(
            payload.CaseId,
            targetKind,
            payload.TargetId,
            status,
            payload.Verdict is null ? null : Enum.Parse<RecoveryVerdict>(payload.Verdict, ignoreCase: false),
            occurredAt,
            entity.SnapshotVersion.Value,
            entity.StreamSequence.Value);
    }

    private static ControlLeaseNotification ToControlLeaseNotification(
        OutboxEventEntity entity,
        DateTimeOffset occurredAt)
    {
        var payload = JsonSerializer.Deserialize<ControlLeaseOutboxPayload>(entity.PayloadJson, SerializerOptions)
            ?? throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an empty payload.");
        if (entity.SnapshotVersion is null || entity.StreamSequence is null)
        {
            throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an invalid cursor.");
        }

        if (payload.LeaseId is null || payload.LeaseId == Guid.Empty)
        {
            // 策略变更事件：只携带 RemoteControlEnabled。
            if (payload.RemoteControlEnabled is null)
            {
                throw new InvalidOperationException(
                    $"Outbox event '{entity.EventId}' has an invalid RemoteControlPolicy payload.");
            }
            return new ControlLeaseNotification(
                null, null, null, null, null, null, null,
                payload.RemoteControlEnabled,
                occurredAt,
                entity.SnapshotVersion.Value,
                entity.StreamSequence.Value);
        }

        if (!Enum.TryParse<ControlLeaseStatus>(payload.Status, ignoreCase: false, out var status) ||
            payload.LastHeartbeatAt is null)
        {
            throw new InvalidOperationException(
                $"Outbox event '{entity.EventId}' has an invalid ControlLease payload.");
        }
        return new ControlLeaseNotification(
            payload.LeaseId,
            payload.Target,
            payload.OwnerUserId,
            status,
            DateTimeOffset.Parse(payload.LastHeartbeatAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            payload.EndedAt is null
                ? null
                : DateTimeOffset.Parse(payload.EndedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            payload.LeaseVersion,
            payload.RemoteControlEnabled,
            occurredAt,
            entity.SnapshotVersion.Value,
            entity.StreamSequence.Value);
    }

    private sealed record RecoveryCaseOutboxPayload(
        Guid CaseId,
        string TargetKind,
        string TargetId,
        string Status,
        string? Verdict);

    private static SystemDictUpdatedNotification ToSystemDictUpdatedNotification(
        OutboxEventEntity entity,
        DateTimeOffset occurredAt)
    {
        var payload = JsonSerializer.Deserialize<SystemDictUpdatedOutboxPayload>(entity.PayloadJson, SerializerOptions)
            ?? throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an empty payload.");
        if (string.IsNullOrWhiteSpace(payload.TypeCode) ||
            payload.TypeInstanceId == Guid.Empty ||
            string.IsNullOrWhiteSpace(payload.Action) ||
            entity.SnapshotVersion is null ||
            entity.StreamSequence is null)
        {
            throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an invalid SystemDictUpdated payload or cursor.");
        }
        return new SystemDictUpdatedNotification(
            payload.TypeCode,
            payload.TypeInstanceId,
            payload.Version,
            payload.Action,
            occurredAt,
            entity.SnapshotVersion.Value,
            entity.StreamSequence.Value);
    }

    private sealed record SystemDictUpdatedOutboxPayload(
        string TypeCode,
        Guid TypeInstanceId,
        long Version,
        string Action);

    private static BomChangedNotification ToBomChangedNotification(
        OutboxEventEntity entity,
        DateTimeOffset occurredAt)
    {
        var payload = JsonSerializer.Deserialize<BomChangedOutboxPayload>(entity.PayloadJson, SerializerOptions)
            ?? throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an empty payload.");
        if (string.IsNullOrWhiteSpace(payload.BomCode) ||
            string.IsNullOrWhiteSpace(payload.PackagingMaterialCode) ||
            string.IsNullOrWhiteSpace(payload.ChangeKind) ||
            entity.SnapshotVersion is null ||
            entity.StreamSequence is null)
        {
            throw new InvalidOperationException($"Outbox event '{entity.EventId}' has an invalid BomChanged payload or cursor.");
        }
        return new BomChangedNotification(
            payload.BomId,
            payload.BomCode,
            payload.PackagingMaterialCode,
            payload.ChangeKind,
            payload.Version,
            occurredAt,
            entity.SnapshotVersion.Value,
            entity.StreamSequence.Value);
    }

    private sealed record BomChangedOutboxPayload(
        Guid BomId,
        string BomCode,
        string PackagingMaterialCode,
        string ChangeKind,
        long Version);
}

/// <summary>ControlLeaseChanged outbox 载荷；LeaseId 为空表示 RemoteControlPolicy 变更。</summary>
internal sealed record ControlLeaseOutboxPayload(
    Guid? LeaseId,
    string? Target,
    string? OwnerUserId,
    string? Status,
    string? LastHeartbeatAt,
    string? EndedAt,
    long? LeaseVersion,
    bool? RemoteControlEnabled);
