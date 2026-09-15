using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Contracts.Runtime;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 身份管理命令集成测试（R14-b）：User.ResetPassword 与 Role.SavePermissions 的
/// 高风险门禁、目标态证据与行为闭环。
/// </summary>
public sealed class IdentityAdminCommandTests
{
    private const string AdministratorName = "reset-administrator";
    private const string AdministratorPassword = "Reset-Administrator-Passw0rd!";

    private static async Task<(DpsWebApplicationFactory Factory, HttpClient AdminClient)> CreateWithAdminAsync()
    {
        var factory = new DpsWebApplicationFactory(services =>
        {
            services.AddSingleton<IRuntimeProjectionReader, MaintenanceRuntimeProjectionReader>();
        });
        await factory.SeedOperatorAsync(
            AdministratorName,
            AdministratorPassword,
            includeUserManage: true,
            includeRoleManage: true);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SetAntiforgeryAsync(client);
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(AdministratorName, AdministratorPassword));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await SetAntiforgeryAsync(client);
        using var reauthentication = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(AdministratorPassword));
        Assert.Equal(HttpStatusCode.OK, reauthentication.StatusCode);
        await SetAntiforgeryAsync(client);
        return (factory, client);
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        client.DefaultRequestHeaders.Remove(token!.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }

    private static object CommandBody(
        string reason,
        long? expectedVersion,
        object payload) => new
    {
        commandId = Guid.NewGuid(),
        clientTimestamp = DateTimeOffset.UtcNow,
        expectedVersion,
        reason,
        payload,
    };

    private static object ResetPasswordBody(Guid userId, long? expectedVersion, string temporaryPassword) => new
    {
        commandId = Guid.NewGuid(),
        clientTimestamp = DateTimeOffset.UtcNow,
        expectedVersion,
        reason = "operator reset",
        payload = new UserResetPasswordPayload(userId, temporaryPassword),
    };

    private static readonly string[] SavePermissionsExpected = ["Material.Read", "Production.Read"];

    private static object SavePermissionsBody(string roleName, long expectedVersion, IReadOnlyList<string> permissions) => new
    {
        commandId = Guid.NewGuid(),
        clientTimestamp = DateTimeOffset.UtcNow,
        expectedVersion,
        reason = "permission update",
        payload = new RoleSavePermissionsPayload(roleName, permissions),
    };

    private static async Task<CommandStatusResponse> WaitForTerminalAsync(
        HttpClient client,
        Guid commandId)
    {
        for (var attempt = 0; attempt < 300; attempt++)
        {
            var status = await client.GetFromJsonAsync<CommandStatusResponse>($"/api/v1/commands/{commandId}");
            if (status is not null && status.State is not
                (CommandState.Accepted or CommandState.Executing or CommandState.Requested or CommandState.Validating))
            {
                return status;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"Command {commandId} did not reach a terminal state.");
    }

    [Fact]
    public async Task ResetPassword_requires_user_manage_permission()
    {
        var (factory, operatorClient) = await CreateOperatorWithoutManagePermissionAsync();
        var targetUserId = await factory.SeedOperatorAsync("reset-target-1", "Reset-Target-Passw0rd!");

        using var denied = await operatorClient.PostAsJsonAsync(
            "/api/v1/commands/User.ResetPassword",
            ResetPasswordBody(targetUserId, null, "Temp-Passw0rd-1!"));

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    private static async Task<(DpsWebApplicationFactory Factory, HttpClient OperatorClient)>
        CreateOperatorWithoutManagePermissionAsync()
    {
        var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRuntimeProjectionReader>();
        });
        await factory.SeedOperatorAsync("plain-operator-1", "Plain-Operator-Passw0rd!");
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SetAntiforgeryAsync(client);
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("plain-operator-1", "Plain-Operator-Passw0rd!"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await SetAntiforgeryAsync(client);
        return (factory, client);
    }

    [Fact]
    public async Task ResetPassword_blocks_login_with_old_password_and_forces_password_change()
    {
        var (factory, adminClient) = await CreateWithAdminAsync();
        const string targetName = "reset-target-2";
        const string targetPassword = "Reset-Target2-Passw0rd!";
        const string temporaryPassword = "Temp-Reset2-Passw0rd!";
        var targetUserId = await factory.SeedOperatorAsync(targetName, targetPassword);

        using var accepted = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/User.ResetPassword",
            ResetPasswordBody(targetUserId, null, temporaryPassword));
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var resetReceipt = await accepted.Content.ReadFromJsonAsync<JsonElement>();
        var resetTerminal = await WaitForTerminalAsync(
            adminClient, resetReceipt.GetProperty("commandId").GetGuid());
        Assert.Equal(CommandState.Completed, resetTerminal.State);

        using var targetClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SetAntiforgeryAsync(targetClient);
        using (var oldPasswordLogin = await targetClient.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(targetName, targetPassword)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, oldPasswordLogin.StatusCode);
        }

        await SetAntiforgeryAsync(targetClient);
        using (var temporaryLogin = await targetClient.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(targetName, temporaryPassword)))
        {
            Assert.Equal(HttpStatusCode.OK, temporaryLogin.StatusCode);
        }

        // 首登强制改密：改密前访问受 PasswordChanged 门禁的命令被拒。
        await SetAntiforgeryAsync(targetClient);
        using (var gated = await targetClient.PostAsJsonAsync(
            "/api/v1/auth/lock",
            new { }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, gated.StatusCode);
        }
    }

    [Fact]
    public async Task SavePermissions_replaces_role_permission_set_and_persists()
    {
        var (factory, adminClient) = await CreateWithAdminAsync();
        const string roleName = "custom-edit-role";
        var (_, rowVersion) = await factory.CreateNonSystemRoleAsync(roleName, ["Production.Read"]);
        var roleId = await factory.GetRoleIdAsync(roleName);
        Assert.NotEqual(Guid.Empty, roleId);

        using var accepted = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/Role.SavePermissions",
            SavePermissionsBody(roleName, rowVersion, ["Production.Read", "Material.Read"]));
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var receipt = await accepted.Content.ReadFromJsonAsync<JsonElement>();
        var terminal = await WaitForTerminalAsync(
            adminClient, receipt.GetProperty("commandId").GetGuid());
        Assert.Equal(CommandState.Completed, terminal.State);

        using var scope = factory.Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
        var role = await roleManager.FindByNameAsync(roleName);
        Assert.NotNull(role);
        var claims = await roleManager.GetClaimsAsync(role);
        var permissionClaims = claims
            .Where(claim => claim.Type == "permission")
            .Select(claim => claim.Value)
            .Order()
            .ToArray();
        Assert.Equal(SavePermissionsExpected, permissionClaims);
    }

    [Fact]
    public async Task SavePermissions_rejects_system_role_and_unknown_permission()
    {
        var (factory, adminClient) = await CreateWithAdminAsync();
        const string customRole = "custom-test-role";
        var (_, rowVersion) = await factory.CreateNonSystemRoleAsync(customRole, ["Production.Read"]);

        // 播种系统角色（Administrator）验证冻结行为：拒绝并给出 SystemRoleImmutable。
        using (var scope = factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
            if (await roleManager.FindByNameAsync("Administrator") is null)
            {
                await roleManager.CreateAsync(new DpsRole
                {
                    Name = "Administrator",
                    DisplayName = "Administrator",
                    IsSystemRole = true,
                });
            }
        }

        using var immutable = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/Role.SavePermissions",
            SavePermissionsBody("Administrator", 1, ["Production.Read"]));
        Assert.Equal(HttpStatusCode.Accepted, immutable.StatusCode);
        var immutableReceipt = await immutable.Content.ReadFromJsonAsync<JsonElement>();
        var immutableTerminal = await WaitForTerminalAsync(
            adminClient, immutableReceipt.GetProperty("commandId").GetGuid());
        Assert.Equal(CommandState.Failed, immutableTerminal.State);
        Assert.Equal("SystemRoleImmutable", immutableTerminal.FailureCode);

        using var unknown = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/Role.SavePermissions",
            SavePermissionsBody(customRole, rowVersion, ["Not.A.Permission"]));
        Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
        var unknownReceipt = await unknown.Content.ReadFromJsonAsync<JsonElement>();
        var unknownTerminal = await WaitForTerminalAsync(
            adminClient, unknownReceipt.GetProperty("commandId").GetGuid());
        Assert.Equal(CommandState.Failed, unknownTerminal.State);
        Assert.Equal("UnknownPermission", unknownTerminal.FailureCode);
    }

    [Fact]
    public async Task SavePermissions_version_conflict_is_rejected()
    {
        var (factory, adminClient) = await CreateWithAdminAsync();
        const string roleName = "custom-conflict-role";
        var (_, rowVersion) = await factory.CreateNonSystemRoleAsync(roleName, ["Production.Read"]);
        await factory.GetRoleIdAsync(roleName);

        // 第一次保存推进 RowVersion → 同版本重放触发 RoleVersionConflict。
        using (var first = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/Role.SavePermissions",
            SavePermissionsBody(roleName, rowVersion, ["Production.Read"])))
        {
            Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
            var firstReceipt = await first.Content.ReadFromJsonAsync<JsonElement>();
            var firstTerminal = await WaitForTerminalAsync(
                adminClient, firstReceipt.GetProperty("commandId").GetGuid());
            Assert.Equal(CommandState.Completed, firstTerminal.State);
        }

        using (var replay = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/Role.SavePermissions",
            SavePermissionsBody(roleName, rowVersion, ["Production.Read"])))
        {
            Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
            var replayReceipt = await replay.Content.ReadFromJsonAsync<JsonElement>();
            var replayTerminal = await WaitForTerminalAsync(
                adminClient, replayReceipt.GetProperty("commandId").GetGuid());
            Assert.Equal(CommandState.Failed, replayTerminal.State);
            Assert.Equal("RoleVersionConflict", replayTerminal.FailureCode);
        }
    }


    private static readonly string[] IdentityTestReasons = ["identity-test"];

    [Fact]
    public async Task UserCreate_creates_user_with_temporary_password_and_roles()
    {
        var (factory, adminClient) = await CreateWithAdminAsync();
        await factory.CreateNonSystemRoleAsync("line-operator-role", ["Production.Read"]);

        using var accepted = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/User.Create",
            new
            {
                commandId = Guid.NewGuid(),
                clientTimestamp = DateTimeOffset.UtcNow,
                reason = "new line operator onboarding",
                payload = new UserCreatePayload(
                    "created-operator-1",
                    "新建操作员",
                    "Temp-Create-Passw0rd!",
                    ["line-operator-role"]),
            });
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var receipt = await accepted.Content.ReadFromJsonAsync<JsonElement>();
        var terminal = await WaitForTerminalAsync(adminClient, receipt.GetProperty("commandId").GetGuid());
        Assert.Equal(CommandState.Completed, terminal.State);

        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var created = await userManager.FindByNameAsync("created-operator-1");
        Assert.NotNull(created);
        Assert.True(created!.RequiresPasswordChange);
        var assignedRoles = await userManager.GetRolesAsync(created);
        Assert.Contains("line-operator-role", assignedRoles);
    }

    [Fact]
    public async Task UserCreate_rejects_duplicate_user_name_at_the_gate()
    {
        var (factory, adminClient) = await CreateWithAdminAsync();
        await factory.SeedOperatorAsync("existing-operator", "Existing-Operator-Passw0rd!");

        using var response = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/User.Create",
            new
            {
                commandId = Guid.NewGuid(),
                clientTimestamp = DateTimeOffset.UtcNow,
                reason = "duplicate attempt",
                payload = new UserCreatePayload(
                    "existing-operator",
                    "重复账号",
                    "Temp-Dup-Passw0rd!",
                    []),
            });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("UserNameConflict", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AssignRoles_replaces_role_set_and_advances_row_version()
    {
        var (factory, adminClient) = await CreateWithAdminAsync();
        await factory.CreateNonSystemRoleAsync("assign-target-role", ["Production.Read"]);
        var targetUserId = await factory.SeedOperatorAsync("assign-target-1", "Assign-Target-Passw0rd!");

        long currentVersion;
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<DpsIdentityDbContext>();
            currentVersion = (await context.Users.SingleAsync(user => user.Id == targetUserId)).RowVersion;
        }

        using var accepted = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/User.AssignRoles",
            new
            {
                commandId = Guid.NewGuid(),
                clientTimestamp = DateTimeOffset.UtcNow,
                expectedVersion = currentVersion,
                reason = "assign line operator role",
                payload = new UserAssignRolesPayload(targetUserId, ["assign-target-role"]),
            });
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var receipt = await accepted.Content.ReadFromJsonAsync<JsonElement>();
        var terminal = await WaitForTerminalAsync(adminClient, receipt.GetProperty("commandId").GetGuid());
        Assert.Equal(CommandState.Completed, terminal.State);

        using var verifyScope = factory.Services.CreateScope();
        var userManager = verifyScope.ServiceProvider.GetRequiredService<UserManager<DpsUser>>();
        var updated = await userManager.FindByIdAsync(targetUserId.ToString("D"));
        Assert.NotNull(updated);
        Assert.Equal(currentVersion + 1, updated!.RowVersion);
        var assignedRoles = await userManager.GetRolesAsync(updated);
        Assert.Equal(["assign-target-role"], assignedRoles.ToArray());
    }

    [Fact]
    public async Task AssignRoles_rejects_self_privilege_removal_at_the_gate()
    {
        var (factory, adminClient) = await CreateWithAdminAsync();
        Guid adminId;
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<DpsIdentityDbContext>();
            adminId = (await context.Users.SingleAsync(user => user.UserName == AdministratorName)).Id;
        }

        // 操作者把自己从全部 User.Manage 角色中移除 → 门禁拒绝（管理面自锁保护）。
        using var response = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/User.AssignRoles",
            new
            {
                commandId = Guid.NewGuid(),
                clientTimestamp = DateTimeOffset.UtcNow,
                expectedVersion = 1,
                reason = "self privilege removal attempt",
                payload = new UserAssignRolesPayload(adminId, []),
            });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SelfPrivilegeRemoval", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task RoleCreate_creates_non_system_role_and_rejects_duplicates()
    {
        var (factory, adminClient) = await CreateWithAdminAsync();

        using var accepted = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/Role.Create",
            new
            {
                commandId = Guid.NewGuid(),
                clientTimestamp = DateTimeOffset.UtcNow,
                reason = "create shift-lead role",
                payload = new RoleCreatePayload("shift-lead-role", "班组长"),
            });
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var receipt = await accepted.Content.ReadFromJsonAsync<JsonElement>();
        var terminal = await WaitForTerminalAsync(adminClient, receipt.GetProperty("commandId").GetGuid());
        Assert.Equal(CommandState.Completed, terminal.State);

        using var scope = factory.Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<DpsRole>>();
        var created = await roleManager.FindByNameAsync("shift-lead-role");
        Assert.NotNull(created);
        Assert.False(created!.IsSystemRole);

        using var duplicate = await adminClient.PostAsJsonAsync(
            "/api/v1/commands/Role.Create",
            new
            {
                commandId = Guid.NewGuid(),
                clientTimestamp = DateTimeOffset.UtcNow,
                reason = "duplicate role attempt",
                payload = new RoleCreatePayload("shift-lead-role", "重复角色"),
            });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var problem = await duplicate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("RoleNameConflict", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task UserCreate_requires_user_manage_permission()
    {
        var (_, operatorClient) = await CreateOperatorWithoutManagePermissionAsync();

        using var denied = await operatorClient.PostAsJsonAsync(
            "/api/v1/commands/User.Create",
            new
            {
                commandId = Guid.NewGuid(),
                clientTimestamp = DateTimeOffset.UtcNow,
                reason = "no permission attempt",
                payload = new UserCreatePayload("denied-user", "无权限", "Temp-Denied-Passw0rd!", []),
            });

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    /// <summary>测试替身：Maintenance 模式投影。</summary>
    private sealed class MaintenanceRuntimeProjectionReader : Domec.DPS.Application.Runtime.IRuntimeProjectionReader
    {
        public ValueTask<Domec.DPS.Application.Runtime.RuntimeProjection> GetSnapshotAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new Domec.DPS.Application.Runtime.RuntimeProjection(
                "identity-test-epoch", 1, 0, DateTimeOffset.UtcNow,
                "Unknown", "Maintenance",
                ServiceReady: true, OperationalReady: false,
                IdentityTestReasons, 0, false, Array.Empty<Domec.DPS.Application.Runtime.RuntimeCommandProjection>()));
    }
}
