namespace Domec.DPS.Identity.Model;

public sealed class DpsUserSession
{
    public string Id { get; set; } = string.Empty;

    public Guid UserId { get; set; }

    public DateTimeOffset IssuedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? LockedAt { get; set; }

    public DateTimeOffset? ReauthenticatedUntil { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string SecurityStamp { get; set; } = string.Empty;

    public long Version { get; set; }

    public DpsUser User { get; set; } = null!;
}
