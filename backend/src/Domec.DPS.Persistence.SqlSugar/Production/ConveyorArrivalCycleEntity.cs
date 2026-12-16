using System.Globalization;
using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

/// <summary>
/// 抓取位到位周期表实体：DataReady 与 PickRequest 按同工位、同到位周期汇合。
/// </summary>
[SugarTable("conveyor_arrival_cycles")]
internal sealed class ConveyorArrivalCycleEntity
{
    [SugarColumn(ColumnName = "arrival_cycle_id", IsPrimaryKey = true)] public string ArrivalCycleId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "device_id")] public string DeviceId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "station_point")] public string StationPoint { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "station_id")] public string StationId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "area")] public string Area { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "cycle_id")] public string CycleId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "barcode", IsNullable = true)] public string? Barcode { get; set; }
    [SugarColumn(ColumnName = "gross_weight_kg", IsNullable = true)] public double? GrossWeightKg { get; set; }
    [SugarColumn(ColumnName = "net_weight_kg", IsNullable = true)] public double? NetWeightKg { get; set; }
    [SugarColumn(ColumnName = "box_length_mm", IsNullable = true)] public double? BoxLengthMm { get; set; }
    [SugarColumn(ColumnName = "box_width_mm", IsNullable = true)] public double? BoxWidthMm { get; set; }
    [SugarColumn(ColumnName = "box_height_mm", IsNullable = true)] public double? BoxHeightMm { get; set; }
    [SugarColumn(ColumnName = "quality_flag", IsNullable = true)] public int? QualityFlag { get; set; }
    [SugarColumn(ColumnName = "data_ready_at")] public string DataReadyAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "data_acked_at", IsNullable = true)] public string? DataAckedAt { get; set; }
    [SugarColumn(ColumnName = "pick_requested_at", IsNullable = true)] public string? PickRequestedAt { get; set; }
    [SugarColumn(ColumnName = "pick_acknowledged_at", IsNullable = true)] public string? PickAcknowledgedAt { get; set; }
    [SugarColumn(ColumnName = "pick_done_at", IsNullable = true)] public string? PickDoneAt { get; set; }
    [SugarColumn(ColumnName = "status")] public string Status { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "blocked_reason", IsNullable = true)] public string? BlockedReason { get; set; }
    [SugarColumn(ColumnName = "block_detail", IsNullable = true)] public string? BlockDetail { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }

    public static ConveyorArrivalCycleEntity FromDomain(ConveyorArrivalCycle cycle) => new()
    {
        ArrivalCycleId = cycle.Id.ToString("D"),
        DeviceId = cycle.DeviceId,
        StationPoint = cycle.StationPoint,
        StationId = cycle.StationId,
        Area = cycle.Area == PalletRoute.Upper ? "Upper" : "Lower",
        CycleId = cycle.CycleId.ToString("D"),
        Barcode = cycle.Barcode,
        GrossWeightKg = cycle.GrossWeightKg is { } gross ? (double)gross : null,
        NetWeightKg = cycle.NetWeightKg is { } net ? (double)net : null,
        BoxLengthMm = cycle.BoxLengthMm is { } length ? (double)length : null,
        BoxWidthMm = cycle.BoxWidthMm is { } width ? (double)width : null,
        BoxHeightMm = cycle.BoxHeightMm is { } height ? (double)height : null,
        QualityFlag = cycle.QualityFlag,
        DataReadyAt = cycle.DataReadyAt.ToString("O"),
        DataAckedAt = cycle.DataAckedAt?.ToString("O"),
        PickRequestedAt = cycle.PickRequestedAt?.ToString("O"),
        PickAcknowledgedAt = cycle.PickAcknowledgedAt?.ToString("O"),
        PickDoneAt = cycle.PickDoneAt?.ToString("O"),
        Status = cycle.Status.ToString(),
        BlockedReason = cycle.BlockedReason,
        BlockDetail = cycle.BlockDetail,
        CreatedAt = cycle.CreatedAt.ToString("O"),
        UpdatedAt = cycle.UpdatedAt.ToString("O"),
        Version = cycle.Version,
    };

    public ConveyorArrivalCycle ToDomain() => ConveyorArrivalCycle.Rehydrate(
        Guid.Parse(ArrivalCycleId),
        DeviceId,
        StationPoint,
        StationId,
        Area.Equals("Upper", StringComparison.OrdinalIgnoreCase) ? PalletRoute.Upper : PalletRoute.Lower,
        Guid.Parse(CycleId),
        Barcode,
        GrossWeightKg is { } gross ? (decimal)gross : null,
        NetWeightKg is { } net ? (decimal)net : null,
        BoxLengthMm is { } length ? (decimal)length : null,
        BoxWidthMm is { } width ? (decimal)width : null,
        BoxHeightMm is { } height ? (decimal)height : null,
        QualityFlag is { } quality ? (short)quality : null,
        Enum.TryParse<ArrivalCycleStatus>(Status, ignoreCase: true, out var status)
            ? status
            : ArrivalCycleStatus.AwaitingPick,
        BlockedReason,
        BlockDetail,
        Version,
        ParseRequired(DataReadyAt),
        Parse(DataAckedAt),
        Parse(PickRequestedAt),
        Parse(PickAcknowledgedAt),
        Parse(PickDoneAt),
        ParseRequired(CreatedAt),
        ParseRequired(UpdatedAt));

    private static DateTimeOffset ParseRequired(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static DateTimeOffset? Parse(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
