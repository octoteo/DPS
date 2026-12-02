namespace Domec.DPS.Server.Security;

internal static class DpsPolicies
{
    public static readonly TimeSpan RecentReauthenticationLifetime = TimeSpan.FromMinutes(5);

    public const string PasswordChanged = "DPS.PasswordChanged";
    public const string WorkstationUnlocked = "DPS.WorkstationUnlocked";
    public const string RecentReauthentication = "DPS.RecentReauthentication";
    public const string RealtimeDeliveryReady = "DPS.RealtimeDeliveryReady";
    public const string BomReadOrInspectionRead = "DPS.BomReadOrInspectionRead";
    public const string WorkstationLockedClaim = Identity.Sessions.DpsSessionClaims.WorkstationLocked;
    public const string ReauthenticatedUntilClaim = Identity.Sessions.DpsSessionClaims.ReauthenticatedUntil;
    public const string SessionIdClaim = Identity.Sessions.DpsSessionClaims.SessionId;

    public const string SuperAdministratorRole = "SuperAdministrator";
    public const string SuperAdminRole = "SuperAdmin";

    public static bool HasCompletedFirstPasswordChange(System.Security.Claims.ClaimsPrincipal user) =>
        string.Equals(
            user.FindFirst("requires_password_change")?.Value,
            "false",
            StringComparison.OrdinalIgnoreCase);

    public static bool IsWorkstationUnlocked(System.Security.Claims.ClaimsPrincipal user) =>
        !string.Equals(
            user.FindFirst(WorkstationLockedClaim)?.Value,
            "true",
            StringComparison.OrdinalIgnoreCase);

    public static bool IsSuperAdmin(System.Security.Claims.ClaimsPrincipal user)
    {
        var userName = user.Identity?.Name ?? user.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value;
        if (string.Equals(userName, "superadmin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(userName, "root", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return user.FindAll(System.Security.Claims.ClaimTypes.Role).Any(claim =>
            string.Equals(claim.Value, SuperAdministratorRole, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(claim.Value, SuperAdminRole, StringComparison.OrdinalIgnoreCase));
    }

    public static DateTimeOffset? ReadReauthentication(System.Security.Claims.ClaimsPrincipal user)
    {
        var value = user.FindFirst(ReauthenticatedUntilClaim)?.Value;
        return DateTimeOffset.TryParse(
            value,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : null;
    }
}
