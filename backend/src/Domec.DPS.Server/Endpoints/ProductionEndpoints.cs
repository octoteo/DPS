using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Production;
using Domec.DPS.Communication.Abstractions.Mes;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Materials;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.Options;
using DomainProduction = Domec.DPS.Domain.Production;

namespace Domec.DPS.Server.Endpoints;

internal static class ProductionEndpoints
{
    public static IEndpointRouteBuilder MapProductionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var pallets = endpoints.MapGroup("/api/v1/pallet-stations")
            .WithTags("Pallets")
            .RequireAuthorization(Permissions.ProductionRead);
        pallets.MapGet("", ReadPalletStationsAsync)
            .Produces<PalletStationPageResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        pallets.MapGet("/{palletStationId}", ReadPalletStationAsync)
            .Produces<PalletStationResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        endpoints.MapGet("/api/v1/pallet-cycles/completed", ReadCompletedPalletCyclesAsync)
            .WithTags("Pallets")
            .RequireAuthorization(Permissions.ReportRead)
            .Produces<CompletedPalletCyclePageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        var orders = endpoints.MapGroup("/api/v1/production-orders")
            .WithTags("Pallets")
            .RequireAuthorization(Permissions.ProductionRead);
        orders.MapGet("/orderable-materials", ReadOrderableMaterialsAsync)
            .Produces<OrderableFinishedMaterialPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        orders.MapGet("", ReadProductionOrdersAsync)
            .Produces<ProductionOrderPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        orders.MapGet("/{palletCycleId:guid}", ReadProductionOrderAsync)
            .Produces<PalletCycleResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        var labels = endpoints.MapGroup("/api/v1/labels")
            .WithTags("Labels")
            .RequireAuthorization(Permissions.InspectionRead);
        labels.MapGet("", ReadLabelsAsync)
            .Produces<BarcodeLabelPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        labels.MapGet("/mes-preview", PreviewMesWorkOrderLabelsAsync)
            .Produces<MesWorkOrderLabelsPreviewResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        labels.MapGet("/{barcode}", ReadLabelAsync)
            .Produces<BarcodeLabelResponse>()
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

    private static async Task<IResult> ReadCompletedPalletCyclesAsync(
        int? page, int? pageSize, IProductionRepository repository, CancellationToken cancellationToken)
    {
        var number = page ?? 1;
        var size = pageSize ?? 50;
        if (number < 1 || size is < 1 or > 200 || number > int.MaxValue / size)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["pagination"] = ["页码必须从 1 开始，每页显示 1 至 200 条记录。"],
            });
        }
        var records = await repository.ReadCompletedPalletCyclesAsync(number, size, cancellationToken).ConfigureAwait(false);
        return Results.Ok(new CompletedPalletCyclePageResponse(
            records.Items.Select(cycle => ProductionContractMapper.PalletCycle(cycle, includeLayout: false)).ToArray(),
            records.Page, records.PageSize, records.Total,
            records.MaterialTotals.Select(item => new CompletedMaterialTotalResponse(item.FinishedMaterialCode, item.FinishedMaterialName,
                item.Pallets, item.Boxes)).ToArray()));
    }

    private static async Task<IResult> ReadOrderableMaterialsAsync(
        string? keyword,
        IMaterialBomRepository repository,
        CancellationToken cancellationToken)
    {
        if (keyword is { Length: > 128 })
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["keyword"] = ["关键字长度不能超过 128 个字符。"],
            });
        }

        var result = await repository.ReadOrderableFinishedMaterialsAsync(keyword, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(new OrderableFinishedMaterialPageResponse(
            result.Items.Select(item => new OrderableFinishedMaterialResponse(
                item.MaterialId,
                item.Code,
                item.Name,
                item.Spec,
                item.PackagingMaterialCode,
                item.RecipeCode)).ToArray(),
            result.Total));
    }

    private static async Task<IResult> ReadProductionOrdersAsync(
        int? page,
        int? pageSize,
        string? businessDate,
        PalletCycleStatus? status,
        Guid? palletId,
        string? palletStationId,
        string? search,
        bool? includeDeleted,
        IProductionRepository repository,
        CancellationToken cancellationToken)
    {
        var number = page ?? 1;
        var size = pageSize ?? 20;
        if (number < 1 || size is < 1 or > 200 || number > int.MaxValue / size)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["pagination"] = ["页码必须从 1 开始，每页显示 1 至 200 条记录。"],
            });
        }

        DomainProduction.PalletCycleStatus? domainStatus = status.HasValue
            ? Enum.Parse<DomainProduction.PalletCycleStatus>(status.Value.ToString(), ignoreCase: false)
            : null;
        var result = await repository.ReadProductionOrdersAsync(
            new ProductionOrderQuery(number, size, businessDate, domainStatus, palletId, palletStationId, search, includeDeleted ?? false),
            cancellationToken).ConfigureAwait(false);

        return Results.Ok(new ProductionOrderPageResponse(
            result.Items.Select(cycle => ProductionContractMapper.PalletCycle(cycle, includeLayout: false)).ToArray(),
            result.Page,
            result.PageSize,
            result.Total,
            new ProductionOrderSummaryResponse(
                result.Summary.TotalOrders,
                result.Summary.ActiveOrders,
                result.Summary.CompletedOrders,
                result.Summary.TotalBoxes)));
    }

    private static async Task<IResult> ReadProductionOrderAsync(
        Guid palletCycleId,
        IProductionRepository repository,
        CancellationToken cancellationToken)
    {
        var cycle = await repository.FindPalletCycleAsync(palletCycleId, cancellationToken).ConfigureAwait(false);
        return cycle is null ? Results.NotFound() : Results.Ok(ProductionContractMapper.PalletCycle(cycle, includeLayout: true));
    }

    private static async Task<IResult> ReadPalletStationsAsync(
        string? zone,
        PalletStationState? state,
        string? search,
        IProductionRepository repository,
        IPalletPresenceObservationStore observationStore,
        CancellationToken cancellationToken)
    {
        var stations = await repository.ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(new PalletStationPageResponse(
            stations.Where(station => (string.IsNullOrWhiteSpace(zone) || station.Configuration.ZoneName == zone) &&
                    (!state.HasValue || station.State.ToString() == state.Value.ToString()) &&
                    (string.IsNullOrWhiteSpace(search) || station.Id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                     station.CurrentCycle?.Material.Code.Contains(search, StringComparison.OrdinalIgnoreCase) == true ||
                     station.CurrentCycle?.Material.Name?.Contains(search, StringComparison.OrdinalIgnoreCase) == true))
                .OrderBy(station => station.Configuration.DisplayOrder).ThenBy(station => station.Id, StringComparer.Ordinal)
                .Select(station => ProductionContractMapper.PalletStation(
                    station,
                    includeLayout: false,
                    observedPalletPresent: observationStore.GetObservedPresent(station.Id))).ToArray()));
    }

    private static async Task<IResult> ReadPalletStationAsync(
        string palletStationId,
        IProductionRepository repository,
        IPalletPresenceObservationStore observationStore,
        CancellationToken cancellationToken)
    {
        var station = await repository.FindPalletStationAsync(palletStationId, cancellationToken).ConfigureAwait(false);
        return station is null
            ? Results.NotFound()
            : Results.Ok(ProductionContractMapper.PalletStation(
                station,
                observedPalletPresent: observationStore.GetObservedPresent(station.Id)));
    }

    private static async Task<IResult> ReadLabelsAsync(
        int? page,
        int? pageSize,
        string? keyword,
        string? search,
        string? source,
        string? bindingStatus,
        string? status,
        string? workOrderCode,
        string? lineStage,
        IInspectionRepository repository,
        IServiceProvider serviceProvider,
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

        DomainProduction.LabelSource? parsedSource = null;
        if (!string.IsNullOrWhiteSpace(source))
        {
            if (!Enum.TryParse<DomainProduction.LabelSource>(source.Trim(), ignoreCase: true, out var s))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["source"] = [$"Unknown label source '{source}'."],
                });
            }
            parsedSource = s;
        }

        DomainProduction.LabelStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<DomainProduction.LabelStatus>(status.Trim(), ignoreCase: true, out var st))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["status"] = [$"Unknown label status '{status}'."],
                });
            }
            parsedStatus = st;
        }

        DomainProduction.LinePassStage? parsedLineStage = null;
        if (!string.IsNullOrWhiteSpace(lineStage))
        {
            if (!Enum.TryParse<DomainProduction.LinePassStage>(lineStage.Trim(), ignoreCase: true, out var ls))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["lineStage"] = [$"Unknown line stage '{lineStage}'."],
                });
            }
            parsedLineStage = ls;
        }

        var effectiveKeyword = string.IsNullOrWhiteSpace(keyword) ? search : keyword;
        var result = await repository.ReadBarcodeLabelsAsync(
            new BarcodeLabelQuery(
                resolvedPage,
                resolvedPageSize,
                effectiveKeyword,
                parsedSource,
                bindingStatus,
                parsedStatus,
                workOrderCode,
                parsedLineStage),
            cancellationToken).ConfigureAwait(false);

        var mesClient = serviceProvider.GetService<IMesIntegrationClient>();
        var mesConnected = mesClient is not null && await mesClient.PingAsync(cancellationToken).ConfigureAwait(false);

        // 目标箱位来自本箱已提交的放料任务：未派发放料时保持 null，前端据此显示「等待锁定」。
        var items = new List<BarcodeLabelResponse>(result.Items.Count);
        foreach (var label in result.Items)
        {
            var view = ProductionContractMapper.BarcodeLabel(label);
            var placeTasks = await repository
                .ReadPlaceTasksByBarcodeAsync(label.Id, cancellationToken)
                .ConfigureAwait(false);
            var current = placeTasks
                .Where(task => task.Status is DomainProduction.RobotTaskStatus.Submitted
                    or DomainProduction.RobotTaskStatus.Executing
                    or DomainProduction.RobotTaskStatus.Done)
                .OrderByDescending(task => task.CreatedAt)
                .FirstOrDefault();
            // 抓取位侧阻断（如缺定位面标定）不在标签自身字段上，必须单独投影，否则现场看到空白。
            var arrival = await repository
                .FindCurrentArrivalCycleByBarcodeAsync(label.Id, cancellationToken)
                .ConfigureAwait(false);
            items.Add(view with
            {
                TargetBoxSequence = current?.GlobalSequence,
                PickStationBlockDetail = arrival is { Status: DomainProduction.ArrivalCycleStatus.Blocked }
                    ? arrival.BlockDetail ?? arrival.BlockedReason
                    : null,
                PickStationBlockReason = arrival is { Status: DomainProduction.ArrivalCycleStatus.Blocked }
                    ? arrival.BlockedReason
                    : null,
            });
        }

        return Results.Ok(new BarcodeLabelPageResponse(
            items,
            result.Page,
            result.PageSize,
            result.Total,
            result.PendingBindingCount,
            result.BoundCount,
            result.InProgressCount,
            mesConnected));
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

    private static async Task<IResult> ReadLabelAsync(
        string barcode,
        IInspectionRepository repository,
        CancellationToken cancellationToken)
    {
        var label = await repository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false);
        return label is null ? Results.NotFound() : Results.Ok(ProductionContractMapper.BarcodeLabel(label));
    }

    private static async Task<IResult> PreviewMesWorkOrderLabelsAsync(
        string? workOrderCode,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(workOrderCode))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["workOrderCode"] = ["workOrderCode is required."],
            });
        }

        var mesClient = serviceProvider.GetService<IMesIntegrationClient>();
        if (mesClient is null)
        {
            return Results.Ok(new MesWorkOrderLabelsPreviewResponse(
                false,
                503,
                "系统未注册 MES 集成客户端。",
                []));
        }

        var res = await mesClient.QueryWorkOrderLabelsAsync(workOrderCode.Trim(), cancellationToken).ConfigureAwait(false);
        var items = res.Items.Select(item => new BarcodeLabelImportItemPayload(
            item.Barcode,
            item.WorkOrderCode ?? workOrderCode.Trim(),
            item.FinishedMaterialCode,
            item.FinishedMaterialName,
            item.GrossWeightKg,
            item.NetWeightKg,
            null,
            item.ProducedAt,
            item.Remark)).ToArray();

        return Results.Ok(new MesWorkOrderLabelsPreviewResponse(
            res.Success,
            res.StatusCode,
            res.Message,
            items));
    }
}

internal static class ProductionContractMapper
{
    public static PalletStationResponse PalletStation(
        DomainProduction.PalletStation station,
        bool includeLayout = true,
        bool? observedPalletPresent = null) => new(
        station.Id,
        Parse<PalletStationState>(station.State),
        station.StateVersion,
        station.State == DomainProduction.PalletStationState.Empty || station.CurrentCycle is null
            ? null : PalletCycle(station.CurrentCycle, includeLayout),
        station.BlockedReason,
        station.CreatedAt,
        station.UpdatedAt,
        station.CurrentCycle?.Recipe.RecipeCode,
        Parse<PalletRouteDomain>(station.Configuration.RouteDomain),
        station.Configuration.ZoneName,
        station.Configuration.DisplayOrder,
        station.Configuration.PlcIndex,
        station.Configuration.IsEnabled,
        station.IsPalletPresent,
        Parse<PalletDispatchMode>(station.Configuration.DispatchMode),
        station.Configuration.LockedMaterialCode,
        station.BoundPallet is { } pallet
            ? new PalletBindingSnapshotResponse(
                pallet.PalletId,
                pallet.Code,
                pallet.Name,
                pallet.Area,
                pallet.LengthMm,
                pallet.WidthMm,
                pallet.HeightMm,
                pallet.MaxLoadKg)
            : null,
        observedPalletPresent);

    public static PalletCycleResponse PalletCycle(DomainProduction.PalletCycle cycle, bool includeLayout) => new(
        cycle.Id,
        cycle.PalletStationId,
        cycle.Material.Code,
        cycle.Material.Name,
        cycle.Recipe.RecipeVersionId,
        Recipe(cycle.Recipe, includeLayout),
        Parse<PalletCycleStatus>(cycle.Status),
        cycle.TotalPlacedCount,
        cycle.CurrentLayer,
        cycle.CurrentLayerCount,
        !includeLayout ? [] : cycle.Placements.Select(item => new PalletPlacementResponse(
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
        cycle.ClearedAt,
        cycle.DocumentNo,
        cycle.BusinessDate,
        cycle.Pallet?.PalletId,
        cycle.Pallet?.Code,
        cycle.Pallet?.Name,
        cycle.Pallet?.LengthMm,
        cycle.Pallet?.WidthMm,
        cycle.Pallet?.HeightMm,
        cycle.Pallet?.MaxLoadKg,
        cycle.Remark,
        cycle.DeletedAt,
        cycle.DeletedBy,
        cycle.DeleteReason);

    private static RecipeProductionSnapshotResponse Recipe(DomainProduction.RecipeProductionSnapshot recipe, bool includeLayout = true) => new(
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
        !includeLayout ? [] : recipe.Positions.Select(item => new PalletPositionSnapshotResponse(
            item.GlobalSequence,
            item.LayerNumber,
            item.PlacementId,
            item.LayerSequence,
            item.XMm,
            item.YMm,
            item.ZMm,
            Parse<Domec.DPS.Contracts.Recipes.BoxRotation>(item.Rotation),
            item.LabelFace)).ToArray(),
        recipe.PackagingMaterialLengthMm,
        recipe.PackagingMaterialWidthMm,
        recipe.PackagingMaterialHeightMm);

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

    public static BarcodeLabelResponse BarcodeLabel(DomainProduction.BarcodeLabel label) => new(
        label.Id,
        label.WorkOrderCode,
        label.FinishedMaterialCode,
        label.FinishedMaterialName,
        label.ProducedAt,
        label.GrossWeightKg,
        label.NetWeightKg,
        label.WeightKg,
        label.Remark,
        Parse<LabelSource>(label.Source),
        label.MaterialBindingStatus,
        Parse<LabelStatus>(label.Status),
        Parse<LinePassStage>(label.LineStage),
        label.MesSyncedAt,
        label.Recipe?.RecipeVersionId,
        label.Recipe?.RecipeCode,
        label.WeightUnit,
        label.WeightQuality.ToString(),
        label.WeightFreshness.ToString(),
        label.WeightStable,
        label.WeightObservedAt,
        label.Recipe?.NominalPackedUnitWeightKg,
        label.DeviationKg,
        label.DeviationPercent,
        label.Verdict is null ? null : Parse<WeightVerdict>(label.Verdict),
        label.JudgmentReason,
        label.PolicyVersion,
        label.Route is null ? null : Parse<PalletRoute>(label.Route),
        label.RoutingPolicyVersion,
        label.RoutedAt,
        label.BlockedReason is null ? null : Parse<LabelBlockReason>(label.BlockedReason),
        label.BlockDetail,
        label.CreatedBy,
        label.CreatedAt,
        label.IdentifiedAt,
        label.UpdatedAt,
        label.EndedAt,
        label.Version)
    {
        ReservedPalletStationId = label.ReservedPalletStationId,
    };

    internal static T Parse<T>(Enum value) where T : struct, Enum =>
        Enum.Parse<T>(value.ToString(), ignoreCase: false);
}
