using Domec.DPS.Application.Materials;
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
        return endpoints;
    }

    private static async Task<IResult> GetPageAsync(
        int? page, int? pageSize, string? kind, string? status, string? search,
        IMaterialRepository repository, CancellationToken cancellationToken)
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
        return Results.Ok(new MaterialPageResponse(
            result.Items.Select(Map).ToArray(), result.Page, result.PageSize, result.Total));
    }

    private static T? ParseEnum<T>(string? value, string field, Dictionary<string, string[]> errors)
        where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (Enum.TryParse<T>(value, ignoreCase: false, out var parsed)) return parsed;
        errors[field] = [$"{field} is invalid."];
        return null;
    }

    private static MaterialResponse Map(DomainMaterial material) => new(
        material.Id, material.Version, material.Code, material.Name,
        Enum.Parse<MaterialKind>(material.Kind.ToString()),
        Enum.Parse<MaterialStatus>(material.Status.ToString()),
        material.LengthMm is null ? null : new MaterialDimensionsResponse(
            material.LengthMm.Value, material.WidthMm!.Value, material.HeightMm!.Value),
        material.UnitOfMeasure, material.Barcode, material.Gtin, material.TareWeightKg,
        material.EnabledForPalletizing, material.Notes, material.CreatedAt, material.UpdatedAt);
}
