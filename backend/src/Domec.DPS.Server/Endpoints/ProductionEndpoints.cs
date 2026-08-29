using Domec.DPS.Application.Production;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Production;
using DomainProduction = Domec.DPS.Domain.Production;

namespace Domec.DPS.Server.Endpoints;

internal static class ProductionEndpoints
{
    public static IEndpointRouteBuilder MapProductionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var batches = endpoints.MapGroup("/api/v1/batches")
            .WithTags("Batches")
            .RequireAuthorization(Permissions.BatchRead);
        batches.MapGet("", ReadBatchesAsync)
            .Produces<BatchPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        batches.MapGet("/{batchId:guid}", ReadBatchAsync)
            .Produces<BatchResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        var pallets = endpoints.MapGroup("/api/v1/pallet-stations")
            .WithTags("Pallets")
            .RequireAuthorization(Permissions.PalletRead);
        pallets.MapGet("", ReadPalletStationsAsync)
            .Produces<PalletStationPageResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        pallets.MapGet("/{palletStationId}", ReadPalletStationAsync)
            .Produces<PalletStationResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> ReadBatchesAsync(
        int? page,
        int? pageSize,
        string? status,
        string? search,
        IProductionRepository repository,
        CancellationToken cancellationToken)
    {
        var resolvedPage = page ?? 1;
        var resolvedPageSize = pageSize ?? 50;
        if (resolvedPage < 1 || resolvedPageSize is < 1 or > 200)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["pagination"] = ["page must be >= 1 and pageSize must be within 1..200."],
            });
        }
        DomainProduction.BatchStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<DomainProduction.BatchStatus>(status, ignoreCase: false, out var parsed))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["status"] = [$"Unknown Batch status '{status}'."],
                });
            }
            parsedStatus = parsed;
        }
        var result = await repository.ReadBatchesAsync(
            new BatchQuery(resolvedPage, resolvedPageSize, parsedStatus, search),
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(new BatchPageResponse(
            result.Items.Select(ProductionContractMapper.BatchSummary).ToArray(),
            result.Page,
            result.PageSize,
            result.Total));
    }

    private static async Task<IResult> ReadBatchAsync(
        Guid batchId,
        IProductionRepository repository,
        CancellationToken cancellationToken)
    {
        var batch = await repository.FindBatchAsync(batchId, cancellationToken).ConfigureAwait(false);
        return batch is null ? Results.NotFound() : Results.Ok(ProductionContractMapper.Batch(batch));
    }

    private static async Task<IResult> ReadPalletStationsAsync(
        IProductionRepository repository,
        CancellationToken cancellationToken)
    {
        var stations = await repository.ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(new PalletStationPageResponse(
            stations.Select(ProductionContractMapper.PalletStation).ToArray()));
    }

    private static async Task<IResult> ReadPalletStationAsync(
        string palletStationId,
        IProductionRepository repository,
        CancellationToken cancellationToken)
    {
        var station = await repository.FindPalletStationAsync(palletStationId, cancellationToken).ConfigureAwait(false);
        return station is null ? Results.NotFound() : Results.Ok(ProductionContractMapper.PalletStation(station));
    }
}

internal static class ProductionContractMapper
{
    public static BatchSummaryResponse BatchSummary(DomainProduction.Batch batch) => new(
        batch.Id,
        batch.Code,
        Recipe(batch.Recipe),
        batch.PlannedQuantity,
        batch.ActualQuantity,
        batch.Source,
        Parse<BatchStatus>(batch.Status),
        batch.Version,
        batch.CreatedAt,
        batch.UpdatedAt,
        batch.StartedAt,
        batch.CompletedAt);

    public static BatchResponse Batch(DomainProduction.Batch batch) => new(
        batch.Id,
        batch.Code,
        Recipe(batch.Recipe),
        batch.PlannedQuantity,
        batch.ActualQuantity,
        batch.Source,
        Parse<BatchStatus>(batch.Status),
        batch.CreatedBy,
        batch.StartedBy,
        batch.CompletedBy,
        batch.CompletionReason,
        batch.Version,
        batch.CreatedAt,
        batch.UpdatedAt,
        batch.StartedAt,
        batch.CompletedAt);

    public static PalletStationResponse PalletStation(DomainProduction.PalletStation station) => new(
        station.Id,
        Parse<PalletStationState>(station.State),
        station.StateVersion,
        station.CurrentCycle is null ? null : PalletCycle(station.CurrentCycle),
        station.BlockedReason,
        station.CreatedAt,
        station.UpdatedAt);

    private static PalletCycleResponse PalletCycle(DomainProduction.PalletCycle cycle) => new(
        cycle.Id,
        cycle.PalletStationId,
        cycle.BatchId,
        cycle.Recipe.RecipeVersionId,
        Recipe(cycle.Recipe),
        Parse<PalletCycleStatus>(cycle.Status),
        cycle.TotalPlacedCount,
        cycle.CurrentLayer,
        cycle.CurrentLayerCount,
        cycle.Placements.Select(item => new PalletPlacementResponse(
            item.GlobalSequence,
            item.LayerNumber,
            item.PlacementId,
            item.CommittedAt)).ToArray(),
        cycle.StartedBy,
        cycle.ClearReason,
        cycle.ClearedBy,
        cycle.ClearDeviceResult,
        cycle.Version,
        cycle.StartedAt,
        cycle.UpdatedAt,
        cycle.EndedAt,
        cycle.ClearedAt);

    private static RecipeProductionSnapshotResponse Recipe(DomainProduction.RecipeProductionSnapshot recipe) => new(
        recipe.RecipeVersionId,
        recipe.RecipeId,
        recipe.RecipeRevision,
        recipe.RecipeVersion,
        recipe.RecipeCode,
        recipe.RecipeName,
        recipe.FinishedMaterialId,
        recipe.FinishedMaterialVersion,
        recipe.FinishedMaterialCode,
        recipe.PackagingMaterialId,
        recipe.PackagingMaterialVersion,
        recipe.PackagingMaterialCode,
        recipe.LayerCount,
        recipe.TotalBoxes,
        recipe.ContentHash,
        recipe.RuleSetVersion,
        recipe.Positions.Select(item => new PalletPositionSnapshotResponse(
            item.GlobalSequence,
            item.LayerNumber,
            item.PlacementId,
            item.LayerSequence,
            item.XMm,
            item.YMm,
            item.ZMm,
            Parse<Domec.DPS.Contracts.Recipes.BoxRotation>(item.Rotation),
            item.LabelFace)).ToArray());

    private static T Parse<T>(Enum value) where T : struct, Enum =>
        Enum.Parse<T>(value.ToString(), ignoreCase: false);
}
