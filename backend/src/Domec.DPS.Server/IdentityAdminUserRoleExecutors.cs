using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Domec.DPS.Server;

/// <summary>
/// User.Create：管理员新增用户。临时密码 + 强制首登改密 + 初始角色指派；
/// 用户名唯一且创建后不可改名（身份不可变，显示名可维护）。
/// </summary>
internal sealed class UserCreateCommandExecutor(
    IServiceScopeFactory scopeFactory) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.UserCreate;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        UserCreatePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<UserCreatePayload>(command.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidUserCreatePayload", exception.Message);
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.UserName))
        {
            return CommandExecutionResult.Failed("InvalidUserCreatePayload", "userName must not be empty.");
        }
        if (string.IsNullOrWhiteSpace(payload.DisplayName))
        {
            return CommandExecutionResult.Failed("InvalidUserCreatePayload", "displayName must not be empty.");
        }
        if (string.IsNullOrWhiteSpace(payload.TemporaryPassword))
        {
            return CommandExecutionResult.Failed("InvalidUserCreatePayload", "temporaryPassword must not be empty.");
        }

        using var scope = scopeFactory.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
        var context = scope.ServiceProvider.GetRequiredService<DpsIdentityDbContext>();

        var userName = payload.UserName.Trim();
        if (await userManager.FindByNameAsync(userName).ConfigureAwait(false) is not null)
        {
            return CommandExecutionResult.Failed("UserNameConflict", $"User name '{userName}' already exists.");
        }

        foreach (var roleName in payload.RoleNames)
        {
            if (await roleManager.FindByNameAsync(roleName).ConfigureAwait(false) is null)
            {
                return CommandExecutionResult.Failed("RoleNotFound", $"Role '{roleName}' was not found.");
            }
        }

        var user = new DpsUser
        {
            Id = Guid.NewGuid(),
            UserName = userName,
            DisplayName = payload.DisplayName.Trim(),
            CreatedAt = DateTimeOffset.UtcNow,
            RequiresPasswordChange = true,
        };
        var created = await userManager.CreateAsync(user, payload.TemporaryPassword).ConfigureAwait(false);
        if (!created.Succeeded)
        {
            return CommandExecutionResult.Failed(
                "PasswordPolicyRejected",
                string.Join("; ", created.Errors.Select(error => error.Description)));
        }
        if (payload.RoleNames.Count > 0)
        {
            var assigned = await userManager.AddToRolesAsync(user, payload.RoleNames).ConfigureAwait(false);
            if (!assigned.Succeeded)
            {
                return CommandExecutionResult.Failed(
                    "RoleAssignmentFailed",
                    string.Join("; ", assigned.Errors.Select(error => error.Description)));
            }
        }

        _ = context; // 角色写入由 UserManager 在同一 identity.db 完成；此处仅保持依赖显式。
        return CommandExecutionResult.Completed();
    }
}

/// <summary>
/// User.AssignRoles：整体替换用户角色集（乐观并发：expectedVersion 命中 RowVersion）。
/// 不得移除操作者自身的 User.Manage 能力（防止管理面自锁）。
/// </summary>
internal sealed class UserAssignRolesCommandExecutor(
    IServiceScopeFactory scopeFactory) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.UserAssignRoles;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        UserAssignRolesPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<UserAssignRolesPayload>(command.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidAssignRolesPayload", exception.Message);
        }

        if (payload is null || payload.UserId == Guid.Empty)
        {
            return CommandExecutionResult.Failed("InvalidAssignRolesPayload", "userId must identify a target user.");
        }
        if (command.ExpectedVersion is null)
        {
            return CommandExecutionResult.Failed(
                "ExpectedVersionRequired", "expectedVersion is required for role assignment.");
        }

        using var scope = scopeFactory.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
        var context = scope.ServiceProvider.GetRequiredService<DpsIdentityDbContext>();

        var user = await userManager.FindByIdAsync(payload.UserId.ToString("D")).ConfigureAwait(false);
        if (user is null)
        {
            return CommandExecutionResult.Failed("UserNotFound", $"User '{payload.UserId:D}' was not found.");
        }
        if (user.IsDisabled)
        {
            return CommandExecutionResult.Failed(
                "UserAlreadyDisabled", $"User '{payload.UserId:D}' is disabled; role assignment is unavailable.");
        }
        if (user.RowVersion != command.ExpectedVersion.Value)
        {
            return CommandExecutionResult.Failed(
                "UserVersionConflict",
                $"Expected user version {command.ExpectedVersion.Value}, but current version is {user.RowVersion}.");
        }

        foreach (var roleName in payload.RoleNames)
        {
            if (await roleManager.FindByNameAsync(roleName).ConfigureAwait(false) is null)
            {
                return CommandExecutionResult.Failed("RoleNotFound", $"Role '{roleName}' was not found.");
            }
        }

        if (IsSelfPrivilegeRemoval(command.ActorUserId, user, payload.RoleNames, context))
        {
            return CommandExecutionResult.Failed(
                "SelfPrivilegeRemoval",
                "Removing your own User.Manage capability would lock the administration surface.");
        }

        var currentRoles = await userManager.GetRolesAsync(user).ConfigureAwait(false);
        var removed = await userManager.RemoveFromRolesAsync(user, currentRoles).ConfigureAwait(false);
        if (!removed.Succeeded)
        {
            return CommandExecutionResult.Failed(
                "RoleAssignmentFailed",
                string.Join("; ", removed.Errors.Select(error => error.Description)));
        }
        if (payload.RoleNames.Count > 0)
        {
            var assigned = await userManager.AddToRolesAsync(user, payload.RoleNames).ConfigureAwait(false);
            if (!assigned.Succeeded)
            {
                return CommandExecutionResult.Failed(
                    "RoleAssignmentFailed",
                    string.Join("; ", assigned.Errors.Select(error => error.Description)));
            }
        }

        user.RowVersion++;
        await userManager.UpdateAsync(user).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    private static bool IsSelfPrivilegeRemoval(
        string actorUserId,
        DpsUser target,
        IReadOnlyList<string> nextRoleNames,
        DpsIdentityDbContext context)
    {
        if (!Guid.TryParse(actorUserId, out var actorId) || actorId != target.Id)
        {
            return false;
        }
        var managerRoleIds = context.Roles
            .Join(
                context.RoleClaims.Where(claim =>
                    claim.ClaimType == Contracts.Permissions.ClaimType &&
                    claim.ClaimValue == Contracts.Permissions.UserManage),
                role => role.Id,
                claim => claim.RoleId,
                (role, claim) => role.Name)
            .ToArray();
        return !nextRoleNames.Any(roleName => managerRoleIds.Contains(roleName, StringComparer.Ordinal));
    }
}

/// <summary>
/// Role.Create：新增非系统角色（角色名唯一）；权限集创建后由 Role.SavePermissions 配置。
/// </summary>
internal sealed class RoleCreateCommandExecutor(
    IServiceScopeFactory scopeFactory) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.RoleCreate;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        RoleCreatePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<RoleCreatePayload>(command.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidRolePayload", exception.Message);
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.RoleName))
        {
            return CommandExecutionResult.Failed("InvalidRolePayload", "roleName must not be empty.");
        }
        if (string.IsNullOrWhiteSpace(payload.DisplayName))
        {
            return CommandExecutionResult.Failed("InvalidRolePayload", "displayName must not be empty.");
        }

        using var scope = scopeFactory.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
        var roleName = payload.RoleName.Trim();
        if (await roleManager.FindByNameAsync(roleName).ConfigureAwait(false) is not null)
        {
            return CommandExecutionResult.Failed("RoleNameConflict", $"Role '{roleName}' already exists.");
        }

        var created = await roleManager.CreateAsync(new DpsRole
        {
            Name = roleName,
            DisplayName = payload.DisplayName.Trim(),
            IsSystemRole = false,
        }).ConfigureAwait(false);
        if (!created.Succeeded)
        {
            return CommandExecutionResult.Failed(
                "RoleCreateFailed",
                string.Join("; ", created.Errors.Select(error => error.Description)));
        }
        return CommandExecutionResult.Completed();
    }
}
