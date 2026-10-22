using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Domain.Recipes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class ProductionApiTests
{
    [Fact]
    public async Task New_production_bindings_reject_old_rule_snapshots_and_preserve_history()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRuntimeProjectionReader>();
            services.AddSingleton<IRuntimeProjectionReader, ManualRuntimeProjectionReader>();
        });
        var recipe = await SeedPublishedRecipeAsync(factory, "recipe-rules/1.0.0");
        const string user = "old-rule-planner"; const string password = "Old-Rule-Planner-Passw0rd!";
        await factory.SeedOperatorAsync(user, password, includeBatchRead: true, includeBatchEdit: true, includePalletRead: true, includePalletChange: true);
        using var client = Client(factory); await LoginAsync(client, user, password); await SetAntiforgeryAsync(client);
        using var batch = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.BatchCreate}", Request(Guid.NewGuid(), null, null, new BatchCreatePayload("OLD-RULE", recipe.Id, 100, "Manual")));
        Assert.Equal(HttpStatusCode.Conflict, batch.StatusCode);
        using var batchProblem = JsonDocument.Parse(await batch.Content.ReadAsStringAsync());
        Assert.Equal("RecipeRuleSetRevalidationRequired", batchProblem.RootElement.GetProperty("code").GetString());
        var station = await client.GetFromJsonAsync<PalletStationResponse>("/api/v1/pallet-stations/P01");
        using var cycle = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.PalletStartCycle}", Request(Guid.NewGuid(), station!.StateVersion, null, new PalletStartCyclePayload("P01", recipe.Id, null)));
        Assert.Equal(HttpStatusCode.Conflict, cycle.StatusCode);
        using var cycleProblem = JsonDocument.Parse(await cycle.Content.ReadAsStringAsync());
        Assert.Equal("RecipeRuleSetRevalidationRequired", cycleProblem.RootElement.GetProperty("code").GetString());
        var batches = await client.GetFromJsonAsync<BatchPageResponse>("/api/v1/batches");
        Assert.Empty(batches!.Items);
        using var scope = factory.Services.CreateScope();
        var persisted = await scope.ServiceProvider.GetRequiredService<IRecipeRepository>().FindAsync(recipe.Id, CancellationToken.None);
        Assert.Equal(recipe.ContentHash, persisted!.ContentHash);
        Assert.Equal("recipe-rules/1.0.0", persisted.Publication!.RuleSetVersion);
    }

    [Fact]
    public async Task Batch_and_pallet_commands_publish_authoritative_query_projections()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRuntimeProjectionReader>();
            services.AddSingleton<IRuntimeProjectionReader, ManualRuntimeProjectionReader>();
        });
        using var anonymous = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/batches")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/pallet-stations")).StatusCode);

        var recipe = await SeedPublishedRecipeAsync(factory);
        const string userName = "production-planner";
        const string password = "Production-Planner-Passw0rd!";
        await factory.SeedOperatorAsync(
            userName,
            password,
            includeProductionRead: false,
            includeSystemRead: false,
            includeBatchRead: true,
            includeBatchEdit: true,
            includePalletRead: true,
            includePalletChange: true);
        using var client = Client(factory);
        await LoginAsync(client, userName, password);
        await SetAntiforgeryAsync(client);

        await SubmitAndWaitAsync(
            client,
            CommandTypes.BatchCreate,
            null,
            null,
            new BatchCreatePayload("BATCH-API-001", recipe.Id, 100, "Manual"));
        var batches = await client.GetFromJsonAsync<BatchPageResponse>("/api/v1/batches?page=1&pageSize=20");
        var batch = Assert.Single(batches!.Items);
        Assert.Equal(BatchStatus.Planned, batch.Status);
        Assert.Equal(recipe.Id, batch.Recipe.RecipeVersionId);
        Assert.Equal(recipe.ContentHash, batch.Recipe.ContentHash);

        await SubmitAndWaitAsync(
            client,
            CommandTypes.BatchStart,
            batch.Version,
            null,
            new BatchStartPayload(batch.BatchId));
        var active = await client.GetFromJsonAsync<BatchResponse>($"/api/v1/batches/{batch.BatchId:D}");
        Assert.Equal(BatchStatus.Active, active!.Status);

        var stations = await client.GetFromJsonAsync<PalletStationPageResponse>("/api/v1/pallet-stations");
        Assert.Equal(20, stations!.Items.Count);
        var station = Assert.Single(stations.Items, item => item.PalletStationId == "P01");
        await SubmitAndWaitAsync(
            client,
            CommandTypes.PalletStartCycle,
            station.StateVersion,
            null,
            new PalletStartCyclePayload("P01", recipe.Id, batch.BatchId));

        var activeStation = await client.GetFromJsonAsync<PalletStationResponse>("/api/v1/pallet-stations/P01");
        Assert.Equal(PalletStationState.Active, activeStation!.State);
        Assert.Equal(batch.BatchId, activeStation.CurrentCycle!.BatchId);
        Assert.Equal(recipe.Id, activeStation.CurrentCycle.RecipeVersionId);
        Assert.Equal(recipe.ContentHash, activeStation.CurrentCycle.Recipe.ContentHash);

        using (var reauthenticate = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(password)))
        {
            Assert.Equal(HttpStatusCode.OK, reauthenticate.StatusCode);
        }
        await SubmitAndWaitAsync(
            client,
            CommandTypes.PalletRequestClear,
            activeStation.StateVersion,
            "planned pallet change",
            new PalletRequestClearPayload("P01"));
        var clearing = await client.GetFromJsonAsync<PalletStationResponse>("/api/v1/pallet-stations/P01");
        Assert.Equal(PalletStationState.Clearing, clearing!.State);

        using var confirm = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletConfirmCleared}",
            Request(
                Guid.NewGuid(),
                clearing.StateVersion,
                "physical pallet removed",
                new PalletConfirmClearedPayload("P01", true, "ClientReportedSucceeded")));
        Assert.Equal(HttpStatusCode.Conflict, confirm.StatusCode);
        var problem = await confirm.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PalletClearDeviceEvidenceUnavailable", problem.GetProperty("code").GetString());
    }

    private static async Task<RecipeVersion> SeedPublishedRecipeAsync(DpsWebApplicationFactory factory, string? ruleSetVersion = null)
    {
        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IRecipeRepository>();
        var clock = scope.ServiceProvider.GetRequiredService<IRuntimeVersionClock>();
        var now = DateTimeOffset.UtcNow;
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-PRODUCTION-API",
            "Production API recipe",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", [new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 2));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-API", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packagingId, 1, "PKG-API", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "test", now);
        await repository.SaveDraftAsync(recipe, null, Cursor(clock), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, now);
        await repository.SaveDraftAsync(recipe, 1, Cursor(clock), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, now);
        await repository.SaveDraftAsync(recipe, 2, Cursor(clock), CancellationToken.None);
        recipe.Publish(RecipeCompiler.Compile(definition, dependencies, constraints, ruleSetVersion ?? RecipeGeometry.RuleSetVersion),
            "test", "verified", now);
        await repository.PublishAsync(recipe, 3, Cursor(clock), CancellationToken.None);
        return recipe;
    }

    private static RuntimeEventCursor Cursor(IRuntimeVersionClock clock)
    {
        var (snapshotVersion, streamSequence) = clock.Advance();
        return new RuntimeEventCursor(clock.ServerEpoch, snapshotVersion, streamSequence);
    }

    private static CommandRequest Request<T>(Guid commandId, long? expectedVersion, string? reason, T payload) => new(
        commandId,
        expectedVersion,
        reason,
        DateTimeOffset.UtcNow,
        JsonSerializer.SerializeToElement(payload));

    private static async Task SubmitAndWaitAsync<T>(
        HttpClient client,
        string commandType,
        long? expectedVersion,
        string? reason,
        T payload)
    {
        var commandId = Guid.NewGuid();
        using var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{commandType}",
            Request(commandId, expectedVersion, reason, payload));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var terminal = await WaitForTerminalAsync(client, commandId);
        Assert.Equal(CommandState.Completed, terminal.State);
    }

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

    private sealed class ManualRuntimeProjectionReader : IRuntimeProjectionReader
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
