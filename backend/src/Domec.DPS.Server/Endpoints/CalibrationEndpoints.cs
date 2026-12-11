using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Calibration;
using Domec.DPS.Domain.Production;
using DomainCalibrationTargetType = Domec.DPS.Domain.Production.CalibrationTargetType;

namespace Domec.DPS.Server.Endpoints;

internal static class CalibrationEndpoints
{
    public static IEndpointRouteBuilder MapCalibrationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/calibration")
            .WithTags("Calibration")
            .RequireAuthorization(Permissions.CalibrationRead);

        group.MapGet("", GetSnapshotAsync)
            .Produces<CalibrationSnapshotResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapGet("/stations/{stationId}", GetStationAsync)
            .Produces<PalletStationCalibrationResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapGet("/pick-points/{area}", GetPickPointAsync)
            .Produces<PickPointCalibrationResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        return endpoints;
    }

    private static async Task<IResult> GetSnapshotAsync(
        IPalletStationCalibrationRepository repository,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var all = await repository.ReadAllAsync(cancellationToken).ConfigureAwait(false);
        var stations = all
            .Where(x => x.TargetType == DomainCalibrationTargetType.PalletStation)
            .OrderBy(x => x.TargetId, StringComparer.Ordinal)
            .Select(MapStation)
            .ToArray();

        var pickPoints = all
            .Where(x => x.TargetType == DomainCalibrationTargetType.PickBaseline)
            .OrderBy(x => x.TargetId, StringComparer.Ordinal)
            .Select(MapPickPoint)
            .ToArray();

        return Results.Ok(new CalibrationSnapshotResponse(
            stations,
            pickPoints,
            timeProvider.GetUtcNow()));
    }

    private static async Task<IResult> GetStationAsync(
        string stationId,
        IPalletStationCalibrationRepository repository,
        CancellationToken cancellationToken)
    {
        var station = await repository.GetByStationAsync(stationId, cancellationToken).ConfigureAwait(false);
        return station is null ? Results.NotFound() : Results.Ok(MapStation(station));
    }

    private static async Task<IResult> GetPickPointAsync(
        string area,
        IPalletStationCalibrationRepository repository,
        CancellationToken cancellationToken)
    {
        var pick = await repository.GetPickBaselineAsync(area, cancellationToken).ConfigureAwait(false);
        return pick is null ? Results.NotFound() : Results.Ok(MapPickPoint(pick));
    }

    private static PalletStationCalibrationResponse MapStation(PalletStationCalibration item)
    {
        var stationId = item.StationId ?? item.TargetId;
        var stationIndex = int.TryParse(stationId.AsSpan(1), out var idx) ? idx : 0;
        return new(
            StationId: stationId,
            Area: item.Area == PalletRoute.Upper ? "A" : "B",
            StationIndex: stationIndex,
            OriginX: item.X,
            OriginY: item.Y,
            OriginZ: item.Z,
            OriginR: item.R,
            Version: item.Version,
            UpdatedAt: item.UpdatedAt,
            UpdatedBy: item.UpdatedBy,
            Notes: item.Notes);
    }

    private static PickPointCalibrationResponse MapPickPoint(PalletStationCalibration item) =>
        new(
            Area: item.Area == PalletRoute.Upper ? "A" : "B",
            PickX: item.X,
            PickY: item.Y,
            PickZ: item.Z,
            PickR: item.R,
            Version: item.Version,
            UpdatedAt: item.UpdatedAt,
            UpdatedBy: item.UpdatedBy,
            Notes: item.Notes,
            FrameKind: Enum.Parse<Domec.DPS.Contracts.Calibration.PickFrameKind>(item.FrameKind.ToString(), ignoreCase: false),
            InwardUDeg: item.InwardUDeg,
            InwardVDeg: item.InwardVDeg,
            ApproachRDeg: item.ApproachRDeg,
            EntrySwapLengthWidth: item.EntrySwapLengthWidth);
}
