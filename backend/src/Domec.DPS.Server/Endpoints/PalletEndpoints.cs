using Domec.DPS.Application.Pallets;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Pallets;
using DomainPallet = Domec.DPS.Domain.Pallets.Pallet;

namespace Domec.DPS.Server.Endpoints;

internal static class PalletEndpoints
{
    public static IEndpointRouteBuilder MapPalletEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/pallets", GetPageAsync)
            .WithTags("Pallets")
            .Produces<PalletPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.PalletRead);

        endpoints.MapGet("/api/v1/pallets/{id:guid}", GetDetailAsync)
            .WithTags("Pallets")
            .Produces<PalletResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.PalletRead);

        return endpoints;
    }

    private static async Task<IResult> GetPageAsync(
        int? page,
        int? pageSize,
        string? area,
        string? status,
        string? search,
        IPalletRepository repository,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1)
        {
            errors["page"] = ["page must be greater than or equal to 1."];
        }

        if (requestedPageSize is < 1 or > 200)
        {
            errors["pageSize"] = ["pageSize must be between 1 and 200."];
        }

        if (area?.Length > 32)
        {
            errors["area"] = ["area must not exceed 32 characters."];
        }

        var parsedStatus = ParseEnum<Domec.DPS.Domain.Pallets.PalletStatus>(status, "status", errors);
        if (search?.Length > 128)
        {
            errors["search"] = ["search must not exceed 128 characters."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var result = await repository.ReadPageAsync(
            new PalletQuery(requestedPage, requestedPageSize, area, parsedStatus, search),
            cancellationToken).ConfigureAwait(false);

        return Results.Ok(new PalletPageResponse(
            result.Items.Select(Map).ToArray(),
            result.Page,
            result.PageSize,
            result.Total));
    }

    private static async Task<IResult> GetDetailAsync(
        Guid id,
        IPalletRepository repository,
        CancellationToken cancellationToken)
    {
        var pallet = await repository.FindAsync(id, cancellationToken).ConfigureAwait(false);
        return pallet is null ? Results.NotFound() : Results.Ok(Map(pallet));
    }

    private static T? ParseEnum<T>(string? value, string field, Dictionary<string, string[]> errors)
        where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (Enum.TryParse<T>(value, ignoreCase: false, out var parsed))
        {
            return parsed;
        }

        errors[field] = [$"{field} is invalid."];
        return null;
    }

    private static PalletResponse Map(DomainPallet pallet) => new(
        pallet.Id,
        pallet.Version,
        pallet.Code,
        pallet.Name,
        pallet.Area,
        Enum.Parse<PalletStatus>(pallet.Status.ToString()),
        pallet.LengthMm is not null && pallet.WidthMm is not null && pallet.HeightMm is not null
            ? new PalletDimensionsResponse(pallet.LengthMm.Value, pallet.WidthMm.Value, pallet.HeightMm.Value)
            : null,
        pallet.LengthMm,
        pallet.WidthMm,
        pallet.HeightMm,
        pallet.MaxLoadKg,
        pallet.MaxStackHeightMm,
        pallet.Notes,
        pallet.CreatedAt,
        pallet.UpdatedAt);
}
