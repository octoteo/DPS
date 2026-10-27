using Domec.DPS.Application.Production;
using Domec.DPS.Communication.Abstractions.Mes;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.Options;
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

        var boxFlows = endpoints.MapGroup("/api/v1/box-flows")
            .WithTags("Inspections")
            .RequireAuthorization(Permissions.InspectionRead);
        boxFlows.MapGet("", ReadBoxFlowsAsync)
            .Produces<BoxFlowPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        boxFlows.MapGet("/in-flight", ReadInFlightLabelsAsync)
            .Produces<InFlightLabelsResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        boxFlows.MapGet("/{barcode}", ReadBoxFlowAsync)
            .Produces<BoxFlowResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        var labels = endpoints.MapGroup("/api/v1/labels")
            .WithTags("Labels")
            .RequireAuthorization(Permissions.InspectionRead);
        labels.MapGet("/in-flight", ReadInFlightLabelsAsync)
            .Produces<InFlightLabelsResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        labels.MapGet("", ReadBoxFlowsAsync)
            .Produces<BoxFlowPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        labels.MapGet("/{barcode}", ReadBoxFlowAsync)
            .Produces<BoxFlowResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        var recoveryCases = endpoints.MapGroup("/api/v1/recovery-cases")
            .WithTags("Recovery")
            .RequireAuthorization(Permissions.RecoveryResolve);
        recoveryCases.MapGet("", ReadRecoveryCasesAsync)
            .Produces<RecoveryCasePageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        var controlLease = endpoints.MapGroup("/api/v1/control-lease")
            .WithTags("ControlAuthority")
            .RequireAuthorization(Permissions.ProductionControl);
        controlLease.MapGet("", ReadControlLeaseAsync)
            .Produces<ControlLeaseStateResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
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

    private static async Task<IResult> ReadBoxFlowsAsync(
        int? page,
        int? pageSize,
        string? stage,
        string? search,
        IInspectionRepository repository,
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
        DomainProduction.BoxFlowStage? parsedStage = null;
        if (!string.IsNullOrWhiteSpace(stage))
        {
            if (!Enum.TryParse<DomainProduction.BoxFlowStage>(stage, ignoreCase: false, out var parsed))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["stage"] = [$"Unknown BoxFlow stage '{stage}'."],
                });
            }
            parsedStage = parsed;
        }
        var result = await repository.ReadBoxFlowsAsync(
            new BoxFlowQuery(resolvedPage, resolvedPageSize, parsedStage, search),
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(new BoxFlowPageResponse(
            result.Items.Select(ProductionContractMapper.BoxFlow).ToArray(),
            result.Page,
            result.PageSize,
            result.Total));
    }

    private static async Task<IResult> ReadRecoveryCasesAsync(
        int? page,
        int? pageSize,
        string? status,
        string? search,
        IRecoveryRepository repository,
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
        var result = await repository.ReadCasesAsync(
            new RecoveryCaseQuery(resolvedPage, resolvedPageSize, status, search),
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(new RecoveryCasePageResponse(
            result.Items.Select(ProductionContractMapper.RecoveryCase).ToArray(),
            result.Page,
            result.PageSize,
            result.Total));
    }

    private static async Task<IResult> ReadControlLeaseAsync(
        IControlLeaseRepository repository,
        IOptions<ControlLeaseOptions> controlLeaseOptions,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var heartbeatTimeout = TimeSpan.FromSeconds(controlLeaseOptions.Value.HeartbeatTimeoutSeconds);
        var lease = await repository.FindCurrentLeaseAsync(cancellationToken).ConfigureAwait(false);
        var policy = await repository.FindRemoteControlPolicyAsync(cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();

        // Dead-man 判定权在 Server：读投影时对 Held 租约做惰性过期判定；
        // 落库仍由命令路径完成，GET 保持无副作用。
        ControlLeaseSnapshot? snapshot = null;
        if (lease is not null)
        {
            var projectedExpired = lease.Status == DomainProduction.ControlLeaseStatus.Held &&
                lease.IsExpired(heartbeatTimeout, now);
            snapshot = new ControlLeaseSnapshot(
                lease.Id,
                lease.Target,
                lease.OwnerUserId,
                projectedExpired
                    ? ControlLeaseStatus.Expired
                    : Enum.Parse<ControlLeaseStatus>(lease.Status.ToString(), ignoreCase: false),
                lease.LastHeartbeatAt,
                lease.EndedAt,
                lease.Version);
        }

        return Results.Ok(new ControlLeaseStateResponse(
            snapshot,
            policy?.Enabled ?? false,
            controlLeaseOptions.Value.HeartbeatTimeoutSeconds,
            now));
    }

    private static async Task<IResult> ReadBoxFlowAsync(
        string barcode,
        IInspectionRepository repository,
        CancellationToken cancellationToken)
    {
        var flow = await repository.FindBoxFlowAsync(barcode, cancellationToken).ConfigureAwait(false);
        return flow is null ? Results.NotFound() : Results.Ok(ProductionContractMapper.BoxFlow(flow));
    }

    private static async Task<IResult> ReadInFlightLabelsAsync(
        string? keyword,
        string? status,
        string? stage,
        IInspectionRepository repository,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken)
    {
        var flows = await repository.ReadInFlightBoxFlowsAsync(cancellationToken).ConfigureAwait(false);
        var mesClient = serviceProvider.GetService<IMesIntegrationClient>();
        var mesConnected = mesClient is not null && await mesClient.PingAsync(cancellationToken).ConfigureAwait(false);

        var query = flows.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var trimmed = keyword.Trim();
            query = query.Where(f => f.Id.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                                     (f.Recipe?.RecipeName?.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ?? false) ||
                                     (f.Recipe?.RecipeCode?.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(f => string.Equals(f.MaterialBindingStatus, status.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(stage) && Enum.TryParse<DomainProduction.BoxFlowStage>(stage.Trim(), true, out var parsedStage))
        {
            query = query.Where(f => f.Stage == parsedStage);
        }

        var items = query.Select(flow => new InFlightLabelSummary(
            flow.Id,
            flow.Recipe?.FinishedMaterialCode ?? flow.Recipe?.RecipeCode,
            flow.Recipe?.RecipeName,
            flow.GrossWeightKg,
            flow.NetWeightKg,
            flow.WeightKg,
            ProductionContractMapper.Parse<BoxFlowStage>(flow.Stage),
            flow.MaterialBindingStatus,
            flow.Route is null ? null : ProductionContractMapper.Parse<PalletRoute>(flow.Route),
            flow.IdentifiedAt,
            flow.UpdatedAt,
            flow.Recipe?.RecipeCode)).ToArray();

        var pendingCount = flows.Count(flow => string.Equals(flow.MaterialBindingStatus, "Pending", StringComparison.OrdinalIgnoreCase));
        return Results.Ok(new InFlightLabelsResponse(items, flows.Count, pendingCount, mesConnected));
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
        recipe.NominalPackedUnitWeightKg,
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

    public static RecoveryCaseResponse RecoveryCase(DomainProduction.RecoveryCase recoveryCase) => new(
        recoveryCase.Id,
        Parse<RecoveryTargetKind>(recoveryCase.TargetKind),
        recoveryCase.TargetId,
        recoveryCase.Barcode,
        Parse<RecoveryReason>(recoveryCase.Reason),
        recoveryCase.ReasonDetail,
        Parse<RecoveryCaseStatus>(recoveryCase.Status),
        recoveryCase.Verdict is null ? null : Parse<RecoveryVerdict>(recoveryCase.Verdict),
        recoveryCase.ResolvedBy,
        recoveryCase.ResolutionReason,
        recoveryCase.Version,
        recoveryCase.CreatedAt,
        recoveryCase.UpdatedAt,
        recoveryCase.ResolvedAt);

    public static TracePickTaskResponse PickTask(DomainProduction.PickTask task) => new(
        task.Id,
        task.Barcode,
        Parse<PalletRoute>(task.Area),
        task.RobotId,
        task.PickReqSeq,
        task.TaskSeq == 0 ? null : task.TaskSeq,
        Parse<RobotTaskStatus>(task.Status),
        task.FailureDetail,
        task.Version,
        task.CreatedAt,
        task.UpdatedAt,
        task.FinishedAt);

    public static TracePlaceTaskResponse PlaceTask(DomainProduction.PlaceTask task) => new(
        task.Id,
        task.Barcode,
        Parse<PalletRoute>(task.Area),
        task.RobotId,
        task.PalletStationId,
        task.GlobalSequence,
        task.LayerNumber,
        task.PlacementId,
        task.TaskSeq == 0 ? null : task.TaskSeq,
        Parse<RobotTaskStatus>(task.Status),
        task.FailureDetail,
        task.Version,
        task.CreatedAt,
        task.UpdatedAt,
        task.FinishedAt);

    public static BoxFlowResponse BoxFlow(DomainProduction.BoxFlow flow) => new(
        flow.Id,
        flow.BatchId,
        flow.Recipe?.RecipeVersionId ?? Guid.Empty,
        flow.Recipe?.RecipeCode ?? string.Empty,
        Parse<BoxFlowStage>(flow.Stage),
        flow.Version,
        flow.QrReqSeq,
        flow.QrResultSeq,
        flow.ScaleReqSeq,
        flow.WeightResultSeq,
        flow.RoutingReqSeq,
        flow.Route is null ? null : Parse<PalletRoute>(flow.Route),
        flow.RoutingPolicyVersion,
        flow.RouteResultSeq,
        flow.RoutedAt,
        flow.WeightKg,
        flow.WeightUnit,
        flow.WeightQuality.ToString(),
        flow.WeightFreshness.ToString(),
        flow.WeightStable,
        flow.WeightObservedAt,
        flow.Recipe?.NominalPackedUnitWeightKg,
        flow.DeviationKg,
        flow.DeviationPercent,
        flow.Verdict is null ? null : Parse<WeightVerdict>(flow.Verdict),
        flow.JudgmentReason,
        flow.PolicyVersion,
        flow.BlockedReason is null ? null : Parse<BoxFlowBlockReason>(flow.BlockedReason),
        flow.BlockDetail,
        flow.IdentifiedAt,
        flow.UpdatedAt,
        flow.EndedAt,
        flow.GrossWeightKg,
        flow.NetWeightKg,
        flow.MaterialBindingStatus);

    internal static T Parse<T>(Enum value) where T : struct, Enum =>
        Enum.Parse<T>(value.ToString(), ignoreCase: false);
}
