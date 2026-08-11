using System.Globalization;
using System.Security.Claims;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Security;
using Domec.DPS.Server.Hubs;
using Domec.DPS.Server.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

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

        group.MapPost("/auth/logout", async (DpsSignInManager signInManager) =>
            {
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
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory)
    {
        var user = await userManager.FindByNameAsync(request.UserName).ConfigureAwait(false);
        if (user is null || user.IsDisabled)
        {
            return InvalidCredentials(httpContext);
        }

        var result = await signInManager.PasswordSignInAsync(
            user,
            request.Password,
            request.RememberMe,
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

        await signInManager.SignInWithClaimsAsync(
            user,
            request.RememberMe,
            [new Claim(DpsPolicies.SessionIdClaim, Guid.NewGuid().ToString("N"))]).ConfigureAwait(false);

        return Results.Ok(new LoginResponse(
            user.Id.ToString("D"),
            user.UserName!,
            user.DisplayName,
            user.RequiresPasswordChange,
            null));
    }

    private static async Task<IResult> ChangePasswordAsync(
        ChangePasswordRequest request,
        HttpContext httpContext,
        ClaimsPrincipal principal,
        UserManager<DpsUser> userManager,
        DpsSignInManager signInManager,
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

        await ReplaceSessionCookieAsync(httpContext, signInManager, user, []).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> ReauthenticateAsync(
        ReauthenticateRequest request,
        HttpContext httpContext,
        ClaimsPrincipal principal,
        UserManager<DpsUser> userManager,
        DpsSignInManager signInManager,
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

        var validUntil = timeProvider.GetUtcNow().AddMinutes(5);
        await ReplaceSessionCookieAsync(
            httpContext,
            signInManager,
            user,
            [new Claim(
                DpsPolicies.ReauthenticatedUntilClaim,
                validUntil.ToString("O", CultureInfo.InvariantCulture))]).ConfigureAwait(false);
        return Results.Ok(new ReauthenticateResponse(validUntil));
    }

    private static async Task<IResult> LockWorkstationAsync(
        HttpContext httpContext,
        ClaimsPrincipal principal,
        UserManager<DpsUser> userManager,
        DpsSignInManager signInManager,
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

        var sessionId = principal.FindFirstValue(DpsPolicies.SessionIdClaim);
        await ReplaceSessionCookieAsync(
            httpContext,
            signInManager,
            user,
            [new Claim(DpsPolicies.WorkstationLockedClaim, "true")]).ConfigureAwait(false);
        hubConnections.AbortSession(user.Id.ToString("D"), sessionId);
        return Results.NoContent();
    }

    private static async Task<IResult> UnlockWorkstationAsync(
        UnlockWorkstationRequest request,
        HttpContext httpContext,
        ClaimsPrincipal principal,
        UserManager<DpsUser> userManager,
        DpsSignInManager signInManager)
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

        await ReplaceSessionCookieAsync(httpContext, signInManager, user, []).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task ReplaceSessionCookieAsync(
        HttpContext httpContext,
        DpsSignInManager signInManager,
        DpsUser user,
        IEnumerable<Claim> additionalClaims)
    {
        var authentication = await httpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme)
            .ConfigureAwait(false);
        var properties = authentication.Properties ?? new AuthenticationProperties();
        var sessionId = httpContext.User.FindFirstValue(DpsPolicies.SessionIdClaim)
            ?? Guid.NewGuid().ToString("N");
        await signInManager.SignInWithClaimsAsync(
            user,
            properties,
            [new Claim(DpsPolicies.SessionIdClaim, sessionId), .. additionalClaims]).ConfigureAwait(false);
    }

    internal static DateTimeOffset? ReadReauthentication(ClaimsPrincipal principal)
        => DpsPolicies.ReadReauthentication(principal);

    private static IResult InvalidCredentials(
        HttpContext context,
        string code = "InvalidCredentials") => Problem(
            context,
            StatusCodes.Status401Unauthorized,
            code,
            "Authentication failed",
            "The credentials are invalid or the account is unavailable.");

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
