using System.Collections.Concurrent;

namespace Domec.DPS.Server.Hubs;

internal sealed class RuntimeHubConnectionRegistry
{
    private readonly ConcurrentDictionary<string, RegisteredConnection> _connections = new(StringComparer.Ordinal);

    public void Register(
        string connectionId,
        string userId,
        string? sessionId,
        Action abort)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(abort);
        _connections[connectionId] = new RegisteredConnection(userId, sessionId, abort);
    }

    public void Unregister(string connectionId) => _connections.TryRemove(connectionId, out _);

    public RuntimeHubConnection[] Snapshot() => _connections
        .Select(pair => new RuntimeHubConnection(
            pair.Key,
            pair.Value.UserId,
            pair.Value.SessionId))
        .ToArray();

    public bool AbortConnection(string connectionId)
    {
        if (!_connections.TryRemove(connectionId, out var connection))
        {
            return false;
        }

        connection.Abort();
        return true;
    }

    public int AbortSession(string userId, string? sessionId)
    {
        var aborted = 0;
        foreach (var pair in _connections)
        {
            if (!string.Equals(pair.Value.UserId, userId, StringComparison.Ordinal) ||
                (sessionId is not null && !string.Equals(pair.Value.SessionId, sessionId, StringComparison.Ordinal)))
            {
                continue;
            }

            if (!_connections.TryRemove(pair.Key, out var connection))
            {
                continue;
            }

            connection.Abort();
            aborted++;
        }

        return aborted;
    }

    private sealed record RegisteredConnection(string UserId, string? SessionId, Action Abort);
}

internal sealed record RuntimeHubConnection(string ConnectionId, string UserId, string? SessionId);
