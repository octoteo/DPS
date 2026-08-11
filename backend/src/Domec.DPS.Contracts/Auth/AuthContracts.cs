namespace Domec.DPS.Contracts.Auth;

public sealed record LoginRequest(string UserName, string Password, bool RememberMe = false);

public sealed record LoginResponse(
    string UserId,
    string UserName,
    string DisplayName,
    bool RequiresPasswordChange,
    DateTimeOffset? SessionExpiresAt);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record UnlockWorkstationRequest(string Password);

public sealed record ReauthenticateRequest(string Password);

public sealed record ReauthenticateResponse(DateTimeOffset ValidUntil);

public sealed record AntiforgeryTokenResponse(string HeaderName, string RequestToken);

public sealed record CurrentUserResponse(
    string UserId,
    string UserName,
    string DisplayName,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    bool RequiresPasswordChange,
    bool SessionLocked,
    DateTimeOffset? SessionExpiresAt,
    DateTimeOffset? RecentReauthenticationUntil);
