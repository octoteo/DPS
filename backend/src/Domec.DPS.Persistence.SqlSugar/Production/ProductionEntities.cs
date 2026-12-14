using System.Text.Json;
using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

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

    [SugarColumn(ColumnName = "route_domain")] public string RouteDomain { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "zone_name")] public string ZoneName { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "display_order")] public int DisplayOrder { get; set; }
    [SugarColumn(ColumnName = "plc_index", IsNullable = true)] public int? PlcIndex { get; set; }
    [SugarColumn(ColumnName = "is_enabled")] public bool IsEnabled { get; set; }
    [SugarColumn(ColumnName = "is_pallet_present")] public bool IsPalletPresent { get; set; }
    [SugarColumn(ColumnName = "dispatch_mode")] public string DispatchMode { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "locked_material_code", IsNullable = true)] public string? LockedMaterialCode { get; set; }
    [SugarColumn(ColumnName = "pallet_id", IsNullable = true)] public string? PalletId { get; set; }

    public static PalletStationEntity FromDomain(PalletStation station) => new()
    {
        PalletStationId = station.Id,
        State = station.State.ToString(),
        StateVersion = station.StateVersion,
        CurrentCycleId = station.CurrentCycle?.Id.ToString("D"),
        BlockedReason = station.BlockedReason,
        RouteDomain = station.Configuration.RouteDomain.ToString(),
        ZoneName = station.Configuration.ZoneName,
        DisplayOrder = station.Configuration.DisplayOrder,
        PlcIndex = station.Configuration.PlcIndex,
        IsEnabled = station.Configuration.IsEnabled,
        IsPalletPresent = station.IsPalletPresent,
        DispatchMode = station.Configuration.DispatchMode.ToString(),
        LockedMaterialCode = station.Configuration.LockedMaterialCode,
        PalletId = station.Configuration.PalletId?.ToString("D"),
        CreatedAt = station.CreatedAt.ToString("O"),
        UpdatedAt = station.UpdatedAt.ToString("O"),
    };

    public PalletStation ToDomain(PalletCycle? cycle, PalletStationPalletBinding? boundPallet = null) => PalletStation.Rehydrate(
        PalletStationId,
        Enum.Parse<PalletStationState>(State, ignoreCase: false),
        StateVersion,
        cycle,
        BlockedReason,
        BarcodeLabelEntity.Parse(CreatedAt),
        BarcodeLabelEntity.Parse(UpdatedAt),
        new PalletStationConfiguration(Enum.Parse<PalletRouteDomain>(RouteDomain), ZoneName, DisplayOrder, PlcIndex,
            IsEnabled, Enum.Parse<PalletDispatchMode>(DispatchMode), LockedMaterialCode,
            Guid.TryParse(PalletId, out var parsedPalletId) ? parsedPalletId : null),
        IsPalletPresent,
        boundPallet);
}

[SugarTable("pallet_cycles")]
internal sealed class PalletCycleEntity
{
    [SugarColumn(ColumnName = "pallet_cycle_id", IsPrimaryKey = true)] public string PalletCycleId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "pallet_station_id")] public string PalletStationId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "recipe_version_id")] public string RecipeVersionId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "finished_material_id", IsNullable = true)] public string? FinishedMaterialId { get; set; }
    [SugarColumn(ColumnName = "finished_material_code")] public string FinishedMaterialCode { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "finished_material_name", IsNullable = true)] public string? FinishedMaterialName { get; set; }
    [SugarColumn(ColumnName = "packaging_material_code")] public string PackagingMaterialCode { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "packaging_dimensions")] public string PackagingDimensions { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "recipe_snapshot_json")] public string RecipeSnapshotJson { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "status")] public string Status { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "started_by")] public string StartedBy { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "clear_reason", IsNullable = true)] public string? ClearReason { get; set; }
    [SugarColumn(ColumnName = "cleared_by", IsNullable = true)] public string? ClearedBy { get; set; }
    [SugarColumn(ColumnName = "clear_device_result", IsNullable = true)] public string? ClearDeviceResult { get; set; }
    [SugarColumn(ColumnName = "remark", IsNullable = true)] public string? Remark { get; set; }
    [SugarColumn(ColumnName = "deleted_by", IsNullable = true)] public string? DeletedBy { get; set; }
    [SugarColumn(ColumnName = "delete_reason", IsNullable = true)] public string? DeleteReason { get; set; }
    [SugarColumn(ColumnName = "deleted_at", IsNullable = true)] public string? DeletedAt { get; set; }
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "started_at")] public string StartedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "ended_at", IsNullable = true)] public string? EndedAt { get; set; }
    [SugarColumn(ColumnName = "cleared_at", IsNullable = true)] public string? ClearedAt { get; set; }
    [SugarColumn(ColumnName = "document_no", IsNullable = true)] public string? DocumentNo { get; set; }
    [SugarColumn(ColumnName = "business_date", IsNullable = true)] public string? BusinessDate { get; set; }
    [SugarColumn(ColumnName = "pallet_id", IsNullable = true)] public string? PalletId { get; set; }
    [SugarColumn(ColumnName = "pallet_code", IsNullable = true)] public string? PalletCode { get; set; }
    [SugarColumn(ColumnName = "pallet_name", IsNullable = true)] public string? PalletName { get; set; }
    [SugarColumn(ColumnName = "pallet_dimensions", IsNullable = true)] public string? PalletDimensions { get; set; }
    [SugarColumn(ColumnName = "pallet_max_load_kg", IsNullable = true)] public double? PalletMaxLoadKg { get; set; }

    private sealed record PalletDimensionsJson(decimal? LengthMm, decimal? WidthMm, decimal? HeightMm);

    public static PalletCycleEntity FromDomain(PalletCycle cycle, JsonSerializerOptions options) => new()
    {
        PalletCycleId = cycle.Id.ToString("D"),
        PalletStationId = cycle.PalletStationId,
        RecipeVersionId = cycle.Recipe.RecipeVersionId.ToString("D"),
        FinishedMaterialId = cycle.Material.Id?.ToString("D"),
        FinishedMaterialCode = cycle.Material.Code,
        FinishedMaterialName = cycle.Material.Name,
        PackagingMaterialCode = cycle.Recipe.PackagingMaterialCode,
        PackagingDimensions = JsonSerializer.Serialize(new
        {
            lengthMm = cycle.Recipe.PackagingMaterialLengthMm,
            widthMm = cycle.Recipe.PackagingMaterialWidthMm,
            heightMm = cycle.Recipe.PackagingMaterialHeightMm,
        }, options),
        RecipeSnapshotJson = JsonSerializer.Serialize(cycle.Recipe, options),
        Status = cycle.Status.ToString(),
        StartedBy = cycle.StartedBy,
        ClearReason = cycle.ClearReason,
        ClearedBy = cycle.ClearedBy,
        ClearDeviceResult = cycle.ClearDeviceResult,
        Remark = cycle.Remark,
        DeletedBy = cycle.DeletedBy,
        DeleteReason = cycle.DeleteReason,
        DeletedAt = cycle.DeletedAt?.ToString("O"),
        Version = cycle.Version,
        StartedAt = cycle.StartedAt.ToString("O"),
        UpdatedAt = cycle.UpdatedAt.ToString("O"),
        EndedAt = cycle.EndedAt?.ToString("O"),
        ClearedAt = cycle.ClearedAt?.ToString("O"),
        DocumentNo = cycle.DocumentNo,
        BusinessDate = cycle.BusinessDate,
        PalletId = cycle.Pallet?.PalletId?.ToString("D"),
        PalletCode = cycle.Pallet?.Code,
        PalletName = cycle.Pallet?.Name,
        PalletDimensions = cycle.Pallet is null
            ? null
            : JsonSerializer.Serialize(new
            {
                lengthMm = cycle.Pallet.LengthMm,
                widthMm = cycle.Pallet.WidthMm,
                heightMm = cycle.Pallet.HeightMm,
            }, options),
        PalletMaxLoadKg = cycle.Pallet?.MaxLoadKg is { } load ? (double)load : null,
    };

    public PalletCycle ToDomain(
        IReadOnlyList<PalletPlacementEntity> placements,
        JsonSerializerOptions options)
    {
        PalletCyclePalletSnapshot? palletSnapshot = null;
        if (!string.IsNullOrWhiteSpace(PalletCode) || !string.IsNullOrWhiteSpace(PalletId))
        {
            PalletDimensionsJson? dims = null;
            if (!string.IsNullOrWhiteSpace(PalletDimensions))
            {
                dims = JsonSerializer.Deserialize<PalletDimensionsJson>(PalletDimensions, options);
            }
            palletSnapshot = new PalletCyclePalletSnapshot(
                Guid.TryParse(PalletId, out var parsedId) ? parsedId : null,
                PalletCode ?? string.Empty,
                PalletName ?? string.Empty,
                dims?.LengthMm,
                dims?.WidthMm,
                dims?.HeightMm,
                PalletMaxLoadKg.HasValue ? (decimal)PalletMaxLoadKg.Value : null);
        }

        return PalletCycle.Rehydrate(
            Guid.Parse(PalletCycleId),
            PalletStationId,
            new PalletCycleMaterial(FinishedMaterialId is null ? null : Guid.Parse(FinishedMaterialId), FinishedMaterialCode, FinishedMaterialName),
            JsonSerializer.Deserialize<RecipeProductionSnapshot>(RecipeSnapshotJson, options)
                ?? throw new InvalidDataException($"PalletCycle '{PalletCycleId}' has an invalid Recipe snapshot."),
            Enum.Parse<PalletCycleStatus>(Status, ignoreCase: false),
            placements.Select(item => item.ToDomain()).ToArray(),
            StartedBy,
            ClearReason,
            ClearedBy,
            ClearDeviceResult,
            Version,
            BarcodeLabelEntity.Parse(StartedAt),
            BarcodeLabelEntity.Parse(UpdatedAt),
            BarcodeLabelEntity.ParseNullable(EndedAt),
            BarcodeLabelEntity.ParseNullable(ClearedAt),
            DocumentNo,
            BusinessDate,
            palletSnapshot,
            Remark,
            DeletedBy,
            DeleteReason,
            BarcodeLabelEntity.ParseNullable(DeletedAt));
    }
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
        BarcodeLabelEntity.Parse(CommittedAt));
}

