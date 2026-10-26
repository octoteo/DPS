using System.Globalization;
using System.Text.Json;
using Domec.DPS.Application.Production;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

[SugarTable("box_flows")]
public sealed class BoxFlowEntity
{
    [SugarColumn(ColumnName = "barcode", IsPrimaryKey = true)] public string Barcode { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "batch_id", IsNullable = true)] public string? BatchId { get; set; }
    [SugarColumn(ColumnName = "recipe_version_id")] public string RecipeVersionId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "recipe_snapshot_json")] public string RecipeSnapshotJson { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "stage")] public string Stage { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "qr_req_seq")] public long QrReqSeq { get; set; }
    [SugarColumn(ColumnName = "qr_result_seq", IsNullable = true)] public long? QrResultSeq { get; set; }
    [SugarColumn(ColumnName = "scale_req_seq", IsNullable = true)] public long? ScaleReqSeq { get; set; }
    [SugarColumn(ColumnName = "weight_result_seq", IsNullable = true)] public long? WeightResultSeq { get; set; }
    [SugarColumn(ColumnName = "routing_req_seq", IsNullable = true)] public long? RoutingReqSeq { get; set; }
    [SugarColumn(ColumnName = "route", IsNullable = true)] public string? Route { get; set; }
    [SugarColumn(ColumnName = "routing_policy_version", IsNullable = true)] public string? RoutingPolicyVersion { get; set; }
    [SugarColumn(ColumnName = "route_result_seq", IsNullable = true)] public long? RouteResultSeq { get; set; }
    [SugarColumn(ColumnName = "routed_at", IsNullable = true)] public string? RoutedAt { get; set; }
    [SugarColumn(ColumnName = "weight_kg", IsNullable = true)] public decimal? WeightKg { get; set; }
    [SugarColumn(ColumnName = "weight_unit", IsNullable = true)] public string? WeightUnit { get; set; }
    [SugarColumn(ColumnName = "weight_quality")] public string WeightQuality { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "weight_freshness")] public string WeightFreshness { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "weight_stable")] public bool WeightStable { get; set; }
    [SugarColumn(ColumnName = "weight_observed_at", IsNullable = true)] public string? WeightObservedAt { get; set; }
    [SugarColumn(ColumnName = "policy_version", IsNullable = true)] public string? PolicyVersion { get; set; }
    [SugarColumn(ColumnName = "deviation_kg", IsNullable = true)] public decimal? DeviationKg { get; set; }
    [SugarColumn(ColumnName = "deviation_percent", IsNullable = true)] public decimal? DeviationPercent { get; set; }
    [SugarColumn(ColumnName = "verdict", IsNullable = true)] public string? Verdict { get; set; }
    [SugarColumn(ColumnName = "judgment_reason", IsNullable = true)] public string? JudgmentReason { get; set; }
    [SugarColumn(ColumnName = "blocked_reason", IsNullable = true)] public string? BlockedReason { get; set; }
    [SugarColumn(ColumnName = "block_detail", IsNullable = true)] public string? BlockDetail { get; set; }
    [SugarColumn(ColumnName = "identified_at")] public string IdentifiedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "ended_at", IsNullable = true)] public string? EndedAt { get; set; }
    [SugarColumn(ColumnName = "gross_weight_kg", IsNullable = true)] public decimal? GrossWeightKg { get; set; }
    [SugarColumn(ColumnName = "net_weight_kg", IsNullable = true)] public decimal? NetWeightKg { get; set; }
    [SugarColumn(ColumnName = "material_binding_status")] public string MaterialBindingStatus { get; set; } = "Bound";
    [SugarColumn(ColumnName = "raw_text", IsNullable = true)] public string? RawText { get; set; }
    [SugarColumn(ColumnName = "lot_number", IsNullable = true)] public string? LotNumber { get; set; }
    [SugarColumn(ColumnName = "line_code", IsNullable = true)] public string? LineCode { get; set; }
    [SugarColumn(ColumnName = "produced_at", IsNullable = true)] public string? ProducedAt { get; set; }
    [SugarColumn(ColumnName = "raw_metadata_json", IsNullable = true)] public string? RawMetadataJson { get; set; }

    public static BoxFlowEntity FromDomain(BoxFlow flow, JsonSerializerOptions options) => new()
    {
        Barcode = flow.Id,
        BatchId = flow.BatchId?.ToString("D"),
        RecipeVersionId = flow.Recipe?.RecipeVersionId.ToString("D") ?? string.Empty,
        RecipeSnapshotJson = flow.Recipe is not null ? JsonSerializer.Serialize(flow.Recipe, options) : string.Empty,
        Stage = flow.Stage.ToString(),
        Version = flow.Version,
        QrReqSeq = flow.QrReqSeq,
        QrResultSeq = flow.QrResultSeq,
        ScaleReqSeq = flow.ScaleReqSeq,
        WeightResultSeq = flow.WeightResultSeq,
        RoutingReqSeq = flow.RoutingReqSeq,
        Route = flow.Route?.ToString(),
        RoutingPolicyVersion = flow.RoutingPolicyVersion,
        RouteResultSeq = flow.RouteResultSeq,
        RoutedAt = flow.RoutedAt?.ToString("O"),
        WeightKg = flow.WeightKg,
        WeightUnit = flow.WeightUnit,
        WeightQuality = flow.WeightQuality.ToString(),
        WeightFreshness = flow.WeightFreshness.ToString(),
        WeightStable = flow.WeightStable,
        WeightObservedAt = flow.WeightObservedAt?.ToString("O"),
        PolicyVersion = flow.PolicyVersion,
        DeviationKg = flow.DeviationKg,
        DeviationPercent = flow.DeviationPercent,
        Verdict = flow.Verdict?.ToString(),
        JudgmentReason = flow.JudgmentReason,
        BlockedReason = flow.BlockedReason?.ToString(),
        BlockDetail = flow.BlockDetail,
        IdentifiedAt = flow.IdentifiedAt.ToString("O"),
        UpdatedAt = flow.UpdatedAt.ToString("O"),
        EndedAt = flow.EndedAt?.ToString("O"),
        GrossWeightKg = flow.GrossWeightKg,
        NetWeightKg = flow.NetWeightKg,
        MaterialBindingStatus = flow.MaterialBindingStatus,
        RawText = flow.RawText,
        LotNumber = flow.LotNumber,
        LineCode = flow.LineCode,
        ProducedAt = flow.ProducedAt?.ToString("O"),
        RawMetadataJson = flow.Metadata.Count > 0 ? JsonSerializer.Serialize(flow.Metadata, options) : null,
    };

    public BoxFlow ToDomain(JsonSerializerOptions options) => BoxFlow.Rehydrate(
        Barcode,
        BatchId is null ? null : Guid.Parse(BatchId),
        string.IsNullOrWhiteSpace(RecipeSnapshotJson)
            ? null
            : JsonSerializer.Deserialize<RecipeProductionSnapshot>(RecipeSnapshotJson, options),
        Enum.Parse<BoxFlowStage>(Stage, ignoreCase: false),
        Version,
        QrReqSeq,
        QrResultSeq,
        ScaleReqSeq,
        WeightResultSeq,
        RoutingReqSeq,
        Route is null ? null : Enum.Parse<PalletRoute>(Route, ignoreCase: false),
        RoutingPolicyVersion,
        RouteResultSeq,
        ParseNullable(RoutedAt),
        WeightKg,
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
        BlockedReason is null ? null : Enum.Parse<BoxFlowBlockReason>(BlockedReason, ignoreCase: false),
        BlockDetail,
        Parse(IdentifiedAt),
        Parse(UpdatedAt),
        ParseNullable(EndedAt),
        GrossWeightKg,
        NetWeightKg,
        MaterialBindingStatus,
        RawText,
        LotNumber,
        LineCode,
        ParseNullable(ProducedAt),
        string.IsNullOrWhiteSpace(RawMetadataJson)
            ? null
            : JsonSerializer.Deserialize<Dictionary<string, string>>(RawMetadataJson, options));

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
