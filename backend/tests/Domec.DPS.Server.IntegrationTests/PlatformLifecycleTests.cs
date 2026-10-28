using Domec.DPS.Contracts.System;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Contracts;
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
            (await client.PostAsync("/hubs/dps/negotiate?negotiateVersion=1", content: null)).StatusCode);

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

    [Fact]
    public async Task CommandGateRejectsMissingAtomicPermissionWithProblemDetails()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        const string userName = "production-reader";
        const string password = "Production-Reader-Passw0rd!";
        await factory.SeedOperatorAsync(
            userName,
            password,
            includeProductionRead: true,
            includeSystemRead: false);
        await SetAntiforgeryAsync(client);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password))).StatusCode);
        await SetAntiforgeryAsync(client);

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.SystemPing}",
            Command(Guid.NewGuid(), reason: null, expectedVersion: null));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("PermissionDenied", problem.RootElement.GetProperty("code").GetString());
        Assert.Contains(
            Permissions.SystemRead,
            problem.RootElement.GetProperty("disabledReason").GetString(),
            StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(
            problem.RootElement.GetProperty("correlationId").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(
            problem.RootElement.GetProperty("recoveryHint").GetString()));
    }

    [Fact]
    public async Task DirectApiHighRiskCommandRequiresReauthenticationReasonAndExpectedVersion()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<ICommandGatePolicyCatalog>();
            services.AddSingleton<ICommandGatePolicyCatalog, HighRiskPingPolicyCatalog>();
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        const string userName = "high-risk-operator";
        const string password = "High-Risk-Operator-Passw0rd!";
        await factory.SeedOperatorAsync(userName, password);
        await SetAntiforgeryAsync(client);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password))).StatusCode);
        await SetAntiforgeryAsync(client);
        var commandId = Guid.NewGuid();

        using (var noReauthentication = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.SystemPing}",
            Command(commandId, "approved maintenance", expectedVersion: 1)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noReauthentication.StatusCode);
            Assert.Equal("RecentReauthenticationRequired", await ProblemCodeAsync(noReauthentication));
        }

        using (var reauthenticate = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(password)))
        {
            Assert.Equal(HttpStatusCode.OK, reauthenticate.StatusCode);
        }
        await SetAntiforgeryAsync(client);

        using (var noReason = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.SystemPing}",
            Command(commandId, reason: null, expectedVersion: 1)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
            Assert.Equal("CommandReasonRequired", await ProblemCodeAsync(noReason));
        }

        using (var noExpectedVersion = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.SystemPing}",
            Command(commandId, "approved maintenance", expectedVersion: null)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noExpectedVersion.StatusCode);
            Assert.Equal("ExpectedVersionRequired", await ProblemCodeAsync(noExpectedVersion));
        }

        using var accepted = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.SystemPing}",
            Command(commandId, "approved maintenance", expectedVersion: 1));
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
    }

    [Fact]
    public async Task DirectApiTargetEvidenceGateFailsClosedWithoutFeatureEvidence()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<ICommandGatePolicyCatalog>();
            services.AddSingleton<ICommandGatePolicyCatalog, EvidenceRequiredPingPolicyCatalog>();
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        const string userName = "evidence-gate-operator";
        const string password = "Evidence-Gate-Operator-Passw0rd!";
        await factory.SeedOperatorAsync(userName, password);
        await SetAntiforgeryAsync(client);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password))).StatusCode);
        await SetAntiforgeryAsync(client);
        var commandId = Guid.NewGuid();

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.SystemPing}",
            Command(commandId, reason: null, expectedVersion: null));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("DeviceEvidenceNotReady", await ProblemCodeAsync(response));
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/v1/commands/{commandId:D}")).StatusCode);
    }

    [Fact]
    public async Task DirectApiUsesFeatureEvidenceProviderBeforeAcceptingACommand()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<ICommandGatePolicyCatalog>();
            services.AddSingleton<ICommandGatePolicyCatalog, EvidenceRequiredPingPolicyCatalog>();
            services.AddScoped<ICommandTargetGateEvidenceProvider, SuccessfulPingEvidenceProvider>();
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        const string userName = "evidence-provider-operator";
        const string password = "Evidence-Provider-Operator-Passw0rd!";
        await factory.SeedOperatorAsync(userName, password);
        await SetAntiforgeryAsync(client);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password))).StatusCode);
        await SetAntiforgeryAsync(client);
        var commandId = Guid.NewGuid();

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.SystemPing}",
            Command(commandId, reason: null, expectedVersion: null));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, commandId)).State);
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

    private static CommandRequest Command(Guid commandId, string? reason, long? expectedVersion) => new(
        commandId,
        expectedVersion,
        reason,
        DateTimeOffset.UtcNow,
        JsonSerializer.SerializeToElement(new { probe = "command-gate" }));

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.GetProperty("code").GetString();
    }

    private sealed class HighRiskPingPolicyCatalog : ICommandGatePolicyCatalog
    {
        private static readonly CommandGatePolicy Policy = new(
            CommandTypes.SystemPing,
            Permissions.SystemRead,
            CommandRiskLevel.High,
            RequiresRecentReauthentication: true,
            RequiresReason: true,
            RequiresExpectedVersion: true,
            RequiresServiceReady: true,
            RequiresOperationalReady: false,
            RequiresGoodFreshDeviceEvidence: false,
            RequiresTargetStateEvidence: false,
            new HashSet<string>(["Unknown"], StringComparer.Ordinal),
            new HashSet<string>(["Maintenance"], StringComparer.Ordinal));

        public IReadOnlyCollection<CommandGatePolicy> All { get; } = [Policy];

        public bool TryGet(string commandType, out CommandGatePolicy policy)
        {
            policy = Policy;
            return string.Equals(commandType, CommandTypes.SystemPing, StringComparison.Ordinal);
        }
    }

    private sealed class EvidenceRequiredPingPolicyCatalog : ICommandGatePolicyCatalog
    {
        private static readonly CommandGatePolicy Policy = new(
            CommandTypes.SystemPing,
            Permissions.SystemRead,
            CommandRiskLevel.Standard,
            RequiresRecentReauthentication: false,
            RequiresReason: false,
            RequiresExpectedVersion: false,
            RequiresServiceReady: true,
            RequiresOperationalReady: false,
            RequiresGoodFreshDeviceEvidence: true,
            RequiresTargetStateEvidence: true,
            new HashSet<string>(["Unknown"], StringComparer.Ordinal),
            new HashSet<string>(["Maintenance"], StringComparer.Ordinal));

        public IReadOnlyCollection<CommandGatePolicy> All { get; } = [Policy];

        public bool TryGet(string commandType, out CommandGatePolicy policy)
        {
            policy = Policy;
            return string.Equals(commandType, CommandTypes.SystemPing, StringComparison.Ordinal);
        }
    }

    private sealed class SuccessfulPingEvidenceProvider : ICommandTargetGateEvidenceProvider
    {
        public string CommandType => CommandTypes.SystemPing;

        public ValueTask<CommandTargetGateEvidence> EvaluateAsync(
            CommandTargetGateRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(CommandTypes.SystemPing, request.CommandType);
            Assert.False(string.IsNullOrWhiteSpace(request.PayloadJson));
            Assert.False(string.IsNullOrWhiteSpace(request.ActorUserId));
            return ValueTask.FromResult(new CommandTargetGateEvidence(
                GoodFreshDeviceEvidence: true,
                TargetStateEvidence: true));
        }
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

    [Fact]
    public async Task ExitKiosk_AcceptsAnonymousRequest_AndReturnsSuccess()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/v1/system/exit-kiosk", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<ExitKioskResponse>();
        Assert.NotNull(payload);
        Assert.True(payload.Success);
        Assert.Contains("触控全屏", payload.Message);
    }

    [Fact]
    public async Task OpenKeyboard_AcceptsAnonymousRequest_AndReturnsSuccess()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/v1/system/open-keyboard", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<OpenKeyboardResponse>();
        Assert.NotNull(payload);
        Assert.True(payload.Success);
        Assert.Contains("键盘", payload.Message);
    }
}