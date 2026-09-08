using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Domec.DPS.Server.Hubs;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Domec.DPS.Server;

/// <summary>
/// User.ResetPassword（R14-b）：管理员为目标用户重置为临时密码。
/// 行为：密码散列替换 + RequiresPasswordChange=true（强制首登改密）+
/// 撤销全部活动会话 + SignalR 断连 + RowVersion 乐观并发推进。
/// </summary>
internal sealed class UserResetPasswordCommandExecutor(
    IDbContextFactory<DpsIdentityDbContext> contextFactory,
    IServiceScopeFactory scopeFactory,
    RuntimeHubConnectionRegistry hubConnections,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.UserResetPassword;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        UserResetPasswordPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<UserResetPasswordPayload>(command.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidResetPasswordPayload", exception.Message);
        }

        if (payload is null || payload.UserId == Guid.Empty)
        {
            return CommandExecutionResult.Failed(
                "InvalidResetPasswordPayload", "userId must identify a target user.");
        }
        if (string.IsNullOrWhiteSpace(payload.TemporaryPassword))
        {
            return CommandExecutionResult.Failed(
                "InvalidResetPasswordPayload", "temporaryPassword must not be empty.");
        }

        var now = timeProvider.GetUtcNow();
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var user = await context.Users
            .SingleOrDefaultAsync(item => item.Id == payload.UserId, cancellationToken)
            .ConfigureAwait(false);
        if (user is null)
        {
            return CommandExecutionResult.Failed("UserNotFound", $"User '{payload.UserId:D}' was not found.");
        }

        // 复用 UserManager 的密码策略校验与散列：临时密码必须满足复杂度。
        // UserManager 是 scoped 服务，单写者执行器经 scope 工厂按次解析。
        using var identityScope = scopeFactory.CreateScope();
        var userManager = identityScope.ServiceProvider
            .GetRequiredService<UserManager<DpsUser>>();
        var token = await userManager
            .GeneratePasswordResetTokenAsync(user)
            .ConfigureAwait(false);
        var reset = await userManager.ResetPasswordAsync(user, token, payload.TemporaryPassword)
            .ConfigureAwait(false);
        if (!reset.Succeeded)
        {
            return CommandExecutionResult.Failed(
                "PasswordPolicyRejected",
                string.Join("; ", reset.Errors.Select(error => error.Description)));
        }

        user.RequiresPasswordChange = true;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.ConcurrencyStamp = Guid.NewGuid().ToString("N");
        user.RowVersion++;
        var activeSessions = await context.Sessions
            .Where(session => session.UserId == payload.UserId && session.RevokedAt == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var session in activeSessions)
        {
            session.RevokedAt = now;
            session.ReauthenticatedUntil = null;
            session.Version++;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        hubConnections.AbortSession(payload.UserId.ToString("D"), sessionId: null);
        return CommandExecutionResult.Completed();
    }
}

/// <summary>
/// Role.SavePermissions（R14-b）：整体替换角色的权限声明集。
/// 行为：删除该角色全部 permission 声明，写入新集合 + RowVersion 推进。
/// 受影响用户在线权限随下一次安全戳校验收敛。
/// </summary>
internal sealed class RoleSavePermissionsCommandExecutor(
    IDbContextFactory<DpsIdentityDbContext> contextFactory) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.RoleSavePermissions;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        RoleSavePermissionsPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<RoleSavePermissionsPayload>(command.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidRolePayload", exception.Message);
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.RoleName))
        {
            return CommandExecutionResult.Failed("InvalidRolePayload", "roleName must identify a role.");
        }
        if (payload.Permissions.Any(permission => string.IsNullOrWhiteSpace(permission)))
        {
            return CommandExecutionResult.Failed(
                "InvalidRolePayload", "permissions must not contain empty entries.");
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var role = await context.Roles
            .SingleOrDefaultAsync(item => item.Name == payload.RoleName, cancellationToken)
            .ConfigureAwait(false);
        if (role is null)
        {
            return CommandExecutionResult.Failed("RoleNotFound", $"Role '{payload.RoleName}' was not found.");
        }
        if (role.IsSystemRole)
        {
            return CommandExecutionResult.Failed(
                "SystemRoleImmutable",
                $"Role '{payload.RoleName}' is a system role; its permission set is frozen.");
        }
        if (role.RowVersion != command.ExpectedVersion)
        {
            return CommandExecutionResult.Failed(
                "RoleVersionConflict",
                $"Expected role version {command.ExpectedVersion}, but current version is {role.RowVersion}.");
        }

        var knownPermissions = new HashSet<string>(
            Contracts.Permissions.All, StringComparer.Ordinal);
        foreach (var permission in payload.Permissions)
        {
            if (!knownPermissions.Contains(permission))
            {
                return CommandExecutionResult.Failed(
                    "UnknownPermission",
                    $"Permission '{permission}' is not part of the permission catalog.");
            }
        }

        var existingClaims = await context.RoleClaims
            .Where(claim => claim.RoleId == role.Id && claim.ClaimType == "permission")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var claim in existingClaims)
        {
            context.RoleClaims.Remove(claim);
        }

        foreach (var permission in payload.Permissions.Distinct(StringComparer.Ordinal))
        {
            context.RoleClaims.Add(new IdentityRoleClaim<Guid>
            {
                RoleId = role.Id,
                ClaimType = "permission",
                ClaimValue = permission,
            });
        }

        role.RowVersion++;
        role.ConcurrencyStamp = Guid.NewGuid().ToString("N");
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }
}
