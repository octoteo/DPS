using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Bootstrap;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Materials;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class SecurityMatrixTests
{
    private const string UserName = "matrix-operator";
    private const string Password = "Matrix-Passw0rd!";

    private const string ExpectedCsp =
        "default-src 'self'; base-uri 'none'; frame-ancestors 'none'; " +
        "object-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; " +
        "font-src 'self'; connect-src 'self'; form-action 'self'";

    // === SubTask 11.1: XSS 测试 ===

    [Fact]
    public async Task SecurityHeadersIncludeXContentTypeOptionsNosniff()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("X-Content-Type-Options"));
        Assert.Equal(
            "nosniff",
            response.Headers.GetValues("X-Content-Type-Options").First(),
            StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SecurityHeadersIncludeXFrameOptionsDeny()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("X-Frame-Options"));
        var frameOptions = response.Headers.GetValues("X-Frame-Options").First();
        Assert.True(
            string.Equals(frameOptions, "DENY", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(frameOptions, "SAMEORIGIN", StringComparison.OrdinalIgnoreCase),
            $"X-Frame-Options must be DENY or SAMEORIGIN, but was '{frameOptions}'.");
    }

    [Fact]
    public async Task SecurityHeadersIncludeContentSecurityPolicy()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
        var csp = response.Headers.GetValues("Content-Security-Policy").First();
        Assert.Equal(ExpectedCsp, csp, StringComparer.Ordinal);
    }

    [Fact]
    public async Task MaterialSaveCommandWithXssPayloadIsConstrainedByCspAndJsonContentType()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(
            "matrix-material-editor",
            "Material-Editor-Passw0rd!",
            includeProductionRead: false,
            includeSystemRead: false,
            includeMaterialRead: true,
            includeMaterialEdit: true);
        using var client = CreateClient(factory);
        await LoginAsync(client, "matrix-material-editor", "Material-Editor-Passw0rd!");
        await SetAntiforgeryAsync(client);

        var xssName = "<script>alert('XSS')</script>";
        var payload = new MaterialSavePayload(
            MaterialId: null,
            Code: "PKG-XSS-PROBE",
            Name: xssName,
            Kind: MaterialKind.Packaging,
            Status: MaterialStatus.Active,
            LengthMm: 100,
            WidthMm: 200,
            HeightMm: 300,
            UnitOfMeasure: "box",
            Barcode: "BARCODE-XSS",
            Gtin: null,
            TareWeightKg: null,
            EnabledForPalletizing: false,
            Notes: null);
        var request = new CommandRequest(
            Guid.NewGuid(),
            ExpectedVersion: null,
            Reason: null,
            ClientTimestamp: DateTimeOffset.UtcNow,
            Payload: JsonSerializer.SerializeToElement(payload));

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.MaterialSave}",
            request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(
            "application/json",
            response.Content.Headers.ContentType?.MediaType,
            StringComparer.OrdinalIgnoreCase);
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
        var csp = response.Headers.GetValues("Content-Security-Policy").First();
        Assert.DoesNotContain("unsafe-inline", csp, StringComparison.OrdinalIgnoreCase);
    }

    // === SubTask 11.1: CSRF 测试 ===

    [Fact]
    public async Task PostCommandWithoutAntiforgeryTokenIsRejected()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password);
        using var client = CreateClient(factory);
        await LoginAsync(client, UserName, Password);

        client.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");

        var request = BuildPingCommand();
        using var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.SystemPing}",
            request);

        Assert.True(
            response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized,
            $"POST without antiforgery token must be rejected, but was '{response.StatusCode}'.");
    }

    [Fact]
    public async Task PostCommandWithInvalidAntiforgeryTokenIsRejected()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password);
        using var client = CreateClient(factory);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        client.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", "tampered-token-value");

        var request = BuildPingCommand();
        using var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.SystemPing}",
            request);

        Assert.True(
            response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized,
            $"POST with invalid antiforgery token must be rejected, but was '{response.StatusCode}'.");
    }

    [Fact]
    public async Task GetRequestDoesNotRequireAntiforgeryToken()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password);
        using var client = CreateClient(factory);
        await LoginAsync(client, UserName, Password);

        client.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");

        using var response = await client.GetAsync("/api/v1/runtime/snapshot");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CookieAttributesEnforceHttpOnlyAndSameSiteStrict()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password);
        using var client = CreateRawCookieClient(factory);
        var cookies = new TestCookieJar();

        using var antiforgeryResponse = await client.GetAsync("/api/v1/security/antiforgery");
        antiforgeryResponse.EnsureSuccessStatusCode();
        var antiforgerySetCookies = antiforgeryResponse.Headers.GetValues("Set-Cookie").ToArray();
        var antiforgeryCookie = Assert.Single(
            antiforgerySetCookies,
            header => header.StartsWith("DPS.XSRF=", StringComparison.Ordinal));
        Assert.Contains("httponly", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);

        cookies.Capture(antiforgeryResponse);
        cookies.Apply(client);
        var token = await antiforgeryResponse.Content.ReadFromJsonAsync<AntiforgeryTokenResponse>();
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);

        using var loginResponse = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(UserName, Password));
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var loginSetCookies = loginResponse.Headers.GetValues("Set-Cookie").ToArray();
        var sessionCookie = Assert.Single(
            loginSetCookies,
            header => header.StartsWith("DPS.Session=", StringComparison.Ordinal));
        Assert.Contains("httponly", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", sessionCookie, StringComparison.OrdinalIgnoreCase);
    }

    // === SubTask 11.2: Session 固化/重放/降权测试 ===

    [Fact]
    public async Task SessionCookieDoesNotContainPredictableUserInfo()
    {
        const string fixationToken = "session-fixation-user";
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(fixationToken, Password);
        using var client = CreateRawCookieClient(factory);
        var cookies = new TestCookieJar();

        await SetAntiforgeryAsync(client, cookies);
        using var loginResponse = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(fixationToken, Password));
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        cookies.Capture(loginResponse);

        var sessionValue = cookies.Get("DPS.Session");
        Assert.False(string.IsNullOrWhiteSpace(sessionValue));
        Assert.DoesNotContain(fixationToken, sessionValue, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Domec", sessionValue, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("admin", sessionValue, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LogoutRevokesSessionAndRejectsCookieReplay()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password);
        using var client = CreateRawCookieClient(factory);
        var cookies = new TestCookieJar();

        await SetAntiforgeryAsync(client, cookies);
        using (var loginResponse = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(UserName, Password)))
        {
            Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
            cookies.Capture(loginResponse);
        }
        cookies.Apply(client);

        await SetAntiforgeryAsync(client, cookies);
        using (var logoutResponse = await client.PostAsync("/api/v1/auth/logout", content: null))
        {
            Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);
        }

        cookies.Apply(client);
        using var replayResponse = await client.GetAsync("/api/v1/runtime/snapshot");
        Assert.Equal(HttpStatusCode.Unauthorized, replayResponse.StatusCode);

        var sessions = await factory.GetSessionsAsync(UserName);
        Assert.NotNull(Assert.Single(sessions).RevokedAt);
    }

    [Fact]
    public async Task SecurityStampChangeInvalidatesCookieOnNextRequest()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password);
        using var client = CreateClient(factory);
        await LoginAsync(client, UserName, Password);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);

        await factory.UpdateSecurityStampAsync(UserName);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
        Assert.Null((await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap"))?.CurrentUser);
    }

    // === SubTask 11.5: CSP 头部验证测试 ===

    [Fact]
    public async Task AllResponsesIncludeCspHeader()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);

        foreach (var path in new[] { "/health/live", "/api/v1/bootstrap", "/api/v1/security/antiforgery" })
        {
            using var response = await client.GetAsync(path);
            Assert.True(response.IsSuccessStatusCode, $"Endpoint '{path}' should succeed.");
            Assert.True(
                response.Headers.Contains("Content-Security-Policy"),
                $"Response for '{path}' must include Content-Security-Policy header.");
        }
    }

    [Fact]
    public async Task CspExcludesUnsafeInlineAndUnsafeEval()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/health/live");
        var csp = response.Headers.GetValues("Content-Security-Policy").First();

        Assert.DoesNotContain("unsafe-inline", csp, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unsafe-eval", csp, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CspScriptSrcRestrictsToSelf()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/health/live");
        var csp = response.Headers.GetValues("Content-Security-Policy").First();

        Assert.Contains("script-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("object-src 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("base-uri 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HstsIsNotEnabledUnderHttpLanTransport()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/health/live");

        Assert.False(
            response.Headers.Contains("Strict-Transport-Security"),
            "HSTS must not be emitted under HTTP LAN transport (SEC-RISK-001 accepted deviation).");
    }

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

    private static CommandRequest BuildPingCommand() =>
        new(
            CommandId: Guid.NewGuid(),
            ExpectedVersion: null,
            Reason: null,
            ClientTimestamp: DateTimeOffset.UtcNow,
            Payload: JsonSerializer.SerializeToElement(new { probe = "security-matrix" }));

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
