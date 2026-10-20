using System.Text.Json.Serialization;

namespace Domec.DPS.Contracts.Calibration;

[JsonConverter(typeof(JsonStringEnumConverter<CalibrationTargetType>))]
public enum CalibrationTargetType
{
    Station,
    PickPoint,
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
    string? Notes);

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
    string? Notes = null);
