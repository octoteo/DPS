using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Bootstrap;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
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
        Assert.Equal("AccountDisabled", await ReadProblemCodeAsync(response));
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

    private static Task<HttpResponseMessage> NegotiateRuntimeHubAsync(HttpClient client) =>
        client.PostAsync("/hubs/runtime/negotiate?negotiateVersion=1", content: null);

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("code").GetString();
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
