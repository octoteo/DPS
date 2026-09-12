using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Contracts.Production;
using Microsoft.EntityFrameworkCore;

namespace Domec.DPS.Server.Security;

/// <summary>
/// User.ResetPassword 目标态证据：目标用户存在、未禁用（禁用用户走重新启用流程），
/// expectedVersion 命中 RowVersion。
/// </summary>
internal sealed class UserResetPasswordGateEvidenceProvider(
    IDbContextFactory<DpsIdentityDbContext> contextFactory)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.UserResetPassword;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        UserResetPasswordPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<UserResetPasswordPayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidResetPasswordPayload", exception.Message);
        }
        if (payload is null || payload.UserId == Guid.Empty)
        {
            return Deny("InvalidResetPasswordPayload", "userId must identify a target user.");
        }
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var user = await context.Users
            .AsNoTracking()
            .Where(item => item.Id == payload.UserId)
            .Select(item => new { item.IsDisabled, item.RowVersion })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (user is null)
        {
            return Deny("UserNotFound", $"User '{payload.UserId:D}' was not found.");
        }
        if (user.IsDisabled)
        {
            return Deny("UserAlreadyDisabled", $"User '{payload.UserId:D}' is disabled; reset-password is unavailable.");
        }
        var expected = request.ExpectedVersion.GetValueOrDefault();
        if (user.RowVersion != expected)
        {
            return Deny(
                "UserVersionConflict",
                $"Expected user version {expected}, but current version is {user.RowVersion}.");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the authoritative user projection and submit a new CommandId.");
}

/// <summary>
/// Role.SavePermissions 目标态证据：角色存在、非系统角色（冻结）、
/// expectedVersion 命中 RowVersion、权限集合均属权限目录。
/// </summary>
internal sealed class RoleSavePermissionsGateEvidenceProvider(
    IDbContextFactory<DpsIdentityDbContext> contextFactory)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.RoleSavePermissions;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        RoleSavePermissionsPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<RoleSavePermissionsPayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidRolePayload", exception.Message);
        }
        if (payload is null || string.IsNullOrWhiteSpace(payload.RoleName))
        {
            return Deny("InvalidRolePayload", "roleName must identify a role.");
        }
        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", "expectedVersion is required for role save-permissions.");
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var role = await context.Roles
            .AsNoTracking()
            .Where(item => item.Name == payload.RoleName)
            .Select(item => new { item.IsSystemRole, item.RowVersion })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (role is null)
        {
            return Deny("RoleNotFound", $"Role '{payload.RoleName}' was not found.");
        }
        if (role.IsSystemRole)
        {
            return Deny("SystemRoleImmutable", $"Role '{payload.RoleName}' is a system role; permissions are frozen.");
        }
        var expectedRoleVersion = request.ExpectedVersion.GetValueOrDefault();
        if (role.RowVersion != expectedRoleVersion)
        {
            return Deny(
                "RoleVersionConflict",
                $"Expected role version {request.ExpectedVersion.Value}, but current version is {role.RowVersion}.");
        }
        foreach (var permission in payload.Permissions)
        {
            if (!Permissions.All.Contains(permission))
            {
                return Deny("UnknownPermission", $"Permission '{permission}' is not part of the permission catalog.");
            }
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the authoritative role/user projection and submit a new CommandId.");
}

/// <summary>
/// User.Create 目标态证据：用户名格式合法且未占用；初始角色全部存在。
/// </summary>
internal sealed class UserCreateGateEvidenceProvider(
    IDbContextFactory<DpsIdentityDbContext> contextFactory)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.UserCreate;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        UserCreatePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<UserCreatePayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidUserCreatePayload", exception.Message);
        }
        if (payload is null ||
            string.IsNullOrWhiteSpace(payload.UserName) ||
            string.IsNullOrWhiteSpace(payload.DisplayName) ||
            string.IsNullOrWhiteSpace(payload.TemporaryPassword))
        {
            return Deny("InvalidUserCreatePayload", "userName, displayName and temporaryPassword are required.");
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var normalizedUserName = payload.UserName.Trim().ToUpperInvariant();
        var occupied = await context.Users
            .AsNoTracking()
            .AnyAsync(item => item.NormalizedUserName == normalizedUserName, cancellationToken)
            .ConfigureAwait(false);
        if (occupied)
        {
            return Deny("UserNameConflict", $"User name '{payload.UserName.Trim()}' already exists.");
        }
        foreach (var roleName in payload.RoleNames.Distinct(StringComparer.Ordinal))
        {
            var exists = await context.Roles
                .AsNoTracking()
                .AnyAsync(role => role.Name == roleName, cancellationToken)
                .ConfigureAwait(false);
            if (!exists)
            {
                return Deny("RoleNotFound", $"Role '{roleName}' was not found.");
            }
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Resolve the conflicting user/role projection and submit a new CommandId.");
}

/// <summary>
/// User.AssignRoles 目标态证据：用户存在且未禁用、expectedVersion 命中 RowVersion、
/// 角色全部存在、不得移除操作者自身的 User.Manage 能力。
/// </summary>
internal sealed class UserAssignRolesGateEvidenceProvider(
    IDbContextFactory<DpsIdentityDbContext> contextFactory)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.UserAssignRoles;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        UserAssignRolesPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<UserAssignRolesPayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidAssignRolesPayload", exception.Message);
        }
        if (payload is null || payload.UserId == Guid.Empty)
        {
            return Deny("InvalidAssignRolesPayload", "userId must identify a target user.");
        }
        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", "expectedVersion is required for role assignment.");
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var user = await context.Users
            .AsNoTracking()
            .Where(item => item.Id == payload.UserId)
            .Select(item => new { item.IsDisabled, item.RowVersion })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (user is null)
        {
            return Deny("UserNotFound", $"User '{payload.UserId:D}' was not found.");
        }
        if (user.IsDisabled)
        {
            return Deny("UserAlreadyDisabled", $"User '{payload.UserId:D}' is disabled; role assignment is unavailable.");
        }
        if (user.RowVersion != request.ExpectedVersion.Value)
        {
            return Deny(
                "UserVersionConflict",
                $"Expected user version {request.ExpectedVersion.Value}, but current version is {user.RowVersion}.");
        }
        foreach (var roleName in payload.RoleNames.Distinct(StringComparer.Ordinal))
        {
            var exists = await context.Roles
                .AsNoTracking()
                .AnyAsync(role => role.Name == roleName, cancellationToken)
                .ConfigureAwait(false);
            if (!exists)
            {
                return Deny("RoleNotFound", $"Role '{roleName}' was not found.");
            }
        }

        if (Guid.TryParse(request.ActorUserId, out var actorId) && actorId == payload.UserId)
        {
            var managerRoleNames = await context.Roles
                .Join(
                    context.RoleClaims.Where(claim =>
                        claim.ClaimType == Permissions.ClaimType &&
                        claim.ClaimValue == Permissions.UserManage),
                    role => role.Id,
                    claim => claim.RoleId,
                    (role, claim) => role.Name)
                .ToArrayAsync(cancellationToken)
                .ConfigureAwait(false);
            if (!payload.RoleNames.Any(roleName => managerRoleNames.Contains(roleName, StringComparer.Ordinal)))
            {
                return Deny(
                    "SelfPrivilegeRemoval",
                    "Removing your own User.Manage capability would lock the administration surface.");
            }
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the authoritative user projection and submit a new CommandId.");
}

/// <summary>
/// Role.Create 目标态证据：角色名非空且未占用。
/// </summary>
internal sealed class RoleCreateGateEvidenceProvider(
    IDbContextFactory<DpsIdentityDbContext> contextFactory)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.RoleCreate;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        RoleCreatePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<RoleCreatePayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidRolePayload", exception.Message);
        }
        if (payload is null ||
            string.IsNullOrWhiteSpace(payload.RoleName) ||
            string.IsNullOrWhiteSpace(payload.DisplayName))
        {
            return Deny("InvalidRolePayload", "roleName and displayName are required.");
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var normalizedRoleName = payload.RoleName.Trim().ToUpperInvariant();
        var occupied = await context.Roles
            .AsNoTracking()
            .AnyAsync(role => role.NormalizedName == normalizedRoleName, cancellationToken)
            .ConfigureAwait(false);
        if (occupied)
        {
            return Deny("RoleNameConflict", $"Role '{payload.RoleName}' already exists.");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Resolve the conflicting role projection and submit a new CommandId.");
}
