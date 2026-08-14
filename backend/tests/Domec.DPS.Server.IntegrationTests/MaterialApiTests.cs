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
