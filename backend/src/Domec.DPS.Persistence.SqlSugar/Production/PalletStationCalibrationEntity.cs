using System.Globalization;
using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

[SugarTable("pallet_station_calibrations")]
internal sealed class PalletStationCalibrationEntity
{
    [SugarColumn(ColumnName = "calibration_id", IsPrimaryKey = true)]
    public string CalibrationId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "target_type")]
    public string TargetType { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "target_id")]
    public string TargetId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "area")]
    public string Area { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "station_id", IsNullable = true)]
    public string? StationId { get; set; }

    [SugarColumn(ColumnName = "x")]
    public double X { get; set; }

    [SugarColumn(ColumnName = "y")]
    public double Y { get; set; }

    [SugarColumn(ColumnName = "z")]
    public double Z { get; set; }

    [SugarColumn(ColumnName = "r")]
    public double R { get; set; }

    [SugarColumn(ColumnName = "version")]
    public long Version { get; set; }

    [SugarColumn(ColumnName = "updated_by")]
    public string UpdatedBy { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "created_at")]
    public string CreatedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "remark", IsNullable = true)]
    public string? Remark { get; set; }

    [SugarColumn(ColumnName = "frame_kind")]
    public string FrameKind { get; set; } = "LegacyTeachPoint";

    [SugarColumn(ColumnName = "inward_u_deg", IsNullable = true)]
    public double? InwardUDeg { get; set; }

    [SugarColumn(ColumnName = "inward_v_deg", IsNullable = true)]
    public double? InwardVDeg { get; set; }

    [SugarColumn(ColumnName = "approach_r_deg", IsNullable = true)]
    public double? ApproachRDeg { get; set; }

    [SugarColumn(ColumnName = "entry_swap_lw")]
    public bool EntrySwapLengthWidth { get; set; }

    public static PalletStationCalibrationEntity FromDomain(PalletStationCalibration domain) => new()
    {
        CalibrationId = domain.Id.ToString("D"),
        TargetType = domain.TargetType == CalibrationTargetType.PalletStation ? "Station" : "PickBaseline",
        TargetId = domain.TargetId,
        Area = domain.Area == PalletRoute.Upper ? "A" : "B",
        StationId = domain.StationId,
        X = (double)domain.X,
        Y = (double)domain.Y,
        Z = (double)domain.Z,
        R = (double)domain.R,
        Version = domain.Version,
        UpdatedBy = domain.UpdatedBy,
        CreatedAt = domain.CreatedAt.ToString("O"),
        UpdatedAt = domain.UpdatedAt.ToString("O"),
        Remark = domain.Notes,
        FrameKind = domain.FrameKind.ToString(),
        InwardUDeg = domain.InwardUDeg is { } inwardU ? (double)inwardU : null,
        InwardVDeg = domain.InwardVDeg is { } inwardV ? (double)inwardV : null,
        ApproachRDeg = domain.ApproachRDeg is { } approachR ? (double)approachR : null,
        EntrySwapLengthWidth = domain.EntrySwapLengthWidth,
    };

    public PalletStationCalibration ToDomain() => PalletStationCalibration.Rehydrate(
        Guid.Parse(CalibrationId),
        TargetId,
        TargetType == "Station" ? CalibrationTargetType.PalletStation : CalibrationTargetType.PickBaseline,
        Area.Equals("A", StringComparison.OrdinalIgnoreCase) ? PalletRoute.Upper : PalletRoute.Lower,
        StationId,
        (decimal)X,
        (decimal)Y,
        (decimal)Z,
        (decimal)R,
        Version,
        UpdatedBy,
        DateTimeOffset.Parse(CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        DateTimeOffset.Parse(UpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        Remark,
        Enum.TryParse<PickFrameKind>(FrameKind, ignoreCase: true, out var frameKind)
            ? frameKind
            : PickFrameKind.LegacyTeachPoint,
        InwardUDeg is { } inwardU ? (decimal)inwardU : null,
        InwardVDeg is { } inwardV ? (decimal)inwardV : null,
        ApproachRDeg is { } approachR ? (decimal)approachR : null,
        EntrySwapLengthWidth);
}
