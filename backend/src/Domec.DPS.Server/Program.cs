using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Communication.Modbus;
using Domec.DPS.Communication.OpcUa;
using Domec.DPS.Communication.Runtime;
using Domec.DPS.Communication.Tcp;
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
using Domec.DPS.Communication.Runtime.Ledger;
#if INCLUDE_SIMULATOR
using Domec.DPS.Server.Simulation;
#endif
using Domec.DPS.Server.Middleware;
using Domec.DPS.Server.OpenApi;
using Domec.DPS.Server.Realtime;
using Domec.DPS.Server.Services;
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
builder.Services.AddDpsDeviceRuntime();
builder.Services.AddDpsRecipeRuntime(builder.Configuration);
builder.Services.AddDpsProductionRuntime();
builder.Services.AddSingleton<ICommandExecutor, UserDisableCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, AlarmAcknowledgeCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, AlarmResetCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, UserResetPasswordCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, RoleSavePermissionsCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, UserCreateCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, UserAssignRolesCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, RoleCreateCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, SystemConfigSaveCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, SystemConfigDeleteCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, DictTypeSaveCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, DictTypeDeleteCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, DictDataSaveCommandExecutor>();
builder.Services.AddSingleton<ICommandExecutor, DictDataDeleteCommandExecutor>();
// 设备通信运行时 + 三协议 Driver（文档 #42）：IDeviceLedgerSource/Profile 解析/写审计 Sink
// 由 AddDpsPersistence 提供持久化实现（后注册覆盖内存实现）。
// DeviceRuntimeHost 为 HostedService：在 InitializeDatabasesAsync 完成后的 app.RunAsync() 启动阶段启动，
// 天然满足"数据库初始化成功之后再加载台账"的时序要求（HostedService 由 RunAsync 启动）。
#if INCLUDE_SIMULATOR
if (builder.Environment.IsDevelopment() &&
    builder.Configuration.GetValue("DeviceSimulation:Enabled", false))
{
    // R13 本地模拟产线：仅显式 IncludeSimulator build + Development 生效。
    builder.Services.AddHostedService<SimulationLedgerBootstrapper>();
}
#endif

builder.Services.AddDpsCommunicationRuntime(builder.Configuration)
    .AddDpsOpcUaDriver(options =>
    {
        // TODO_SITE_CONFIRMATION：证书存储位置由现场签署（Communication:OpcUaCertificateStorePath）；
        // 未配置时保持 Driver 的开发默认值（用户本地数据目录，文档 #46 生产必须显式配置）。
        var certificateStorePath = builder.Configuration["Communication:OpcUaCertificateStorePath"];
        if (!string.IsNullOrWhiteSpace(certificateStorePath))
        {
            options.PkiRootPath = certificateStorePath;
        }
    })
    .AddDpsModbusTcpDriver()
    .AddDpsCustomTcpDriver();
builder.Services.AddDeviceIoTelemetryDecorator();
#if INCLUDE_SIMULATOR
    // R13 模拟产线：仅模拟构建暴露 InMemory 具体类型供 Bootstrapper 使用。
    builder.Services.AddSingleton<InMemoryDeviceLedgerSource>(sp =>
        (InMemoryDeviceLedgerSource)sp.GetRequiredService<IDeviceLedgerSource>());
    builder.Services.AddSingleton<InMemoryCommunicationProfileSource>(sp =>
        (InMemoryCommunicationProfileSource)sp.GetRequiredService<ICommunicationProfileSource>());
#endif
builder.Services.AddSingleton<IRealtimeEventPublisher, SignalRRealtimeEventPublisher>();
builder.Services.AddSingleton<ICommandGatePolicyCatalog, CommandGatePolicyCatalog>();
builder.Services.AddScoped<ICommandTargetGateEvidenceCatalog, CommandTargetGateEvidenceCatalog>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, MaterialSaveGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, MaterialDeleteGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, PalletSaveGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, PalletDeleteGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, CapabilitySaveDraftGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, CapabilityActivateGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DeviceLedgerSaveGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DeviceLedgerActivateGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DeviceLedgerDraftDiscardGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, ObservationRebuildGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, RecipeSaveDraftGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, RecipeCreateRevisionGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, RecipePublishGateEvidenceProvider>();



foreach (var commandType in new[] { CommandTypes.StationRegister, CommandTypes.StationUpdateConfig, CommandTypes.StationSetPalletPresence })
{
    builder.Services.AddScoped<ICommandTargetGateEvidenceProvider>(provider =>
        ActivatorUtilities.CreateInstance<StationGateEvidenceProvider>(provider, commandType));
}
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, PalletStartCycleGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, PalletRequestClearGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, PalletConfirmClearedGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, PalletUpdateOrderGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, PalletDeleteOrderGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, PalletBatchDeleteOrdersGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, RecollectPickArrivalGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, UserDisableGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, AlarmAcknowledgeGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, AlarmResetGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, UserResetPasswordGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, RoleSavePermissionsGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, UserCreateGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, UserAssignRolesGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, RoleCreateGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, SystemConfigSaveGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, SystemConfigDeleteGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DictTypeSaveGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DictTypeDeleteGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DictDataSaveGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DictDataDeleteGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, CalibrationSaveGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DeviceStartJogGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DeviceHomeGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DeviceParkGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DeviceSetSuctionGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DeviceManualPositionGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DeviceCalibrateGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, DeviceWritePointGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, BomCreateHeaderGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, BomUpdateHeaderGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, BomDeleteHeaderGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, BomAddItemGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, BomUpdateItemGateEvidenceProvider>();
builder.Services.AddScoped<ICommandTargetGateEvidenceProvider, BomRemoveItemGateEvidenceProvider>();
builder.Services.AddScoped<ISubscriptionQueryService, SubscriptionQueryService>();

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
    options.AddPolicy(DpsPolicies.BomReadOrInspectionRead, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireAssertion(context =>
            DpsPolicies.IsSuperAdmin(context.User) ||
            context.User.HasClaim(Permissions.ClaimType, Permissions.BomRead) ||
            context.User.HasClaim(Permissions.ClaimType, Permissions.InspectionRead));
        policy.RequireAssertion(context =>
            DpsPolicies.IsSuperAdmin(context.User) ||
            DpsPolicies.HasCompletedFirstPasswordChange(context.User));
        policy.RequireAssertion(context =>
            DpsPolicies.IsSuperAdmin(context.User) ||
            DpsPolicies.IsWorkstationUnlocked(context.User));
    });
    foreach (var permission in Permissions.All)
    {
        options.AddPolicy(permission, policy =>
        {
            policy.RequireAuthenticatedUser();
            policy.RequireAssertion(context =>
                DpsPolicies.IsSuperAdmin(context.User) ||
                context.User.HasClaim(Permissions.ClaimType, permission));
            policy.RequireAssertion(context =>
                DpsPolicies.IsSuperAdmin(context.User) ||
                DpsPolicies.HasCompletedFirstPasswordChange(context.User));
            policy.RequireAssertion(context =>
                DpsPolicies.IsSuperAdmin(context.User) ||
                DpsPolicies.IsWorkstationUnlocked(context.User));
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
    .AddCheck<DeviceRuntimeHealthCheck>("device-runtime", tags: ["ready", "operational"])
    .AddCheck<OperationalHealthCheck>("operational", tags: ["operational"]);

var app = builder.Build();
var dataRoot = builder.Configuration["Paths:DataRoot"]
    ?? throw new InvalidOperationException("Paths:DataRoot was not resolved.");
using var dataRootLock = DataRootExclusiveLock.Acquire(dataRoot);
using var dataRootLockShutdownRegistration = app.Lifetime.ApplicationStopped.Register(dataRootLock.Dispose);
DataRootRecoveryGuard.ThrowIfRestoreIncomplete(dataRoot);

// 启动选项先行验证：显式解析触发与 ValidateOnStart 相同的选项验证链，
// 使 Release/DatabaseStartup/SecurityTransport 配置错误先于 ACL 校验与数据库初始化失败，
// 避免 ACL 异常掩盖更根本的配置错误（如 SessionLifetimeMinutes 未现场签署）。
ValidateStartupOptions(app.Services);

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
app.MapBomEndpoints();
app.MapPalletEndpoints();
app.MapCapabilityEndpoints();
app.MapDeviceEndpoints();
app.MapSubscriptionEndpoints();
app.MapRecipeEndpoints();
app.MapProductionEndpoints();
app.MapTraceSystemEndpoints();
app.MapSystemConfigEndpoints();
app.MapDictEndpoints();
app.MapCalibrationEndpoints();
app.MapDpsHealthEndpoints();
app.MapHub<RuntimeHub>("/hubs/dps", options =>
    {
        options.CloseOnAuthenticationExpiration = true;
    })
    .RequireAuthorization(
        Permissions.ProductionRead,
        DpsPolicies.PasswordChanged,
        DpsPolicies.RealtimeDeliveryReady);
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

// ACL 校验置于选项验证与数据库初始化之后、监听启动之前：
// Production 下 ACL 违规仍拒绝启动（拦截语义保留），但不再掩盖选项/数据库校验错误。
await ValidateDataRootAclAsync(app.Services, app.Environment, dataRoot, dataProtectionPath, app.Lifetime.ApplicationStopping);

await app.RunAsync();

static void ValidateStartupOptions(IServiceProvider services)
{
    // 解析 .Value 触发完整选项验证链（DataAnnotations + Validate 委托），与 ValidateOnStart 等价。
    _ = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ReleaseOptions>>().Value;
    _ = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<DatabaseStartupOptions>>().Value;
    _ = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<SecurityTransportOptions>>().Value;
}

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

static async Task ValidateDataRootAclAsync(
    IServiceProvider services,
    IHostEnvironment environment,
    string dataRoot,
    string dataProtectionKeysPath,
    CancellationToken cancellationToken)
{
    var logger = services.GetRequiredService<ILogger<DataRootAclValidator>>();
    var startupOptions = services.GetRequiredService<
        Microsoft.Extensions.Options.IOptions<DatabaseStartupOptions>>().Value;
    var validator = new DataRootAclValidator(dataRoot, dataProtectionKeysPath, logger);
    var result = await validator.ValidateAsync(cancellationToken);

    if (result.IsCompliant)
    {
        return;
    }

    var isMaintenance = startupOptions.Mode == DatabaseStartupMode.Migrate;
    var violationSummary = string.Join(
        "; ",
        result.Violations.Select(v => $"[{v.Category}] {v.Description}"));

    if (isMaintenance)
    {
        Program.LogAclMaintenanceBypass(logger, violationSummary);
        return;
    }

    if (environment.IsProduction())
    {
        throw new InvalidOperationException(
            "DataRoot ACL validation failed in Production; the server refuses to start with an insecure ACL. " +
            "Run Install-DpsAcl.ps1 to disable inheritance and retain only Service Account, Administrators, " +
            "and SYSTEM Allow entries on DataRoot and data-protection-keys. " +
            "To bypass for repair, set DatabaseStartup:Mode=Migrate (Maintenance mode). " +
            $"Violations: {violationSummary}");
    }

    Program.LogAclDevelopmentBypass(logger, violationSummary);
}

public partial class Program
{
    [LoggerMessage(
        2301,
        LogLevel.Warning,
        "DataRoot ACL validation failed but Maintenance mode (DatabaseStartup:Migrate) is active; " +
        "continuing startup for repair. Violations: {Violations}. " +
        "Fix ACL via Install-DpsAcl.ps1 before switching to Operational mode.")]
    private static partial void LogAclMaintenanceBypass(ILogger logger, string violations);

    [LoggerMessage(
        2302,
        LogLevel.Warning,
        "DataRoot ACL validation failed in Development; continuing startup. " +
        "Fix ACL via Install-DpsAcl.ps1 before Production deployment. Violations: {Violations}.")]
    private static partial void LogAclDevelopmentBypass(ILogger logger, string violations);
}
