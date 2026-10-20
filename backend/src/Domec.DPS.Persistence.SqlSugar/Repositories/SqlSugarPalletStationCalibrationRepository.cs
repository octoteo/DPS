using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Persistence.SqlSugar.Production;
using Microsoft.Data.Sqlite;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Repositories;

internal sealed class SqlSugarPalletStationCalibrationRepository(ISqlSugarClient database) : IPalletStationCalibrationRepository
{
    public ValueTask<PalletStationCalibration?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<PalletStationCalibrationEntity>().InSingle(id.ToString("D"));
        return ValueTask.FromResult(entity?.ToDomain());
    }

    public ValueTask<PalletStationCalibration?> GetByStationAsync(string stationId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalized = stationId.Trim().ToUpperInvariant();
        var entity = database.Queryable<PalletStationCalibrationEntity>()
            .First(x => x.TargetType == "Station" && x.StationId == normalized);
        return ValueTask.FromResult(entity?.ToDomain());
    }

    public ValueTask<PalletStationCalibration?> GetPickBaselineAsync(PalletRoute area, CancellationToken cancellationToken = default)
    {
        var areaStr = area == PalletRoute.Upper ? "A" : "B";
        return GetPickBaselineAsync(areaStr, cancellationToken);
    }

    public ValueTask<PalletStationCalibration?> GetPickBaselineAsync(string area, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(area))
        {
            return ValueTask.FromResult<PalletStationCalibration?>(null);
        }

        var rawUpper = area.Trim().ToUpperInvariant();
        var normalizedArea = NormalizeArea(area);
        var entity = database.Queryable<PalletStationCalibrationEntity>()
            .First(x => x.TargetType == "PickBaseline" && (x.Area == normalizedArea || x.TargetId == rawUpper || x.TargetId == normalizedArea));
        return ValueTask.FromResult(entity?.ToDomain());
    }

    public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadAllAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entities = database.Queryable<PalletStationCalibrationEntity>()
            .OrderBy(x => x.Area, OrderByType.Asc)
            .OrderBy(x => x.TargetId, OrderByType.Asc)
            .ToList();
        return ValueTask.FromResult<IReadOnlyList<PalletStationCalibration>>(entities.Select(x => x.ToDomain()).ToArray());
    }

    public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(PalletRoute area, CancellationToken cancellationToken = default)
    {
        var areaStr = area == PalletRoute.Upper ? "A" : "B";
        return ReadByAreaAsync(areaStr, cancellationToken);
    }

    public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(string area, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalizedArea = NormalizeArea(area);
        var entities = database.Queryable<PalletStationCalibrationEntity>()
            .Where(x => x.Area == normalizedArea)
            .OrderBy(x => x.TargetId, OrderByType.Asc)
            .ToList();
        return ValueTask.FromResult<IReadOnlyList<PalletStationCalibration>>(entities.Select(x => x.ToDomain()).ToArray());
    }

    public ValueTask SaveAsync(PalletStationCalibration calibration, long? expectedVersion, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = PalletStationCalibrationEntity.FromDomain(calibration);
        try
        {
            if (expectedVersion is null)
            {
                database.Insertable(entity).ExecuteCommand();
            }
            else
            {
                var updated = database.Updateable(entity)
                    .Where(x => x.CalibrationId == entity.CalibrationId && x.Version == expectedVersion.Value)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "CalibrationVersionConflict",
                        $"PalletStationCalibration '{calibration.TargetId}' no longer has expected version {expectedVersion.Value}.");
                }
            }
        }
        catch (Exception ex) when (IsUniqueConstraint(ex))
        {
            throw new DomainRuleException("DuplicateCalibrationTarget", $"Calibration target '{calibration.TargetId}' already exists.");
        }

        return ValueTask.CompletedTask;
    }

    private static string NormalizeArea(string area)
    {
        if (string.IsNullOrWhiteSpace(area))
        {
            return string.Empty;
        }

        var normalized = area.Trim().ToUpperInvariant();
        return normalized switch
        {
            "A" or "PICK_A" or "PICKA" or "PICKAREAA" or "UPPER" => "A",
            "B" or "PICK_B" or "PICKB" or "PICKAREAB" or "LOWER" => "B",
            _ => normalized,
        };
    }

    private static bool IsUniqueConstraint(Exception exception) =>
        exception.ToString().Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase);
}
