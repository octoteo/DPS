using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Capabilities;
using Domec.DPS.Contracts.Commands;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class CapabilityApiTests
{
    [Fact]
    public async Task CapabilityQueryDraftAndActivationGatesFailClosed()
    {
        using var factory = new DpsWebApplicationFactory();
        using var anonymous = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/v1/system/capabilities")).StatusCode);

        const string userName = "capability-engineer";
        const string password = "Capability-Engineer-Passw0rd!";
        await factory.SeedOperatorAsync(
            userName,
            password,
            includeProductionRead: false,
            includeSystemRead: true,
            includeSystemConfigure: true,
            includeCapabilityActivate: true);
        using var client = Client(factory);
        await LoginAsync(client, userName, password);

        var initial = await client.GetFromJsonAsync<CapabilityOverviewResponse>("/api/v1/system/capabilities");
        Assert.NotNull(initial);
        Assert.Null(initial.ActiveMechanical);
        Assert.Null(initial.ActiveOperational);
        Assert.Contains("ACTIVE_OPERATIONAL_CAPABILITY_NOT_CONFIGURED", initial.Impact.DisabledReasons);

        await SetAntiforgeryAsync(client);
        var mechanicalPayload = Draft(CapabilityScope.Mechanical);
        using (var missingReason = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CapabilitySaveDraft}",
            Request(Guid.NewGuid(), null, null, mechanicalPayload)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);
            Assert.Equal("CommandReasonRequired", await ProblemCodeAsync(missingReason));
        }

        var saveId = Guid.NewGuid();
        using (var saved = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CapabilitySaveDraft}",
            Request(saveId, null, "test mechanical envelope", mechanicalPayload)))
        {
            Assert.Equal(HttpStatusCode.Accepted, saved.StatusCode);
        }
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, saveId)).State);

        var afterSave = await client.GetFromJsonAsync<CapabilityOverviewResponse>("/api/v1/system/capabilities");
        var mechanicalDraft = Assert.Single(afterSave!.Profiles);
        Assert.Equal(CapabilityLifecycle.Draft, mechanicalDraft.Lifecycle);

        var operationalId = Guid.NewGuid();
        using (var operational = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CapabilitySaveDraft}",
            Request(operationalId, null, "test operational profile", Draft(CapabilityScope.Operational))))
        {
            Assert.Equal(HttpStatusCode.Conflict, operational.StatusCode);
            Assert.Equal("ActiveMechanicalCapabilityRequired", await ProblemCodeAsync(operational));
        }

        using (var noReauthentication = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CapabilityActivate}",
            Request(Guid.NewGuid(), mechanicalDraft.Version, "activate test profile",
                new CapabilityActivatePayload(mechanicalDraft.Id))))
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
        using var wrongMode = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CapabilityActivate}",
            Request(Guid.NewGuid(), mechanicalDraft.Version, "activate test profile",
                new CapabilityActivatePayload(mechanicalDraft.Id)));
        Assert.Equal(HttpStatusCode.Conflict, wrongMode.StatusCode);
        Assert.Equal("OperatingModeNotAllowed", await ProblemCodeAsync(wrongMode));
    }

    private static CapabilitySaveDraftPayload Draft(CapabilityScope scope) => new(
        null, scope, DimensionPolicy.NormalizedHorizontalSides,
        100, 500, 80, 400, 50, 300);

    private static CommandRequest Request<T>(
        Guid commandId,
        long? expectedVersion,
        string? reason,
        T payload) => new(
            commandId,
            expectedVersion,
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
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password))).StatusCode);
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
            if (status?.State is CommandState.Completed or CommandState.Failed or CommandState.Unknown) return status;
            await Task.Delay(10);
        }
        throw new TimeoutException($"Command {commandId} did not reach a terminal state.");
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.GetProperty("code").GetString();
    }
}
