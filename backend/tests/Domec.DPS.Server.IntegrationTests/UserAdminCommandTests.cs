using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Production;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class UserAdminCommandTests
{
    [Fact]
    public async Task UserDisableRequiresHighRiskGateThenRevokesSessionsAndBlocksLogin()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRuntimeProjectionReader>();
            services.AddSingleton<IRuntimeProjectionReader, MaintenanceRuntimeProjectionReader>();
        });
        const string administratorName = "user-administrator";
        const string administratorPassword = "User-Administrator-Passw0rd!";
        const string targetName = "disabled-target";
        const string targetPassword = "Disabled-Target-Passw0rd!";
        await factory.SeedOperatorAsync(
            administratorName,
            administratorPassword,
            includeUserManage: true);
        await factory.SeedOperatorAsync(targetName, targetPassword);

        using var targetClient = Client(factory);
        await LoginAsync(targetClient, targetName, targetPassword);
        Assert.Contains(await factory.GetSessionsAsync(targetName), session => session.RevokedAt is null);

        using var administratorClient = Client(factory);
        await LoginAsync(administratorClient, administratorName, administratorPassword);
        var users = await administratorClient.GetFromJsonAsync<SystemUsersResponse>("/api/v1/system/users");
        var target = Assert.Single(users!.Items, user => user.UserName == targetName);

        await SetAntiforgeryAsync(administratorClient);
        using (var missingReauthentication = await administratorClient.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.UserDisable}",
            Request(Guid.NewGuid(), "disable compromised account", new UserDisablePayload(target.UserId))))
        {
            Assert.Equal(HttpStatusCode.Forbidden, missingReauthentication.StatusCode);
            var problem = await missingReauthentication.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("RecentReauthenticationRequired", problem.GetProperty("code").GetString());
        }

        using (var reauthentication = await administratorClient.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(administratorPassword)))
        {
            Assert.Equal(HttpStatusCode.OK, reauthentication.StatusCode);
        }

        var commandId = Guid.NewGuid();
        using (var accepted = await administratorClient.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.UserDisable}",
            Request(commandId, "disable compromised account", new UserDisablePayload(target.UserId))))
        {
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        }
        var terminal = await WaitForTerminalAsync(administratorClient, commandId);
        Assert.Equal(CommandState.Completed, terminal.State);

        Assert.All(await factory.GetSessionsAsync(targetName), session => Assert.NotNull(session.RevokedAt));
        var targetBootstrap = await targetClient.GetFromJsonAsync<Domec.DPS.Contracts.Bootstrap.BootstrapResponse>(
            "/api/v1/bootstrap");
        Assert.Null(targetBootstrap!.CurrentUser);

        await SetAntiforgeryAsync(targetClient);
        using var disabledLogin = await targetClient.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(targetName, targetPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, disabledLogin.StatusCode);

        var refreshedUsers = await administratorClient.GetFromJsonAsync<SystemUsersResponse>("/api/v1/system/users");
        Assert.True(Assert.Single(refreshedUsers!.Items, user => user.UserId == target.UserId).IsDisabled);
    }

    [Fact]
    public async Task UserDisableRejectsSelfTargetBeforeCommandAcceptance()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRuntimeProjectionReader>();
            services.AddSingleton<IRuntimeProjectionReader, MaintenanceRuntimeProjectionReader>();
        });
        const string administratorName = "self-disable-administrator";
        const string administratorPassword = "Self-Disable-Administrator-Passw0rd!";
        await factory.SeedOperatorAsync(
            administratorName,
            administratorPassword,
            includeUserManage: true);
        using var client = Client(factory);
        await LoginAsync(client, administratorName, administratorPassword);
        var users = await client.GetFromJsonAsync<SystemUsersResponse>("/api/v1/system/users");
        var administrator = Assert.Single(users!.Items, user => user.UserName == administratorName);
        await SetAntiforgeryAsync(client);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync(
                "/api/v1/auth/reauthenticate",
                new ReauthenticateRequest(administratorPassword))).StatusCode);

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.UserDisable}",
            Request(Guid.NewGuid(), "attempt self disable", new UserDisablePayload(administrator.UserId)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SelfDisableNotAllowed", problem.GetProperty("code").GetString());
    }

    private static CommandRequest Request<T>(Guid commandId, string reason, T payload) => new(
        commandId,
        ExpectedVersion: null,
        reason,
        DateTimeOffset.UtcNow,
        JsonSerializer.SerializeToElement(payload));

    private static HttpClient Client(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        await SetAntiforgeryAsync(client);
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(userName, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }

    private static async Task<CommandStatusResponse> WaitForTerminalAsync(HttpClient client, Guid commandId)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var status = await client.GetFromJsonAsync<CommandStatusResponse>($"/api/v1/commands/{commandId:D}");
            if (status?.State is CommandState.Completed or CommandState.Failed or CommandState.Unknown)
            {
                return status;
            }
            await Task.Delay(10);
        }
        throw new TimeoutException($"Command {commandId:D} did not reach a terminal state.");
    }

    private sealed class MaintenanceRuntimeProjectionReader : IRuntimeProjectionReader
    {
        public ValueTask<RuntimeProjection> GetSnapshotAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new RuntimeProjection(
                "11111111-2222-3333-4444-555555555555",
                1,
                0,
                DateTimeOffset.UtcNow,
                "Manual",
                "Maintenance",
                ServiceReady: true,
                OperationalReady: false,
                ["TODO_SITE_CONFIRMATION"],
                0,
                false,
                []));
    }
}
