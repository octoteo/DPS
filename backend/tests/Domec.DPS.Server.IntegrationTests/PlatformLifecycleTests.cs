using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Bootstrap;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Runtime;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class PlatformLifecycleTests
{
    [Fact]
    public async Task IdentityBootstrapSnapshotAndCommand_FormAWorkingSameOriginSlice()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        var anonymousBootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.NotNull(anonymousBootstrap);
        Assert.Null(anonymousBootstrap.CurrentUser);
        Assert.False(anonymousBootstrap.OperationalReady);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);

        const string userName = "operator";
        const string password = "Integration-Passw0rd!";
        await factory.SeedOperatorAsync(userName, password);

        var missingCsrf = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password));
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);

        await SetAntiforgeryAsync(client);
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var bootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.NotNull(bootstrap?.CurrentUser);
        Assert.Contains("Production.Read", bootstrap.CurrentUser.Permissions);
        Assert.Contains("System.Read", bootstrap.CurrentUser.Permissions);
        Assert.True(bootstrap.ServiceReady);
        Assert.False(bootstrap.OperationalReady);

        var snapshotResponse = await client.GetAsync("/api/v1/runtime/snapshot");
        Assert.Equal(HttpStatusCode.OK, snapshotResponse.StatusCode);
        var snapshot = await snapshotResponse.Content.ReadFromJsonAsync<RuntimeSnapshotResponse>();
        Assert.NotNull(snapshot);
        Assert.Equal(RuntimeState.Maintenance, snapshot.RuntimeState);
        Assert.True(snapshot.SnapshotVersion >= 1);

        await SetAntiforgeryAsync(client);
        var commandId = Guid.NewGuid();
        var command = new CommandRequest(
            commandId,
            null,
            null,
            DateTimeOffset.UtcNow,
            JsonSerializer.SerializeToElement(new { probe = "integration" }));
        var acceptedResponse = await client.PostAsJsonAsync("/api/v1/commands/System.Ping", command);
        Assert.Equal(HttpStatusCode.Accepted, acceptedResponse.StatusCode);
        var accepted = await acceptedResponse.Content.ReadFromJsonAsync<CommandAcceptedResponse>();
        Assert.NotNull(accepted);
        Assert.False(accepted.Duplicate);
        Assert.Equal(CommandState.Accepted, accepted.CurrentState);

        var completed = await WaitForTerminalAsync(client, commandId);
        Assert.Equal(CommandState.Completed, completed.State);

        var duplicateResponse = await client.PostAsJsonAsync("/api/v1/commands/System.Ping", command);
        Assert.Equal(HttpStatusCode.Accepted, duplicateResponse.StatusCode);
        var duplicate = await duplicateResponse.Content.ReadFromJsonAsync<CommandAcceptedResponse>();
        Assert.True(duplicate?.Duplicate);
        Assert.Equal(CommandState.Completed, duplicate?.CurrentState);

        var conflictCommand = command with
        {
            Payload = JsonSerializer.SerializeToElement(new { probe = "different" }),
        };
        var conflict = await client.PostAsJsonAsync("/api/v1/commands/System.Ping", conflictCommand);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("default-src 'self'", conflict.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task FirstPasswordChangeBlocksRuntimeAndPermissionPolicies()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        const string userName = "temporary-operator";
        const string password = "Temporary-Passw0rd!";
        await factory.SeedOperatorAsync(userName, password, requiresPasswordChange: true);

        await SetAntiforgeryAsync(client);
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var bootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.NotNull(bootstrap?.CurrentUser);
        Assert.True(bootstrap.CurrentUser.RequiresPasswordChange);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
    }

    [Fact]
    public async Task RealtimeDeliveryFailureDegradesHealthBootstrapAndSnapshot()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRealtimeDeliveryHealthReader>();
            services.AddSingleton<IRealtimeDeliveryHealthReader, UnavailableRealtimeDeliveryHealth>();
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        const string userName = "delivery-health-operator";
        const string password = "Delivery-Health-Passw0rd!";
        await factory.SeedOperatorAsync(userName, password);
        await SetAntiforgeryAsync(client);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password))).StatusCode);

        var bootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.False(bootstrap?.ServiceReady);
        Assert.False(bootstrap?.OperationalReady);
        Assert.Contains("RealtimeDeliveryPublishFailed", bootstrap?.OperationalDisabledReasons ?? []);
        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            (await client.GetAsync("/health/service-ready")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await client.PostAsync("/hubs/runtime/negotiate?negotiateVersion=1", content: null)).StatusCode);

        await SetAntiforgeryAsync(client);
        var blockedCommand = new CommandRequest(
            Guid.NewGuid(),
            null,
            "delivery readiness test",
            DateTimeOffset.UtcNow,
            JsonSerializer.SerializeToElement(new { probe = "delivery-unready" }));
        using var blockedResponse = await client.PostAsJsonAsync(
            "/api/v1/commands/System.Ping",
            blockedCommand);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, blockedResponse.StatusCode);
        using var problem = JsonDocument.Parse(await blockedResponse.Content.ReadAsStringAsync());
        Assert.Equal("RealtimeDeliveryUnavailable", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            "RealtimeDeliveryUnavailable",
            problem.RootElement.GetProperty("disabledReason").GetString());

        var snapshot = await client.GetFromJsonAsync<RuntimeSnapshotResponse>("/api/v1/runtime/snapshot");
        Assert.False(snapshot?.ServiceReady);
        Assert.False(snapshot?.OperationalReady);
        Assert.Contains("RealtimeDeliveryPublishFailed", snapshot?.OperationalDisabledReasons ?? []);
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
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var response = await client.GetAsync($"/api/v1/commands/{commandId:D}");
            response.EnsureSuccessStatusCode();
            var command = await response.Content.ReadFromJsonAsync<CommandStatusResponse>();
            if (command?.State is CommandState.Completed or CommandState.Failed or CommandState.Unknown)
            {
                return command;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException($"Command {commandId} did not reach a terminal state.");
    }

    private sealed class UnavailableRealtimeDeliveryHealth : IRealtimeDeliveryHealthReader
    {
        public RealtimeDeliveryHealth GetStatus() => new(
            false,
            null,
            DateTimeOffset.UtcNow,
            3,
            1,
            false,
            "RealtimeDeliveryPublishFailed");
    }
}
