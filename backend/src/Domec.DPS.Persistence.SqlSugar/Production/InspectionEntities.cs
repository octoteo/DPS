using System.Globalization;
using System.Text.Json;
using Domec.DPS.Application.Production;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

[SugarTable("barcode_labels")]
public sealed class BarcodeLabelEntity
{
    [SugarColumn(ColumnName = "barcode", IsPrimaryKey = true)] public string Barcode { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "work_order_code", IsNullable = true)] public string? WorkOrderCode { get; set; }
    [SugarColumn(ColumnName = "finished_material_code", IsNullable = true)] public string? FinishedMaterialCode { get; set; }
    [SugarColumn(ColumnName = "finished_material_name", IsNullable = true)] public string? FinishedMaterialName { get; set; }
    [SugarColumn(ColumnName = "produced_at", IsNullable = true)] public string? ProducedAt { get; set; }
    [SugarColumn(ColumnName = "gross_weight_kg", IsNullable = true)] public decimal? GrossWeightKg { get; set; }
    [SugarColumn(ColumnName = "net_weight_kg", IsNullable = true)] public decimal? NetWeightKg { get; set; }
    [SugarColumn(ColumnName = "weight_kg", IsNullable = true)] public decimal? WeightKg { get; set; }
    [SugarColumn(ColumnName = "remark", IsNullable = true)] public string? Remark { get; set; }
    [SugarColumn(ColumnName = "source")] public string Source { get; set; } = "LineScan";
    [SugarColumn(ColumnName = "material_binding_status")] public string MaterialBindingStatus { get; set; } = "Pending";
    [SugarColumn(ColumnName = "label_status")] public string LabelStatus { get; set; } = "Created";
    [SugarColumn(ColumnName = "line_stage")] public string LineStage { get; set; } = "Idle";
    [SugarColumn(ColumnName = "mes_synced_at", IsNullable = true)] public string? MesSyncedAt { get; set; }
    [SugarColumn(ColumnName = "raw_text", IsNullable = true)] public string? RawText { get; set; }
    [SugarColumn(ColumnName = "raw_metadata_json", IsNullable = true)] public string? RawMetadataJson { get; set; }
    [SugarColumn(ColumnName = "reserved_pallet_station_id", IsNullable = true)] public string? ReservedPalletStationId { get; set; }
    [SugarColumn(ColumnName = "reserved_pallet_cycle_id", IsNullable = true)] public string? ReservedPalletCycleId { get; set; }
    [SugarColumn(ColumnName = "recipe_version_id", IsNullable = true)] public string? RecipeVersionId { get; set; }
    [SugarColumn(ColumnName = "recipe_snapshot_json", IsNullable = true)] public string? RecipeSnapshotJson { get; set; }
    [SugarColumn(ColumnName = "weight_unit", IsNullable = true)] public string? WeightUnit { get; set; }
    [SugarColumn(ColumnName = "weight_quality")] public string WeightQuality { get; set; } = "Unknown";
    [SugarColumn(ColumnName = "weight_freshness")] public string WeightFreshness { get; set; } = "Unknown";
    [SugarColumn(ColumnName = "weight_stable")] public bool WeightStable { get; set; }
    [SugarColumn(ColumnName = "weight_observed_at", IsNullable = true)] public string? WeightObservedAt { get; set; }
    [SugarColumn(ColumnName = "policy_version", IsNullable = true)] public string? PolicyVersion { get; set; }
    [SugarColumn(ColumnName = "deviation_kg", IsNullable = true)] public decimal? DeviationKg { get; set; }
    [SugarColumn(ColumnName = "deviation_percent", IsNullable = true)] public decimal? DeviationPercent { get; set; }
    [SugarColumn(ColumnName = "verdict", IsNullable = true)] public string? Verdict { get; set; }
    [SugarColumn(ColumnName = "judgment_reason", IsNullable = true)] public string? JudgmentReason { get; set; }
    [SugarColumn(ColumnName = "route", IsNullable = true)] public string? Route { get; set; }
    [SugarColumn(ColumnName = "routing_policy_version", IsNullable = true)] public string? RoutingPolicyVersion { get; set; }
    [SugarColumn(ColumnName = "routed_at", IsNullable = true)] public string? RoutedAt { get; set; }
    [SugarColumn(ColumnName = "blocked_reason", IsNullable = true)] public string? BlockedReason { get; set; }
    [SugarColumn(ColumnName = "block_detail", IsNullable = true)] public string? BlockDetail { get; set; }
    [SugarColumn(ColumnName = "created_by", IsNullable = true)] public string? CreatedBy { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "identified_at", IsNullable = true)] public string? IdentifiedAt { get; set; }
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "ended_at", IsNullable = true)] public string? EndedAt { get; set; }
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }

    public static BarcodeLabelEntity FromDomain(BarcodeLabel label, JsonSerializerOptions options) => new()
    {
        Barcode = label.Id,
        WorkOrderCode = label.WorkOrderCode,
        FinishedMaterialCode = label.FinishedMaterialCode,
        FinishedMaterialName = label.FinishedMaterialName,
        ProducedAt = label.ProducedAt?.ToString("O"),
        GrossWeightKg = label.GrossWeightKg,
        NetWeightKg = label.NetWeightKg,
        WeightKg = label.WeightKg,
        Remark = label.Remark,
        Source = label.Source.ToString(),
        MaterialBindingStatus = label.MaterialBindingStatus,
        LabelStatus = label.Status.ToString(),
        LineStage = label.LineStage.ToString(),
        MesSyncedAt = label.MesSyncedAt?.ToString("O"),
        RawText = label.RawText,
        RawMetadataJson = label.Metadata.Count > 0 ? JsonSerializer.Serialize(label.Metadata, options) : null,
        ReservedPalletStationId = label.ReservedPalletStationId,
        ReservedPalletCycleId = label.ReservedPalletCycleId?.ToString("D"),
        RecipeVersionId = label.Recipe?.RecipeVersionId.ToString("D"),
        RecipeSnapshotJson = label.Recipe is not null ? JsonSerializer.Serialize(label.Recipe, options) : null,
        WeightUnit = label.WeightUnit,
        WeightQuality = label.WeightQuality.ToString(),
        WeightFreshness = label.WeightFreshness.ToString(),
        WeightStable = label.WeightStable,
        WeightObservedAt = label.WeightObservedAt?.ToString("O"),
        PolicyVersion = label.PolicyVersion,
        DeviationKg = label.DeviationKg,
        DeviationPercent = label.DeviationPercent,
        Verdict = label.Verdict?.ToString(),
        JudgmentReason = label.JudgmentReason,
        Route = label.Route?.ToString(),
        RoutingPolicyVersion = label.RoutingPolicyVersion,
        RoutedAt = label.RoutedAt?.ToString("O"),
        BlockedReason = label.BlockedReason?.ToString(),
        BlockDetail = label.BlockDetail,
        CreatedBy = label.CreatedBy,
        CreatedAt = label.CreatedAt.ToString("O"),
        IdentifiedAt = label.IdentifiedAt?.ToString("O"),
        UpdatedAt = label.UpdatedAt.ToString("O"),
        EndedAt = label.EndedAt?.ToString("O"),
        Version = label.Version,
    };

    public BarcodeLabel ToDomain(JsonSerializerOptions options) => BarcodeLabel.Rehydrate(
        Barcode,
        WorkOrderCode,
        FinishedMaterialCode,
        FinishedMaterialName,
        ParseNullable(ProducedAt),
        GrossWeightKg,
        NetWeightKg,
        WeightKg,
        Remark,
        Enum.Parse<LabelSource>(Source, ignoreCase: false),
        MaterialBindingStatus,
        Enum.Parse<LabelStatus>(LabelStatus, ignoreCase: false),
        Enum.Parse<LinePassStage>(LineStage, ignoreCase: false),
        ParseNullable(MesSyncedAt),
        RawText,
        string.IsNullOrWhiteSpace(RawMetadataJson)
            ? null
            : JsonSerializer.Deserialize<Dictionary<string, string>>(RawMetadataJson, options),
        string.IsNullOrWhiteSpace(RecipeSnapshotJson)
            ? null
            : JsonSerializer.Deserialize<RecipeProductionSnapshot>(RecipeSnapshotJson, options),
        WeightUnit,
        Enum.Parse<DeviceQuality>(WeightQuality, ignoreCase: false),
        Enum.Parse<DeviceFreshness>(WeightFreshness, ignoreCase: false),
        WeightStable,
        ParseNullable(WeightObservedAt),
        PolicyVersion,
        DeviationKg,
        DeviationPercent,
        Verdict is null ? null : Enum.Parse<WeightVerdict>(Verdict, ignoreCase: false),
        JudgmentReason,
        Route is null ? null : Enum.Parse<PalletRoute>(Route, ignoreCase: false),
        RoutingPolicyVersion,
        ParseNullable(RoutedAt),
        BlockedReason is null ? null : Enum.Parse<LabelBlockReason>(BlockedReason, ignoreCase: false),
        BlockDetail,
        CreatedBy,
        Parse(CreatedAt),
        ParseNullable(IdentifiedAt),
        Parse(UpdatedAt),
        ParseNullable(EndedAt),
        Version,
        ReservedPalletStationId,
        string.IsNullOrWhiteSpace(ReservedPalletCycleId) ? null : Guid.Parse(ReservedPalletCycleId));

    internal static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    internal static DateTimeOffset? ParseNullable(string? value) =>
        value is null ? null : Parse(value);
}

[SugarTable("inspection_events")]
internal sealed class InspectionEventEntity
{
    [SugarColumn(ColumnName = "event_id", IsPrimaryKey = true)] public string EventId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "kind")] public string Kind { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "seq")] public long Seq { get; set; }
    [SugarColumn(ColumnName = "barcode", IsNullable = true)] public string? Barcode { get; set; }
    [SugarColumn(ColumnName = "code")] public string Code { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "detail")] public string Detail { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "result_seq", IsNullable = true)] public long? ResultSeq { get; set; }
    [SugarColumn(ColumnName = "occurred_at")] public string OccurredAt { get; set; } = string.Empty;

    public static InspectionEventEntity FromDomain(InspectionEvent @event, long? resultSeq) => new()
    {
        EventId = @event.Id.ToString("D"),
        Kind = @event.Kind,
        Seq = @event.Seq,
        Barcode = @event.Barcode,
        Code = @event.Code,
        Detail = @event.Detail,
        ResultSeq = resultSeq,
        OccurredAt = @event.OccurredAt.ToString("O"),
    };
}

[SugarTable("inspection_seq_cursors")]
internal sealed class InspectionSeqCursorEntity
{
    [SugarColumn(ColumnName = "cursor_key", IsPrimaryKey = true)] public string CursorKey { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "last_seq")] public long LastSeq { get; set; }
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
}
