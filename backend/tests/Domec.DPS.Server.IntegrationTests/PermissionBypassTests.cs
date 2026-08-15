using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Materials;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class PermissionBypassTests
{
    // === SubTask 11.3: Permission 越权测试 ===

    [Fact]
    public async Task AnonymousApiCallReturnsUnauthorized()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);

        using var commandResponse = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.SystemPing}",
            BuildPingCommand());
        Assert.Equal(HttpStatusCode.Unauthorized, commandResponse.StatusCode);

        using var snapshotResponse = await client.GetAsync("/api/v1/runtime/snapshot");
        Assert.Equal(HttpStatusCode.Unauthorized, snapshotResponse.StatusCode);

        using var materialResponse = await client.GetAsync("/api/v1/materials");
        Assert.Equal(HttpStatusCode.Unauthorized, materialResponse.StatusCode);
    }

    [Fact]
    public async Task AuthenticatedUserWithoutMaterialEditCannotSaveMaterial()
    {
        const string userName = "no-material-edit-user";
        const string password = "NoMaterialEdit-Passw0rd!";
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(
            userName,
            password,
            includeProductionRead: false,
            includeSystemRead: true,
            includeMaterialRead: false,
            includeMaterialEdit: false);
        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await SetAntiforgeryAsync(client);

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.MaterialSave}",
            BuildMaterialSavePayload("PKG-DENIED-1"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("PermissionDenied", await ReadProblemCodeAsync(response));
    }

    [Fact]
    public async Task UserWithMaterialReadButNotEditCannotSaveMaterial()
    {
        const string userName = "material-reader-only";
        const string password = "MaterialReader-Passw0rd!";
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(
            userName,
            password,
            includeProductionRead: false,
            includeSystemRead: false,
            includeMaterialRead: true,
            includeMaterialEdit: false);
        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);

        using var readResponse = await client.GetAsync("/api/v1/materials?page=1&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, readResponse.StatusCode);

        await SetAntiforgeryAsync(client);
        using var saveResponse = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.MaterialSave}",
            BuildMaterialSavePayload("PKG-DENIED-2"));

        Assert.Equal(HttpStatusCode.Forbidden, saveResponse.StatusCode);
        Assert.Equal("PermissionDenied", await ReadProblemCodeAsync(saveResponse));
    }

    [Fact]
    public async Task DirectApiCallCannotBypassBackendGate()
    {
        const string userName = "gate-bypass-attacker";
        const string password = "GateBypass-Passw0rd!";
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(
            userName,
            password,
            includeProductionRead: false,
            includeSystemRead: false,
            includeMaterialRead: true,
            includeMaterialEdit: false);
        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await SetAntiforgeryAsync(client);

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.MaterialSave}",
            BuildMaterialSavePayload("PKG-BYPASS-PROBE"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("PermissionDenied", await ReadProblemCodeAsync(response));
    }

    [Fact]
    public async Task EveryPermissionInCatalogHasBackendPolicy()
    {
        using var factory = new DpsWebApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var options = scope.ServiceProvider
            .GetRequiredService<IOptions<AuthorizationOptions>>().Value;

        foreach (var permission in Permissions.All)
        {
            var policy = options.GetPolicy(permission);
            Assert.True(
                policy is not null,
                $"Permission '{permission}' must have a matching backend authorization policy.");
        }
    }

    private static HttpClient CreateClient(DpsWebApplicationFactory factory) =>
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

    private static CommandRequest BuildPingCommand() =>
        new(
            CommandId: Guid.NewGuid(),
            ExpectedVersion: null,
            Reason: null,
            ClientTimestamp: DateTimeOffset.UtcNow,
            Payload: JsonSerializer.SerializeToElement(new { probe = "permission-bypass" }));

    private static CommandRequest BuildMaterialSavePayload(string code)
    {
        var payload = new MaterialSavePayload(
            MaterialId: null,
            Code: code,
            Name: "Permission Bypass Probe",
            Kind: MaterialKind.Packaging,
            Status: MaterialStatus.Active,
            LengthMm: 100,
            WidthMm: 200,
            HeightMm: 300,
            UnitOfMeasure: "box",
            Barcode: "BARCODE-BYPASS",
            Gtin: null,
            TareWeightKg: null,
            EnabledForPalletizing: false,
            Notes: null);
        return new CommandRequest(
            CommandId: Guid.NewGuid(),
            ExpectedVersion: null,
            Reason: null,
            ClientTimestamp: DateTimeOffset.UtcNow,
            Payload: JsonSerializer.SerializeToElement(payload));
    }

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("code").GetString();
    }
}
