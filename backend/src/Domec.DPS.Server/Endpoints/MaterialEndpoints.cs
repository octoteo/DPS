using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Capabilities;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Materials;
using DomainMaterial = Domec.DPS.Domain.Materials.Material;

namespace Domec.DPS.Server.Endpoints;

internal static class MaterialEndpoints
{
    public static IEndpointRouteBuilder MapMaterialEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/materials", GetPageAsync)
            .WithTags("Materials")
            .Produces<MaterialPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.MaterialRead);

        endpoints.MapGet("/api/v1/materials/{id:guid}", GetDetailAsync)
            .WithTags("Materials")
            .Produces<MaterialDetailResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.MaterialRead);

        endpoints.MapGet("/api/v1/materials/{id:guid}/recipe-usages", GetRecipeUsagesAsync)
            .WithTags("Materials")
            .Produces<MaterialRecipeUsagePageResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.MaterialRead);

        return endpoints;
    }

    private static async Task<IResult> GetPageAsync(
        int? page, int? pageSize, string? kind, string? status, string? search,
        IMaterialRepository repository,
        ICapabilityRepository capabilityRepository,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1) errors["page"] = ["page must be greater than or equal to 1."];
        if (requestedPageSize is < 1 or > 200) errors["pageSize"] = ["pageSize must be between 1 and 200."];
        var parsedKind = ParseEnum<Domec.DPS.Domain.Materials.MaterialKind>(kind, "kind", errors);
        var parsedStatus = ParseEnum<Domec.DPS.Domain.Materials.MaterialStatus>(status, "status", errors);
        if (search?.Length > 128) errors["search"] = ["search must not exceed 128 characters."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var result = await repository.ReadPageAsync(
            new MaterialQuery(requestedPage, requestedPageSize, parsedKind, parsedStatus, search),
            cancellationToken).ConfigureAwait(false);
        var operational = await capabilityRepository.FindActiveAsync(
            CapabilityScope.Operational,
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(new MaterialPageResponse(
            result.Items.Select(material => Map(material, operational)).ToArray(),
            result.Page, result.PageSize, result.Total));
    }

    private static async Task<IResult> GetDetailAsync(
        Guid id,
        IMaterialRepository repository,
        ICapabilityRepository capabilityRepository,
        CancellationToken cancellationToken)
    {
        var material = await repository.FindAsync(id, cancellationToken).ConfigureAwait(false);
        if (material is null) return Results.NotFound();

        var operational = await capabilityRepository.FindActiveAsync(
            CapabilityScope.Operational,
            cancellationToken).ConfigureAwait(false);
        var materialResponse = Map(material, operational);

        var recipeUsageCount = await repository.CountRecipeReferencesAsync(id, cancellationToken).ConfigureAwait(false);
        var recentUsagesPage = await repository.ReadRecipeUsagesPageAsync(id, 1, 5, cancellationToken).ConfigureAwait(false);
        var recentUsages = recentUsagesPage.Items.Select(x => new MaterialRecipeUsageResponse(
            x.RecipeVersionId,
            x.RecipeId,
            x.RecipeCode,
            x.RecipeName,
            x.Revision,
            x.Lifecycle,
            x.Version)).ToArray();

        var batchCount = await repository.CountBatchReferencesAsync(id, cancellationToken).ConfigureAwait(false);
        var palletCycleCount = await repository.CountPalletCycleReferencesAsync(id, cancellationToken).ConfigureAwait(false);

        return Results.Ok(new MaterialDetailResponse(
            materialResponse,
            recipeUsageCount,
            recentUsages,
            batchCount,
            palletCycleCount));
    }

    private static async Task<IResult> GetRecipeUsagesAsync(
        Guid id,
        int? page,
        int? pageSize,
        IMaterialRepository repository,
        CancellationToken cancellationToken)
    {
        var material = await repository.FindAsync(id, cancellationToken).ConfigureAwait(false);
        if (material is null) return Results.NotFound();

        var requestedPage = Math.Max(1, page ?? 1);
        var requestedPageSize = Math.Clamp(pageSize ?? 20, 1, 100);

        var result = await repository.ReadRecipeUsagesPageAsync(
            id, requestedPage, requestedPageSize, cancellationToken).ConfigureAwait(false);

        var items = result.Items.Select(x => new MaterialRecipeUsageResponse(
            x.RecipeVersionId,
            x.RecipeId,
            x.RecipeCode,
            x.RecipeName,
            x.Revision,
            x.Lifecycle,
            x.Version)).ToArray();

        return Results.Ok(new MaterialRecipeUsagePageResponse(
            items,
            result.Page,
            result.PageSize,
            result.Total));
    }

    private static T? ParseEnum<T>(string? value, string field, Dictionary<string, string[]> errors)
        where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (Enum.TryParse<T>(value, ignoreCase: false, out var parsed)) return parsed;
        errors[field] = [$"{field} is invalid."];
        return null;
    }

    private static MaterialResponse Map(
        DomainMaterial material,
        PackagingCapabilityProfile? operational) => new(
        material.Id, material.Version, material.Code, material.Name,
        Enum.Parse<MaterialKind>(material.Kind.ToString()),
        Enum.Parse<MaterialStatus>(material.Status.ToString()),
        material.LengthMm is not null && material.WidthMm is not null && material.HeightMm is not null
            ? new MaterialDimensionsResponse(material.LengthMm.Value, material.WidthMm.Value, material.HeightMm.Value)
            : null,
        material.UnitOfMeasure, material.Barcode, material.Gtin, material.TareWeightKg,
        material.EnabledForPalletizing, Eligibility(material, operational), material.Notes,
        material.CreatedAt, material.UpdatedAt,
        material.Spec,
        material.LengthMm,
        material.WidthMm,
        material.HeightMm,
        material.LabelFace);

    private static MaterialPalletizingEligibilityResponse Eligibility(
        DomainMaterial material,
        PackagingCapabilityProfile? operational)
    {
        if (!material.EnabledForPalletizing)
            return Ineligible("MaterialPalletizingNotEnabled",
                "Material master data is not enabled for palletizing.", operational);
        if (material.Kind != Domec.DPS.Domain.Materials.MaterialKind.Packaging)
            return Ineligible("PackagingMaterialRequiredForPalletizing",
                "Only Packaging Material can be eligible for palletizing.", operational);
        if (material.Status != Domec.DPS.Domain.Materials.MaterialStatus.Active)
            return Ineligible("ActiveMaterialRequiredForPalletizing",
                "Material status must be Active for palletizing.", operational);
        if (operational is null)
            return Ineligible("ActiveOperationalCapabilityRequired",
                "No Active Operational Capability is available.", null);
        if (material.LengthMm is null || material.WidthMm is null || material.HeightMm is null)
            return Ineligible("PackagingDimensionsRequired",
                "Packaging dimensions are incomplete.", operational);
        var validation = operational.Validate(new PackagingDimensions(
            material.LengthMm.Value, material.WidthMm.Value, material.HeightMm.Value));
        return new MaterialPalletizingEligibilityResponse(
            validation.Eligible,
            validation.Code,
            validation.Eligible ? null : validation.Explanation,
            operational.Id,
            operational.Revision,
            operational.Version);
    }

    private static MaterialPalletizingEligibilityResponse Ineligible(
        string code,
        string reason,
        PackagingCapabilityProfile? operational) => new(
            false, code, reason, operational?.Id, operational?.Revision, operational?.Version);
}
