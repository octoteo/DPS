using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Observability;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class ObservabilityTests
{
    [Fact]
    public async Task RuntimeObservabilityRequiresDeviceReadAndReturnsServerHealthProjection()
    {
        using var factory = new DpsWebApplicationFactory();
        using var anonymous = CreateClient(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/observability/runtime")).StatusCode);

        const string deniedUser = "observability-denied";
        const string deniedPassword = "Observability-Denied-Passw0rd!";
        await factory.SeedOperatorAsync(
            deniedUser,
            deniedPassword,
            includeProductionRead: false,
            includeSystemRead: false);
        using var denied = CreateClient(factory);
        await LoginAsync(denied, deniedUser, deniedPassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync("/api/v1/observability/runtime")).StatusCode);

        const string readerUser = "observability-reader";
        const string readerPassword = "Observability-Reader-Passw0rd!";
        await factory.SeedOperatorAsync(
            readerUser,
            readerPassword,
            includeProductionRead: false,
            includeSystemRead: false,
            includeAuditRead: false,
            includeDeviceRead: true);
        using var reader = CreateClient(factory);
        await LoginAsync(reader, readerUser, readerPassword);

        using var response = await reader.GetAsync("/api/v1/observability/runtime");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        var model = JsonSerializer.Deserialize<ObservabilityResponse>(json, WebJson);
        Assert.NotNull(model);
        Assert.False(string.IsNullOrWhiteSpace(model.ServerEpoch));
        Assert.Equal("0019", model.DpsDatabase.SchemaVersion);
        Assert.Equal("20260906121344_AddIdentityVersionColumns", model.IdentityDatabase.SchemaVersion);
        Assert.True(model.DpsDatabase.Writable);
        Assert.True(model.IdentityDatabase.Writable);
        Assert.DoesNotContain("connectionString", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("databasePath", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("nodeId", json, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private static HttpClient CreateClient(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(userName, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
