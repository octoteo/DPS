using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Bootstrap;
using Domec.DPS.Identity.Sessions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class StorageSecurityTests
{
    private const string UserName = "storage-auditor";
    private const string Password = "Storage-Passw0rd!";

    // === SubTask 11.4: Storage 扫描 ===

    [Fact]
    public async Task ServerResponseUsesCookiesOnlyForSessionAndAntiforgeryStorage()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password);
        using var client = CreateRawCookieClient(factory);
        var cookies = new TestCookieJar();

        await SetAntiforgeryAsync(client, cookies);
        using var loginResponse = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(UserName, Password));
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var setCookieNames = loginResponse.Headers
            .GetValues("Set-Cookie")
            .Select(header => header[..header.IndexOf('=', StringComparison.Ordinal)])
            .ToArray();

        Assert.Contains("DPS.Session", setCookieNames, StringComparer.Ordinal);
        foreach (var name in setCookieNames)
        {
            Assert.True(
                name is "DPS.Session" or "DPS.XSRF",
                $"Server must not emit storage cookies beyond DPS.Session/DPS.XSRF, but found '{name}'.");
        }
    }

    [Fact]
    public async Task SessionCookieCarriesPersistedSessionIdentifierWithoutProductionFactClaims()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password);
        using var client = CreateRawCookieClient(factory);
        var cookies = new TestCookieJar();

        await SetAntiforgeryAsync(client, cookies);
        using var loginResponse = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(UserName, Password));
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        cookies.Capture(loginResponse);

        var sessionValue = cookies.Get("DPS.Session");
        Assert.False(string.IsNullOrWhiteSpace(sessionValue));

        var cookieOptions = factory.Services
            .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        var ticket = cookieOptions.TicketDataFormat.Unprotect(Uri.UnescapeDataString(sessionValue));
        Assert.NotNull(ticket);
        var sessionClaim = Assert.Single(
            ticket.Principal.Claims,
            claim => claim.Type == DpsSessionClaims.SessionId);
        var persistedSession = Assert.Single(await factory.GetSessionsAsync(UserName));
        Assert.Equal(persistedSession.SessionId, sessionClaim.Value);

        var serializedClaimTypes = string.Join('\n', ticket.Principal.Claims.Select(claim => claim.Type));

        var productionFactKeywords = new[]
        {
            "material", "recipe", "pallet", "plc", "device", "alarm",
            "batch", "capability", "calibration", "production",
        };
        foreach (var keyword in productionFactKeywords)
        {
            Assert.DoesNotContain(
                keyword,
                serializedClaimTypes,
                StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task ServerResponseDoesNotInjectLocalStorageOrSessionStorageScript()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);

        foreach (var path in new[] { "/api/v1/bootstrap", "/api/v1/security/antiforgery", "/health/live" })
        {
            using var response = await client.GetAsync(path);
            Assert.True(response.IsSuccessStatusCode, $"Endpoint '{path}' should succeed.");

            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("localStorage", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sessionStorage", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("document.cookie", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<script", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task BootstrapResponseDoesNotExposeSensitiveCredentials()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password);
        using var client = CreateClient(factory);
        await LoginAsync(client, UserName, Password);

        using var response = await client.GetAsync("/api/v1/bootstrap");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();

        var bootstrap = JsonSerializer.Deserialize<BootstrapResponse>(body, JsonWebOptions);
        Assert.NotNull(bootstrap);

        var sensitiveKeywords = new[]
        {
            "secret", "connectionstring", "apikey",
            "api_key", "accesstoken", "refresh_token", "privatekey",
        };
        foreach (var keyword in sensitiveKeywords)
        {
            Assert.DoesNotContain(
                keyword,
                body,
                StringComparison.OrdinalIgnoreCase);
        }

        Assert.NotNull(bootstrap.CurrentUser);
        Assert.All(bootstrap.CurrentUser.Permissions, permission =>
            Assert.False(string.IsNullOrWhiteSpace(permission)));
    }

    private static readonly JsonSerializerOptions JsonWebOptions =
        new(JsonSerializerDefaults.Web);

    private static HttpClient CreateClient(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    private static HttpClient CreateRawCookieClient(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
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

    private static async Task SetAntiforgeryAsync(HttpClient client, TestCookieJar cookies)
    {
        cookies.Apply(client);
        using var response = await client.GetAsync("/api/v1/security/antiforgery");
        response.EnsureSuccessStatusCode();
        cookies.Capture(response);
        cookies.Apply(client);
        var token = await response.Content.ReadFromJsonAsync<AntiforgeryTokenResponse>();
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }

    private sealed class TestCookieJar
    {
        private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

        public void Capture(HttpResponseMessage response)
        {
            if (!response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                return;
            }

            foreach (var value in values)
            {
                var pair = value.Split(';', 2)[0];
                var separator = pair.IndexOf('=', StringComparison.Ordinal);
                if (separator <= 0)
                {
                    continue;
                }

                _cookies[pair[..separator]] = pair[(separator + 1)..];
            }
        }

        public string Get(string name) => _cookies.TryGetValue(name, out var value)
            ? value
            : throw new InvalidOperationException($"Cookie '{name}' was not captured.");

        public void Apply(HttpClient client)
        {
            client.DefaultRequestHeaders.Remove("Cookie");
            if (_cookies.Count > 0)
            {
                client.DefaultRequestHeaders.Add(
                    "Cookie",
                    string.Join("; ", _cookies.Select(cookie => $"{cookie.Key}={cookie.Value}")));
            }
        }
    }
}
