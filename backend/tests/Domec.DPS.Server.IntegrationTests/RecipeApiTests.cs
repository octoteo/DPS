using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Capabilities;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Recipes;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Materials;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Domec.DPS.Runtime.Recipes;
using DomainCapabilityScope = Domec.DPS.Domain.Capabilities.CapabilityScope;
using DomainDimensionPolicy = Domec.DPS.Domain.Capabilities.DimensionPolicy;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class RecipeApiTests
{
    [Fact]
    public async Task RecipeLifecyclePublishesFrozenSnapshotAndPreservesImmutableRevision()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRuntimeProjectionReader>();
            services.AddSingleton<IRuntimeProjectionReader, ManualRuntimeProjectionReader>();
        });
        using var anonymous = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/recipes")).StatusCode);

        var dependencies = await SeedDependenciesAsync(factory);

        const string readerName = "recipe-reader";
        const string readerPassword = "Recipe-Reader-Passw0rd!";
        await factory.SeedOperatorAsync(
            readerName,
            readerPassword,
            includeProductionRead: false,
            includeSystemRead: false,
            includeRecipeRead: true);
        using var reader = Client(factory);
        await LoginAsync(reader, readerName, readerPassword);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/v1/recipes?page=1&pageSize=20")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reader.GetAsync($"/api/v1/recipes/layout-candidates?packagingMaterialId={dependencies.PackagingId:D}")).StatusCode);
        await SetAntiforgeryAsync(reader);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reader.PostAsJsonAsync(
                $"/api/v1/commands/{CommandTypes.RecipeSaveDraft}",
                Request(Guid.NewGuid(), null, null, Draft(dependencies, RecipeLifecycle.Draft)))).StatusCode);

        const string editorName = "recipe-engineer";
        const string editorPassword = "Recipe-Engineer-Passw0rd!";
        await factory.SeedOperatorAsync(
            editorName,
            editorPassword,
            includeProductionRead: false,
            includeSystemRead: false,
            includeMaterialEdit: true,
            includeRecipeRead: true,
            includeRecipeEdit: true,
            includeRecipePublish: true);
        using var editor = Client(factory);
        await LoginAsync(editor, editorName, editorPassword);
        await SetAntiforgeryAsync(editor);

        var candidates = await editor.GetFromJsonAsync<AutoLayoutResponse>(
            $"/api/v1/recipes/layout-candidates?packagingMaterialId={dependencies.PackagingId:D}&gapMm=5&labelFace=Front");
        Assert.NotNull(candidates);
        Assert.Equal(dependencies.PackagingId, candidates.PackagingMaterialId);
        Assert.True(candidates.Candidates.Count >= 2);
        Assert.Equal(
            candidates.Candidates.OrderByDescending(item => item.BoxCount).ThenBy(item => item.Key, StringComparer.Ordinal)
                .Select(item => item.Key),
            candidates.Candidates.Select(item => item.Key));

        // 验证 targetBoxesPerLayer=0（自动转义为 null 自由最大化求解）与 enforceOutwardLabels=true 透传
        var candidatesOutward = await editor.GetFromJsonAsync<AutoLayoutResponse>(
            $"/api/v1/recipes/layout-candidates?packagingMaterialId={dependencies.PackagingId:D}&gapMm=5&labelFace=Front&targetBoxesPerLayer=0&enforceOutwardLabels=true");
        Assert.NotNull(candidatesOutward);
        Assert.True(candidatesOutward.Candidates.Count >= 2);

        var createId = Guid.NewGuid();
        using (var accepted = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.RecipeSaveDraft}",
            Request(createId, null, null, Draft(dependencies, RecipeLifecycle.Draft))))
        {
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        }
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, createId)).State);

        var page = await editor.GetFromJsonAsync<RecipeVersionPageResponse>("/api/v1/recipes?page=1&pageSize=20&search=RCP-001");
        var draft = Assert.Single(page!.Items);
        Assert.Equal(1, draft.Revision);
        Assert.Equal(RecipeLifecycle.Draft, draft.Lifecycle);
        Assert.Equal(ProductionEligibilityStatus.NotEvaluated, draft.ProductionEligibility.Status);

        var review = Draft(dependencies, RecipeLifecycle.ReviewReady) with { RecipeVersionId = draft.Id };
        await SubmitAndWaitAsync(editor, CommandTypes.RecipeSaveDraft, draft.Version, null, review);
        var reviewProjection = await editor.GetFromJsonAsync<RecipeVersionResponse>($"/api/v1/recipes/{draft.Id:D}");
        Assert.Equal(RecipeLifecycle.ReviewReady, reviewProjection!.Lifecycle);

        var approved = review with { Lifecycle = RecipeLifecycle.Approved };
        await SubmitAndWaitAsync(editor, CommandTypes.RecipeSaveDraft, reviewProjection.Version, null, approved);
        var approvedProjection = await editor.GetFromJsonAsync<RecipeVersionResponse>($"/api/v1/recipes/{draft.Id:D}");
        Assert.Equal(RecipeLifecycle.Approved, approvedProjection!.Lifecycle);

        using (var noReauthentication = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.RecipePublish}",
            Request(Guid.NewGuid(), approvedProjection.Version, "publish verified layout", new RecipePublishPayload(draft.Id))))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noReauthentication.StatusCode);
            Assert.Equal("RecentReauthenticationRequired", await ProblemCodeAsync(noReauthentication));
        }

        using (var reauthenticate = await editor.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(editorPassword)))
        {
            Assert.Equal(HttpStatusCode.OK, reauthenticate.StatusCode);
        }
        await SetAntiforgeryAsync(editor);
        await SubmitAndWaitAsync(
            editor,
            CommandTypes.RecipePublish,
            approvedProjection.Version,
            "publish verified layout",
            new RecipePublishPayload(draft.Id));

        var published = await editor.GetFromJsonAsync<RecipeVersionResponse>($"/api/v1/recipes/{draft.Id:D}");
        Assert.Equal(RecipeLifecycle.Published, published!.Lifecycle);
        Assert.NotNull(published.Publication);
        Assert.Equal(64, published.Publication.ContentHash.Length);
        Assert.Equal(ProductionEligibilityStatus.NotEvaluated, published.Publication.ProductionEligibility.Status);
        Assert.Equal(["SITE-008", "SITE-009", "SITE-022"], published.Publication.ProductionEligibility.ReasonCodes);
        Assert.Equal(dependencies.PackagingId, published.Publication.Dependencies.PackagingMaterial.MaterialId);
        Assert.Equal(4, published.Publication.Layout.TotalBoxes);

        await SubmitAndWaitAsync(
            editor,
            CommandTypes.MaterialSave,
            1,
            null,
            new Domec.DPS.Contracts.Materials.MaterialSavePayload(
                dependencies.PackagingId,
                "PKG-001",
                "Carton revision 2",
                Domec.DPS.Contracts.Materials.MaterialKind.Packaging,
                Domec.DPS.Contracts.Materials.MaterialStatus.Active,
                200,
                100,
                50,
                "box",
                "PKG-001",
                null,
                0.5m,
                true,
                "dependency change"));
        var invalidated = await editor.GetFromJsonAsync<RecipeVersionResponse>($"/api/v1/recipes/{draft.Id:D}");
        Assert.Equal(RecipeLifecycle.NeedsRevalidation, invalidated!.Lifecycle);
        Assert.Equal(ProductionEligibilityStatus.Ineligible, invalidated.CurrentEvaluation!.ProductionEligibility.Status);
        Assert.Equal(["RecipeNeedsRevalidation"], invalidated.CurrentEvaluation.ProductionEligibility.ReasonCodes);
        Assert.Equal(published.Publication.ContentHash, invalidated.Publication!.ContentHash);

        using (var immutable = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.RecipeSaveDraft}",
            Request(Guid.NewGuid(), invalidated.Version, null, approved)))
        {
            Assert.Equal(HttpStatusCode.Conflict, immutable.StatusCode);
            Assert.Equal("PublishedRecipeImmutable", await ProblemCodeAsync(immutable));
        }

        await SubmitAndWaitAsync(
            editor,
            CommandTypes.RecipeCreateRevision,
            invalidated.Version,
            "next engineering revision",
            new RecipeCreateRevisionPayload(published.Id));
        var revisions = await editor.GetFromJsonAsync<RecipeVersionPageResponse>("/api/v1/recipes?page=1&pageSize=20&search=RCP-001");
        Assert.Equal(2, revisions!.Total);
        Assert.Contains(revisions.Items, item =>
            item.Revision == 1 &&
            item.Lifecycle == RecipeLifecycle.NeedsRevalidation &&
            item.ProductionEligibility.Status == ProductionEligibilityStatus.Ineligible);
        Assert.Contains(revisions.Items, item => item.Revision == 2 && item.Lifecycle == RecipeLifecycle.Draft);
    }

    [Fact]
    public async Task RecipeSummaryKeepsMaterialCodesWhenCurrentCompilationIsUnavailable()
    {
        using var factory = new DpsWebApplicationFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var materials = scope.ServiceProvider.GetRequiredService<IMaterialRepository>();
            var recipes = scope.ServiceProvider.GetRequiredService<Domec.DPS.Application.Recipes.IRecipeRepository>();
            var now = DateTimeOffset.UtcNow;
            var finished = Material.Create(
                Guid.NewGuid(), "FG-NO-CAP", "Finished", MaterialKind.FinishedGoods, MaterialStatus.Active,
                null, null, null, "piece", null, null, null, false, null, now);
            var packaging = Material.Create(
                Guid.NewGuid(), "PKG-NO-CAP", "Carton", MaterialKind.Packaging, MaterialStatus.Active,
                200, 100, 50, "box", null, null, null, false, null, now);
            await materials.SaveAsync(finished, null, CancellationToken.None);
            await materials.SaveAsync(packaging, null, CancellationToken.None);
            var definition = new Domec.DPS.Domain.Recipes.RecipeDefinition(
                "RCP-NO-CAP",
                "Unavailable compilation",
                finished.Id,
                packaging.Id,
                null,
                [new Domec.DPS.Domain.Recipes.LayerPattern(
                    "PRIMARY",
                    [new Domec.DPS.Domain.Recipes.BoxPlacement(
                        Guid.NewGuid(), 1, 100, 50, Domec.DPS.Domain.Recipes.BoxRotation.Deg0, "Front")])],
                new Domec.DPS.Domain.Recipes.LayerRule(
                    Domec.DPS.Domain.Recipes.LayerRuleKind.SinglePatternRepeat, "PRIMARY", null, 1));
            var recipe = Domec.DPS.Domain.Recipes.RecipeVersion.CreateDraft(
                Guid.NewGuid(), Guid.NewGuid(), 1, definition, "test", now);
            await recipes.SaveDraftAsync(
                recipe,
                null,
                new RuntimeEventCursor("recipe-no-cap", 2, 1),
                CancellationToken.None);
        }

        const string userName = "recipe-no-cap-reader";
        const string password = "Recipe-No-Cap-Passw0rd!";
        await factory.SeedOperatorAsync(
            userName,
            password,
            includeProductionRead: false,
            includeSystemRead: false,
            includeRecipeRead: true);
        using var client = Client(factory);
        await LoginAsync(client, userName, password);

        var page = await client.GetFromJsonAsync<RecipeVersionPageResponse>(
            "/api/v1/recipes?page=1&pageSize=20&search=RCP-NO-CAP");

        var summary = Assert.Single(page!.Items);
        Assert.Equal("FG-NO-CAP", summary.FinishedMaterialCode);
        Assert.Equal("PKG-NO-CAP", summary.PackagingMaterialCode);
        Assert.Equal(ProductionEligibilityStatus.Ineligible, summary.ProductionEligibility.Status);
        Assert.Equal(["ActiveOperationalCapabilityRequired"], summary.ProductionEligibility.ReasonCodes);
    }

    [Fact]
    public async Task Frozen_physical_rules_block_publication_without_creating_a_snapshot()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRuntimeProjectionReader>();
            services.AddSingleton<IRuntimeProjectionReader, ManualRuntimeProjectionReader>();
        }, extraConfiguration: new Dictionary<string, string?>
        {
            ["Recipes:SiteConstraints:GripperAndLabelRulesVersion"] = "test-physical/2",
            ["Recipes:SiteConstraints:AllowedLabelFaces:0"] = "Right",
            ["Recipes:SiteConstraints:MinimumBoxGapMm"] = "5",
            ["Recipes:SiteConstraints:MinimumSupportRatio"] = "0.8",
            ["Recipes:SiteConstraints:MaximumCenterOfMassOffsetMm"] = "500",
            // 托盘规格不再来自配置节（改由托盘主数据提供），因此必须种子一个启用托盘，
            // 否则约束源会 fail-closed 返回 Unconfigured，SITE-009 令配方保持 NotEvaluated，
            // 间隙类阻断问题也就不会被评估出来，本用例将失去验证意义。
        });
        await SeedActivePalletAsync(factory, 1400m, 1200m, 3000m, 3000m);
        var dependencies = await SeedDependenciesAsync(factory);
        const string user = "physical-editor";
        const string password = "Physical-Editor-Passw0rd!";
        await factory.SeedOperatorAsync(user, password, includeRecipeRead: true, includeRecipeEdit: true, includeRecipePublish: true);
        using var client = Client(factory);
        await LoginAsync(client, user, password); await SetAntiforgeryAsync(client);
        var valid = Draft(dependencies, RecipeLifecycle.Draft) with
        {
            Patterns = [new("PRIMARY", [new(Guid.NewGuid(), 1, 550, 600, BoxRotation.Deg180, "Right"), new(Guid.NewGuid(), 2, 850, 600, BoxRotation.Deg0, "Right")])],
        };
        await SubmitAndWaitAsync(client, CommandTypes.RecipeSaveDraft, null, null, valid);
        var page = await client.GetFromJsonAsync<RecipeVersionPageResponse>("/api/v1/recipes?search=RCP-001");
        var recipe = Assert.Single(page!.Items);
        await SubmitAndWaitAsync(client, CommandTypes.RecipeSaveDraft, recipe.Version, null, valid with { RecipeVersionId = recipe.Id, Lifecycle = RecipeLifecycle.ReviewReady });
        var detail = await client.GetFromJsonAsync<RecipeVersionResponse>($"/api/v1/recipes/{recipe.Id}");
        await SubmitAndWaitAsync(client, CommandTypes.RecipeSaveDraft, detail!.Version, null, valid with { RecipeVersionId = recipe.Id, Lifecycle = RecipeLifecycle.Approved });
        var changedSite = factory.Services.GetRequiredService<IOptions<RecipeSiteConstraintsOptions>>().Value;
        changedSite.MinimumBoxGapMm = 150;
        changedSite.GripperAndLabelRulesVersion = "test-physical/3";
        detail = await client.GetFromJsonAsync<RecipeVersionResponse>($"/api/v1/recipes/{recipe.Id}");
        Assert.Contains(detail!.CurrentEvaluation!.Issues, i => i.Code == "PlacementGapInsufficient");
        using var auth = await client.PostAsJsonAsync("/api/v1/auth/reauthenticate", new ReauthenticateRequest(password));
        Assert.Equal(HttpStatusCode.OK, auth.StatusCode); await SetAntiforgeryAsync(client);
        using var rejected = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.RecipePublish}", Request(Guid.NewGuid(), detail.Version, "物理负向验证", new RecipePublishPayload(recipe.Id)));
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Equal("RecipePublicationBlocked", await ProblemCodeAsync(rejected));
        detail = await client.GetFromJsonAsync<RecipeVersionResponse>($"/api/v1/recipes/{recipe.Id}");
        Assert.Equal(RecipeLifecycle.Approved, detail!.Lifecycle);
        Assert.Null(detail.Publication);
        var noCandidate = await client.GetAsync($"/api/v1/recipes/layout-candidates?packagingMaterialId={dependencies.PackagingId}&targetBoxesPerLayer=100&gapMm=500");
        Assert.Equal(HttpStatusCode.BadRequest, noCandidate.StatusCode);
    }

    private static RecipeSaveDraftPayload Draft(RecipeDependencies dependencies, RecipeLifecycle lifecycle) => new(
        null,
        null,
        lifecycle,
        "RCP-001",
        "Integration Recipe",
        dependencies.FinishedId,
        dependencies.PackagingId,
        2.5m,
        [
            new LayerPatternPayload(
                "PRIMARY",
                [
                    new BoxPlacementPayload(Guid.Parse("11111111-0000-0000-0000-000000000001"), 1, 100, 50, BoxRotation.Deg180, "Right"),
                    new BoxPlacementPayload(Guid.Parse("11111111-0000-0000-0000-000000000002"), 2, 300, 50, BoxRotation.Deg0, "Right"),
                ]),
        ],
        new LayerRulePayload(LayerRuleKind.SinglePatternRepeat, "PRIMARY", null, 2));

    private static async Task<RecipeDependencies> SeedDependenciesAsync(DpsWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var capabilityRepository = scope.ServiceProvider.GetRequiredService<ICapabilityRepository>();
        var materialRepository = scope.ServiceProvider.GetRequiredService<IMaterialRepository>();
        var now = DateTimeOffset.UtcNow;

        var mechanical = PackagingCapabilityProfile.CreateDraft(
            Guid.NewGuid(), DomainCapabilityScope.Mechanical, 1, DomainDimensionPolicy.NormalizedHorizontalSides,
            50, 1_000, 50, 1_000, 10, 500, null, null, "integration mechanical", "test", now);
        await capabilityRepository.SaveDraftAsync(mechanical, null, CancellationToken.None);
        mechanical.Activate("test", now);
        await capabilityRepository.ActivateAsync(mechanical, null, 1, CancellationToken.None);

        var operational = PackagingCapabilityProfile.CreateDraft(
            Guid.NewGuid(), DomainCapabilityScope.Operational, 1, DomainDimensionPolicy.NormalizedHorizontalSides,
            50, 500, 50, 400, 10, 300, null, null, "integration operational", "test", now);
        await capabilityRepository.SaveDraftAsync(operational, null, CancellationToken.None);
        operational.Activate("test", now);
        await capabilityRepository.ActivateAsync(operational, null, 1, CancellationToken.None);

        var finished = Material.Create(
            Guid.NewGuid(), "FG-001", "Finished Goods", MaterialKind.FinishedGoods, MaterialStatus.Active,
            null, null, null, "piece", null, null, null, false, null, now);
        await materialRepository.SaveAsync(finished, null, CancellationToken.None);
        var packaging = Material.Create(
            Guid.NewGuid(), "PKG-001", "Carton", MaterialKind.Packaging, MaterialStatus.Active,
            200, 100, 50, "box", "PKG-001", null, 0.5m, true, null, now, capabilityValidated: true);
        await materialRepository.SaveAsync(packaging, null, CancellationToken.None);
        return new RecipeDependencies(finished.Id, packaging.Id);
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
        var status = await WaitForTerminalAsync(client, commandId);
        Assert.Equal(CommandState.Completed, status.State);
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

    [Fact]
    public async Task RecipeCompilationLoadsConfiguredSiteConstraintsWhenEnvironmentIsDevelopment()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRuntimeProjectionReader>();
            services.AddSingleton<IRuntimeProjectionReader, ManualRuntimeProjectionReader>();
        }, environment: "Development");

        var options = factory.Services.GetRequiredService<IOptions<Domec.DPS.Runtime.Recipes.RecipeSiteConstraintsOptions>>().Value;
        Assert.NotNull(options);
        Assert.Equal("vacuum-gripper/v1", options.GripperAndLabelRulesVersion);
        Assert.Equal(0m, options.MinimumBoxGapMm);
        Assert.Equal(0.75m, options.MinimumSupportRatio);
        Assert.Equal(500m, options.MaximumCenterOfMassOffsetMm);

        // 托盘规格已从配置节迁出（避免两处事实源互相漂移），必须由托盘主数据提供。
        // 因此这里断言配置不再声明托盘规格，再验证约束源确实读到了启用托盘。
        Assert.Null(options.PalletSpecification);

        await SeedActivePalletAsync(factory, 1200m, 1000m, 2000m, 1500m);

        using var scope = factory.Services.CreateScope();
        var constraints = await scope.ServiceProvider
            .GetRequiredService<Domec.DPS.Application.Recipes.IRecipeConstraintSource>()
            .ReadAsync(CancellationToken.None);

        var pallet = constraints.PalletSpecification;
        Assert.NotNull(pallet);
        Assert.StartsWith("pallet-unified-r", pallet.Version, StringComparison.Ordinal);
        Assert.Equal(1200m, pallet.UsableLengthMm);
        Assert.Equal(1000m, pallet.UsableWidthMm);
        Assert.Equal(2000m, pallet.MaximumHeightMm);
        Assert.Equal(1500m, pallet.MaximumLoadKg);
    }

    /// <summary>
    /// 种子一个启用托盘，作为配方编译的托盘基准规格（方案 C）。
    /// </summary>
    private static async Task SeedActivePalletAsync(
        DpsWebApplicationFactory factory,
        decimal lengthMm,
        decimal widthMm,
        decimal maxStackHeightMm,
        decimal maxLoadKg)
    {
        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider
            .GetRequiredService<Domec.DPS.Application.Pallets.IPalletRepository>();
        var pallet = Domec.DPS.Domain.Pallets.Pallet.Create(
            Guid.NewGuid(),
            "PLT-SITE-BASE",
            "基准托盘",
            "A",
            Domec.DPS.Domain.Pallets.PalletStatus.Active,
            lengthMm,
            widthMm,
            150m,
            maxLoadKg,
            maxStackHeightMm,
            null,
            DateTimeOffset.UtcNow);
        await repository.SaveAsync(pallet, null, CancellationToken.None);
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.GetProperty("code").GetString();
    }

    private sealed record RecipeDependencies(Guid FinishedId, Guid PackagingId);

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
