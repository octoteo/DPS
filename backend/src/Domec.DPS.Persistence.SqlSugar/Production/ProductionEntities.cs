using System.Globalization;
using System.Text.Json;
using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

[SugarTable("batches")]
internal sealed class BatchEntity
{
    [SugarColumn(ColumnName = "batch_id", IsPrimaryKey = true)] public string BatchId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "code")] public string Code { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "code_normalized")] public string CodeNormalized { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "recipe_version_id")] public string RecipeVersionId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "finished_material_id")] public string FinishedMaterialId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "recipe_snapshot_json")] public string RecipeSnapshotJson { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "planned_quantity")] public int PlannedQuantity { get; set; }
    [SugarColumn(ColumnName = "actual_quantity")] public int ActualQuantity { get; set; }
    [SugarColumn(ColumnName = "source")] public string Source { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "status")] public string Status { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "created_by")] public string CreatedBy { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "started_by", IsNullable = true)] public string? StartedBy { get; set; }
    [SugarColumn(ColumnName = "completed_by", IsNullable = true)] public string? CompletedBy { get; set; }
    [SugarColumn(ColumnName = "completion_reason", IsNullable = true)] public string? CompletionReason { get; set; }
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "started_at", IsNullable = true)] public string? StartedAt { get; set; }
    [SugarColumn(ColumnName = "completed_at", IsNullable = true)] public string? CompletedAt { get; set; }

    public static BatchEntity FromDomain(Batch batch, JsonSerializerOptions options) => new()
    {
        BatchId = batch.Id.ToString("D"),
        Code = batch.Code,
        CodeNormalized = batch.Code.Trim().ToUpperInvariant(),
        RecipeVersionId = batch.Recipe.RecipeVersionId.ToString("D"),
        FinishedMaterialId = batch.Recipe.FinishedMaterialId.ToString("D"),
        RecipeSnapshotJson = JsonSerializer.Serialize(batch.Recipe, options),
        PlannedQuantity = batch.PlannedQuantity,
        ActualQuantity = batch.ActualQuantity,
        Source = batch.Source,
        Status = batch.Status.ToString(),
        CreatedBy = batch.CreatedBy,
        StartedBy = batch.StartedBy,
        CompletedBy = batch.CompletedBy,
        CompletionReason = batch.CompletionReason,
        Version = batch.Version,
        CreatedAt = batch.CreatedAt.ToString("O"),
        UpdatedAt = batch.UpdatedAt.ToString("O"),
        StartedAt = batch.StartedAt?.ToString("O"),
        CompletedAt = batch.CompletedAt?.ToString("O"),
    };

    public Batch ToDomain(JsonSerializerOptions options) => Batch.Rehydrate(
        Guid.Parse(BatchId),
        Code,
        JsonSerializer.Deserialize<RecipeProductionSnapshot>(RecipeSnapshotJson, options)
            ?? throw new InvalidDataException($"Batch '{BatchId}' has an invalid Recipe snapshot."),
        PlannedQuantity,
        ActualQuantity,
        Source,
        Enum.Parse<BatchStatus>(Status, ignoreCase: false),
        CreatedBy,
        StartedBy,
        CompletedBy,
        CompletionReason,
        Version,
        Parse(CreatedAt),
        Parse(UpdatedAt),
        ParseNullable(StartedAt),
        ParseNullable(CompletedAt));

    internal static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    internal static DateTimeOffset? ParseNullable(string? value) =>
        value is null ? null : Parse(value);
}

[SugarTable("pallet_stations")]
internal sealed class PalletStationEntity
{
    [SugarColumn(ColumnName = "pallet_station_id", IsPrimaryKey = true)] public string PalletStationId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "state")] public string State { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "state_version")] public long StateVersion { get; set; }
    [SugarColumn(ColumnName = "current_cycle_id", IsNullable = true)] public string? CurrentCycleId { get; set; }
    [SugarColumn(ColumnName = "blocked_reason", IsNullable = true)] public string? BlockedReason { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;

    public static PalletStationEntity FromDomain(PalletStation station) => new()
    {
        PalletStationId = station.Id,
        State = station.State.ToString(),
        StateVersion = station.StateVersion,
        CurrentCycleId = station.CurrentCycle?.Id.ToString("D"),
        BlockedReason = station.BlockedReason,
        CreatedAt = station.CreatedAt.ToString("O"),
        UpdatedAt = station.UpdatedAt.ToString("O"),
    };

    public PalletStation ToDomain(PalletCycle? cycle) => PalletStation.Rehydrate(
        PalletStationId,
        Enum.Parse<PalletStationState>(State, ignoreCase: false),
        StateVersion,
        cycle,
        BlockedReason,
        BatchEntity.Parse(CreatedAt),
        BatchEntity.Parse(UpdatedAt));
}

[SugarTable("pallet_cycles")]
internal sealed class PalletCycleEntity
{
    [SugarColumn(ColumnName = "pallet_cycle_id", IsPrimaryKey = true)] public string PalletCycleId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "pallet_station_id")] public string PalletStationId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "batch_id", IsNullable = true)] public string? BatchId { get; set; }
    [SugarColumn(ColumnName = "recipe_version_id")] public string RecipeVersionId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "finished_material_id")] public string FinishedMaterialId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "recipe_snapshot_json")] public string RecipeSnapshotJson { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "status")] public string Status { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "started_by")] public string StartedBy { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "clear_reason", IsNullable = true)] public string? ClearReason { get; set; }
    [SugarColumn(ColumnName = "cleared_by", IsNullable = true)] public string? ClearedBy { get; set; }
    [SugarColumn(ColumnName = "clear_device_result", IsNullable = true)] public string? ClearDeviceResult { get; set; }
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "started_at")] public string StartedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "ended_at", IsNullable = true)] public string? EndedAt { get; set; }
    [SugarColumn(ColumnName = "cleared_at", IsNullable = true)] public string? ClearedAt { get; set; }

    public static PalletCycleEntity FromDomain(PalletCycle cycle, JsonSerializerOptions options) => new()
    {
        PalletCycleId = cycle.Id.ToString("D"),
        PalletStationId = cycle.PalletStationId,
        BatchId = cycle.BatchId?.ToString("D"),
        RecipeVersionId = cycle.Recipe.RecipeVersionId.ToString("D"),
        FinishedMaterialId = cycle.Recipe.FinishedMaterialId.ToString("D"),
        RecipeSnapshotJson = JsonSerializer.Serialize(cycle.Recipe, options),
        Status = cycle.Status.ToString(),
        StartedBy = cycle.StartedBy,
        ClearReason = cycle.ClearReason,
        ClearedBy = cycle.ClearedBy,
        ClearDeviceResult = cycle.ClearDeviceResult,
        Version = cycle.Version,
        StartedAt = cycle.StartedAt.ToString("O"),
        UpdatedAt = cycle.UpdatedAt.ToString("O"),
        EndedAt = cycle.EndedAt?.ToString("O"),
        ClearedAt = cycle.ClearedAt?.ToString("O"),
    };

    public PalletCycle ToDomain(
        IReadOnlyList<PalletPlacementEntity> placements,
        JsonSerializerOptions options) => PalletCycle.Rehydrate(
        Guid.Parse(PalletCycleId),
        PalletStationId,
        BatchId is null ? null : Guid.Parse(BatchId),
        JsonSerializer.Deserialize<RecipeProductionSnapshot>(RecipeSnapshotJson, options)
            ?? throw new InvalidDataException($"PalletCycle '{PalletCycleId}' has an invalid Recipe snapshot."),
        Enum.Parse<PalletCycleStatus>(Status, ignoreCase: false),
        placements.Select(item => item.ToDomain()).ToArray(),
        StartedBy,
        ClearReason,
        ClearedBy,
        ClearDeviceResult,
        Version,
        BatchEntity.Parse(StartedAt),
        BatchEntity.Parse(UpdatedAt),
        BatchEntity.ParseNullable(EndedAt),
        BatchEntity.ParseNullable(ClearedAt));
}

[SugarTable("pallet_placements")]
internal sealed class PalletPlacementEntity
{
    [SugarColumn(ColumnName = "pallet_cycle_id")] public string PalletCycleId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "global_sequence")] public int GlobalSequence { get; set; }
    [SugarColumn(ColumnName = "layer_number")] public int LayerNumber { get; set; }
    [SugarColumn(ColumnName = "placement_id")] public string PlacementId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "committed_at")] public string CommittedAt { get; set; } = string.Empty;

    public static PalletPlacementEntity FromDomain(Guid cycleId, PalletPlacement placement) => new()
    {
        PalletCycleId = cycleId.ToString("D"),
        GlobalSequence = placement.GlobalSequence,
        LayerNumber = placement.LayerNumber,
        PlacementId = placement.PlacementId.ToString("D"),
        CommittedAt = placement.CommittedAt.ToString("O"),
    };

    public PalletPlacement ToDomain() => new(
        GlobalSequence,
        LayerNumber,
        Guid.Parse(PlacementId),
        BatchEntity.Parse(CommittedAt));
}

