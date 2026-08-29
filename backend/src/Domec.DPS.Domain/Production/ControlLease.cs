using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Production;

public enum ControlLeaseStatus
{
    Held,
    Released,
    Expired,
    TakenOver,
}

/// <summary>
/// 控制租约（R9，MTHMI-004/005/009）：同一目标同一时刻至多一个 Owner。
/// Dead-man 采用读时惰性判定：LastHeartbeatAt + 心跳超时 <= now 即过期，
/// Owner 的续约与控制命令随之一并被拒；ForceTakeover 先阻断旧 Owner 再授予新 Lease。
/// </summary>
public sealed class ControlLease
{
    private ControlLease() { }

    public Guid Id { get; private set; }

    /// <summary>受控目标（如设备标识）；R9 语义上全局单目标。</summary>
    public string Target { get; private set; } = string.Empty;
    public string OwnerUserId { get; private set; } = string.Empty;
    public string TerminalId { get; private set; } = string.Empty;
    public ControlLeaseStatus Status { get; private set; }
    public DateTimeOffset LastHeartbeatAt { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }

    public static ControlLease Acquire(
        Guid id,
        string target,
        string ownerUserId,
        string terminalId,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(ownerUserId) || string.IsNullOrWhiteSpace(terminalId))
        {
            throw new DomainRuleException(
                "InvalidControlLeaseIdentity",
                "A ControlLease requires a target, an owner user and a terminal id.");
        }
        return new ControlLease
        {
            Id = id,
            Target = target.Trim(),
            OwnerUserId = ownerUserId.Trim(),
            TerminalId = terminalId.Trim(),
            Status = ControlLeaseStatus.Held,
            LastHeartbeatAt = now,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>读时惰性过期判定（Dead-man）。</summary>
    public bool IsExpired(TimeSpan heartbeatTimeout, DateTimeOffset now) =>
        Status == ControlLeaseStatus.Held && LastHeartbeatAt + heartbeatTimeout <= now;

    /// <summary>Owner 心跳续约；过期后不可续约。</summary>
    public void Heartbeat(string ownerUserId, TimeSpan heartbeatTimeout, DateTimeOffset now)
    {
        EnsureOwner(ownerUserId);
        if (Status == ControlLeaseStatus.Expired)
        {
            throw new DomainRuleException(
                "ControlLeaseExpired",
                "The control lease has expired; acquire a new lease.");
        }
        if (Status != ControlLeaseStatus.Held)
        {
            throw new DomainRuleException(
                "ControlLeaseNotHeld",
                $"ControlLease '{Id}' is {Status} and cannot accept a heartbeat.");
        }
        if (IsExpired(heartbeatTimeout, now))
        {
            MarkExpired(now);
            throw new DomainRuleException(
                "ControlLeaseExpired",
                "The control lease has expired; acquire a new lease.");
        }
        LastHeartbeatAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Owner 主动释放；过期后仅落库终态。</summary>
    public bool Release(string ownerUserId, TimeSpan heartbeatTimeout, DateTimeOffset now)
    {
        EnsureOwner(ownerUserId);
        if (Status != ControlLeaseStatus.Held)
        {
            throw new DomainRuleException(
                "ControlLeaseNotHeld",
                $"ControlLease '{Id}' is {Status} and cannot be released.");
        }
        if (IsExpired(heartbeatTimeout, now))
        {
            MarkExpired(now);
            return false;
        }
        Status = ControlLeaseStatus.Released;
        EndedAt = now;
        UpdatedAt = now;
        Version++;
        return true;
    }

    /// <summary>强制接管：先阻断旧 Owner（状态 TakenOver），新 Lease 由仓储另行创建。</summary>
    public void ForceTakeover(DateTimeOffset now)
    {
        if (Status != ControlLeaseStatus.Held)
        {
            throw new DomainRuleException(
                "ControlLeaseNotHeld",
                $"ControlLease '{Id}' is {Status} and cannot be taken over.");
        }
        Status = ControlLeaseStatus.TakenOver;
        EndedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>惰性过期落库（由仓储在判定过期后调用）。</summary>
    public void MarkExpired(DateTimeOffset now)
    {
        if (Status != ControlLeaseStatus.Held)
        {
            throw new DomainRuleException(
                "ControlLeaseNotHeld",
                $"ControlLease '{Id}' is {Status} and cannot expire.");
        }
        Status = ControlLeaseStatus.Expired;
        EndedAt = now;
        UpdatedAt = now;
        Version++;
    }

    private void EnsureOwner(string ownerUserId)
    {
        if (!string.Equals(OwnerUserId, ownerUserId.Trim(), StringComparison.Ordinal))
        {
            throw new DomainRuleException(
                "ControlLeaseOwnerMismatch",
                $"ControlLease '{Id}' is owned by another user.");
        }
    }

    public static ControlLease Rehydrate(
        Guid id,
        string target,
        string ownerUserId,
        string terminalId,
        ControlLeaseStatus status,
        DateTimeOffset lastHeartbeatAt,
        long version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? endedAt) => new()
    {
        Id = id,
        Target = target,
        OwnerUserId = ownerUserId,
        TerminalId = terminalId,
        Status = status,
        LastHeartbeatAt = lastHeartbeatAt,
        Version = version,
        CreatedAt = createdAt,
        UpdatedAt = updatedAt,
        EndedAt = endedAt,
    };
}

/// <summary>远程控制全局开关（MTHMI-007）：Disabled 时新 Acquire 被拒，已 Held 的 Lease 保持至自然到期。</summary>
public sealed class RemoteControlPolicyState
{
    private RemoteControlPolicyState() { }

    public bool Enabled { get; private set; }
    public string? ChangedBy { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }
    public long Version { get; private set; }

    public void SetEnabled(bool enabled, string changedBy, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(changedBy))
        {
            throw new DomainRuleException("InvalidRemoteControlActor", "A remote control policy change requires an actor.");
        }
        Enabled = enabled;
        ChangedBy = changedBy.Trim();
        ChangedAt = now;
        Version++;
    }

    public static RemoteControlPolicyState Rehydrate(
        bool enabled, string? changedBy, DateTimeOffset changedAt, long version) => new()
    {
        Enabled = enabled,
        ChangedBy = changedBy,
        ChangedAt = changedAt,
        Version = version,
    };
}
