using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Domec.DPS.Identity.Sessions;

internal sealed class EfDpsSessionStore(IDbContextFactory<DpsIdentityDbContext> contextFactory)
    : IDpsSessionStore
{
    public async Task CreateAsync(DpsSessionState session, CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        context.Sessions.Add(new DpsUserSession
        {
            Id = session.SessionId,
            UserId = session.UserId,
            IssuedAt = session.IssuedAt,
            ExpiresAt = session.ExpiresAt,
            LockedAt = session.LockedAt,
            ReauthenticatedUntil = session.ReauthenticatedUntil,
            RevokedAt = session.RevokedAt,
            SecurityStamp = session.SecurityStamp,
            Version = session.Version,
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<DpsSessionState?> FindAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Sessions
            .AsNoTracking()
            .Where(session => session.Id == sessionId)
            .Select(session => new DpsSessionState(
                session.Id,
                session.UserId,
                session.IssuedAt,
                session.ExpiresAt,
                session.LockedAt,
                session.ReauthenticatedUntil,
                session.RevokedAt,
                session.SecurityStamp,
                session.Version))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<bool> LockAsync(
        string sessionId,
        Guid userId,
        DateTimeOffset lockedAt,
        CancellationToken cancellationToken = default) => UpdateAsync(
            sessionId,
            userId,
            lockedAt,
            session =>
            {
                session.LockedAt = lockedAt;
                session.ReauthenticatedUntil = null;
            },
            cancellationToken);

    public Task<bool> UnlockAsync(
        string sessionId,
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default) => UpdateAsync(
            sessionId,
            userId,
            now,
            session =>
            {
                session.LockedAt = null;
                session.ReauthenticatedUntil = null;
            },
            cancellationToken,
            requireLocked: true);

    public Task<bool> SetReauthenticationAsync(
        string sessionId,
        Guid userId,
        DateTimeOffset validUntil,
        DateTimeOffset now,
        CancellationToken cancellationToken = default) => UpdateAsync(
            sessionId,
            userId,
            now,
            session => session.ReauthenticatedUntil = validUntil,
            cancellationToken,
            requireUnlocked: true);

    public Task<bool> RefreshSecurityStampAsync(
        string sessionId,
        Guid userId,
        string securityStamp,
        DateTimeOffset now,
        CancellationToken cancellationToken = default) => UpdateAsync(
            sessionId,
            userId,
            now,
            session =>
            {
                session.SecurityStamp = securityStamp;
                session.ReauthenticatedUntil = null;
            },
            cancellationToken);

    public Task<bool> RevokeAsync(
        string sessionId,
        Guid userId,
        DateTimeOffset revokedAt,
        CancellationToken cancellationToken = default) => UpdateAsync(
            sessionId,
            userId,
            revokedAt,
            session =>
            {
                session.RevokedAt = revokedAt;
                session.ReauthenticatedUntil = null;
            },
            cancellationToken);

    public async Task<IReadOnlyList<string>> RevokeAllForUserAsync(
        Guid userId,
        DateTimeOffset revokedAt,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var activeSessions = await context.Sessions
            .Where(session => session.UserId == userId && session.RevokedAt == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var session in activeSessions)
        {
            session.RevokedAt = revokedAt;
            session.ReauthenticatedUntil = null;
            session.Version++;
        }
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return activeSessions.Select(session => session.Id).ToArray();
    }

    private async Task<bool> UpdateAsync(
        string sessionId,
        Guid userId,
        DateTimeOffset now,
        Action<DpsUserSession> update,
        CancellationToken cancellationToken,
        bool requireLocked = false,
        bool requireUnlocked = false)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var session = await context.Sessions
                .SingleOrDefaultAsync(
                    item => item.Id == sessionId && item.UserId == userId,
                    cancellationToken)
                .ConfigureAwait(false);
            if (session is null ||
                session.RevokedAt is not null ||
                session.ExpiresAt <= now ||
                (requireLocked && session.LockedAt is null) ||
                (requireUnlocked && session.LockedAt is not null))
            {
                return false;
            }

            update(session);
            session.Version++;
            try
            {
                return await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false) == 1;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
                // Reload in a new DbContext and retry against the latest Session version.
            }
        }

        return false;
    }
}
