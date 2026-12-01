using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// Recovery.ResolveTask 的 Single Writer executor。
/// 结论与目标不匹配时 fail-closed 拒绝且案例保持 Open；
/// 处置成功时案例结案、任务/流程新事实、审计与 Realtime 事件同一事务。
/// 原任务历史不改写——只有对账结论驱动的状态迁移。
/// </summary>
internal sealed class RecoveryResolveTaskCommandExecutor(
    IRecoveryRepository recoveryRepository,
    IInspectionRepository inspectionRepository,
    IProductionRepository productionRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.RecoveryResolveTask;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<RecoveryResolveTaskIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "Recovery resolution payload is required.");
            var recoveryCase = intent.CaseId == Guid.Empty
                ? null
                : await recoveryRepository.FindCaseAsync(intent.CaseId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("RecoveryCaseNotFound", $"RecoveryCase '{intent.CaseId}' was not found.");
            if (recoveryCase!.Status != RecoveryCaseStatus.Open)
            {
                throw new DomainRuleException(
                    "RecoveryCaseNotOpen",
                    $"RecoveryCase '{recoveryCase.Id}' is {recoveryCase.Status} and cannot be resolved.");
            }
            if (!Enum.TryParse<RecoveryVerdict>(intent.Verdict, ignoreCase: true, out var verdict))
            {
                throw new DomainRuleException("InvalidProductionPayload", $"Unknown recovery verdict '{intent.Verdict}'.");
            }

            var result = recoveryCase.TargetKind switch
            {
                RecoveryTargetKind.PickTask => await ResolvePickTaskAsync(recoveryCase, verdict, command, cancellationToken).ConfigureAwait(false),
                RecoveryTargetKind.PlaceTask => await ResolvePlaceTaskAsync(recoveryCase, verdict, intent, command, cancellationToken).ConfigureAwait(false),
                RecoveryTargetKind.BarcodeLabel => await ResolveBarcodeLabelAsync(recoveryCase, verdict, command, cancellationToken).ConfigureAwait(false),
                _ => throw new DomainRuleException("InvalidProductionPayload", "Unknown recovery target kind."),
            };

            var expectedCaseVersion = recoveryCase.Version;
            recoveryCase.Resolve(verdict, command.ActorUserId, command.Reason ?? "recovery resolution", UtcNow());
            await recoveryRepository.UpdateCaseAsync(recoveryCase, expectedCaseVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return CommandExecutionResult.Failed(
                exception is DomainRuleException domain ? domain.Code : "InvalidProductionPayload",
                exception.Message);
        }
    }

    private async ValueTask<CommandExecutionResult> ResolvePickTaskAsync(
        RecoveryCase recoveryCase,
        RecoveryVerdict verdict,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (verdict == RecoveryVerdict.ConfirmedPlaced)
        {
            throw new DomainRuleException(
                "RecoveryVerdictMismatch",
                "A pick task cannot be resolved with ConfirmedPlaced.");
        }
        var task = await inspectionRepository.FindPickTaskAsync(Guid.Parse(recoveryCase.TargetId), cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("RecoveryTargetNotFound", $"PickTask '{recoveryCase.TargetId}' was not found.");
        var flow = await inspectionRepository.FindBarcodeLabelAsync(task.Barcode, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("RecoveryTargetNotFound", $"BarcodeLabel '{task.Barcode}' was not found.");
        var expectedTaskVersion = task.Version;
        var expectedFlowVersion = flow.Version;

        if (verdict == RecoveryVerdict.ConfirmedStillAtPickStation)
        {
            // 对账确认仍在抓取点：任务取消、流程回 Routed 等待重新抓取。
            if (task.Status is not (RobotTaskStatus.Unknown or RobotTaskStatus.Submitted or RobotTaskStatus.Executing))
            {
                throw new DomainRuleException("RecoveryVerdictMismatch", $"PickTask '{task.Id}' is {task.Status}; ConfirmedStillAtPickStation requires an unproven task.");
            }
            task.MarkFailed("Recovery: confirmed still at pick station; task cancelled.", UtcNow());
            if (flow.LineStage == LinePassStage.Picking)
            {
                flow.ReturnToRouted(UtcNow());
            }
            await inspectionRepository.TryCommitPickFailureAsync(
                task, expectedTaskVersion, flow, expectedFlowVersion,
                task.FailureDetail ?? "recovered: still at pick station", 0, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        // ConfirmedHeldByRobot：机器人实际持箱 → 任务 Done、流程回 HeldByRobot 并重规划新 PlaceTask。
        if (task.Status == RobotTaskStatus.Unknown)
        {
            task.MarkDone(UtcNow());
            await inspectionRepository.UpdatePickTaskAsync(task, expectedTaskVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        }
        var currentFlow = (await inspectionRepository.FindBarcodeLabelAsync(flow.Id, cancellationToken).ConfigureAwait(false))!;
        if (currentFlow.LineStage == LinePassStage.HeldByRobot || currentFlow.LineStage == LinePassStage.Placing)
        {
            // 流程已在持箱链上：只重规划。
            return await ReplanPlaceTaskAsync(currentFlow, task.Area, command, cancellationToken).ConfigureAwait(false);
        }
        if (currentFlow.LineStage != LinePassStage.Routed && currentFlow.LineStage != LinePassStage.Picking)
        {
            throw new DomainRuleException(
                "RecoveryVerdictMismatch",
                $"BarcodeLabel '{currentFlow.Id}' is in stage {currentFlow.LineStage}; ConfirmedHeldByRobot requires a pre-hold stage.");
        }
        var heldExpectedVersion = currentFlow.Version;
        currentFlow.MarkHeldByRobot(UtcNow());
        await inspectionRepository.UpdateBarcodeLabelSimpleAsync(currentFlow, heldExpectedVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        var heldFlow = (await inspectionRepository.FindBarcodeLabelAsync(flow.Id, cancellationToken).ConfigureAwait(false))!;
        return await ReplanPlaceTaskAsync(heldFlow, task.Area, command, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<CommandExecutionResult> ResolvePlaceTaskAsync(
        RecoveryCase recoveryCase,
        RecoveryVerdict verdict,
        RecoveryResolveTaskIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (verdict != RecoveryVerdict.ConfirmedPlaced)
        {
            throw new DomainRuleException(
                "RecoveryVerdictMismatch",
                "A place task can only be resolved with ConfirmedPlaced.");
        }
        var task = await inspectionRepository.FindPlaceTaskAsync(Guid.Parse(recoveryCase.TargetId), cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("RecoveryTargetNotFound", $"PlaceTask '{recoveryCase.TargetId}' was not found.");
        var flow = await inspectionRepository.FindBarcodeLabelAsync(task.Barcode, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("RecoveryTargetNotFound", $"BarcodeLabel '{task.Barcode}' was not found.");
        if (intent.PalletStationId is null || intent.GlobalSequence is null)
        {
            throw new DomainRuleException(
                "InvalidProductionPayload",
                "ConfimedPlaced requires the pallet station and global sequence to commit.");
        }
        var station = await productionRepository.FindPalletStationAsync(intent.PalletStationId, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("PalletStationNotFound", $"PalletStation '{intent.PalletStationId}' was not found.");
        var expectedTaskVersion = task.Version;
        var expectedStationVersion = station.StateVersion;
        var expectedFlowVersion = flow.Version;
        if (task.Status == RobotTaskStatus.Submitted)
        {
            task.MarkExecuting(UtcNow());
        }
        task.MarkDone(UtcNow());
        station.RecordPlacement(intent.GlobalSequence.Value, UtcNow(), expectedStationVersion);
        flow.MarkPlaced(UtcNow());
        await inspectionRepository.TryCommitPlaceDoneAsync(
            task, expectedTaskVersion,
            station, expectedStationVersion,
            flow, expectedFlowVersion,
            0, NextCursor(), cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    private async ValueTask<CommandExecutionResult> ResolveBarcodeLabelAsync(
        RecoveryCase recoveryCase,
        RecoveryVerdict verdict,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (verdict == RecoveryVerdict.ConfirmedPlaced)
        {
            throw new DomainRuleException(
                "RecoveryVerdictMismatch",
                "A stalled BarcodeLabel can only be resolved with ConfirmedHeldByRobot or ConfirmedStillAtPickStation.");
        }
        var flow = await inspectionRepository.FindBarcodeLabelAsync(recoveryCase.TargetId, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("RecoveryTargetNotFound", $"BarcodeLabel '{recoveryCase.TargetId}' was not found.");

        if (flow.LineStage == LinePassStage.Picking)
        {
            if (verdict == RecoveryVerdict.ConfirmedStillAtPickStation)
            {
                var expectedFlowVersion = flow.Version;
                flow.ReturnToRouted(UtcNow());
                await inspectionRepository.UpdateBarcodeLabelSimpleAsync(flow, expectedFlowVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }
            if (verdict == RecoveryVerdict.ConfirmedHeldByRobot)
            {
                var expectedFlowVersion = flow.Version;
                flow.MarkHeldByRobot(UtcNow());
                await inspectionRepository.UpdateBarcodeLabelSimpleAsync(flow, expectedFlowVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
                var targetArea = flow.Route ?? PalletRoute.Upper;
                return await ReplanPlaceTaskAsync(flow, targetArea, command, cancellationToken).ConfigureAwait(false);
            }

            throw new DomainRuleException(
                "RecoveryVerdictMismatch",
                $"BarcodeLabel '{flow.Id}' is in stage Picking and cannot be resolved with verdict '{verdict}'.");
        }

        if (verdict == RecoveryVerdict.ConfirmedStillAtPickStation)
        {
            throw new DomainRuleException(
                "RecoveryVerdictMismatch",
                "A stalled BarcodeLabel cannot return to the pick station; use a new recovery of the underlying task.");
        }
        if (flow.LineStage != LinePassStage.HeldByRobot && flow.LineStage != LinePassStage.Placing && flow.LineStage != LinePassStage.Blocked)
        {
            throw new DomainRuleException(
                "RecoveryVerdictMismatch",
                $"BarcodeLabel '{flow.Id}' is in stage {flow.LineStage}; no recovery to HeldByRobot is required.");
        }
        var area = flow.Route ?? PalletRoute.Upper;
        return await ReplanPlaceTaskAsync(flow, area, command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>重规划并创建新 PlaceTask（复用 R7 的固定区域层映射与最新占用）。</summary>
    private async ValueTask<CommandExecutionResult> ReplanPlaceTaskAsync(
        BarcodeLabel flow,
        PalletRoute area,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var layerNumber = area == PalletRoute.Upper ? 2 : 1;
        var stations = await productionRepository.ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
        foreach (var station in stations
            .Where(item => item.State == PalletStationState.Active && item.CurrentCycle is not null)
            .OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            var cycle = station.CurrentCycle!;
            if (flow.Recipe is not null &&
                !string.Equals(cycle.Recipe.RecipeCode, flow.Recipe.RecipeCode, StringComparison.Ordinal) &&
                cycle.Recipe.RecipeId != flow.Recipe.RecipeId)
            {
                continue;
            }
            var position = cycle.Recipe.Positions
                .Where(item => item.LayerNumber == layerNumber)
                .OrderBy(item => item.GlobalSequence)
                .FirstOrDefault(candidate => cycle.Placements.All(placement => placement.GlobalSequence != candidate.GlobalSequence));
            if (position is null)
            {
                continue;
            }
            var placeTask = PlaceTask.Create(
                Guid.NewGuid(), flow.Id, area, area == PalletRoute.Upper ? "Robot1" : "Robot2",
                station.Id, position, UtcNow());
            var heldFlow = (await inspectionRepository.FindBarcodeLabelAsync(flow.Id, cancellationToken).ConfigureAwait(false))!;
            var heldVersion = heldFlow.Version;
            if (heldFlow.LineStage == LinePassStage.HeldByRobot)
            {
                heldFlow.BeginPlacing(UtcNow());
            }
            var placeTaskSeq = await inspectionRepository.TryCommitPlaceTaskAsync(
                placeTask, heldFlow, heldVersion, 0, NextCursor(), cancellationToken).ConfigureAwait(false);
            if (placeTaskSeq == 0)
            {
                continue;
            }
            var plan = new ProductionSideEffectPlan(
                new ProductionIntent(Guid.NewGuid(), command.Id, "Inspection.PlaceTaskWriteback", JsonSerializer.Serialize(new
                {
                    taskId = placeTask.Id,
                    taskSeq = placeTaskSeq,
                    barcode = placeTask.Barcode,
                    stationId = placeTask.PalletStationId,
                    placementId = placeTask.PlacementId,
                    route = placeTask.Area.ToString(),
                }, JsonOptions), UtcNow()),
                new DeviceSideEffectIntent(
                    Guid.NewGuid(),
                    command.Id,
                    "PLC-01",
                    "PlcHandshake.V1:Operation.WritePlaceTask",
                    JsonSerializer.Serialize(new
                    {
                        taskId = placeTask.Id,
                        taskSeq = placeTaskSeq,
                        barcode = placeTask.Barcode,
                        stationId = placeTask.PalletStationId,
                        placementId = placeTask.PlacementId,
                        route = placeTask.Area.ToString(),
                    }, JsonOptions),
                    $"recovery:{command.Id:N}",
                    UtcNow()));
            return CommandExecutionResult.RequiresDispatch(plan);
        }
        throw new DomainRuleException(
            "PlaceTargetUnavailable",
            "No available placement for the recovery replanning; the case stays open.");
    }

    private RuntimeEventCursor NextCursor()
    {
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        return new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
    }

    private DateTimeOffset UtcNow() => timeProvider.GetUtcNow();
}
