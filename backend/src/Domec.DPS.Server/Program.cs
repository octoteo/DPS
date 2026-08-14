using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Contracts;
using Domec.DPS.Identity;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Domec.DPS.Runtime;
using Domec.DPS.Server;
using Domec.DPS.Server.Endpoints;
using Domec.DPS.Server.Health;
using Domec.DPS.Server.Hosting;
using Domec.DPS.Server.Hubs;
using Domec.DPS.Server.Middleware;
using Domec.DPS.Server.OpenApi;
using Domec.DPS.Server.Realtime;
using Domec.DPS.Server.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);
DpsPathBootstrapper.Resolve(builder.Configuration, builder.Environment);

builder.Host.UseWindowsService(options => options.ServiceName = "Domec DPS Server");
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();

builder.Services.Configure<JsonOptions>(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddHttpContextAccessor();
var configuredTransport = builder.Configuration
    .GetSection(SecurityTransportOptions.SectionName)
    .Get<SecurityTransportOptions>() ?? new SecurityTransportOptions();
var dataProtectionPath = Path.GetFullPath(
    configuredTransport.DataProtectionKeysPath,
    AppContext.BaseDirectory);
Directory.CreateDirectory(dataProtectionPath);
var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("Domec.DPS")
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionPath));
if (OperatingSystem.IsWindows())
{
    dataProtection.ProtectKeysWithDpapi(protectToLocalMachine: true);
}
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";
    options.Cookie.Name = configuredTransport.TransportMode == TransportMode.Https
        ? "__Host-DPS-XSRF"
        : "DPS.XSRF";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = configuredTransport.TransportMode == TransportMode.Https
        ? CookieSecurePolicy.Always
        : CookieSecurePolicy.None;
});
builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
    options.MaximumReceiveMessageSize = 64 * 1024;
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
    options.KeepAliveInterval = TimeSpan.FromSeconds(10);
});
builder.Services.AddSingleton<RuntimeHubConnectionRegistry>();
builder.Services.AddSingleton<DpsSessionConnectionReaper>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<DpsSessionConnectionReaper>());
builder.Services.AddScoped<DpsCookieAuthenticationEvents>();
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<CommandPayloadDocumentTransformer>());

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDpsPersistence(builder.Configuration);
builder.Services.AddDpsIdentity(builder.Configuration);
builder.Services.AddDpsRuntime(builder.Configuration);
builder.Services.AddDpsMaterialRuntime();
builder.Services.AddDpsCapabilityRuntime();
builder.Services.AddSingleton<IRealtimeEventPublisher, SignalRRealtimeEventPublisher>();
builder.Services.AddSingleton<ICommandGatePolicyCatalog, CommandGatePolicyCatalog>();
builder.Services.AddScoped<ICommandTargetGateEvidenceCatalog, CommandTargetGateEvidenceCatalog>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, MaterialSaveGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, CapabilitySaveDraftGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, CapabilityActivateGateEvidenceProvider>();

builder.Services.AddOptions<ReleaseOptions>()
    .Bind(builder.Configuration.GetSection(ReleaseOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<DatabaseStartupOptions>()
    .Bind(builder.Configuration.GetSection(DatabaseStartupOptions.SectionName))
    .Validate(
        options => options.Mode is DatabaseStartupMode.ValidateOnly or DatabaseStartupMode.Migrate,
        "DatabaseStartup Mode is invalid.")
    .Validate(
        options => !builder.Environment.IsProduction() || options.Mode == DatabaseStartupMode.ValidateOnly,
        "Production only supports DatabaseStartup Mode ValidateOnly.")
    .ValidateOnStart();
builder.Services.AddOptions<SecurityTransportOptions>()
    .Bind(builder.Configuration.GetSection(SecurityTransportOptions.SectionName))
    .Validate(options => !string.IsNullOrWhiteSpace(options.DataProtectionKeysPath),
        "DataProtectionKeysPath is required.")
    .Validate(
        options => options.SessionLifetimeMinutes is >= 5 and <= 1440,
        "SessionLifetimeMinutes must be site-configured between 5 and 1440 minutes.")
    .ValidateOnStart();
builder.Services.AddHostedService<SecurityRiskReporter>();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "DPS.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = configuredTransport.TransportMode == TransportMode.Https
        ? CookieSecurePolicy.Always
        : CookieSecurePolicy.None;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(Math.Max(1, configuredTransport.SessionLifetimeMinutes));
    options.SlidingExpiration = false;
    options.EventsType = typeof(DpsCookieAuthenticationEvents);
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(DpsPolicies.PasswordChanged, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireAssertion(context => DpsPolicies.HasCompletedFirstPasswordChange(context.User));
    });
    options.AddPolicy(DpsPolicies.WorkstationUnlocked, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireAssertion(context => DpsPolicies.IsWorkstationUnlocked(context.User));
    });
    options.AddPolicy(DpsPolicies.RecentReauthentication, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new RecentReauthenticationRequirement());
    });
    options.AddPolicy(DpsPolicies.RealtimeDeliveryReady, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new RealtimeDeliveryReadyRequirement());
    });
    foreach (var permission in Permissions.All)
    {
        options.AddPolicy(permission, policy =>
        {
            policy.RequireAuthenticatedUser();
            policy.RequireClaim(Permissions.ClaimType, permission);
            policy.RequireAssertion(context => DpsPolicies.HasCompletedFirstPasswordChange(context.User));
            policy.RequireAssertion(context => DpsPolicies.IsWorkstationUnlocked(context.User));
        });
    }
});
builder.Services.AddSingleton<IAuthorizationHandler, RecentReauthenticationHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, RealtimeDeliveryReadyHandler>();

builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"])
    .AddCheck<BusinessDatabaseHealthCheck>("dps-database", tags: ["ready"])
    .AddCheck<IdentityDatabaseHealthCheck>("identity-database", tags: ["ready"])
    .AddCheck<RealtimeDeliveryHealthCheck>("realtime-delivery", tags: ["ready"])
    .AddCheck<OperationalHealthCheck>("operational", tags: ["operational"]);

var app = builder.Build();
var dataRoot = builder.Configuration["Paths:DataRoot"]
    ?? throw new InvalidOperationException("Paths:DataRoot was not resolved.");
using var dataRootLock = DataRootExclusiveLock.Acquire(dataRoot);
using var dataRootLockShutdownRegistration = app.Lifetime.ApplicationStopped.Register(dataRootLock.Dispose);

app.UseExceptionHandler();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();

if (configuredTransport.TransportMode == TransportMode.Https)
{
    if (!app.Environment.IsDevelopment())
    {
        app.UseHsts();
    }

    app.UseHttpsRedirection();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapPlatformEndpoints();
app.MapCommandEndpoints();
app.MapAuditEndpoints();
app.MapObservabilityEndpoints();
app.MapMaterialEndpoints();
app.MapCapabilityEndpoints();
app.MapDpsHealthEndpoints();
app.MapHub<RuntimeHub>("/hubs/runtime", options =>
    {
        options.CloseOnAuthenticationExpiration = true;
    })
    .RequireAuthorization(
        Permissions.ProductionRead,
        DpsPolicies.PasswordChanged,
        DpsPolicies.RealtimeDeliveryReady);
app.MapFallbackToFile("index.html");

await InitializeDatabasesAsync(app.Services, app.Lifetime.ApplicationStopping);
await app.RunAsync();

static async Task InitializeDatabasesAsync(IServiceProvider services, CancellationToken cancellationToken)
{
    await using var scope = services.CreateAsyncScope();
    var startup = scope.ServiceProvider.GetRequiredService<
        Microsoft.Extensions.Options.IOptions<DatabaseStartupOptions>>().Value;
    var business = scope.ServiceProvider.GetRequiredService<IBusinessDatabaseMigrator>();
    var identity = scope.ServiceProvider.GetRequiredService<IIdentityDatabaseMigrator>();

    if (startup.Mode == DatabaseStartupMode.Migrate)
    {
        await business.MigrateAsync(cancellationToken);
        await identity.MigrateAsync(cancellationToken);
        return;
    }

    await business.ValidateAsync(cancellationToken);
    await identity.ValidateAsync(cancellationToken);
}

public partial class Program;
