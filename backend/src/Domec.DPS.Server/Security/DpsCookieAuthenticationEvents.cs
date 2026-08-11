using Domec.DPS.Identity.Sessions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace Domec.DPS.Server.Security;

internal sealed partial class DpsCookieAuthenticationEvents(
    IDpsSessionPrincipalValidator validator,
    TimeProvider timeProvider,
    ILogger<DpsCookieAuthenticationEvents> logger) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        if (context.Principal is null)
        {
            await RejectAsync(context, "PrincipalMissing").ConfigureAwait(false);
            return;
        }

        var validation = await validator.ValidateAsync(
            context.Principal,
            timeProvider.GetUtcNow(),
            context.HttpContext.RequestAborted).ConfigureAwait(false);
        if (!validation.IsValid || validation.Principal is null)
        {
            await RejectAsync(context, validation.FailureCode ?? "SessionInvalid").ConfigureAwait(false);
            return;
        }

        context.ReplacePrincipal(validation.Principal);
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    private async Task RejectAsync(CookieValidatePrincipalContext context, string reason)
    {
        LogSessionRejected(logger, reason, context.HttpContext.TraceIdentifier);
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme).ConfigureAwait(false);
    }

    [LoggerMessage(
        2301,
        LogLevel.Warning,
        "Rejected persisted Session during Cookie validation. Reason={reason} CorrelationId={correlationId}")]
    private static partial void LogSessionRejected(ILogger logger, string reason, string correlationId);
}
