using System.Globalization;
using System.Security.Claims;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Security;
using Domec.DPS.Identity.Sessions;
using Domec.DPS.Server.Hubs;
using Domec.DPS.Server.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Server.Endpoints;

internal static partial class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1").WithTags("Authentication");

        group.MapGet("/security/antiforgery", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            return Results.Ok(new AntiforgeryTokenResponse(tokens.HeaderName!, tokens.RequestToken!));
        })
            .Produces<AntiforgeryTokenResponse>()
            .AllowAnonymous();

        group.MapPost("/auth/login", LoginAsync)
            .Produces<LoginResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status423Locked)
            .AllowAnonymous()
            .AddEndpointFilter<AntiforgeryEndpointFilter>();

        group.MapPost("/auth/logout", async (
                HttpContext httpContext,
                ClaimsPrincipal principal,
                DpsSignInManager signInManager,
                IDpsSessionStore sessions,
                RuntimeHubConnectionRegistry hubConnections,
                TimeProvider timeProvider) =>
            {
                if (TryGetSessionIdentity(principal, out var userId, out var sessionId))
                {
                    await sessions.RevokeAsync(
                        sessionId,
                        userId,
                        timeProvider.GetUtcNow(),
                        httpContext.RequestAborted).ConfigureAwait(false);
                    hubConnections.AbortSession(userId.ToString("D"), sessionId);
                }

                await signInManager.SignOutAsync().ConfigureAwait(false);
                return Results.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized)
            .RequireAuthorization()
            .AddEndpointFilter<AntiforgeryEndpointFilter>();

        group.MapPost("/auth/change-password", ChangePasswordAsync)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .RequireAuthorization(DpsPolicies.WorkstationUnlocked)
            .AddEndpointFilter<AntiforgeryEndpointFilter>();

        group.MapPost("/auth/lock", LockWorkstationAsync)
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized)
            .RequireAuthorization(DpsPolicies.PasswordChanged)
            .AddEndpointFilter<AntiforgeryEndpointFilter>();

        group.MapPost("/auth/unlock", UnlockWorkstationAsync)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked)
            .RequireAuthorization()
            .AddEndpointFilter<AntiforgeryEndpointFilter>();

        group.MapPost("/auth/reauthenticate", ReauthenticateAsync)
            .Produces<ReauthenticateResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status423Locked)
            .RequireAuthorization(DpsPolicies.PasswordChanged, DpsPolicies.WorkstationUnlocked)
            .AddEndpointFilter<AntiforgeryEndpointFilter>();

        return endpoints;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        HttpContext httpContext,
        UserManager<DpsUser> userManager,
        DpsSignInManager signInManager,
        IDpsSessionStore sessions,
        ISystemConfigReader configReader,
        RuntimeHubConnectionRegistry hubConnections,
        IOptions<SecurityTransportOptions> securityOptions,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory)
    {
        var user = await userManager.FindByNameAsync(request.UserName).ConfigureAwait(false);
        if (user is null || user.IsDisabled)
        {
            return InvalidCredentials(httpContext);
        }

        var result = await signInManager.CheckPasswordSignInAsync(
            user,
            request.Password,
            lockoutOnFailure: true).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return InvalidCredentials(
                httpContext,
                result.IsLockedOut ? "AccountLocked" : "InvalidCredentials");
        }

        user.LastLoginAt = timeProvider.GetUtcNow();
        var update = await userManager.UpdateAsync(user).ConfigureAwait(false);
        if (!update.Succeeded)
        {
            LogIdentityOperationFailed(
                loggerFactory.CreateLogger(typeof(AuthEndpoints).FullName!),
                "UpdateLastLoginAt",
                ErrorCodes(update),
                httpContext.TraceIdentifier);
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return IdentityPersistenceFailure(httpContext);
        }

        var issuedAt = timeProvider.GetUtcNow();
        // 系统参数热消费（fail-closed）：会话时长覆盖与单设备登录。
        // 参数缺失/非法时回落 appsettings 部署默认值。
        var configuredLifetime = await configReader
            .GetValueAsync<int>("security.session.lifetimeMinutes", httpContext.RequestAborted)
            .ConfigureAwait(false);
        var effectiveLifetime = configuredLifetime is >= 5 and <= 1440
            ? TimeSpan.FromMinutes(configuredLifetime.Value)
            : securityOptions.Value.SessionLifetime;

        var singleDeviceLogin = await configReader
            .GetValueAsync<bool>("security.login.singleDeviceEnabled", httpContext.RequestAborted)
            .ConfigureAwait(false);
        if (singleDeviceLogin == true)
        {
            var revokedSessionIds = await sessions.RevokeAllForUserAsync(
                user.Id,
                issuedAt,
                httpContext.RequestAborted).ConfigureAwait(false);
            foreach (var revokedSessionId in revokedSessionIds)
            {
                hubConnections.AbortSession(user.Id.ToString("D"), revokedSessionId);
            }
        }

        var expiresAt = issuedAt.Add(effectiveLifetime);
        var session = new DpsSessionState(
            Guid.NewGuid().ToString("N"),
            user.Id,
            issuedAt,
            expiresAt,
            null,
            null,
            null,
            user.SecurityStamp ?? string.Empty,
            1);
        try
        {
            await sessions.CreateAsync(session, httpContext.RequestAborted).ConfigureAwait(false);
            await signInManager.SignInWithClaimsAsync(
                user,
                new AuthenticationProperties
                {
                    AllowRefresh = false,
                    IsPersistent = request.RememberMe,
                    IssuedUtc = issuedAt,
                    ExpiresUtc = expiresAt,
                },
                CreateSessionClaims(session, issuedAt)).ConfigureAwait(false);
        }
        catch
        {
            await sessions.RevokeAsync(
                session.SessionId,
                session.UserId,
                timeProvider.GetUtcNow(),
                CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return Results.Ok(new LoginResponse(
            user.Id.ToString("D"),
            user.UserName!,
            user.DisplayName,
            user.RequiresPasswordChange,
            expiresAt));
    }

    private static async Task<IResult> ChangePasswordAsync(
        ChangePasswordRequest request,
        HttpContext httpContext,
        ClaimsPrincipal principal,
        UserManager<DpsUser> userManager,
        DpsSignInManager signInManager,
        IDpsSessionStore sessions,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory)
    {
        var user = await userManager.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        var originalRequiresPasswordChange = user.RequiresPasswordChange;
        user.RequiresPasswordChange = false;
        var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword)
            .ConfigureAwait(false);
        if (!result.Succeeded)
        {
            user.RequiresPasswordChange = originalRequiresPasswordChange;
            if (result.Errors.All(IsPasswordInputError))
            {
                return PasswordChangeRejected(httpContext, result);
            }

            LogIdentityOperationFailed(
                loggerFactory.CreateLogger(typeof(AuthEndpoints).FullName!),
                "ChangePassword",
                ErrorCodes(result),
                httpContext.TraceIdentifier);
            return IdentityPersistenceFailure(httpContext);
        }

        if (!TryGetSessionIdentity(principal, out var sessionUserId, out var sessionId) ||
            sessionUserId != user.Id ||
            !await sessions.RefreshSecurityStampAsync(
                sessionId,
                user.Id,
                user.SecurityStamp ?? string.Empty,
                timeProvider.GetUtcNow(),
                httpContext.RequestAborted).ConfigureAwait(false))
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return SessionUnavailable(httpContext);
        }

        var session = await sessions.FindAsync(sessionId, httpContext.RequestAborted).ConfigureAwait(false);
        if (session is null)
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return SessionUnavailable(httpContext);
        }

        await ReplaceSessionCookieAsync(
            httpContext,
            signInManager,
            user,
            session,
            timeProvider.GetUtcNow()).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> ReauthenticateAsync(
        ReauthenticateRequest request,
        HttpContext httpContext,
        ClaimsPrincipal principal,
        UserManager<DpsUser> userManager,
        DpsSignInManager signInManager,
        IDpsSessionStore sessions,
        TimeProvider timeProvider)
    {
        var user = await userManager.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return InvalidCredentials(httpContext);
        }

        if (user.IsDisabled)
        {
            return InvalidCredentials(httpContext, "AccountDisabled");
        }

        var result = await signInManager.CheckPasswordSignInAsync(
            user,
            request.Password,
            lockoutOnFailure: true).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            var code = result.IsLockedOut
                ? "AccountLocked"
                : result.IsNotAllowed
                    ? "AccountUnavailable"
                    : "InvalidCredentials";
            return InvalidCredentials(httpContext, code);
        }

        if (!TryGetSessionIdentity(principal, out var sessionUserId, out var sessionId) ||
            sessionUserId != user.Id)
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return SessionUnavailable(httpContext);
        }

        var now = timeProvider.GetUtcNow();
        var validUntil = now.Add(DpsPolicies.RecentReauthenticationLifetime);
        if (!await sessions.SetReauthenticationAsync(
            sessionId,
            user.Id,
            validUntil,
            now,
            httpContext.RequestAborted).ConfigureAwait(false))
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return SessionUnavailable(httpContext);
        }

        var session = await sessions.FindAsync(sessionId, httpContext.RequestAborted).ConfigureAwait(false);
        if (session is null)
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return SessionUnavailable(httpContext);
        }

        await ReplaceSessionCookieAsync(
            httpContext,
            signInManager,
            user,
            session,
            now).ConfigureAwait(false);
        return Results.Ok(new ReauthenticateResponse(validUntil));
    }

    private static async Task<IResult> LockWorkstationAsync(
        HttpContext httpContext,
        ClaimsPrincipal principal,
        UserManager<DpsUser> userManager,
        DpsSignInManager signInManager,
        IDpsSessionStore sessions,
        TimeProvider timeProvider,
        RuntimeHubConnectionRegistry hubConnections)
    {
        var user = await userManager.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        if (user.IsDisabled)
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return InvalidCredentials(httpContext, "AccountDisabled");
        }

        if (!DpsPolicies.IsWorkstationUnlocked(principal))
        {
            return Results.NoContent();
        }

        if (!TryGetSessionIdentity(principal, out var sessionUserId, out var sessionId) ||
            sessionUserId != user.Id)
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return SessionUnavailable(httpContext);
        }

        var now = timeProvider.GetUtcNow();
        if (!await sessions.LockAsync(
            sessionId,
            user.Id,
            now,
            httpContext.RequestAborted).ConfigureAwait(false))
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return SessionUnavailable(httpContext);
        }

        var session = await sessions.FindAsync(sessionId, httpContext.RequestAborted).ConfigureAwait(false);
        if (session is null)
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return SessionUnavailable(httpContext);
        }

        await ReplaceSessionCookieAsync(
            httpContext,
            signInManager,
            user,
            session,
            now).ConfigureAwait(false);
        hubConnections.AbortSession(user.Id.ToString("D"), sessionId);
        return Results.NoContent();
    }

    private static async Task<IResult> UnlockWorkstationAsync(
        UnlockWorkstationRequest request,
        HttpContext httpContext,
        ClaimsPrincipal principal,
        UserManager<DpsUser> userManager,
        DpsSignInManager signInManager,
        IDpsSessionStore sessions,
        TimeProvider timeProvider)
    {
        if (DpsPolicies.IsWorkstationUnlocked(principal))
        {
            return Problem(
                httpContext,
                StatusCodes.Status409Conflict,
                "WorkstationNotLocked",
                "Workstation is not locked",
                "The current Session is already unlocked.");
        }

        var user = await userManager.GetUserAsync(principal).ConfigureAwait(false);
        if (user is null)
        {
            return InvalidCredentials(httpContext);
        }

        if (user.IsDisabled)
        {
            return InvalidCredentials(httpContext, "AccountDisabled");
        }

        var result = await signInManager.CheckPasswordSignInAsync(
            user,
            request.Password,
            lockoutOnFailure: true).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            var code = result.IsLockedOut
                ? "AccountLocked"
                : result.IsNotAllowed
                    ? "AccountUnavailable"
                    : "InvalidCredentials";
            return InvalidCredentials(httpContext, code);
        }

        if (!TryGetSessionIdentity(principal, out var sessionUserId, out var sessionId) ||
            sessionUserId != user.Id)
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return SessionUnavailable(httpContext);
        }

        var now = timeProvider.GetUtcNow();
        if (!await sessions.UnlockAsync(
            sessionId,
            user.Id,
            now,
            httpContext.RequestAborted).ConfigureAwait(false))
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return SessionUnavailable(httpContext);
        }

        var session = await sessions.FindAsync(sessionId, httpContext.RequestAborted).ConfigureAwait(false);
        if (session is null)
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            return SessionUnavailable(httpContext);
        }

        await ReplaceSessionCookieAsync(
            httpContext,
            signInManager,
            user,
            session,
            now).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task ReplaceSessionCookieAsync(
        HttpContext httpContext,
        DpsSignInManager signInManager,
        DpsUser user,
        DpsSessionState session,
        DateTimeOffset now)
    {
        var authentication = await httpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme)
            .ConfigureAwait(false);
        var properties = authentication.Properties ?? new AuthenticationProperties();
        await signInManager.SignInWithClaimsAsync(
            user,
            properties,
            CreateSessionClaims(session, now)).ConfigureAwait(false);
    }

    private static Claim[] CreateSessionClaims(DpsSessionState session, DateTimeOffset now)
    {
        var claims = new List<Claim>
        {
            new(DpsPolicies.SessionIdClaim, session.SessionId),
        };
        if (session.LockedAt is not null)
        {
            claims.Add(new Claim(DpsPolicies.WorkstationLockedClaim, "true"));
        }
        else if (session.ReauthenticatedUntil is { } validUntil && validUntil > now)
        {
            claims.Add(new Claim(
                DpsPolicies.ReauthenticatedUntilClaim,
                validUntil.ToString("O", CultureInfo.InvariantCulture)));
        }

        return claims.ToArray();
    }

    private static bool TryGetSessionIdentity(
        ClaimsPrincipal principal,
        out Guid userId,
        out string sessionId)
    {
        userId = default;
        sessionId = principal.FindFirstValue(DpsPolicies.SessionIdClaim) ?? string.Empty;
        return !string.IsNullOrWhiteSpace(sessionId) &&
            Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
    }

    internal static DateTimeOffset? ReadReauthentication(ClaimsPrincipal principal)
        => DpsPolicies.ReadReauthentication(principal);

    private static IResult InvalidCredentials(
        HttpContext context,
        string code = "InvalidCredentials")
    {
        var (title, detail) = code switch
        {
            "AccountLocked" => ("账号已锁定", "账号由于连续密码错误已被系统锁定，请稍后重试或联系管理员解锁。"),
            "AccountDisabled" => ("账号已禁用", "该用户账号已被系统管理员禁用，无法登录系统。"),
            _ => ("身份认证失败", "用户名或密码错误，或该账号处于不可用状态。请核对大小写及账号拼写后重试。")
        };
        return Problem(
            context,
            StatusCodes.Status401Unauthorized,
            code,
            title,
            detail);
    }

    private static IResult PasswordChangeRejected(HttpContext context, IdentityResult result)
    {
        var fieldErrors = result.Errors
            .GroupBy(error => string.Equals(error.Code, "PasswordMismatch", StringComparison.Ordinal)
                ? "currentPassword"
                : "newPassword")
            .ToDictionary(
                group => group.Key,
                group => group.Select(error => error.Description).ToArray(),
                StringComparer.Ordinal);
        return Problem(
            context,
            StatusCodes.Status400BadRequest,
            "PasswordChangeRejected",
            "Password change rejected",
            "The password change was rejected by the identity policy.",
            fieldErrors);
    }

    private static IResult IdentityPersistenceFailure(HttpContext context) => Problem(
        context,
        StatusCodes.Status500InternalServerError,
        "IdentityUpdateFailed",
        "Identity update failed",
        "The identity change could not be persisted. Use the correlationId to inspect server diagnostics.");

    private static IResult SessionUnavailable(HttpContext context) => Problem(
        context,
        StatusCodes.Status401Unauthorized,
        "SessionUnavailable",
        "Session is unavailable",
        "The persisted Session is no longer active. Sign in again before continuing.");

    private static IResult Problem(
        HttpContext context,
        int status,
        string code,
        string title,
        string detail,
        IReadOnlyDictionary<string, string[]>? fieldErrors = null)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["correlationId"] = context.TraceIdentifier,
        };
        if (fieldErrors is not null)
        {
            extensions["fieldErrors"] = fieldErrors;
        }

        return Results.Problem(
            type: $"https://domec.local/problems/{code}",
            title: title,
            statusCode: status,
            detail: detail,
            extensions: extensions);
    }

    private static bool IsPasswordInputError(IdentityError error) =>
        error.Code.StartsWith("Password", StringComparison.Ordinal);

    private static string ErrorCodes(IdentityResult result) =>
        string.Join(',', result.Errors.Select(error => error.Code));

    [LoggerMessage(
        2201,
        LogLevel.Error,
        "Identity operation {operation} failed with codes {errorCodes}. CorrelationId={correlationId}")]
    private static partial void LogIdentityOperationFailed(
        ILogger logger,
        string operation,
        string errorCodes,
        string correlationId);
}
