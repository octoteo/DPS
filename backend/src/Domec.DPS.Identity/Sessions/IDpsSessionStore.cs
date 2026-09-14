namespace Domec.DPS.Identity.Sessions;

public interface IDpsSessionStore
{
    Task CreateAsync(DpsSessionState session, CancellationToken cancellationToken = default);

    Task<DpsSessionState?> FindAsync(string sessionId, CancellationToken cancellationToken = default);

    Task<bool> LockAsync(
        string sessionId,
        Guid userId,
        DateTimeOffset lockedAt,
        CancellationToken cancellationToken = default);

    Task<bool> UnlockAsync(
        string sessionId,
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    Task<bool> SetReauthenticationAsync(
        string sessionId,
        Guid userId,
        DateTimeOffset validUntil,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    Task<bool> RefreshSecurityStampAsync(
        string sessionId,
        Guid userId,
        string securityStamp,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    Task<bool> RevokeAsync(
        string sessionId,
        Guid userId,
        DateTimeOffset revokedAt,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 撤销指定用户的全部活动会话（单设备登录消费：新登录前清退其余会话）。
    /// 返回被撤销的会话 Id 集合（用于中断对应 SignalR 连接）。
    /// </summary>
    Task<IReadOnlyList<string>> RevokeAllForUserAsync(
        Guid userId,
        DateTimeOffset revokedAt,
        CancellationToken cancellationToken = default);
}

public sealed record DpsSessionState(
    string SessionId,
    Guid UserId,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LockedAt,
    DateTimeOffset? ReauthenticatedUntil,
    DateTimeOffset? RevokedAt,
    string SecurityStamp,
    long Version)
{
    public bool IsActiveAt(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}
