using System.Diagnostics;
using Domec.DPS.Contracts.System;
using System.Security.Claims;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Bootstrap;
using Domec.DPS.Contracts.Runtime;
using Domec.DPS.Application.Commands;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Domec.DPS.Runtime.Projection;
using Domec.DPS.Server.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Server.Endpoints;

internal static partial class PlatformEndpoints
{
    private const string DpsDatabaseUnavailable = "DpsDatabaseUnavailable";
    private const string IdentityDatabaseUnavailable = "IdentityDatabaseUnavailable";
    private const string RealtimeDeliveryUnavailable = "RealtimeDeliveryUnavailable";

    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1").WithTags("Platform");
        group.MapGet("/bootstrap", GetBootstrapAsync)
            .Produces<BootstrapResponse>()
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .AllowAnonymous();
        group.MapGet("/runtime/snapshot", GetSnapshotAsync)
            .Produces<RuntimeSnapshotResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.ProductionRead);
        group.MapGet("/alarms/history", GetAlarmHistoryAsync)
            .Produces<AlarmProjectionResponse[]>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.ProductionRead);
        group.MapPost("/system/exit-kiosk", ExitKiosk)
            .Produces<ExitKioskResponse>()
            .AllowAnonymous();
        group.MapPost("/system/open-keyboard", OpenKeyboard)
            .Produces<OpenKeyboardResponse>()
            .AllowAnonymous();
        group.MapPost("/runtime/operating-mode", SetOperatingModeAsync)
            .Produces<OperatingModeUpdateResponse>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceControl);
        return endpoints;
    }

    private static async Task<IResult> GetBootstrapAsync(
        HttpContext httpContext,
        IOptions<ReleaseOptions> releaseOptions,
        [Microsoft.AspNetCore.Mvc.FromServices] IRuntimeProjectionReader projectionReader,
        IBusinessDatabaseMigrator businessMigrator,
        IIdentityDatabaseMigrator identityMigrator,
        IRealtimeDeliveryHealthReader realtimeDeliveryHealth,
        UserManager<DpsUser> userManager,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken,
        [Microsoft.AspNetCore.Mvc.FromServices] ISystemConfigReader? configReader = null)
    {
        var projection = await projectionReader.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var business = await businessMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var identity = await identityMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var realtimeDelivery = realtimeDeliveryHealth.GetStatus();
        var currentUser = httpContext.User.Identity?.IsAuthenticated == true
            ? await CreateCurrentUserAsync(httpContext, userManager).ConfigureAwait(false)
            : null;
        var serviceReady = business.Writable &&
            identity.Writable &&
            realtimeDelivery.Ready &&
            projection.ServiceReady;
        var reasons = projection.OperationalDisabledReasons
            .Concat(business.Writable ? [] : [DpsDatabaseUnavailable])
            .Concat(identity.Writable ? [] : [IdentityDatabaseUnavailable])
            .Concat(realtimeDelivery.Ready
                ? []
                : [realtimeDelivery.DisabledReason ?? RealtimeDeliveryUnavailable])
            .ToArray();
        LogUnavailableDatabase(
            loggerFactory.CreateLogger(typeof(PlatformEndpoints).FullName!),
            "production database",
            business.Writable,
            business.DisabledReason);
        LogUnavailableDatabase(
            loggerFactory.CreateLogger(typeof(PlatformEndpoints).FullName!),
            "identity.db",
            identity.Writable,
            identity.DisabledReason);
        var release = releaseOptions.Value;
        var reauthEnabled = configReader is not null
            ? (await configReader
                .GetValueAsync<bool>(RecentReauthenticationHandler.ReauthenticationEnabledConfigCode, cancellationToken)
                .ConfigureAwait(false)) ?? true
            : true;

        return Results.Ok(new BootstrapResponse(
            release.ApiContractVersion,
            release.RealtimeContractVersion,
            release.ServerReleaseId,
            release.HmiReleaseId,
            new SchemaVersionsResponse(business.Version, identity.Version),
            projection.ServerEpoch,
            projection.RuntimeState,
            serviceReady,
            serviceReady && projection.OperationalReady,
            reasons,
            currentUser,
            projection.GeneratedAt,
            reauthEnabled));
    }

    private static async Task<IResult> GetSnapshotAsync(
        [Microsoft.AspNetCore.Mvc.FromServices] IRuntimeProjectionReader projectionReader,
        IBusinessDatabaseMigrator businessMigrator,
        IIdentityDatabaseMigrator identityMigrator,
        IRealtimeDeliveryHealthReader realtimeDeliveryHealth,
        IAlarmStore alarmStore,
        [Microsoft.AspNetCore.Mvc.FromServices] Domec.DPS.Communication.Runtime.Ledger.IDeviceRuntimeHealthReader? healthReader,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var projection = await projectionReader.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var business = await businessMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var identity = await identityMigrator.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var realtimeDelivery = realtimeDeliveryHealth.GetStatus();
        var serviceReady = projection.ServiceReady &&
            business.Writable &&
            identity.Writable &&
            realtimeDelivery.Ready;
        var disabledReasons = projection.OperationalDisabledReasons
            .Concat(business.Writable ? [] : [DpsDatabaseUnavailable])
            .Concat(identity.Writable ? [] : [IdentityDatabaseUnavailable])
            .Concat(realtimeDelivery.Ready
                ? []
                : [realtimeDelivery.DisabledReason ?? RealtimeDeliveryUnavailable])
            .ToArray();
        var mode = Enum.TryParse<OperatingMode>(projection.OperatingMode, out var parsed)
            ? parsed
            : OperatingMode.Unknown;
        var runtimeState = Enum.TryParse<RuntimeState>(projection.RuntimeState, out var parsedRuntimeState)
            ? parsedRuntimeState
            : RuntimeState.Unknown;

        var deviceHealthList = healthReader?.CaptureSnapshot().Devices
            .Select(d => DeviceHealthAndFreshnessEvaluator.Evaluate(d, timeProvider))
            .ToArray() ?? [];

        return Results.Ok(new RuntimeSnapshotResponse(
            projection.ServerEpoch,
            projection.SnapshotVersion,
            projection.LastStreamSequence,
            projection.GeneratedAt,
            mode,
            runtimeState,
            serviceReady,
            serviceReady && projection.OperationalReady,
            disabledReasons,
            deviceHealthList,
            projection.ActiveCommandCount,
            projection.ActiveCommandsTruncated,
            projection.ActiveCommands.Select(command => new CommandProjectionResponse(
                command.CommandId.ToString("D"),
                command.CommandType,
                command.State.ToString(),
                command.Version,
                command.UpdatedAt,
                command.CorrelationId,
                command.FailureCode,
                command.FailureDetail)).ToArray(),
            (await alarmStore.ListActiveAsync(50, cancellationToken).ConfigureAwait(false))
                .Select(alarm => new AlarmProjectionResponse(
                    alarm.AlarmId,
                    alarm.Severity,
                    alarm.Code,
                    alarm.Message,
                    alarm.Source,
                    alarm.RaisedAt,
                    Acknowledged: alarm.State == AlarmStates.Acknowledged,
                    alarm.Version))
                .ToArray()));
    }

    private static async Task<IResult> GetAlarmHistoryAsync(
        IAlarmStore alarmStore,
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        var severity = request.Query["severity"].ToString();
        var source = request.Query["source"].ToString();
        var state = request.Query["state"].ToString();
        var keyword = request.Query["keyword"].ToString();
        DateTimeOffset? startTime = DateTimeOffset.TryParse(request.Query["startTime"], out var st) ? st : null;
        DateTimeOffset? endTime = DateTimeOffset.TryParse(request.Query["endTime"], out var et) ? et : null;
        int limit = int.TryParse(request.Query["limit"], out var lim) ? lim : 100;

        var records = await alarmStore.QueryHistoryAsync(
            new AlarmHistoryQuery(
                string.IsNullOrWhiteSpace(severity) ? null : severity,
                string.IsNullOrWhiteSpace(source) ? null : source,
                string.IsNullOrWhiteSpace(state) ? null : state,
                string.IsNullOrWhiteSpace(keyword) ? null : keyword,
                startTime,
                endTime,
                limit),
            cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(records.Select(alarm => new AlarmProjectionResponse(
            alarm.AlarmId,
            alarm.Severity,
            alarm.Code,
            alarm.Message,
            alarm.Source,
            alarm.RaisedAt,
            alarm.State == AlarmStates.Acknowledged,
            alarm.Version)).ToArray());
    }

    private static async Task<CurrentUserResponse?> CreateCurrentUserAsync(
        HttpContext context,
        UserManager<DpsUser> userManager)
    {
        var user = await userManager.GetUserAsync(context.User).ConfigureAwait(false);
        if (user is null)
        {
            return null;
        }

        var authentication = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme).ConfigureAwait(false);
        var roles = context.User.FindAll(ClaimTypes.Role).Select(claim => claim.Value).Distinct().Order().ToArray();
        var permissions = DpsPolicies.IsSuperAdmin(context.User)
            ? Permissions.All.OrderBy(value => value, StringComparer.Ordinal).ToArray()
            : context.User.FindAll(Permissions.ClaimType).Select(claim => claim.Value).Distinct().Order().ToArray();
        return new CurrentUserResponse(
            user.Id.ToString("D"),
            user.UserName!,
            user.DisplayName,
            roles,
            permissions,
            user.RequiresPasswordChange,
            !DpsPolicies.IsWorkstationUnlocked(context.User),
            authentication.Properties?.ExpiresUtc,
            AuthEndpoints.ReadReauthentication(context.User));
    }

    private static void LogUnavailableDatabase(
        ILogger logger,
        string databaseName,
        bool writable,
        string? diagnosticDetail)
    {
        if (!writable)
        {
            DatabaseUnavailable(
                logger,
                databaseName,
                diagnosticDetail ?? "No diagnostic detail was provided by the database health source.");
        }
    }

    [LoggerMessage(
        2202,
        LogLevel.Warning,
        "Database {databaseName} is unavailable. DiagnosticDetail={diagnosticDetail}")]
    private static partial void DatabaseUnavailable(
        ILogger logger,
        string databaseName,
        string diagnosticDetail);

    /// <summary>
    /// 处理工业触控一体机退出全屏 Kiosk 接口（由前台隐蔽手势或运维工具触发）。
    /// </summary>
    private static IResult ExitKiosk(
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger(typeof(PlatformEndpoints).FullName!);
        LogKioskExitRequested(logger);

        // 异步延迟执行退出：确保先向客户端完整返回 HTTP 200 OK，避免前端因进程突发终止收到网络连接重置错误
        _ = Task.Run(async () =>
        {
            await Task.Delay(300).ConfigureAwait(false);
            try
            {
                ExitKioskProcesses(logger);
            }
            catch (Exception ex)
            {
                LogKioskExitFailed(logger, ex);
            }
        });

        return Results.Ok(new ExitKioskResponse(true, "触控全屏退出请求已受理，正在返回 Windows 桌面..."));
    }

    /// <summary>
    /// 精准终止 KioskLauncher 守护启动器与关联的 Edge Kiosk 浏览器进程。
    /// </summary>
    private static void ExitKioskProcesses(ILogger logger)
    {
        LogKioskCleanupStarted(logger);

        // 1. 优先精准终止 KioskLauncher 守护启动器
        // KioskLauncher 配置了 Windows 原生 Job Object (JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE)，
        // 终止 KioskLauncher 时，Windows 内核会自动级联销毁由它启动的全部浏览器子进程，杜绝孤儿脱钩
        var launchers = Process.GetProcessesByName("Domec.DPS.KioskLauncher");
        foreach (var launcher in launchers)
        {
            try
            {
                LogKioskLauncherTerminating(logger, launcher.Id);
                launcher.Kill(entireProcessTree: true);
                launcher.Dispose();
            }
            catch (Exception ex)
            {
                LogKioskLauncherTerminationFailed(logger, ex);
            }
        }

        // 2. 深度兜底清理：针对独立脱钩运行或手工快捷方式拉起的 Kiosk 浏览器进行精准命令行特征匹配
        // 严禁无差别 kill 所有 msedge 进程，避免误伤宿主机非 Kiosk 个人浏览器窗口
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -and ($_.CommandLine -like '*Domec*DPS*Kiosk*' -or $_.CommandLine -like '*EdgeProfile*' -or ($_.Name -eq 'msedge.exe' -and $_.CommandLine -like '*--kiosk*')) } | Stop-Process -Force -ErrorAction SilentlyContinue\"",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                };
                using var ps = Process.Start(psi);
                ps?.WaitForExit(3000);
            }
            catch (Exception ex)
            {
                LogBrowserCleanupFailed(logger, ex);
            }
        }

        LogKioskCleanupFinished(logger);
    }

    [LoggerMessage(2210, LogLevel.Information, "Received request to exit Kiosk mode via HMI gesture.")]
    private static partial void LogKioskExitRequested(ILogger logger);

    [LoggerMessage(2211, LogLevel.Information, "Cleaning up Kiosk supervisor and browser processes...")]
    private static partial void LogKioskCleanupStarted(ILogger logger);

    [LoggerMessage(2212, LogLevel.Information, "Terminating KioskLauncher process (PID: {pid})...")]
    private static partial void LogKioskLauncherTerminating(ILogger logger, int pid);

    [LoggerMessage(2213, LogLevel.Warning, "Failed to terminate KioskLauncher process.")]
    private static partial void LogKioskLauncherTerminationFailed(ILogger logger, Exception ex);

    [LoggerMessage(2214, LogLevel.Warning, "Failed to clean up browser processes via PowerShell command.")]
    private static partial void LogBrowserCleanupFailed(ILogger logger, Exception ex);

    [LoggerMessage(2215, LogLevel.Information, "Kiosk process cleanup finished successfully. Returned to Windows desktop.")]
    private static partial void LogKioskCleanupFinished(ILogger logger);

    [LoggerMessage(2216, LogLevel.Error, "Exception occurred while exiting Kiosk mode.")]
    private static partial void LogKioskExitFailed(ILogger logger, Exception ex);

    /// <summary>
    /// 处理工业触控一体机唤起屏幕触摸键盘接口（由前台辅助按钮触发）。
    private static IResult OpenKeyboard(
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger(typeof(PlatformEndpoints).FullName!);
        LogKeyboardOpenRequested(logger);

        if (!OperatingSystem.IsWindows())
        {
            return Results.Ok(new OpenKeyboardResponse(false, "非 Windows 系统环境，无需唤起触摸键盘。"));
        }

        try
        {
            // 优先通过预置的交互式计划任务在当前活跃控制台会话唤起 TabTip.exe
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = "/run /tn \"DPS_Open_Keyboard\"",
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(2000);

            if (proc == null || proc.ExitCode != 0)
            {
                // 兜底直接尝试启动 TabTip / osk
                var fallbackPsi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"if (Test-Path 'C:\\Program Files\\Common Files\\microsoft shared\\ink\\TabTip.exe') { Start-Process 'C:\\Program Files\\Common Files\\microsoft shared\\ink\\TabTip.exe' } else { Start-Process osk.exe }\"",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                };
                using var fb = Process.Start(fallbackPsi);
                fb?.WaitForExit(2000);
            }

            LogKeyboardOpenFinished(logger);
            return Results.Ok(new OpenKeyboardResponse(true, "已请求唤起屏幕触摸键盘。"));
        }
        catch (Exception ex)
        {
            LogKeyboardOpenFailed(logger, ex);
            return Results.Ok(new OpenKeyboardResponse(false, "非 Windows 系统环境，无需唤起触摸键盘。"));
        }
    }

    [LoggerMessage(2217, LogLevel.Information, "Received request to open touch keyboard via HMI button.")]
    private static partial void LogKeyboardOpenRequested(ILogger logger);

    [LoggerMessage(2218, LogLevel.Information, "Triggered touch keyboard invocation task.")]
    private static partial void LogKeyboardOpenFinished(ILogger logger);

    [LoggerMessage(2219, LogLevel.Error, "Exception occurred while opening touch keyboard.")]
    private static partial void LogKeyboardOpenFailed(ILogger logger, Exception ex);

    private static IResult SetOperatingModeAsync(
        [Microsoft.AspNetCore.Mvc.FromBody] OperatingModeUpdateRequest request,
        [Microsoft.AspNetCore.Mvc.FromServices] IRuntimeOperatingModeCoordinator? coordinator,
        [Microsoft.AspNetCore.Mvc.FromServices] TimeProvider timeProvider)
    {
        if (coordinator is null)
        {
            return Results.BadRequest(new ProblemDetails
            {
                Title = "Mode coordinator unavailable",
                Detail = "Runtime operating mode coordinator is not registered.",
                Status = StatusCodes.Status400BadRequest
            });
        }

        string previousMode = coordinator.GetCurrentMode();
        if (!coordinator.TrySetMode(request.Mode, out var errorMessage))
        {
            return Results.BadRequest(new ProblemDetails
            {
                Title = "Invalid operating mode",
                Detail = errorMessage,
                Status = StatusCodes.Status400BadRequest
            });
        }

        return Results.Ok(new OperatingModeUpdateResponse(
            PreviousMode: previousMode,
            CurrentMode: coordinator.GetCurrentMode(),
            UpdatedAtUtc: timeProvider.GetUtcNow()));
    }
}

public sealed record OperatingModeUpdateRequest(string Mode);
public sealed record OperatingModeUpdateResponse(string PreviousMode, string CurrentMode, DateTimeOffset UpdatedAtUtc);