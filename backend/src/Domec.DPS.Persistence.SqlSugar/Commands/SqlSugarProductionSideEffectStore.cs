using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Commands;

internal sealed class SqlSugarProductionSideEffectStore(ISqlSugarClient database) : IProductionSideEffectStore
{
    private const string Pending = "Pending";
    private const string Dispatching = "Dispatching";
    private const string Completed = "Completed";
    private const string Staged = "Staged";

    public ValueTask<SideEffectStageResult> StageAsync(
        ProductionCommand command,
        ProductionSideEffectPlan plan,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidatePlan(command, plan);

        var effectId = plan.SideEffect.EffectId.ToString("D");
        var existingByEffect = database.Queryable<DeviceOutboxEntity>().InSingle(effectId);
        var existingByKey = database.Queryable<DeviceOutboxEntity>()
            .Where(row => row.IdempotencyKey == plan.SideEffect.IdempotencyKey)
            .First();
        var existing = existingByEffect ?? existingByKey;
        if (existing is not null)
        {
            var kind = Matches(existing, plan)
                ? SideEffectStageKind.Duplicate
                : SideEffectStageKind.Conflict;
            return ValueTask.FromResult(new SideEffectStageResult(kind, Guid.Parse(existing.EffectId)));
        }

        var intent = new ProductionIntentEntity
        {
            IntentId = plan.BusinessIntent.IntentId.ToString("D"),
            CommandId = command.Id.ToString("D"),
            IntentType = plan.BusinessIntent.IntentType,
            PayloadJson = plan.BusinessIntent.PayloadJson,
            Status = Staged,
            CreatedAt = plan.BusinessIntent.CreatedAt.ToString("O"),
        };
        var sideEffect = new DeviceOutboxEntity
        {
            EffectId = effectId,
            CommandId = command.Id.ToString("D"),
            IntentId = intent.IntentId,
            DeviceId = plan.SideEffect.DeviceId,
            OperationKey = plan.SideEffect.OperationKey,
            PayloadJson = plan.SideEffect.PayloadJson,
            IdempotencyKey = plan.SideEffect.IdempotencyKey,
            State = Pending,
            AttemptCount = 0,
            CreatedAt = plan.SideEffect.CreatedAt.ToString("O"),
            UpdatedAt = plan.SideEffect.CreatedAt.ToString("O"),
        };
        var realtime = CommandRealtimeOutboxFactory.Create(
            command,
            "CommandSideEffectStaged",
            cursor,
            new { effectId = plan.SideEffect.EffectId, intentId = plan.BusinessIntent.IntentId });

        var transaction = database.Ado.UseTran(() =>
        {
            database.Insertable(intent).ExecuteCommand();
            database.Insertable(sideEffect).ExecuteCommand();
            database.Insertable(realtime).ExecuteCommand();
        });
        if (!transaction.IsSuccess)
        {
            throw new InvalidOperationException(
                "Failed to stage the production intent and device side effect transaction.",
                transaction.ErrorException);
        }
        return ValueTask.FromResult(new SideEffectStageResult(SideEffectStageKind.Created, plan.SideEffect.EffectId));
    }

    private static readonly string[] RequireReadmission =
    [
        "PalletizerRobot.V1:Operation.WritePickTask", "PalletizerRobot.V1:Operation.WritePlaceTask",
        "PlcHandshake.V1:Operation.WritePickTask", "PlcHandshake.V1:Operation.WritePlaceTask",
        "Conveyor.V1:Operation.StationPickDoneWriteback", "Conveyor.V1:Operation.PickChannelAdmission",
        "Conveyor.V1:Operation.StationArrivalDataAck", "Conveyor.V1:Operation.StationArrivalHandshakeReset",
        "Conveyor.V1:Operation.RecollectPickArrival",
    ];

    public ValueTask<DeviceSideEffectDispatch?> TryClaimStalePalletizerAsync(
        string serverEpoch, DateTimeOffset now, CancellationToken cancellationToken) =>
        ClaimPending(serverEpoch, now, true, cancellationToken);

    public ValueTask<DeviceSideEffectDispatch?> TryClaimPendingAsync(
        string serverEpoch, DateTimeOffset now, CancellationToken cancellationToken) =>
        ClaimPending(serverEpoch, now, false, cancellationToken);

    private ValueTask<DeviceSideEffectDispatch?> ClaimPending(
        string serverEpoch,
        DateTimeOffset now,
        bool onlyPalletizer,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(serverEpoch);

        DeviceSideEffectDispatch? dispatch = null;
        var transaction = database.Ado.UseTran(() =>
        {
            var query = database.Queryable<DeviceOutboxEntity>().Where(row => row.State == Pending);
            if (onlyPalletizer)
            {
                query = query.In(row => row.OperationKey, RequireReadmission);
            }
            var pending = query.OrderBy(row => row.CreatedAt, OrderByType.Asc).First();
            if (pending is null)
            {
                return;
            }

            var dispatchId = Guid.NewGuid();
            var nextAttempt = checked(pending.AttemptCount + 1);
            var updated = database.Ado.ExecuteCommand(
                """
                UPDATE device_outbox
                SET state = @state,
                    attempt_count = @attempt,
                    current_dispatch_id = @dispatchId,
                    updated_at = @updatedAt
                WHERE effect_id = @effectId AND state = @pending;
                """,
                new SugarParameter("@state", Dispatching),
                new SugarParameter("@attempt", nextAttempt),
                new SugarParameter("@dispatchId", dispatchId.ToString("D")),
                new SugarParameter("@updatedAt", now.ToString("O")),
                new SugarParameter("@effectId", pending.EffectId),
                new SugarParameter("@pending", Pending));
            if (updated != 1)
            {
                return;
            }

            database.Insertable(new DeviceDispatchJournalEntity
            {
                DispatchId = dispatchId.ToString("D"),
                EffectId = pending.EffectId,
                CommandId = pending.CommandId,
                Attempt = nextAttempt,
                ServerEpoch = serverEpoch,
                StartedAt = now.ToString("O"),
            }).ExecuteCommand();

            dispatch = new DeviceSideEffectDispatch(
                dispatchId,
                Guid.Parse(pending.EffectId),
                Guid.Parse(pending.CommandId),
                pending.DeviceId,
                pending.OperationKey,
                pending.PayloadJson,
                pending.IdempotencyKey,
                nextAttempt,
                serverEpoch,
                now);
        });
        if (!transaction.IsSuccess)
        {
            throw new InvalidOperationException(
                "Failed to claim the pending device side effect transaction.",
                transaction.ErrorException);
        }
        return ValueTask.FromResult(dispatch);
    }

    public ValueTask<SideEffectCompletion> CompleteAsync(
        ProductionCommand command,
        SideEffectDispatchResult result,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (command.Id != result.CommandId)
        {
            throw new InvalidOperationException("Side-effect result CommandId does not match the command aggregate.");
        }

        SideEffectCompletion? completion = null;
        var transaction = database.Ado.UseTran(() =>
        {
            var resultId = result.ResultId.ToString("D");
            var existingInbox = database.Queryable<DeviceInboxEntity>().InSingle(resultId);
            if (existingInbox is not null)
            {
                EnsureInboxMatches(existingInbox, result);
                completion = new SideEffectCompletion(true, LoadCommand(command.Id));
                return;
            }

            var effect = database.Queryable<DeviceOutboxEntity>().InSingle(result.EffectId.ToString("D"))
                ?? throw new InvalidOperationException($"Device side effect '{result.EffectId}' was not found.");
            if (!string.Equals(effect.CommandId, result.CommandId.ToString("D"), StringComparison.Ordinal) ||
                !string.Equals(effect.CurrentDispatchId, result.DispatchId.ToString("D"), StringComparison.Ordinal) ||
                !string.Equals(effect.State, Dispatching, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Device side effect '{result.EffectId}' is not owned by dispatch '{result.DispatchId}'.");
            }

            var journal = database.Queryable<DeviceDispatchJournalEntity>()
                .InSingle(result.DispatchId.ToString("D"))
                ?? throw new InvalidOperationException($"Dispatch journal '{result.DispatchId}' was not found.");
            if (journal.CompletedAt is not null)
            {
                throw new InvalidOperationException($"Dispatch journal '{result.DispatchId}' is already completed.");
            }

            database.Insertable(new DeviceInboxEntity
            {
                ResultId = resultId,
                DispatchId = result.DispatchId.ToString("D"),
                EffectId = result.EffectId.ToString("D"),
                CommandId = result.CommandId.ToString("D"),
                Outcome = result.Outcome.ToString(),
                ReceivedAt = result.CompletedAt.ToString("O"),
            }).ExecuteCommand();
            database.Insertable(new SideEffectAuditEntity
            {
                AuditId = Guid.NewGuid().ToString("D"),
                ResultId = resultId,
                DispatchId = result.DispatchId.ToString("D"),
                EffectId = result.EffectId.ToString("D"),
                CommandId = result.CommandId.ToString("D"),
                Outcome = result.Outcome.ToString(),
                ProtocolCode = result.ProtocolCode,
                Detail = result.Detail,
                RecordedAt = result.CompletedAt.ToString("O"),
            }).ExecuteCommand();

            // 确定性拒绝转终态（Completed + outcome 记录），瞬态拒绝回置 Pending 重试。
            var isRetryableNotDispatched = result.Outcome == SideEffectOutcome.NotDispatched &&
                !SideEffectOutcomeExtensions.IsDeterministicPreDispatchRejection(result);
            var isNotDispatched = result.Outcome == SideEffectOutcome.NotDispatched;
            var updatedEffect = database.Ado.ExecuteCommand(
                """
                UPDATE device_outbox
                SET state = @state,
                    current_dispatch_id = NULL,
                    outcome = @outcome,
                    updated_at = @updatedAt,
                    completed_at = @completedAt
                WHERE effect_id = @effectId AND state = @dispatching;
                """,
                new SugarParameter("@state", isRetryableNotDispatched ? Pending : Completed),
                // outcome 列只承载物理结果枚举（CHECK 约束）；NotDispatched 无物理
                // 证据，保持 NULL，确定性原因记录在 dispatch journal 的 protocol_code。
                new SugarParameter("@outcome", isNotDispatched ? DBNull.Value : result.Outcome.ToString()),
                new SugarParameter("@updatedAt", result.CompletedAt.ToString("O")),
                new SugarParameter("@completedAt", isRetryableNotDispatched ? DBNull.Value : result.CompletedAt.ToString("O")),
                new SugarParameter("@effectId", effect.EffectId),
                new SugarParameter("@dispatching", Dispatching));
            if (updatedEffect != 1)
            {
                throw new InvalidOperationException($"Device side effect '{result.EffectId}' changed while completing.");
            }

            var updatedJournal = database.Ado.ExecuteCommand(
                """
                UPDATE device_dispatch_journal
                SET completed_at = @completedAt,
                    outcome = @outcome,
                    protocol_code = @protocolCode,
                    detail = @detail
                WHERE dispatch_id = @dispatchId AND completed_at IS NULL;
                """,
                new SugarParameter("@completedAt", result.CompletedAt.ToString("O")),
                new SugarParameter("@outcome", result.Outcome.ToString()),
                new SugarParameter("@protocolCode", (object?)result.ProtocolCode ?? DBNull.Value),
                new SugarParameter("@detail", (object?)result.Detail ?? DBNull.Value),
                new SugarParameter("@dispatchId", journal.DispatchId));
            if (updatedJournal != 1)
            {
                throw new InvalidOperationException($"Dispatch journal '{result.DispatchId}' changed while completing.");
            }

            // 旧握手失效时应结束原命令，由新的现场核对触发后续处置。
            // 其他未派发结果沿用现有命令投影规则。
            if (!isNotDispatched || SideEffectOutcomeExtensions.RequiresPalletizerReadmission(result))
            {
                var commandEntity = CommandRecordEntity.FromDomain(command);
                var updatedCommand = database.Updateable(commandEntity)
                    .Where(row => row.CommandId == commandEntity.CommandId && row.Version == command.Version - 1)
                    .ExecuteCommand();
                if (updatedCommand != 1 && !(isNotDispatched && database.Queryable<CommandRecordEntity>()
                    .Any(row => row.CommandId == commandEntity.CommandId && row.Version == commandEntity.Version &&
                                row.Status == commandEntity.Status)))
                {
                    throw new InvalidOperationException(
                        $"Command version conflict for {command.Id}. Expected persisted version {command.Version - 1}.");
                }

                // 意图已收尾，未派发原因由日志保留，命令终态为失败。
                var intentStatus = isNotDispatched || result.Outcome == SideEffectOutcome.Succeeded
                    ? Completed : result.Outcome.ToString();
                var updatedIntent = database.Ado.ExecuteCommand(
                    """
                    UPDATE production_intents
                    SET status = @status, completed_at = @completedAt
                    WHERE intent_id = @intentId AND status = @staged;
                    """,
                    new SugarParameter("@status", intentStatus),
                    new SugarParameter("@completedAt", result.CompletedAt.ToString("O")),
                    new SugarParameter("@intentId", effect.IntentId),
                    new SugarParameter("@staged", Staged));
                if (updatedIntent != 1)
                {
                    throw new InvalidOperationException($"Production intent '{effect.IntentId}' changed while completing.");
                }
            }

            database.Insertable(CommandRealtimeOutboxFactory.Create(
                command,
                isNotDispatched ? "CommandSideEffectNotDispatched" : $"Command{command.Status}",
                cursor,
                new
                {
                    result.EffectId,
                    result.DispatchId,
                    outcome = result.Outcome.ToString(),
                    result.ProtocolCode,
                })).ExecuteCommand();
            completion = new SideEffectCompletion(false, command);
        });
        if (!transaction.IsSuccess)
        {
            throw new InvalidOperationException(
                "Failed to complete the device side effect transaction.",
                transaction.ErrorException);
        }
        return ValueTask.FromResult(completion
            ?? throw new InvalidOperationException("The device side effect completion transaction returned no result."));
    }

    public ValueTask<IReadOnlyList<DeviceSideEffectDispatch>> GetIncompleteDispatchesAsync(
        int batchSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        var effects = database.Queryable<DeviceOutboxEntity>()
            .Where(row => row.State == Dispatching && row.CurrentDispatchId != null)
            .OrderBy(row => row.UpdatedAt, OrderByType.Asc)
            .Take(batchSize)
            .ToList();
        IReadOnlyList<DeviceSideEffectDispatch> dispatches = effects.Select(effect =>
        {
            var journal = database.Queryable<DeviceDispatchJournalEntity>().InSingle(effect.CurrentDispatchId!)
                ?? throw new InvalidDataException(
                    $"Device side effect '{effect.EffectId}' references a missing dispatch journal.");
            return new DeviceSideEffectDispatch(
                Guid.Parse(journal.DispatchId),
                Guid.Parse(effect.EffectId),
                Guid.Parse(effect.CommandId),
                effect.DeviceId,
                effect.OperationKey,
                effect.PayloadJson,
                effect.IdempotencyKey,
                journal.Attempt,
                journal.ServerEpoch,
                DateTimeOffset.Parse(journal.StartedAt, System.Globalization.CultureInfo.InvariantCulture));
        }).ToArray();
        return ValueTask.FromResult(dispatches);
    }

    private ProductionCommand LoadCommand(Guid commandId) =>
        database.Queryable<CommandRecordEntity>().InSingle(commandId.ToString("D"))?.ToDomain()
        ?? throw new InvalidOperationException($"Command '{commandId}' was not found.");

    private static void ValidatePlan(ProductionCommand command, ProductionSideEffectPlan plan)
    {
        if (command.Status != ProductionCommandStatus.Executing)
        {
            throw new InvalidOperationException("A device side effect can only be staged for an Executing command.");
        }

        if (plan.BusinessIntent.CommandId != command.Id || plan.SideEffect.CommandId != command.Id)
        {
            throw new InvalidOperationException("Production intent and side effect must reference the same command.");
        }

        if (plan.BusinessIntent.IntentId == Guid.Empty || plan.SideEffect.EffectId == Guid.Empty)
        {
            throw new InvalidOperationException("Production IntentId and EffectId must not be empty.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(plan.BusinessIntent.IntentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(plan.SideEffect.DeviceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(plan.SideEffect.OperationKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(plan.SideEffect.IdempotencyKey);
    }

    private static bool Matches(DeviceOutboxEntity existing, ProductionSideEffectPlan plan) =>
        string.Equals(existing.EffectId, plan.SideEffect.EffectId.ToString("D"), StringComparison.Ordinal) &&
        string.Equals(existing.CommandId, plan.SideEffect.CommandId.ToString("D"), StringComparison.Ordinal) &&
        string.Equals(existing.IntentId, plan.BusinessIntent.IntentId.ToString("D"), StringComparison.Ordinal) &&
        string.Equals(existing.DeviceId, plan.SideEffect.DeviceId, StringComparison.Ordinal) &&
        string.Equals(existing.OperationKey, plan.SideEffect.OperationKey, StringComparison.Ordinal) &&
        string.Equals(existing.PayloadJson, plan.SideEffect.PayloadJson, StringComparison.Ordinal) &&
        string.Equals(existing.IdempotencyKey, plan.SideEffect.IdempotencyKey, StringComparison.Ordinal);

    private static void EnsureInboxMatches(DeviceInboxEntity existing, SideEffectDispatchResult result)
    {
        if (!string.Equals(existing.DispatchId, result.DispatchId.ToString("D"), StringComparison.Ordinal) ||
            !string.Equals(existing.EffectId, result.EffectId.ToString("D"), StringComparison.Ordinal) ||
            !string.Equals(existing.CommandId, result.CommandId.ToString("D"), StringComparison.Ordinal) ||
            !string.Equals(existing.Outcome, result.Outcome.ToString(), StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"ResultId '{result.ResultId}' has already been used by a different side-effect result.");
        }
    }

}
