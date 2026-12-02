using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Materials;
using Domec.DPS.Server.Security;

namespace Domec.DPS.Server.Endpoints;

internal static class BomEndpoints
{
    public static IEndpointRouteBuilder MapBomEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/boms", GetPageAsync)
            .WithTags("Boms")
            .Produces<BomHeaderPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.BomRead);

        endpoints.MapGet("/api/v1/boms/unbound-finished-materials", GetUnboundFinishedMaterialsAsync)
            .WithTags("Boms")
            .Produces<UnboundFinishedMaterialPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.BomRead);

        endpoints.MapGet("/api/v1/boms/{bomId:guid}", GetDetailAsync)
            .WithTags("Boms")
            .Produces<BomDetailResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.BomRead);

        endpoints.MapGet("/api/v1/boms/resolve/{finishedMaterialCode}", ResolveByFinishedMaterialCodeAsync)
            .WithTags("Boms")
            .Produces<ResolvedMaterialBomResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(DpsPolicies.BomReadOrInspectionRead);

        return endpoints;
    }

    private static async Task<IResult> GetPageAsync(
        int? page,
        int? pageSize,
        string? keyword,
        bool? isEnabled,
        bool? hasRecipe,
        IMaterialBomRepository repository,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1)
        {
            errors["page"] = ["page 必须大于或等于 1。"];
        }
        if (requestedPageSize is < 1 or > 200)
        {
            errors["pageSize"] = ["pageSize 必须在 1 到 200 之间。"];
        }
        if (keyword?.Length > 128)
        {
            errors["keyword"] = ["keyword 长度不能超过 128 个字符。"];
        }
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var result = await repository.ReadHeaderPageAsync(
            new BomHeaderQuery(requestedPage, requestedPageSize, keyword, isEnabled, hasRecipe),
            cancellationToken).ConfigureAwait(false);

        return Results.Ok(new BomHeaderPageResponse(
            result.Items.Select(MapHeader).ToArray(),
            result.Page,
            result.PageSize,
            result.Total,
            new BomKpiSummaryResponse(
                result.Kpi.TotalHeaderCount,
                result.Kpi.EnabledHeaderCount,
                result.Kpi.BoundFinishedMaterialCount,
                result.Kpi.UnboundFinishedMaterialCount,
                result.Kpi.RecipeCoverageCount)));
    }

    private static async Task<IResult> GetUnboundFinishedMaterialsAsync(
        int? page,
        int? pageSize,
        string? keyword,
        IMaterialBomRepository repository,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1)
        {
            errors["page"] = ["page 必须大于或等于 1。"];
        }
        if (requestedPageSize is < 1 or > 200)
        {
            errors["pageSize"] = ["pageSize 必须在 1 到 200 之间。"];
        }
        if (keyword?.Length > 128)
        {
            errors["keyword"] = ["keyword 长度不能超过 128 个字符。"];
        }
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var result = await repository.ReadUnboundFinishedMaterialsAsync(
            requestedPage,
            requestedPageSize,
            keyword,
            cancellationToken).ConfigureAwait(false);

        return Results.Ok(new UnboundFinishedMaterialPageResponse(
            result.Items.Select(x => new UnboundFinishedMaterialResponse(
                x.MaterialId, x.Code, x.Name, x.Spec, x.Status, x.UnitOfMeasure)).ToArray(),
            result.Page,
            result.PageSize,
            result.Total));
    }

    private static async Task<IResult> GetDetailAsync(
        Guid bomId,
        IMaterialBomRepository repository,
        CancellationToken cancellationToken)
    {
        var detail = await repository.GetHeaderDetailAsync(bomId, cancellationToken).ConfigureAwait(false);
        if (detail is null)
        {
            return Results.NotFound(new
            {
                code = "BomHeaderNotFound",
                detail = "未找到指定的物料清单头部，请刷新列表后再试。",
            });
        }

        return Results.Ok(new BomDetailResponse(
            MapHeader(detail.Header),
            detail.Items.Select(MapItem).ToArray()));
    }

    private static async Task<IResult> ResolveByFinishedMaterialCodeAsync(
        string finishedMaterialCode,
        IMaterialBomRepository bomRepository,
        IRecipeRepository recipeRepository,
        CancellationToken cancellationToken)
    {
        var normalized = finishedMaterialCode?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > 128)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["finishedMaterialCode"] = ["成品物料编码不能为空且长度不能超过 128 个字符。"],
            });
        }

        var resolved = await bomRepository.FindActiveByFinishedMaterialCodeAsync(normalized, cancellationToken).ConfigureAwait(false);
        if (resolved is null)
        {
            return Results.NotFound(new
            {
                code = "ActiveMaterialBomNotFound",
                detail = $"成品物料「{normalized}」尚未配置有效的装箱物料清单（BOM）。",
            });
        }

        var recipes = await recipeRepository.ReadPublishedByPackagingMaterialAsync(resolved.PackagingMaterialId, cancellationToken).ConfigureAwait(false);
        var recipe = recipes.Count > 0 ? recipes[0] : null;
        return Results.Ok(new ResolvedMaterialBomResponse(
            resolved.BomId,
            resolved.BomCode,
            resolved.PackagingMaterialId,
            resolved.PackagingMaterialCode,
            resolved.PackagingMaterialName,
            resolved.PackagingLengthMm,
            resolved.PackagingWidthMm,
            resolved.PackagingHeightMm,
            resolved.PackagingTareWeightKg,
            resolved.FinishedMaterialId,
            resolved.FinishedMaterialCode,
            resolved.FinishedMaterialName,
            resolved.PackQuantity,
            resolved.NominalGrossWeightKg,
            resolved.NominalNetWeightKg,
            recipe?.Id,
            recipe?.Definition.Code,
            recipe?.Definition.Name));
    }

    private static BomHeaderResponse MapHeader(BomHeaderSummary s) => new(
        s.BomId,
        s.BomCode,
        s.PackagingMaterialId,
        s.PackagingMaterialCode,
        s.PackagingMaterialName,
        s.PackagingMaterialStatus,
        s.LengthMm,
        s.WidthMm,
        s.HeightMm,
        s.TareWeightKg,
        s.PackQuantity,
        s.NominalGrossWeightKg,
        s.NominalNetWeightKg,
        s.IsEnabled,
        s.Notes,
        s.EnabledItemCount,
        s.TotalItemCount,
        s.PublishedRecipeVersionId,
        s.PublishedRecipeCode,
        s.PublishedRecipeName,
        s.Version,
        s.CreatedAt,
        s.UpdatedAt);

    private static BomItemResponse MapItem(BomItemView x) => new(
        x.ItemId,
        x.BomId,
        x.FinishedMaterialId,
        x.FinishedMaterialCode,
        x.FinishedMaterialName,
        x.FinishedMaterialSpec,
        x.FinishedMaterialStatus,
        x.UnitOfMeasure,
        x.IsEnabled,
        x.Notes,
        x.Version,
        x.CreatedAt,
        x.UpdatedAt);
}
