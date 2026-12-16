using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Materials;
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
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Station_registration_presence_and_published_recipe_are_authoritative(bool legacyRecipe)
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRuntimeProjectionReader>();
            services.AddSingleton<IRuntimeProjectionReader, ManualRuntimeProjectionReader>();
        });
        using var anonymous = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/pallet-stations")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/pallet-cycles/completed")).StatusCode);
        var recipe = await SeedPublishedRecipeAsync(factory, legacyRecipe ? "recipe-rules/1.0.0" : null);
        const string user = "production-planner";
        const string password = "Production-Planner-Passw0rd!";
        await factory.SeedOperatorAsync(user, password, includePalletChange: true);
        using var client = Client(factory);
        await LoginAsync(client, user, password);
        await SetAntiforgeryAsync(client);

        const string path = "/api/v1/pallet-stations/C101";
        var activePalletId = await SeedActivePalletAsync(factory, "PLT-API-1210");
        // 路线 A：工位必须在登记时就绑定托盘，否则开工会被 PalletStationPalletBindingRequired 拒绝。
        await SubmitAndWaitAsync(client, CommandTypes.StationRegister, null, null,
            new StationConfigPayload("C101", PalletRouteDomain.ManualOrAgv, "C区", 21, true, PalletDispatchMode.Auto, null, activePalletId));
        var station = (await client.GetFromJsonAsync<PalletStationResponse>(path))!;
        Assert.False(station.IsPalletPresent);
        Assert.Null(station.PlcIndex);
        var start = new PalletStartCyclePayload("C101", "FG-API", activePalletId);
        using var blocked = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.PalletStartCycle}",
            Request(Guid.NewGuid(), station.StateVersion, null, start));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);

        using (var reauthenticate = await client.PostAsJsonAsync("/api/v1/auth/reauthenticate", new ReauthenticateRequest(password)))
            Assert.Equal(HttpStatusCode.OK, reauthenticate.StatusCode);
        await SubmitAndWaitAsync(client, CommandTypes.StationSetPalletPresence, station.StateVersion, "人工确认空盘在位",
            new StationSetPalletPresencePayload("C101", true));
        station = (await client.GetFromJsonAsync<PalletStationResponse>(path))!;
        Assert.True(station.IsPalletPresent);
        Assert.Null(station.ObservedPalletPresent);
        var observationStore = factory.Services.GetRequiredService<IPalletPresenceObservationStore>();
        observationStore.Record("C101", true, TimeProvider.System.GetUtcNow());
        station = (await client.GetFromJsonAsync<PalletStationResponse>(path))!;
        Assert.True(station.ObservedPalletPresent);
        observationStore.Record("C101", false, TimeProvider.System.GetUtcNow());
        station = (await client.GetFromJsonAsync<PalletStationResponse>(path))!;
        Assert.False(station.ObservedPalletPresent);
        Assert.True(station.IsPalletPresent);
        if (legacyRecipe)
        {
            var id = Guid.NewGuid();
            using var reply = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.PalletStartCycle}",
                Request(id, station.StateVersion, null, start));
            Assert.Equal(HttpStatusCode.Accepted, reply.StatusCode);
            var failed = await WaitForTerminalAsync(client, id);
            Assert.Equal(CommandState.Failed, failed.State);
            Assert.Equal("RecipeRuleSetRevalidationRequired", failed.FailureCode);
            using var scope = factory.Services.CreateScope();
            var persisted = await scope.ServiceProvider.GetRequiredService<IRecipeRepository>().FindAsync(recipe.Id, CancellationToken.None);
            Assert.Equal(recipe.ContentHash, persisted!.ContentHash);
            return;
        }

        await SubmitAndWaitAsync(client, CommandTypes.PalletStartCycle, station.StateVersion, null, start);
        var active = (await client.GetFromJsonAsync<PalletStationResponse>(path))!;
        Assert.Equal(PalletStationState.Active, active.State);
        Assert.Equal("FG-API", active.CurrentCycle!.FinishedMaterialCode);
        Assert.Equal("PLT-API-1210", active.CurrentCycle.PalletCode);
        Assert.Matches("^PO\\d{12}$", active.CurrentCycle.DocumentNo);
        Assert.Equal(recipe.Id, active.CurrentCycle.RecipeVersionId);
        Assert.Equal(recipe.ContentHash, active.CurrentCycle.Recipe.ContentHash);
        Assert.NotEmpty(active.CurrentCycle.Recipe.Positions);
        var summary = await client.GetFromJsonAsync<PalletStationPageResponse>("/api/v1/pallet-stations?search=C101");
        Assert.Empty(Assert.Single(summary!.Items).CurrentCycle!.Recipe.Positions);

        var orderPage = await client.GetFromJsonAsync<ProductionOrderPageResponse>(
            $"/api/v1/production-orders?businessDate={active.CurrentCycle.BusinessDate}&palletId={activePalletId}");
        var order = Assert.Single(orderPage!.Items);
        Assert.Equal(active.CurrentCycle.DocumentNo, order.DocumentNo);
        Assert.Equal("PLT-API-1210", order.PalletCode);

        using (var reauthenticate = await client.PostAsJsonAsync("/api/v1/auth/reauthenticate", new ReauthenticateRequest(password)))
            Assert.Equal(HttpStatusCode.OK, reauthenticate.StatusCode);
        await SubmitAndWaitAsync(client, CommandTypes.PalletRequestClear, active.StateVersion,
            "计划出垛", new PalletRequestClearPayload("C101"));
        var clearing = (await client.GetFromJsonAsync<PalletStationResponse>(path))!;
        Assert.Equal(PalletStationState.Clearing, clearing.State);
        await SubmitAndWaitAsync(client, CommandTypes.PalletConfirmCleared, clearing.StateVersion,
            "人工工位托盘已移走", new PalletConfirmClearedPayload("C101", true, "现场确认"));
        var cleared = (await client.GetFromJsonAsync<PalletStationResponse>(path))!;
        Assert.Equal(PalletStationState.Empty, cleared.State);
        Assert.False(cleared.IsPalletPresent);
    }

    private static async Task<Guid> SeedActivePalletAsync(DpsWebApplicationFactory factory, string code)
    {
        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IPalletRepository>();
        var pallet = Domec.DPS.Domain.Pallets.Pallet.Create(
            Guid.NewGuid(),
            code,
            "集成测试托盘",
            "A",
            Domec.DPS.Domain.Pallets.PalletStatus.Active,
            1200m,
            1000m,
            150m,
            1500m,
            2000m,
            null,
            DateTimeOffset.UtcNow);
        await repository.SaveAsync(pallet, null, CancellationToken.None);
        return pallet.Id;
    }

    private static async Task<RecipeVersion> SeedPublishedRecipeAsync(DpsWebApplicationFactory factory, string? ruleSetVersion = null)
    {
        return await SeedOrderMaterialAsync(factory.Services, ruleSetVersion);
    }

    internal static async Task<RecipeVersion> SeedOrderMaterialAsync(IServiceProvider services, string? ruleSetVersion = null, int layers = 2)
    {
        using var scope = services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IRecipeRepository>();
        var clock = scope.ServiceProvider.GetRequiredService<IRuntimeVersionClock>();
        var now = DateTimeOffset.UtcNow;
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var materials = scope.ServiceProvider.GetRequiredService<IMaterialRepository>();
        var bom = scope.ServiceProvider.GetRequiredService<IMaterialBomRepository>();
        var finished = Material.Create(finishedId, "FG-API", "成品", MaterialKind.FinishedGoods, MaterialStatus.Active,
            null, null, null, "set", null, null, null, false, null, now);
        var packaging = Material.Create(packagingId, "PKG-API", "纸箱", MaterialKind.Packaging, MaterialStatus.Active,
            400, 300, 250, "piece", null, null, 1m, true, null, now, capabilityValidated: true);
        await materials.SaveAsync(finished, null, CancellationToken.None);
        await materials.SaveAsync(packaging, null, CancellationToken.None);
        var header = MaterialBomHeader.Create(Guid.NewGuid(), "API-BOM", packaging, true, null, "test", now);
        await bom.SaveHeaderAsync(header, null, "Created", Cursor(clock), CancellationToken.None);
        var item = MaterialBomItem.Create(Guid.NewGuid(), header.Id, finished, packaging.Status, 1, 10m, 9m, true, null, now);
        await bom.SaveItemAsync(item, null, header, null, null, "Created", Cursor(clock), CancellationToken.None);
        var definition = new RecipeDefinition(
            "RCP-PRODUCTION-API",
            "Production API recipe",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", [new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, layers));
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
