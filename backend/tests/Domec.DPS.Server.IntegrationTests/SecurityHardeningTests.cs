using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Bootstrap;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Server.Hubs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class SecurityHardeningTests
{
    private const string UserName = "security-operator";
    private const string Password = "Security-Passw0rd!";
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task CanonicalAndLegacyRuntimeHubPathsShareTheSameAdmissionPolicy()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);

        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsync("/hubs/dps/negotiate?negotiateVersion=1", content: null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsync("/hubs/runtime/negotiate?negotiateVersion=1", content: null)).StatusCode);
    }

    [Fact]
    public async Task RuntimeHubRejectsUserWithoutProductionRead()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password, includeProductionRead: false);
        await LoginAsync(client, UserName, Password);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await NegotiateRuntimeHubAsync(client)).StatusCode);
    }

    [Fact]
    public async Task RuntimeHubRejectsUserUntilFirstPasswordChangeIsComplete()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password, requiresPasswordChange: true);
        await LoginAsync(client, UserName, Password);

        Assert.Equal(HttpStatusCode.Forbidden, (await NegotiateRuntimeHubAsync(client)).StatusCode);
    }

    [Fact]
    public async Task ReauthenticateUsesIdentityLockoutPolicy()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        HttpResponseMessage? lastFailure = null;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            lastFailure?.Dispose();
            lastFailure = await client.PostAsJsonAsync(
                "/api/v1/auth/reauthenticate",
                new ReauthenticateRequest("Wrong-Reauthentication-Passw0rd!"));
            Assert.Equal(HttpStatusCode.Unauthorized, lastFailure.StatusCode);
        }

        using (lastFailure)
        {
            Assert.Equal("AccountLocked", await ReadProblemCodeAsync(lastFailure!));
        }

        var lockout = await factory.GetLockoutStateAsync(UserName);
        Assert.True(lockout.IsLockedOut);

        using var correctPasswordWhileLocked = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(Password));
        Assert.Equal(HttpStatusCode.Unauthorized, correctPasswordWhileLocked.StatusCode);
        Assert.Equal("AccountLocked", await ReadProblemCodeAsync(correctPasswordWhileLocked));
    }

    [Fact]
    public async Task ReauthenticateRejectsDisabledUserWithAnExistingCookie()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);
        await factory.SetUserDisabledAsync(UserName, isDisabled: true);
        await SetAntiforgeryAsync(client);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(Password));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        Assert.Null((await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap"))?.CurrentUser);
    }

    [Fact]
    public async Task SuccessfulReauthenticationResetsPriorFailures()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var failure = await client.PostAsJsonAsync(
                "/api/v1/auth/reauthenticate",
                new ReauthenticateRequest("Wrong-Reauthentication-Passw0rd!"));
            Assert.Equal(HttpStatusCode.Unauthorized, failure.StatusCode);
        }

        Assert.Equal(2, (await factory.GetLockoutStateAsync(UserName)).AccessFailedCount);

        using var success = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(Password));
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        Assert.Equal(0, (await factory.GetLockoutStateAsync(UserName)).AccessFailedCount);
    }

    [Fact]
    public async Task WorkstationLockIsServerEnforcedUntilPasswordUnlock()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        using (var reauthentication = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(Password)))
        {
            Assert.Equal(HttpStatusCode.OK, reauthentication.StatusCode);
        }
        Assert.NotNull((await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap"))
            ?.CurrentUser?.RecentReauthenticationUntil);

        await SetAntiforgeryAsync(client);
        using (var lockResponse = await client.PostAsync("/api/v1/auth/lock", content: null))
        {
            Assert.Equal(HttpStatusCode.NoContent, lockResponse.StatusCode);
        }

        var lockedBootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.True(lockedBootstrap?.CurrentUser?.SessionLocked);
        Assert.Null(lockedBootstrap?.CurrentUser?.RecentReauthenticationUntil);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await NegotiateRuntimeHubAsync(client)).StatusCode);

        await SetAntiforgeryAsync(client);
        using (var blockedReauthentication = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(Password)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, blockedReauthentication.StatusCode);
        }

        var blockedCommand = new CommandRequest(
            Guid.NewGuid(),
            null,
            "lock gate test",
            DateTimeOffset.UtcNow,
            JsonSerializer.SerializeToElement(new { probe = "locked" }));
        using (var response = await client.PostAsJsonAsync("/api/v1/commands/System.Ping", blockedCommand))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using (var wrongPassword = await client.PostAsJsonAsync(
            "/api/v1/auth/unlock",
            new UnlockWorkstationRequest("Wrong-Unlock-Passw0rd!")))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
            Assert.Equal("InvalidCredentials", await ReadProblemCodeAsync(wrongPassword));
        }
        Assert.Equal(1, (await factory.GetLockoutStateAsync(UserName)).AccessFailedCount);

        using (var unlockResponse = await client.PostAsJsonAsync(
            "/api/v1/auth/unlock",
            new UnlockWorkstationRequest(Password)))
        {
            Assert.Equal(HttpStatusCode.NoContent, unlockResponse.StatusCode);
        }

        var unlockedBootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.False(unlockedBootstrap?.CurrentUser?.SessionLocked);
        Assert.Null(unlockedBootstrap?.CurrentUser?.RecentReauthenticationUntil);
        Assert.Equal(0, (await factory.GetLockoutStateAsync(UserName)).AccessFailedCount);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await NegotiateRuntimeHubAsync(client)).StatusCode);
    }

    [Fact]
    public async Task LoginPersistsSessionAndLogoutRevokesIt()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);

        var created = Assert.Single(await factory.GetSessionsAsync(UserName));
        Assert.Null(created.RevokedAt);
        Assert.True(created.ExpiresAt > created.IssuedAt);
        Assert.Equal(32, created.SessionId.Length);

        await SetAntiforgeryAsync(client);
        using var logout = await client.PostAsync("/api/v1/auth/logout", content: null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var revoked = Assert.Single(await factory.GetSessionsAsync(UserName));
        Assert.NotNull(revoked.RevokedAt);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
    }

    [Fact]
    public async Task PersistedLockSurvivesRestartAndRejectsPreLockCookieReplay()
    {
        var dataRoot = Path.Combine(
            Path.GetTempPath(),
            "Domec.DPS.SessionRestart.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dataRoot);
        string staleSessionCookie;
        try
        {
            using (var firstFactory = new DpsWebApplicationFactory(dataRoot: dataRoot))
            using (var firstClient = CreateRawCookieClient(firstFactory))
            {
                await firstFactory.SeedOperatorAsync(UserName, Password);
                var cookies = new TestCookieJar();
                await SetAntiforgeryAsync(firstClient, cookies);
                using (var login = await firstClient.PostAsJsonAsync(
                    "/api/v1/auth/login",
                    new LoginRequest(UserName, Password)))
                {
                    Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                    cookies.Capture(login);
                }

                staleSessionCookie = cookies.Get("DPS.Session");
                cookies.Apply(firstClient);
                await SetAntiforgeryAsync(firstClient, cookies);
                using var lockResponse = await firstClient.PostAsync("/api/v1/auth/lock", content: null);
                Assert.Equal(HttpStatusCode.NoContent, lockResponse.StatusCode);
                Assert.NotNull(Assert.Single(await firstFactory.GetSessionsAsync(UserName)).LockedAt);
            }

            using var secondFactory = new DpsWebApplicationFactory(
                databaseStartupMode: "ValidateOnly",
                dataRoot: dataRoot);
            using var replayClient = CreateRawCookieClient(secondFactory);
            replayClient.DefaultRequestHeaders.Add("Cookie", $"DPS.Session={staleSessionCookie}");

            var bootstrap = await replayClient.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
            Assert.True(bootstrap?.CurrentUser?.SessionLocked);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await replayClient.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(dataRoot))
            {
                Directory.Delete(dataRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SecurityStampChangeImmediatelyInvalidatesPersistedSession()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);
        await factory.UpdateSecurityStampAsync(UserName);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
        Assert.Null((await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap"))?.CurrentUser);
    }

    [Fact]
    public async Task PersistedSessionExpiryIsEnforcedIndependentlyOfCookieReplay()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 11, 1, 0, 0, TimeSpan.Zero));
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        });
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);
        var session = Assert.Single(await factory.GetSessionsAsync(UserName));
        Assert.Equal(clock.GetUtcNow().AddHours(8), session.ExpiresAt);

        clock.Advance(TimeSpan.FromHours(8).Add(TimeSpan.FromSeconds(1)));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
        Assert.Null((await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap"))?.CurrentUser);
    }

    [Fact]
    public async Task ProductionStartupRejectsUnconfirmedSessionLifetime()
    {
        var dataRoot = Path.Combine(
            Path.GetTempPath(),
            "Domec.DPS.SessionPolicy.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dataRoot);
        try
        {
            using (var setupFactory = new DpsWebApplicationFactory(dataRoot: dataRoot))
            using (var setupClient = setupFactory.CreateClient())
            {
                Assert.Equal(HttpStatusCode.OK, (await setupClient.GetAsync("/health/live")).StatusCode);
            }

            using var factory = new DpsWebApplicationFactory(
                environment: "Production",
                databaseStartupMode: "ValidateOnly",
                dataRoot: dataRoot,
                sessionLifetimeMinutes: null);

            var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

            Assert.Contains(
                "SessionLifetimeMinutes must be site-configured",
                exception.ToString(),
                StringComparison.Ordinal);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(dataRoot))
            {
                Directory.Delete(dataRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task PermissionRemovalIsReprojectedWithoutReLogin()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);

        await factory.RemoveProductionReadPermissionAsync(UserName);

        var bootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.DoesNotContain(Permissions.ProductionRead, bootstrap?.CurrentUser?.Permissions ?? []);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
    }

    [Fact]
    public async Task HubRevalidationAbortsConnectionForDisabledAccount()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);
        var session = Assert.Single(await factory.GetSessionsAsync(UserName));
        var registry = factory.Services.GetRequiredService<RuntimeHubConnectionRegistry>();
        var reaper = factory.Services.GetRequiredService<DpsSessionConnectionReaper>();
        var aborts = 0;
        registry.Register(
            "disabled-account-connection",
            session.UserId.ToString("D"),
            session.SessionId,
            () => aborts++);

        await factory.SetUserDisabledAsync(UserName, isDisabled: true);

        Assert.Equal(1, await reaper.RevalidateOnceAsync());
        Assert.Equal(1, aborts);
        Assert.NotNull(Assert.Single(await factory.GetSessionsAsync(UserName)).RevokedAt);
    }

    [Fact]
    public async Task HubRevalidationAbortsConnectionAfterProductionPermissionRemoval()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);
        var session = Assert.Single(await factory.GetSessionsAsync(UserName));
        var registry = factory.Services.GetRequiredService<RuntimeHubConnectionRegistry>();
        var reaper = factory.Services.GetRequiredService<DpsSessionConnectionReaper>();
        var aborts = 0;
        registry.Register(
            "permission-revoked-connection",
            session.UserId.ToString("D"),
            session.SessionId,
            () => aborts++);

        await factory.RemoveProductionReadPermissionAsync(UserName);

        Assert.Equal(1, await reaper.RevalidateOnceAsync());
        Assert.Equal(1, aborts);
    }

    [Fact]
    public async Task HubRevalidationAbortsAllConnectionsWhenRealtimeDeliveryIsUnavailable()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRealtimeDeliveryHealthReader>();
            services.AddSingleton<IRealtimeDeliveryHealthReader, UnavailableRealtimeDeliveryHealth>();
        });
        var registry = factory.Services.GetRequiredService<RuntimeHubConnectionRegistry>();
        var reaper = factory.Services.GetRequiredService<DpsSessionConnectionReaper>();
        var aborts = 0;
        registry.Register("delivery-unavailable-1", "user-1", "session-1", () => aborts++);
        registry.Register("delivery-unavailable-2", "user-2", "session-2", () => aborts++);

        Assert.Equal(2, await reaper.RevalidateOnceAsync());
        Assert.Equal(2, aborts);
    }

    [Fact]
    public async Task UnlockRejectsAUserDisabledAfterTheWorkstationWasLocked()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);
        using (var lockResponse = await client.PostAsync("/api/v1/auth/lock", content: null))
        {
            Assert.Equal(HttpStatusCode.NoContent, lockResponse.StatusCode);
        }

        await factory.SetUserDisabledAsync(UserName, isDisabled: true);
        await SetAntiforgeryAsync(client);
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/unlock",
            new UnlockWorkstationRequest(Password));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        Assert.Null((await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap"))?.CurrentUser);
    }

    [Fact]
    public async Task RecentReauthenticationPolicyRequiresAFreshUnlockedPrincipal()
    {
        using var factory = new DpsWebApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var validUntil = DateTimeOffset.UtcNow.AddMinutes(2).ToString("O");
        var baseClaims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "policy-user"),
            new Claim("requires_password_change", "false"),
            new Claim("reauthenticated_until", validUntil),
        };

        var unlocked = new ClaimsPrincipal(new ClaimsIdentity(baseClaims, "test"));
        Assert.True((await authorization.AuthorizeAsync(
            unlocked,
            resource: null,
            "DPS.RecentReauthentication")).Succeeded);

        var locked = new ClaimsPrincipal(new ClaimsIdentity(
            [.. baseClaims, new Claim("workstation_locked", "true")],
            "test"));
        Assert.False((await authorization.AuthorizeAsync(
            locked,
            resource: null,
            "DPS.RecentReauthentication")).Succeeded);

        var expired = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "policy-user"),
                new Claim("requires_password_change", "false"),
                new Claim("reauthenticated_until", DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O")),
            ],
            "test"));
        Assert.False((await authorization.AuthorizeAsync(
            expired,
            resource: null,
            "DPS.RecentReauthentication")).Succeeded);
    }

    [Fact]
    public void RuntimeHubRegistryAbortsOnlyTheLockedSession()
    {
        var registry = new RuntimeHubConnectionRegistry();
        var sessionOneAborts = 0;
        var sessionTwoAborts = 0;
        var otherUserAborts = 0;
        registry.Register("connection-1", "user-1", "session-1", () => sessionOneAborts++);
        registry.Register("connection-2", "user-1", "session-1", () => sessionOneAborts++);
        registry.Register("connection-3", "user-1", "session-2", () => sessionTwoAborts++);
        registry.Register("connection-4", "user-2", "session-1", () => otherUserAborts++);

        Assert.Equal(2, registry.AbortSession("user-1", "session-1"));
        Assert.Equal(2, sessionOneAborts);
        Assert.Equal(0, sessionTwoAborts);
        Assert.Equal(0, otherUserAborts);

        Assert.Equal(1, registry.AbortSession("user-1", sessionId: null));
        Assert.Equal(1, sessionTwoAborts);
        Assert.Equal(0, otherUserAborts);
    }

    [Fact]
    public async Task ChangePasswordPersistsPasswordAndFirstLoginGateTogether()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password, requiresPasswordChange: true);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/change-password",
            new ChangePasswordRequest(Password, "Updated-Security-Passw0rd!"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var bootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.False(bootstrap?.CurrentUser?.RequiresPasswordChange);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
    }

    [Fact]
    public async Task RejectedPasswordChangeReturnsFieldErrorsAndKeepsFirstLoginGate()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password, requiresPasswordChange: true);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/change-password",
            new ChangePasswordRequest("Wrong-Current-Passw0rd!", "Updated-Security-Passw0rd!"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("PasswordChangeRejected", problem.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.RootElement.GetProperty("correlationId").GetString()));
        Assert.True(problem.RootElement.GetProperty("fieldErrors").TryGetProperty("currentPassword", out _));
        var bootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.True(bootstrap?.CurrentUser?.RequiresPasswordChange);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/runtime/snapshot")).StatusCode);
    }

    [Fact]
    public async Task FailedLastLoginUpdateReturnsProblemDetailsAndRemovesSession()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<UserManager<DpsUser>>();
            services.AddScoped<UserManager<DpsUser>, FailingExplicitUpdateUserManager>();
        });
        using var client = CreateClient(factory);
        await factory.SeedOperatorAsync(UserName, Password);
        await SetAntiforgeryAsync(client);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(UserName, Password));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("IdentityUpdateFailed", await ReadProblemCodeAsync(response));
        var bootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.Null(bootstrap?.CurrentUser);
    }

    [Fact]
    public async Task AnonymousBootstrapDoesNotExposeDatabaseDiagnosticDetail()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IIdentityDatabaseMigrator>();
            services.AddSingleton<IIdentityDatabaseMigrator, UnavailableIdentityDatabaseMigrator>();
        });
        using var client = CreateClient(factory);

        var responseText = await client.GetStringAsync("/api/v1/bootstrap");
        var bootstrap = JsonSerializer.Deserialize<BootstrapResponse>(responseText, WebJson);

        Assert.NotNull(bootstrap);
        Assert.False(bootstrap.ServiceReady);
        Assert.Contains("IdentityDatabaseUnavailable", bootstrap.OperationalDisabledReasons);
        Assert.DoesNotContain(UnavailableIdentityDatabaseMigrator.SensitiveDiagnostic, responseText);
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

    private static Task<HttpResponseMessage> NegotiateRuntimeHubAsync(HttpClient client) =>
        client.PostAsync("/hubs/dps/negotiate?negotiateVersion=1", content: null);

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("code").GetString();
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

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow = _utcNow.Add(duration);
    }

    private sealed class UnavailableIdentityDatabaseMigrator : IIdentityDatabaseMigrator
    {
        public const string SensitiveDiagnostic =
            "Identity database is unavailable at C:\\ProgramData\\Domec\\DPS\\identity.db: access denied.";

        public Task MigrateAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        public Task ValidateAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        public Task<IdentitySchemaStatus> GetStatusAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new IdentitySchemaStatus("unknown", false, SensitiveDiagnostic));
        }
    }

    private sealed class UnavailableRealtimeDeliveryHealth : IRealtimeDeliveryHealthReader
    {
        public RealtimeDeliveryHealth GetStatus() => new(
            false,
            null,
            DateTimeOffset.UtcNow,
            1,
            0,
            false,
            "RealtimeDeliveryReadFailed");
    }

    private sealed class FailingExplicitUpdateUserManager(
        IUserStore<DpsUser> store,
        IOptions<IdentityOptions> optionsAccessor,
        IPasswordHasher<DpsUser> passwordHasher,
        IEnumerable<IUserValidator<DpsUser>> userValidators,
        IEnumerable<IPasswordValidator<DpsUser>> passwordValidators,
        ILookupNormalizer keyNormalizer,
        IdentityErrorDescriber errors,
        IServiceProvider services,
        ILogger<UserManager<DpsUser>> logger)
        : UserManager<DpsUser>(
            store,
            optionsAccessor,
            passwordHasher,
            userValidators,
            passwordValidators,
            keyNormalizer,
            errors,
            services,
            logger)
    {
        public override Task<IdentityResult> UpdateAsync(DpsUser user) =>
            Task.FromResult(IdentityResult.Failed(new IdentityError
            {
                Code = "InjectedIdentityUpdateFailure",
                Description = "Injected identity update failure.",
            }));
    }
}
