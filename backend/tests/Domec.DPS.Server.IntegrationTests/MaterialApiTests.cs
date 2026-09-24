using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Materials;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class MaterialApiTests
{
    [Fact]
    public async Task MaterialQueryAndVersionedSaveEnforceAuthorizationIdempotencyAndConflicts()
    {
        using var factory = new DpsWebApplicationFactory();
        using var anonymous = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/materials")).StatusCode);

        const string readerName = "material-reader";
        const string readerPassword = "Material-Reader-Passw0rd!";
        await factory.SeedOperatorAsync(readerName, readerPassword, includeProductionRead: false,
            includeSystemRead: false, includeMaterialRead: true);
        using var reader = Client(factory);
        await LoginAsync(reader, readerName, readerPassword);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/v1/materials?page=1&pageSize=20")).StatusCode);
        await SetAntiforgeryAsync(reader);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reader.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}",
                Request(Guid.NewGuid(), null, Packaging(null, "PKG-DENIED")))).StatusCode);

        const string editorName = "material-editor";
        const string editorPassword = "Material-Editor-Passw0rd!";
        await factory.SeedOperatorAsync(editorName, editorPassword, includeProductionRead: false,
            includeSystemRead: false, includeMaterialRead: true, includeMaterialEdit: true);
        using var editor = Client(factory);
        await LoginAsync(editor, editorName, editorPassword);
        await SetAntiforgeryAsync(editor);

        var createId = Guid.NewGuid();
        var create = Request(createId, null, Packaging(null, "PKG-001"));
        using var acceptedResponse = await editor.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", create);
        Assert.Equal(HttpStatusCode.Accepted, acceptedResponse.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, createId)).State);
        using var duplicateResponse = await editor.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", create);
        var duplicate = await duplicateResponse.Content.ReadFromJsonAsync<CommandAcceptedResponse>();
        Assert.Equal(HttpStatusCode.Accepted, duplicateResponse.StatusCode);
        Assert.True(duplicate?.Duplicate);

        var page = await editor.GetFromJsonAsync<MaterialPageResponse>("/api/v1/materials?page=1&pageSize=20&kind=Packaging&search=PKG");
        var material = Assert.Single(page!.Items);
        Assert.Equal(1, material.Version);
        Assert.Equal("BARCODE-NOT-CODE", material.Barcode);
        Assert.False(material.PalletizingEligibility.Eligible);
        Assert.Equal("MaterialPalletizingNotEnabled", material.PalletizingEligibility.Code);
        Assert.Null(material.PalletizingEligibility.CapabilityRevision);

        using var stale = await editor.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}",
            Request(Guid.NewGuid(), 0, Packaging(material.Id, material.Code)));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("MaterialVersionConflict", await ProblemCodeAsync(stale));

        var updateId = Guid.NewGuid();
        using var update = await editor.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}",
            Request(updateId, material.Version, Packaging(material.Id, material.Code) with { Name = "Carton v2" }));
        Assert.Equal(HttpStatusCode.Accepted, update.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, updateId)).State);
        var updated = Assert.Single((await editor.GetFromJsonAsync<MaterialPageResponse>("/api/v1/materials"))!.Items);
        Assert.Equal(2, updated.Version);
        Assert.Equal("Carton v2", updated.Name);

        using var duplicateCode = await editor.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}",
            Request(Guid.NewGuid(), null, Packaging(null, "pkg-001")));
        Assert.Equal(HttpStatusCode.Conflict, duplicateCode.StatusCode);
        Assert.Equal("MaterialCodeConflict", await ProblemCodeAsync(duplicateCode));

        using var capability = await editor.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}",
            Request(Guid.NewGuid(), updated.Version, Packaging(updated.Id, updated.Code) with { EnabledForPalletizing = true }));
        Assert.Equal(HttpStatusCode.Conflict, capability.StatusCode);
        Assert.Equal("ActiveOperationalCapabilityRequired", await ProblemCodeAsync(capability));
    }

    [Fact]
    public async Task MaterialDetailAndRecipeUsagesEndpointsWorkCorrectly()
    {
        using var factory = new DpsWebApplicationFactory();
        const string editorName = "detail-tester";
        const string editorPassword = "Detail-Tester-Passw0rd!";
        await factory.SeedOperatorAsync(editorName, editorPassword, includeProductionRead: false,
            includeSystemRead: false, includeMaterialRead: true, includeMaterialEdit: true);
        using var client = Client(factory);
        await LoginAsync(client, editorName, editorPassword);
        await SetAntiforgeryAsync(client);

        var createId = Guid.NewGuid();
        var createPayload = new MaterialSavePayload(
            null, "FG-DETAIL-01", "Detailed Product", MaterialKind.FinishedGoods,
            MaterialStatus.NeedsMapping, null, null, null, "piece", null, null, null, false, "Notes", "Spec-500ml");
        using var createResp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", Request(createId, null, createPayload));
        Assert.Equal(HttpStatusCode.Accepted, createResp.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, createId)).State);

        var page = await client.GetFromJsonAsync<MaterialPageResponse>("/api/v1/materials?search=FG-DETAIL-01");
        var mat = Assert.Single(page!.Items);
        Assert.Equal("Spec-500ml", mat.Spec);

        var detail = await client.GetFromJsonAsync<MaterialDetailResponse>($"/api/v1/materials/{mat.Id}");
        Assert.NotNull(detail);
        Assert.Equal(mat.Id, detail.Material.Id);
        Assert.Equal("Spec-500ml", detail.Material.Spec);
        Assert.Equal(0, detail.RecipeUsageCount);
        Assert.Equal(0, detail.ProductionBatchCount);
        Assert.Equal(0, detail.PalletCycleCount);

        var usages = await client.GetFromJsonAsync<MaterialRecipeUsagePageResponse>($"/api/v1/materials/{mat.Id}/recipe-usages?page=1&pageSize=10");
        Assert.NotNull(usages);
        Assert.Empty(usages.Items);
        Assert.Equal(0, usages.Total);
    }

    [Fact]
    public async Task MaterialSpecPresenceTrackingPreservesClearsAndUpdates()
    {
        using var factory = new DpsWebApplicationFactory();
        const string editorName = "spec-tester";
        const string editorPassword = "Spec-Tester-Passw0rd!";
        await factory.SeedOperatorAsync(editorName, editorPassword, includeProductionRead: false,
            includeSystemRead: false, includeMaterialRead: true, includeMaterialEdit: true);
        using var client = Client(factory);
        await LoginAsync(client, editorName, editorPassword);
        await SetAntiforgeryAsync(client);

        // 1. Create with spec = "Initial Spec"
        var createId = Guid.NewGuid();
        var createPayload = new MaterialSavePayload(
            null, "MAT-SPEC-01", "Material With Spec", MaterialKind.FinishedGoods,
            MaterialStatus.NeedsMapping, null, null, null, "piece", null, null, null, false, null, "Initial Spec");
        using var createResp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", Request(createId, null, createPayload));
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, createId)).State);

        var page = await client.GetFromJsonAsync<MaterialPageResponse>("/api/v1/materials?search=MAT-SPEC-01");
        var mat = Assert.Single(page!.Items);
        Assert.Equal("Initial Spec", mat.Spec);

        // 2. Update without "spec" property in JSON -> should preserve "Initial Spec"
        var update1Id = Guid.NewGuid();
        var jsonWithoutSpec = JsonSerializer.SerializeToElement(new
        {
            materialId = mat.Id,
            code = mat.Code,
            name = "Material Name Updated",
            kind = "FinishedGoods",
            status = "NeedsMapping",
            unitOfMeasure = "piece",
            enabledForPalletizing = false
        });
        var cmdWithoutSpec = new CommandRequest(update1Id, mat.Version, null, DateTimeOffset.UtcNow, jsonWithoutSpec);
        using var update1Resp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", cmdWithoutSpec);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, update1Id)).State);

        var mat1 = (await client.GetFromJsonAsync<MaterialDetailResponse>($"/api/v1/materials/{mat.Id}"))!.Material;
        Assert.Equal("Initial Spec", mat1.Spec);
        Assert.Equal("Material Name Updated", mat1.Name);

        // 3. Update with "spec": null -> should clear spec
        var update2Id = Guid.NewGuid();
        var jsonWithNullSpec = JsonSerializer.SerializeToElement(new
        {
            materialId = mat.Id,
            code = mat.Code,
            name = "Material Name Updated",
            spec = (string?)null,
            kind = "FinishedGoods",
            status = "NeedsMapping",
            unitOfMeasure = "piece",
            enabledForPalletizing = false
        });
        var cmdWithNullSpec = new CommandRequest(update2Id, mat1.Version, null, DateTimeOffset.UtcNow, jsonWithNullSpec);
        using var update2Resp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", cmdWithNullSpec);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, update2Id)).State);

        var mat2 = (await client.GetFromJsonAsync<MaterialDetailResponse>($"/api/v1/materials/{mat.Id}"))!.Material;
        Assert.Null(mat2.Spec);

        // 4. Update with "spec": "Updated Spec" -> should update spec
        var update3Id = Guid.NewGuid();
        var jsonWithNewSpec = JsonSerializer.SerializeToElement(new
        {
            materialId = mat.Id,
            code = mat.Code,
            name = "Material Name Updated",
            spec = "Updated Spec",
            kind = "FinishedGoods",
            status = "NeedsMapping",
            unitOfMeasure = "piece",
            enabledForPalletizing = false
        });
        var cmdWithNewSpec = new CommandRequest(update3Id, mat2.Version, null, DateTimeOffset.UtcNow, jsonWithNewSpec);
        using var update3Resp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", cmdWithNewSpec);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, update3Id)).State);

        var mat3 = (await client.GetFromJsonAsync<MaterialDetailResponse>($"/api/v1/materials/{mat.Id}"))!.Material;
        Assert.Equal("Updated Spec", mat3.Spec);
    }

    [Fact]
    public async Task MaterialCodeImmutabilityAndInvalidStatusTransitionAreEnforced()
    {
        using var factory = new DpsWebApplicationFactory();
        const string editorName = "immutability-tester";
        const string editorPassword = "Immutability-Tester-Passw0rd!";
        await factory.SeedOperatorAsync(editorName, editorPassword, includeProductionRead: false,
            includeSystemRead: false, includeMaterialRead: true, includeMaterialEdit: true);
        using var client = Client(factory);
        await LoginAsync(client, editorName, editorPassword);
        await SetAntiforgeryAsync(client);

        // Create Active material
        var createId = Guid.NewGuid();
        var createPayload = new MaterialSavePayload(
            null, "FG-IMMUTABLE-01", "Immutable Code Test", MaterialKind.FinishedGoods,
            MaterialStatus.Active, null, null, null, "piece", null, null, null, false, null, null);
        using var createResp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", Request(createId, null, createPayload));
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, createId)).State);

        var mat = (await client.GetFromJsonAsync<MaterialPageResponse>("/api/v1/materials?search=FG-IMMUTABLE-01"))!.Items.Single();

        // 1. Attempt to change code of Active material -> MaterialCodeImmutable
        var changeCodePayload = createPayload with { MaterialId = mat.Id, Code = "FG-IMMUTABLE-MODIFIED" };
        using var changeCodeResp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", Request(Guid.NewGuid(), mat.Version, changeCodePayload));
        Assert.Equal(HttpStatusCode.Conflict, changeCodeResp.StatusCode);
        Assert.Equal("MaterialCodeImmutable", await ProblemCodeAsync(changeCodeResp));

        // 2. Attempt to rollback Active material to NeedsMapping -> InvalidMaterialStatusTransition
        var rollbackStatusPayload = createPayload with { MaterialId = mat.Id, Status = MaterialStatus.NeedsMapping };
        using var rollbackResp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", Request(Guid.NewGuid(), mat.Version, rollbackStatusPayload));
        Assert.Equal(HttpStatusCode.Conflict, rollbackResp.StatusCode);
        Assert.Equal("InvalidMaterialStatusTransition", await ProblemCodeAsync(rollbackResp));
    }

    [Fact]
    public async Task MaterialDeleteEnforcesDraftOnlyAndSucceedsWithCas()
    {
        using var factory = new DpsWebApplicationFactory();
        const string editorName = "delete-tester";
        const string editorPassword = "Delete-Tester-Passw0rd!";
        await factory.SeedOperatorAsync(editorName, editorPassword, includeProductionRead: false,
            includeSystemRead: false, includeMaterialRead: true, includeMaterialEdit: true);
        using var client = Client(factory);
        await LoginAsync(client, editorName, editorPassword);
        await SetAntiforgeryAsync(client);

        // 1. Create Active material and attempt to delete -> rejected with OnlyDraftMaterialCanBeDeleted
        var activeId = Guid.NewGuid();
        var activePayload = new MaterialSavePayload(
            null, "FG-ACTIVE-01", "Active Material", MaterialKind.FinishedGoods,
            MaterialStatus.Active, null, null, null, "piece", null, null, null, false, null, null);
        using var activeResp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", Request(activeId, null, activePayload));
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, activeId)).State);

        var activeMat = (await client.GetFromJsonAsync<MaterialPageResponse>("/api/v1/materials?search=FG-ACTIVE-01"))!.Items.Single();

        var deleteActiveCmd = new CommandRequest(
            Guid.NewGuid(), activeMat.Version, "Trying to delete active", DateTimeOffset.UtcNow,
            JsonSerializer.SerializeToElement(new MaterialDeletePayload(activeMat.Id)));
        using var deleteActiveResp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialDelete}", deleteActiveCmd);
        Assert.Equal(HttpStatusCode.Conflict, deleteActiveResp.StatusCode);
        Assert.Equal("OnlyDraftMaterialCanBeDeleted", await ProblemCodeAsync(deleteActiveResp));

        // 2. Create Draft (NeedsMapping) material and delete -> should succeed
        var draftId = Guid.NewGuid();
        var draftPayload = new MaterialSavePayload(
            null, "FG-DRAFT-DEL", "Draft To Delete", MaterialKind.FinishedGoods,
            MaterialStatus.NeedsMapping, null, null, null, "piece", null, null, null, false, null, null);
        using var draftResp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", Request(draftId, null, draftPayload));
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, draftId)).State);

        var draftMat = (await client.GetFromJsonAsync<MaterialPageResponse>("/api/v1/materials?search=FG-DRAFT-DEL"))!.Items.Single();

        var deleteDraftId = Guid.NewGuid();
        var deleteDraftCmd = new CommandRequest(
            deleteDraftId, draftMat.Version, "Clean deletion of draft", DateTimeOffset.UtcNow,
            JsonSerializer.SerializeToElement(new MaterialDeletePayload(draftMat.Id)));
        using var deleteDraftResp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialDelete}", deleteDraftCmd);
        Assert.Equal(HttpStatusCode.Accepted, deleteDraftResp.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, deleteDraftId)).State);

        // 3. Verify material is gone
        var getGoneResp = await client.GetAsync($"/api/v1/materials/{draftMat.Id}");
        Assert.Equal(HttpStatusCode.NotFound, getGoneResp.StatusCode);
    }

    private static MaterialSavePayload Packaging(Guid? id, string code) => new(
        id, code, "Carton", MaterialKind.Packaging, MaterialStatus.Active, 100, 200, 300,
        "box", "BARCODE-NOT-CODE", null, null, false, null);

    private static CommandRequest Request(Guid commandId, long? expectedVersion, MaterialSavePayload payload) =>
        new(commandId, expectedVersion, null, DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload));

    private static HttpClient Client(DpsWebApplicationFactory factory) => factory.CreateClient(new WebApplicationFactoryClientOptions
    { AllowAutoRedirect = false, HandleCookies = true });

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
