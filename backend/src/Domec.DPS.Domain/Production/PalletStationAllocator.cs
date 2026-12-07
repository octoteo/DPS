namespace Domec.DPS.Domain.Production;

public sealed class PalletStationAllocator : IPalletStationAllocator
{
    public PalletStation? EvaluateAndReserve(
        PalletRoute route,
        BarcodeLabel label,
        IReadOnlyList<PalletStation> stations,
        IReadOnlyList<BarcodeLabel> inFlight,
        Func<PalletStation, bool> canEnter) =>
        SelectTarget(route, label, stations, inFlight, canEnter);

    public PalletStation? SelectTarget(
        PalletRoute route,
        BarcodeLabel label,
        IReadOnlyList<PalletStation> stations,
        IReadOnlyList<BarcodeLabel> inFlight,
        Func<PalletStation, bool> canEnter)
    {
        if (route is not (PalletRoute.Upper or PalletRoute.Lower) ||
            label.Recipe is not { } recipe || string.IsNullOrWhiteSpace(label.FinishedMaterialCode))
        {
            return null;
        }

        var routeDomain = route == PalletRoute.Upper ? PalletRouteDomain.Upper : PalletRouteDomain.Lower;
        var materialCode = label.FinishedMaterialCode;
        var reservations = inFlight.Where(other =>
                other.Id != label.Id && other.Route == route &&
                other.LineStage is LinePassStage.RouteCommitted or LinePassStage.Routed or LinePassStage.Picking
                    or LinePassStage.HeldByRobot or LinePassStage.Placing)
            .ToArray();
        var byStation = reservations.Where(other => other.ReservedPalletStationId is not null)
            .ToLookup(other => other.ReservedPalletStationId, StringComparer.Ordinal);
        // 旧库已分流的箱子没有预占记录，仍为其保留同成品的在途容量。
        var unassigned = reservations.Count(other =>
            other.ReservedPalletStationId is null && Matches(other, materialCode, recipe));

        foreach (var station in stations
                     .Where(station => station.Configuration.RouteDomain == routeDomain &&
                         station.Configuration.PlcIndex.HasValue &&
                         station.Configuration.IsEnabled && station.IsPalletPresent &&
                         (station.State == PalletStationState.Active || station.Configuration.PalletId.HasValue) &&
                         station.AcceptsMaterial(materialCode))
                     .OrderByDescending(station => station.Id == label.ReservedPalletStationId)
                     .ThenByDescending(station => station.State == PalletStationState.Active)
                     .ThenBy(station => station.Configuration.DisplayOrder)
                     .ThenBy(station => station.Id, StringComparer.Ordinal))
        {
            if (!canEnter(station))
            {
                continue;
            }

            var reserved = byStation[station.Id];
            var capacity = station.State switch
            {
                PalletStationState.Active when station.CurrentCycle is { } cycle &&
                    SameCode(cycle.Material.Code, materialCode) && cycle.Recipe.ContentHash == recipe.ContentHash
                        => cycle.Recipe.TotalBoxes - cycle.TotalPlacedCount,
                PalletStationState.Empty when reserved.All(other => Matches(other, materialCode, recipe))
                        => recipe.TotalBoxes,
                _ => 0,
            };
            var free = capacity - reserved.Count();
            if (free > unassigned || (free > 0 && label.LineStage == LinePassStage.HeldByRobot))
            {
                return station;
            }
            unassigned = Math.Max(0, unassigned - Math.Max(0, free));
        }
        return null;
    }

    private static bool Matches(BarcodeLabel label, string code, RecipeProductionSnapshot recipe) =>
        SameCode(label.FinishedMaterialCode, code) && label.Recipe?.ContentHash == recipe.ContentHash;

    private static bool SameCode(string? left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
