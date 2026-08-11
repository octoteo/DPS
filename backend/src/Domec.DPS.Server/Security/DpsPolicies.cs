namespace Domec.DPS.Server.Security;

internal static class DpsPolicies
{
    public const string PasswordChanged = "DPS.PasswordChanged";
    public const string WorkstationUnlocked = "DPS.WorkstationUnlocked";
    public const string RecentReauthentication = "DPS.RecentReauthentication";
    public const string WorkstationLockedClaim = "workstation_locked";
    public const string ReauthenticatedUntilClaim = "reauthenticated_until";
    public const string SessionIdClaim = "dps_session_id";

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
