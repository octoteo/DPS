namespace Domec.DPS.Server.Security;

internal static class DpsPolicies
{
    public const string PasswordChanged = "DPS.PasswordChanged";

    public static bool HasCompletedFirstPasswordChange(System.Security.Claims.ClaimsPrincipal user) =>
        string.Equals(
            user.FindFirst("requires_password_change")?.Value,
            "false",
            StringComparison.OrdinalIgnoreCase);
}
