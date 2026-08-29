using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Application.Production;

public sealed record ControlLeaseAcquireIntent(string Target, string? ClientTerminalId);

public sealed record ControlLeaseHeartbeatIntent(string Target, string? ClientTerminalId);

public sealed record ControlLeaseReleaseIntent(string Target, string? ClientTerminalId);

public sealed record ControlLeaseForceTakeoverIntent(string Target, string? ClientTerminalId);

public sealed record RemoteControlSetEnabledIntent(bool Enabled, string? ClientTerminalId);

/// <summary>
/// 控制租约与远程控制策略仓储端口。 leases 为全局单目标（控制权语义），
/// Acquire 幂等校验由 executor 基于 FindActive 完成后经 Create 保证原子。
/// </summary>
public interface IControlLeaseRepository
{
    /// <summary>取当前租约（含终态）；不存在返回 null。</summary>
    ValueTask<ControlLease?> FindCurrentLeaseAsync(CancellationToken cancellationToken);

    ValueTask CreateLeaseAsync(ControlLease lease, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask UpdateLeaseAsync(ControlLease lease, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken);

    ValueTask<RemoteControlPolicyState?> FindRemoteControlPolicyAsync(CancellationToken cancellationToken);

    ValueTask UpsertRemoteControlPolicyAsync(
        RemoteControlPolicyState policy, RuntimeEventCursor cursor, CancellationToken cancellationToken);
}
