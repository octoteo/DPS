using System.Globalization;
using System.Security.Claims;
using Domec.DPS.Identity.Model;
using Microsoft.AspNetCore.Identity;

namespace Domec.DPS.Identity.Sessions;

public interface IDpsSessionPrincipalValidator
{
    Task<DpsSessionPrincipalValidation> ValidateAsync(
        ClaimsPrincipal presentedPrincipal,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);
}

public sealed record DpsSessionPrincipalValidation(
    bool IsValid,
    ClaimsPrincipal? Principal,
    DpsSessionState? Session,
    string? FailureCode)
{
    public static DpsSessionPrincipalValidation Reject(string failureCode) =>
        new(false, null, null, failureCode);

    public static DpsSessionPrincipalValidation Accept(
        ClaimsPrincipal principal,
        DpsSessionState session) => new(true, principal, session, null);
}

internal sealed class DpsSessionPrincipalValidator(
    IDpsSessionStore sessions,
    UserManager<DpsUser> userManager,
    IUserClaimsPrincipalFactory<DpsUser> claimsFactory) : IDpsSessionPrincipalValidator
{
    public async Task<DpsSessionPrincipalValidation> ValidateAsync(
        ClaimsPrincipal presentedPrincipal,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var sessionId = presentedPrincipal.FindFirstValue(DpsSessionClaims.SessionId);
        var userIdValue = presentedPrincipal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(sessionId) || !Guid.TryParse(userIdValue, out var userId))
        {
            return DpsSessionPrincipalValidation.Reject("SessionIdentityMissing");
        }

        var session = await sessions.FindAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (session is null || session.UserId != userId || !session.IsActiveAt(now))
        {
            return DpsSessionPrincipalValidation.Reject("SessionInactive");
        }

        var user = await userManager.FindByIdAsync(userId.ToString("D")).ConfigureAwait(false);
        if (user is null || user.IsDisabled)
        {
            await sessions.RevokeAsync(sessionId, userId, now, cancellationToken).ConfigureAwait(false);
            return DpsSessionPrincipalValidation.Reject("AccountUnavailable");
        }

        if (!string.Equals(session.SecurityStamp, user.SecurityStamp, StringComparison.Ordinal))
        {
            await sessions.RevokeAsync(sessionId, userId, now, cancellationToken).ConfigureAwait(false);
            return DpsSessionPrincipalValidation.Reject("SecurityStampChanged");
        }

        var principal = await claimsFactory.CreateAsync(user).ConfigureAwait(false);
        var identity = principal.Identities.FirstOrDefault(item => item.IsAuthenticated);
        if (identity is null)
        {
            return DpsSessionPrincipalValidation.Reject("PrincipalGenerationFailed");
        }

        identity.AddClaim(new Claim(DpsSessionClaims.SessionId, session.SessionId));
        if (session.LockedAt is not null)
        {
            identity.AddClaim(new Claim(DpsSessionClaims.WorkstationLocked, "true"));
        }
        else if (session.ReauthenticatedUntil is { } validUntil && validUntil > now)
        {
            identity.AddClaim(new Claim(
                DpsSessionClaims.ReauthenticatedUntil,
                validUntil.ToString("O", CultureInfo.InvariantCulture)));
        }

        return DpsSessionPrincipalValidation.Accept(principal, session);
    }
}
