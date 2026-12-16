using System.Text.Json.Serialization;

namespace Domec.DPS.Contracts.Calibration;

[JsonConverter(typeof(JsonStringEnumConverter<CalibrationTargetType>))]
public enum CalibrationTargetType
{
    Station,
    PickPoint,
}

/// <summary>抓取位坐标基准语义（契约投影；领域枚举不得泄漏到 Contracts）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PickFrameKind>))]
public enum PickFrameKind
{
    LegacyTeachPoint,
    LocatingFaces,
}

public sealed record PalletStationCalibrationResponse(
    string StationId,
    string Area,
    int StationIndex,
    decimal OriginX,
    decimal OriginY,
    decimal OriginZ,
    decimal OriginR,
    long Version,
    DateTimeOffset UpdatedAt,
    string? UpdatedBy,
    string? Notes);

public sealed record PickPointCalibrationResponse(
    string Area,
    decimal PickX,
    decimal PickY,
    decimal PickZ,
    decimal PickR,
    long Version,
    DateTimeOffset UpdatedAt,
    string? UpdatedBy,
    string? Notes,
    // 定位面语义：页面据此回显已确认状态，并允许录入箱内方向与入口姿态。
    PickFrameKind FrameKind = PickFrameKind.LegacyTeachPoint,
    decimal? InwardUDeg = null,
    decimal? InwardVDeg = null,
    decimal? ApproachRDeg = null,
    bool? EntrySwapLengthWidth = null);

public sealed record CalibrationSnapshotResponse(
    IReadOnlyList<PalletStationCalibrationResponse> Stations,
    IReadOnlyList<PickPointCalibrationResponse> PickPoints,
    DateTimeOffset Timestamp);

public sealed record CalibrationSavePayload(
    CalibrationTargetType TargetType,
    string TargetId,
    decimal X,
    decimal Y,
    decimal Z,
    decimal R,
    string? Notes = null,
    // 定位面确认字段：frameKind=LocatingFaces 时必须同时给出两个箱内方向与入口姿态。
    PickFrameKind? FrameKind = null,
    decimal? InwardUDeg = null,
    decimal? InwardVDeg = null,
    decimal? ApproachRDeg = null,
    bool? EntrySwapLengthWidth = null);
