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
