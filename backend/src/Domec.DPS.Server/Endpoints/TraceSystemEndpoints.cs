using Domec.DPS.Application.Production;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Domec.DPS.Server.Endpoints;

/// <summary>
/// 单箱追溯、用户与角色的授权 Query 投影。用户/角色写入经 User.* / Role.*
/// Command Contract 执行（expectedVersion 依赖本投影暴露的 RowVersion）。
/// </summary>
internal static class TraceSystemEndpoints
{
    public static IEndpointRouteBuilder MapTraceSystemEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var trace = endpoints.MapGroup("/api/v1/trace")
            .WithTags("Trace")
            .RequireAuthorization(Permissions.TraceRead);
        trace.MapGet("/{barcode}", ReadTraceAsync)
            .Produces<TraceDetailResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        var users = endpoints.MapGroup("/api/v1/system/users")
            .WithTags("System")
            .RequireAuthorization(Permissions.UserManage);
        users.MapGet("", ReadUsersAsync)
            .Produces<SystemUsersResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        var roles = endpoints.MapGroup("/api/v1/system/roles")
            .WithTags("System")
            .RequireAuthorization(Permissions.RoleManage);
        roles.MapGet("", ReadRolesAsync)
            .Produces<SystemRolesResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        return endpoints;
    }

    private static async Task<IResult> ReadTraceAsync(
        string barcode,
        IInspectionRepository inspectionRepository,
        CancellationToken cancellationToken)
    {
        var barcodeText = barcode.Trim();
        if (barcodeText.Length == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["barcode"] = ["barcode must not be empty."],
            });
        }
        var label = await inspectionRepository.FindBarcodeLabelAsync(barcodeText, cancellationToken).ConfigureAwait(false);
        if (label is null)
        {
            return Results.NotFound();
        }
        var pickTasks = await inspectionRepository.ReadPickTasksByBarcodeAsync(barcodeText, cancellationToken).ConfigureAwait(false);
        var placeTasks = await inspectionRepository.ReadPlaceTasksByBarcodeAsync(barcodeText, cancellationToken).ConfigureAwait(false);
        return Results.Ok(new TraceDetailResponse(
            ProductionContractMapper.BarcodeLabel(label),
            pickTasks.Select(ProductionContractMapper.PickTask).ToArray(),
            placeTasks.Select(ProductionContractMapper.PlaceTask).ToArray()));
    }

    private static async Task<IResult> ReadRolesAsync(
        RoleManager<DpsRole> roleManager,
        DpsIdentityDbContext identityContext,
        CancellationToken cancellationToken)
    {
        var roles = await roleManager.Roles
            .OrderBy(role => role.Name)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var roleIds = roles.Select(role => role.Id).ToArray();
        var claimRows = await identityContext.RoleClaims
            .Where(claim => claim.RoleId != Guid.Empty && roleIds.Contains(claim.RoleId))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var userCounts = await identityContext.UserRoles
            .GroupBy(userRole => userRole.RoleId)
            .Select(group => new { RoleId = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var countByRole = userCounts.ToDictionary(item => item.RoleId, item => item.Count);

        var items = roles.Select(role => new SystemRoleResponse(
            role.Id,
            role.Name ?? string.Empty,
            role.DisplayName,
            role.IsSystemRole,
            claimRows
                .Where(claim => claim.RoleId == role.Id && claim.ClaimType == Permissions.ClaimType)
                .Select(claim => claim.ClaimValue ?? string.Empty)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray(),
            countByRole.GetValueOrDefault(role.Id),
            role.RowVersion)).ToArray();
        return Results.Ok(new SystemRolesResponse(items, Permissions.All));
    }

    private static async Task<IResult> ReadUsersAsync(
        DpsIdentityDbContext identityContext,
        CancellationToken cancellationToken)
    {
        var users = await identityContext.Users
            .OrderBy(user => user.UserName)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var userIds = users.Select(user => user.Id).ToArray();
        var roleRows = await identityContext.UserRoles
            .Where(userRole => userIds.Contains(userRole.UserId))
            .Join(
                identityContext.Roles,
                userRole => userRole.RoleId,
                role => role.Id,
                (userRole, role) => new { userRole.UserId, RoleName = role.Name })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var items = users.Select(user => new SystemUserResponse(
            user.Id,
            user.UserName ?? string.Empty,
            user.DisplayName,
            roleRows
                .Where(row => row.UserId == user.Id)
                .Select(row => row.RoleName ?? string.Empty)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray(),
            user.IsDisabled,
            user.RequiresPasswordChange,
            user.CreatedAt,
            user.LastLoginAt,
            user.RowVersion)).ToArray();
        return Results.Ok(new SystemUsersResponse(items));
    }
}
