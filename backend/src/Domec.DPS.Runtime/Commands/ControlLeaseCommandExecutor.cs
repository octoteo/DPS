using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Commands;

/// <summary>Dead-man 心跳超时（工程配置值；生产数值留待 HIL 冻结，NFR-RC-002）。</summary>
public sealed class ControlLeaseOptions
{
    public const string SectionName = "ControlLease";

    public string Target { get; set; } = "production-control";

    /// <summary>默认 15 秒：仅为工程验证值，生产 MaxAge/Timeout 必须经 HIL 测量冻结。</summary>
    public int HeartbeatTimeoutSeconds { get; set; } = 15;
}

internal sealed record ControlLeaseCommandIntent(
    string? Target,
    string? ClientTerminalId,
    bool? Enabled);

/// <summary>
/// ControlLease.* 与 RemoteControl.SetEnabled 的 Single Writer executor。
/// 五个 CommandType 共用此 executor 的解析逻辑；TerminalId 必须来自 Server 端会话
/// （HTTP 端点注入的 payload 权威字段），客户端自报值不被信任（SEC-017）。
/// </summary>
internal abstract class ControlLeaseCommandExecutorBase(
    IControlLeaseRepository controlLeaseRepository,
    IOptions<ControlLeaseOptions> options,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public abstract string CommandType { get; }

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<ControlLeaseCommandIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "Control lease payload is required.");
            var heartbeatTimeout = TimeSpan.FromSeconds(options.Value.HeartbeatTimeoutSeconds);
            var target = (intent.Target ?? options.Value.Target).Trim();

            switch (command.CommandType)
            {
                case CommandTypes.ControlLeaseAcquire:
                    return await AcquireAsync(command, intent, target, heartbeatTimeout, cancellationToken).ConfigureAwait(false);
                case CommandTypes.ControlLeaseHeartbeat:
                    return await HeartbeatAsync(command, intent, target, heartbeatTimeout, cancellationToken).ConfigureAwait(false);
                case CommandTypes.ControlLeaseRelease:
                    return await ReleaseAsync(command, intent, target, heartbeatTimeout, cancellationToken).ConfigureAwait(false);
                case CommandTypes.ControlLeaseForceTakeover:
                    return await ForceTakeoverAsync(command, intent, target, heartbeatTimeout, cancellationToken).ConfigureAwait(false);
                case CommandTypes.RemoteControlSetEnabled:
                    return await SetRemoteControlAsync(command, intent, cancellationToken).ConfigureAwait(false);
                default:
                    throw new DomainRuleException("InvalidProductionPayload", $"Unknown control lease command '{command.CommandType}'.");
            }
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return CommandExecutionResult.Failed(
                exception is DomainRuleException domain ? domain.Code : "InvalidProductionPayload",
                exception.Message);
        }
    }

    private async ValueTask<CommandExecutionResult> AcquireAsync(
        ProductionCommand command,
        ControlLeaseCommandIntent intent,
        string target,
        TimeSpan heartbeatTimeout,
        CancellationToken cancellationToken)
    {
        var policy = await controlLeaseRepository.FindRemoteControlPolicyAsync(cancellationToken).ConfigureAwait(false);
        if (policy is { Enabled: false })
        {
            throw new DomainRuleException(
                "RemoteControlDisabled",
                "Remote control is disabled; a new control lease cannot be acquired.");
        }
        var terminalId = ResolveTerminalId(command, intent);
        var current = await controlLeaseRepository.FindCurrentLeaseAsync(cancellationToken).ConfigureAwait(false);
        if (current is { Status: ControlLeaseStatus.Held } held)
        {
            if (held.IsExpired(heartbeatTimeout, UtcNow()))
            {
                // 惰性过期落库，腾出目标。
                var expiredVersion = held.Version;
                held.MarkExpired(UtcNow());
                await controlLeaseRepository.UpdateLeaseAsync(held, expiredVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
            }
            else if (string.Equals(held.OwnerUserId, command.ActorUserId, StringComparison.Ordinal) &&
                     string.Equals(held.TerminalId, terminalId, StringComparison.Ordinal))
            {
                // 同 Owner 重复 Acquire 视为幂等续约。
                var heldVersion = held.Version;
                held.Heartbeat(command.ActorUserId, heartbeatTimeout, UtcNow());
                await controlLeaseRepository.UpdateLeaseAsync(held, heldVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }
            else
            {
                throw new DomainRuleException(
                    "ControlLeaseConflict",
                    $"Target '{target}' is held by another owner; force takeover is required.");
            }
        }
        var lease = ControlLease.Acquire(
            Guid.NewGuid(), target, command.ActorUserId, terminalId, UtcNow());
        await controlLeaseRepository.CreateLeaseAsync(lease, NextCursor(), cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    private async ValueTask<CommandExecutionResult> HeartbeatAsync(
        ProductionCommand command,
        ControlLeaseCommandIntent intent,
        string target,
        TimeSpan heartbeatTimeout,
        CancellationToken cancellationToken)
    {
        var terminalId = ResolveTerminalId(command, intent);
        var current = await RequireHeldLeaseAsync(command.ActorUserId, terminalId, heartbeatTimeout, cancellationToken).ConfigureAwait(false);
        var version = current.Version;
        current.Heartbeat(command.ActorUserId, heartbeatTimeout, UtcNow());
        await controlLeaseRepository.UpdateLeaseAsync(current, version, NextCursor(), cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    private async ValueTask<CommandExecutionResult> ReleaseAsync(
        ProductionCommand command,
        ControlLeaseCommandIntent intent,
        string target,
        TimeSpan heartbeatTimeout,
        CancellationToken cancellationToken)
    {
        var terminalId = ResolveTerminalId(command, intent);
        var current = await RequireHeldLeaseAsync(command.ActorUserId, terminalId, heartbeatTimeout, cancellationToken).ConfigureAwait(false);
        var version = current.Version;
        current.Release(command.ActorUserId, heartbeatTimeout, UtcNow());
        await controlLeaseRepository.UpdateLeaseAsync(current, version, NextCursor(), cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    private async ValueTask<CommandExecutionResult> ForceTakeoverAsync(
        ProductionCommand command,
        ControlLeaseCommandIntent intent,
        string target,
        TimeSpan heartbeatTimeout,
        CancellationToken cancellationToken)
    {
        var terminalId = ResolveTerminalId(command, intent);
        var current = await controlLeaseRepository.FindCurrentLeaseAsync(cancellationToken).ConfigureAwait(false);
        if (current is { Status: ControlLeaseStatus.Held } held &&
            !held.IsExpired(heartbeatTimeout, UtcNow()))
        {
            if (string.Equals(held.OwnerUserId, command.ActorUserId, StringComparison.Ordinal))
            {
                return CommandExecutionResult.Completed();
            }
            // 先阻断旧 Owner：原 Lease 转 TakenOver，旧 Owner 后续命令因无有效 Lease 被拒。
            var heldVersion = held.Version;
            held.ForceTakeover(UtcNow());
            await controlLeaseRepository.UpdateLeaseAsync(held, heldVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        }
        var lease = ControlLease.Acquire(
            Guid.NewGuid(), target, command.ActorUserId, terminalId, UtcNow());
        await controlLeaseRepository.CreateLeaseAsync(lease, NextCursor(), cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    private async ValueTask<CommandExecutionResult> SetRemoteControlAsync(
        ProductionCommand command,
        ControlLeaseCommandIntent intent,
        CancellationToken cancellationToken)
    {
        if (intent.Enabled is null)
        {
            throw new DomainRuleException("InvalidProductionPayload", "RemoteControl.SetEnabled requires an enabled flag.");
        }
        var policy = (await controlLeaseRepository.FindRemoteControlPolicyAsync(cancellationToken).ConfigureAwait(false))
            ?? RemoteControlPolicyState.Rehydrate(false, null, UtcNow(), 0);
        policy.SetEnabled(intent.Enabled.Value, command.ActorUserId, UtcNow());
        await controlLeaseRepository.UpsertRemoteControlPolicyAsync(policy, NextCursor(), cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    private async ValueTask<ControlLease> RequireHeldLeaseAsync(
        string ownerUserId,
        string terminalId,
        TimeSpan heartbeatTimeout,
        CancellationToken cancellationToken)
    {
        var current = await controlLeaseRepository.FindCurrentLeaseAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("ControlLeaseNotHeld", "No control lease exists.");
        if (current.Status != ControlLeaseStatus.Held || current.IsExpired(heartbeatTimeout, UtcNow()))
        {
            throw new DomainRuleException(
                "ControlLeaseExpired",
                "The control lease is not active; acquire a new lease.");
        }
        if (!string.Equals(current.OwnerUserId, ownerUserId, StringComparison.Ordinal) ||
            !string.Equals(current.TerminalId, terminalId, StringComparison.Ordinal))
        {
            throw new DomainRuleException(
                "ControlLeaseOwnerMismatch",
                "The control lease belongs to another owner or terminal.");
        }
        return current;
    }

    /// <summary>
    /// TerminalId 服务端权威解析：只接受 HTTP 端点注入的会话标识；
    /// 客户端 payload 自报的 terminalId 直接拒绝（SEC-017）。
    /// </summary>
    private static string ResolveTerminalId(ProductionCommand command, ControlLeaseCommandIntent intent)
    {
        var serverTerminalId = command.TerminalId;
        if (string.IsNullOrWhiteSpace(serverTerminalId))
        {
            throw new DomainRuleException(
                "TerminalTrustRejected",
                "The command does not carry a Server-issued terminal identity.");
        }
        if (!string.IsNullOrWhiteSpace(intent.ClientTerminalId))
        {
            throw new DomainRuleException(
                "TerminalTrustRejected",
                "Client-provided terminal ids are not trusted; only the Server-issued session identity is accepted.");
        }
        return serverTerminalId.Trim();
    }

    private RuntimeEventCursor NextCursor()
    {
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        return new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
    }

    private DateTimeOffset UtcNow() => timeProvider.GetUtcNow();
}

internal sealed class ControlLeaseAcquireCommandExecutor(
    IControlLeaseRepository repository,
    IOptions<ControlLeaseOptions> options,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ControlLeaseCommandExecutorBase(repository, options, versionClock, timeProvider)
{
    public override string CommandType => CommandTypes.ControlLeaseAcquire;
}

internal sealed class ControlLeaseHeartbeatCommandExecutor(
    IControlLeaseRepository repository,
    IOptions<ControlLeaseOptions> options,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ControlLeaseCommandExecutorBase(repository, options, versionClock, timeProvider)
{
    public override string CommandType => CommandTypes.ControlLeaseHeartbeat;
}

internal sealed class ControlLeaseReleaseCommandExecutor(
    IControlLeaseRepository repository,
    IOptions<ControlLeaseOptions> options,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ControlLeaseCommandExecutorBase(repository, options, versionClock, timeProvider)
{
    public override string CommandType => CommandTypes.ControlLeaseRelease;
}

internal sealed class ControlLeaseForceTakeoverCommandExecutor(
    IControlLeaseRepository repository,
    IOptions<ControlLeaseOptions> options,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ControlLeaseCommandExecutorBase(repository, options, versionClock, timeProvider)
{
    public override string CommandType => CommandTypes.ControlLeaseForceTakeover;
}

internal sealed class RemoteControlSetEnabledCommandExecutor(
    IControlLeaseRepository repository,
    IOptions<ControlLeaseOptions> options,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ControlLeaseCommandExecutorBase(repository, options, versionClock, timeProvider)
{
    public override string CommandType => CommandTypes.RemoteControlSetEnabled;
}
