using System.Globalization;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Production;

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
    TimeProvider timeProvider,
    IPalletStationAllocator? stationAllocator = null,
    ForkliftOfflineSafetyService? forkliftSafety = null,
    IPalletStationCalibrationRepository? calibrations = null,
    IPalletStationMatrixSynchronizer? matrix = null,
    IPalletRepository? palletRepository = null,
    Microsoft.Extensions.Options.IOptions<InspectionRuntimeOptions>? runtimeOptions = null) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IPalletStationAllocator _stationAllocator = stationAllocator ?? new PalletStationAllocator();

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

            if (recoveryCase.TargetKind == RecoveryTargetKind.PlaceTask && recoveryCase.Barcode is { } barcode)
            {
                var duplicate = await recoveryRepository.FindOpenCaseForTargetAsync(
                    RecoveryTargetKind.BarcodeLabel, barcode, cancellationToken).ConfigureAwait(false);
                if (duplicate?.Reason == RecoveryReason.HeldByRobotStalled)
                {
                    var version = duplicate.Version;
                    duplicate.Cancel(UtcNow());
                    await recoveryRepository.UpdateCaseAsync(duplicate, version, NextCursor(), cancellationToken).ConfigureAwait(false);
                }
            }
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
            // 受理回执缺失（Submitted/Executing）的任务先按「结果未知」对账，再终止；
            // 否则 Submitted 任务无法直接进入终态，操作员确认仍在抓取位后仍无法重新取料。
            if (task.Status is RobotTaskStatus.Submitted or RobotTaskStatus.Executing)
            {
                task.MarkUnknown("Recovery: 人工确认仍在抓取位，取料受理回执缺失。", UtcNow());
            }
            task.MarkFailed("Recovery: confirmed still at pick station; task cancelled.", UtcNow());
            if (flow.LineStage == LinePassStage.Picking)
            {
                flow.ReturnToRouted(UtcNow());
            }
            // 到位周期可能已被本轮取料消费：必须同一事务回退到「等待取料」，
            // 否则 PLC 持续高电平的取料请求会被判定为已消费，纸箱永远留在抓取位。
            ConveyorArrivalCycle? reopenedCycle = null;
            long? reopenedCycleVersion = null;
            if (!string.IsNullOrWhiteSpace(task.ArrivalStationPoint) && task.ArrivalCycleId is Guid arrivalCycleId)
            {
                var cycle = await inspectionRepository
                    .FindArrivalCycleAsync(task.ArrivalStationPoint, arrivalCycleId, cancellationToken)
                    .ConfigureAwait(false);
                if (cycle is not null)
                {
                    reopenedCycleVersion = cycle.Version;
                    cycle.ReopenForPickRequest(UtcNow());
                    reopenedCycle = cycle;
                }
            }
            await inspectionRepository.TryCommitPickFailureAsync(
                task, expectedTaskVersion, flow, expectedFlowVersion,
                task.FailureDetail ?? "recovered: still at pick station", NextCursor(),
                reopenedCycle, reopenedCycleVersion, cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        // ConfirmedHeldByRobot：机器人实际持箱 → 任务 Done、流程回 HeldByRobot，再进入通道准入。
        // 受理回执缺失（Submitted/Executing）的任务先按「已派发结果未知」对账，再确认完成，
        // 禁止保留一个既不完成也无法证明的状态继续占用通道。
        if (task.Status is RobotTaskStatus.Submitted or RobotTaskStatus.Executing)
        {
            task.MarkUnknown("Recovery: 人工确认机械手已持箱，取料受理回执缺失。", UtcNow());
        }
        if (task.Status == RobotTaskStatus.Unknown)
        {
            task.MarkDone(UtcNow());
        }
        if (flow.LineStage is LinePassStage.HeldByRobot or LinePassStage.Placing)
        {
            // 流程已在持箱链上：任务终态与持箱事实同一事务提交后重规划。
        }
        else if (flow.LineStage is LinePassStage.Routed or LinePassStage.Picking)
        {
            flow.MarkHeldByRobot(UtcNow());
        }
        else
        {
            throw new DomainRuleException(
                "RecoveryVerdictMismatch",
                $"纸箱「{flow.Id}」当前处于「{flow.LineStage}」阶段，人工确认持箱只能用于取料前或持箱中的纸箱。请核对现场后重新处置。");
        }
        // 取料完成、持箱事实与回写依据必须同一事务落库，避免恢复路径再次制造分段窗口。
        await inspectionRepository.TryCommitPickDoneAsync(
            task, expectedTaskVersion, flow, expectedFlowVersion,
            null, null, NextCursor(), cancellationToken).ConfigureAwait(false);
        return await ReplanPlaceTaskAsync(flow, task.Area, command, cancellationToken, task).ConfigureAwait(false);
    }

    private async ValueTask<CommandExecutionResult> ResolvePlaceTaskAsync(
        RecoveryCase recoveryCase,
        RecoveryVerdict verdict,
        RecoveryResolveTaskIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (verdict is not (RecoveryVerdict.ConfirmedPlaced or RecoveryVerdict.ConfirmedHeldByRobot))
        {
            throw new DomainRuleException("RecoveryVerdictMismatch", "请核实放料结果，确认已码放或已停止动作且仍持箱。");
        }
        var task = await inspectionRepository.FindPlaceTaskAsync(Guid.Parse(recoveryCase.TargetId), cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("RecoveryTargetNotFound", $"PlaceTask '{recoveryCase.TargetId}' was not found.");
        var flow = await inspectionRepository.FindBarcodeLabelAsync(task.Barcode, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("RecoveryTargetNotFound", $"BarcodeLabel '{task.Barcode}' was not found.");
        if (verdict == RecoveryVerdict.ConfirmedHeldByRobot)
        {
            // 上一次重规划因无可用托盘失败后，原案例允许继续处理：任务已终态，只需补做重规划。
            var replanAfterFailure = task.Status == RobotTaskStatus.Failed &&
                flow.LineStage == LinePassStage.HeldByRobot && flow.Route == task.Area &&
                flow.ReservedPalletCycleId == task.PalletCycleId &&
                flow.ReservedPalletStationId == task.PalletStationId;
            if (!replanAfterFailure)
            {
                if (task.Status is not (RobotTaskStatus.Unknown or RobotTaskStatus.Submitted or RobotTaskStatus.Executing))
                {
                    throw new DomainRuleException(
                        "RecoveryPlacementMismatch",
                        $"放料任务「{task.Id}」当前状态为「{task.Status}」，不能按「仍持箱」处置。请核对现场后重新选择结论。");
                }
                if (flow.Route != task.Area ||
                    flow.ReservedPalletStationId != task.PalletStationId ||
                    flow.ReservedPalletCycleId != task.PalletCycleId)
                {
                    throw new DomainRuleException("RecoveryPlacementMismatch", "请核对原放料任务、执行区和托盘周期后再确认仍持箱。");
                }
            }
            if (replanAfterFailure)
            {
                return await ReplanPlaceTaskAsync(flow, task.Area, command, cancellationToken).ConfigureAwait(false);
            }
            if (task.Status is RobotTaskStatus.Submitted or RobotTaskStatus.Executing)
            {
                // 受理回执缺失但尚未证明下发：不新建任务，沿既有「续派」分支补做通道准入。
                // 若该任务确实已有派发记录，准入步骤会以 PlaceTaskAlreadyDispatched 阻断重复派发，
                // 严禁在此先行终止任务再建第二条放料指令。
                return await ReplanPlaceTaskAsync(flow, task.Area, command, cancellationToken).ConfigureAwait(false);
            }
            // 结果未知的旧任务：操作员已确认机械手停止动作且仍持箱，旧指令效果终结，
            // 可以终止并重新规划。重复派发由通道准入步骤按派发记录统一阻断。
            var originalVersion = task.Version;
            var labelVersion = flow.Version;
            var now = UtcNow();
            const string detail = "人工确认原放料动作已停止，纸箱仍由机械手持有。";
            flow.ConfirmStillHeld(now);
            task.MarkFailed(detail, now);
            if (!await inspectionRepository.TryCommitPlaceFailureAsync(
                task, originalVersion, flow, labelVersion, detail, NextCursor(), cancellationToken).ConfigureAwait(false))
            {
                throw new DomainRuleException("RecoveryPlacementConflict", "放料记录已变化，请刷新后重新核对。");
            }
            return await ReplanPlaceTaskAsync(flow, task.Area, command, cancellationToken).ConfigureAwait(false);
        }
        if (intent.PalletStationId is null || intent.GlobalSequence is null)
        {
            throw new DomainRuleException(
                "InvalidProductionPayload",
                "ConfimedPlaced requires the pallet station and global sequence to commit.");
        }
        if (!string.Equals(task.PalletStationId, intent.PalletStationId, StringComparison.OrdinalIgnoreCase) ||
            task.GlobalSequence != intent.GlobalSequence)
            throw new DomainRuleException("RecoveryPlacementMismatch", "请按原放料任务核对工位和箱位后再确认。");
        var station = await productionRepository.FindPalletStationAsync(intent.PalletStationId, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("PalletStationNotFound", $"PalletStation '{intent.PalletStationId}' was not found.");
        if (station.CurrentCycle is not { } cycle || !string.Equals(cycle.Material.Code, flow.FinishedMaterialCode, StringComparison.OrdinalIgnoreCase))
            throw new DomainRuleException("RecoveryMaterialMismatch", "箱体成品与工位当前托盘不一致，请核对实际码放并处理异常。");

        // 人工补交必须与正常完成使用同一周期校验：
        // 同一工位若已换上同成品的新托盘，按当前周期补交会把旧箱记到新托盘上。
        if (task.PalletCycleId is Guid boundCycle && cycle.Id != boundCycle)
        {
            throw new DomainRuleException(
                "RecoveryPalletCycleMismatch",
                $"放料任务绑定托盘周期「{boundCycle}」，但工位「{station.Id}」当前周期为「{cycle.Id}」，判断为换托后仍在补交旧箱，已保留核对状态。请核对现场实际托盘与箱位后处理。");
        }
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
            NextCursor(), NextCursor(), cancellationToken).ConfigureAwait(false);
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
                // 缺失分流执行区时阻断：默认回退 A 区可能把 B 区纸箱交给错误的机械手。
                var targetArea = RequireRecoveryArea(flow);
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
        // 缺失分流执行区时阻断：默认回退 A 区可能把 B 区纸箱交给错误的机械手。
        var area = RequireRecoveryArea(flow);
        return await ReplanPlaceTaskAsync(flow, area, command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>恢复放料必须有明确的分流执行区；禁止任何默认 A 区回退。</summary>
    private static PalletRoute RequireRecoveryArea(BarcodeLabel flow)
    {
        if (flow.Route is not (PalletRoute.Upper or PalletRoute.Lower))
        {
            throw new DomainRuleException(
                "RecoveryAreaMissing",
                $"纸箱「{flow.Id}」缺少有效的分流执行区，无法核对机械手通道与放料目标。请先完成 S2 分流并核对设备台账后再恢复。");
        }
        return flow.Route.Value;
    }

    /// <summary>
    /// 复核一条已提交但未下发的放料任务，其原托盘周期与箱位是否仍然有效。
    /// 返回非 null 表示失效原因。坐标复算由续派共用的派发前校验负责，此处不重复比对。
    /// </summary>
    private async ValueTask<string?> RecheckPlaceTargetAsync(
        PlaceTask placeTask,
        BarcodeLabel flow,
        PalletRoute area,
        CancellationToken cancellationToken)
    {
        var station = await productionRepository
            .FindPalletStationAsync(placeTask.PalletStationId, cancellationToken).ConfigureAwait(false);
        if (station is null)
        {
            return $"原放料工位「{placeTask.PalletStationId}」已不存在。";
        }
        // 坐标复算不在此处进行：续派信号随后进入与正常路径共用的派发前校验，
        // 那里会用当前标定重算并比对。在恢复入口重复比对只会在标定数据与
        // 任务创建时刻不一致时产生误判。
        var position = EligibleNextPosition(area, flow, station, placeTask.PalletCycleId);
        if (position is null || position.PlacementId != placeTask.PlacementId ||
            position.GlobalSequence != placeTask.GlobalSequence)
        {
            return $"原放料工位「{placeTask.PalletStationId}」或箱位 {placeTask.GlobalSequence} 已失效（可能已换托或容量变化）。";
        }
        return null;
    }

    /// <summary>
    /// 终止可证明尚未下发的放料任务，并把标签退回持箱阶段后同区重新规划。
    /// 不终止旧任务会让恢复流程反复复用失效目标；已派发或结果未知的任务绝不进入本路径。
    /// </summary>
    private async ValueTask<CommandExecutionResult> AbandonInvalidPlaceTaskAsync(
        PlaceTask placeTask,
        BarcodeLabel flow,
        PalletRoute area,
        PickTask? pickTask,
        string reason,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        // 未下发证据：派发记录只允许「已终结且明确未派发」的旧记录；否则必须保持人工对账。
        if (await inspectionRepository.HasPlaceDispatchAsync(placeTask.Id, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainRuleException(
                "PlaceTaskNeedsReconciliation",
                $"纸箱「{flow.Id}」的放料任务已有派发记录，请先核对机械手受理及放料结果，禁止直接重发。");
        }
        var now = UtcNow();
        var expectedTaskVersion = placeTask.Version;
        var expectedFlowVersion = flow.Version;
        placeTask.MarkAbandonedBeforeDispatch($"原放料目标已失效，任务终止并同区重新规划：{reason}", now);
        if (flow.LineStage == LinePassStage.Placing)
        {
            flow.ConfirmStillHeld(now);
        }
        await inspectionRepository.TryCommitPlaceTaskAbandonmentAsync(
            placeTask, expectedTaskVersion, flow, expectedFlowVersion, NextCursor(), cancellationToken)
            .ConfigureAwait(false);

        // 先落一条可追溯事实，再走统一重规划，避免失效旧任务被再次命中。
        await inspectionRepository.TryCommitRoutingCompletionAsync(
            null, null,
            new InspectionEvent(Guid.NewGuid(), InspectionEventKinds.PickStationReallocated, 0, flow.Id,
                "PickStationReallocated",
                $"纸箱「{flow.Id}」原放料任务「{placeTask.Id}」的目标已失效，已终止该任务并同区重新规划。原因：{reason}",
                UtcNow()),
            NextCursor(), cancellationToken).ConfigureAwait(false);

        return await ReplanPlaceTaskAsync(flow, area, command, cancellationToken, pickTask).ConfigureAwait(false);
    }

    /// <summary>与自动续派路径共用的箱位可用性判定。</summary>
    private static PalletPositionSnapshot? EligibleNextPosition(
        PalletRoute area,
        BarcodeLabel flow,
        PalletStation? station,
        Guid? palletCycleId)
    {
        var routeDomain = area == PalletRoute.Upper ? PalletRouteDomain.Upper : PalletRouteDomain.Lower;
        if (station is null || palletCycleId is null || station.CurrentCycle is not { } cycle ||
            cycle.Id != palletCycleId || station.State != PalletStationState.Active ||
            station.Configuration.RouteDomain != routeDomain || !station.Configuration.IsEnabled ||
            !station.IsPalletPresent ||
            !string.Equals(cycle.Material.Code, flow.FinishedMaterialCode, StringComparison.OrdinalIgnoreCase) ||
            !station.AcceptsMaterial(cycle.Material.Code) || cycle.Recipe.ContentHash != flow.Recipe?.ContentHash ||
            cycle.TotalPlacedCount >= cycle.Recipe.TotalBoxes)
        {
            return null;
        }
        return cycle.Recipe.Positions.OrderBy(item => item.GlobalSequence)
            .FirstOrDefault(candidate => cycle.Placements.All(placement => placement.GlobalSequence != candidate.GlobalSequence));
    }

    /// <summary>
    /// 重规划并在同一物理执行域创建放料任务。
    /// 放料一律先经抓取位通道准入，与正常路径共用同一套握手规则；
    /// 已派发结果未知的放料任务必须先对账，禁止直接重发命令 15。
    /// </summary>
    private async ValueTask<CommandExecutionResult> ReplanPlaceTaskAsync(
        BarcodeLabel flow,
        PalletRoute area,
        ProductionCommand command,
        CancellationToken cancellationToken,
        PickTask? pickTask = null)
    {
        var resolvedArea = RequireRecoveryArea(flow);
        if (resolvedArea != area)
        {
            throw new DomainRuleException(
                "RecoveryAreaMismatch",
                $"纸箱「{flow.Id}」的分流执行区为 {flow.Route}，与恢复案例的执行区 {area} 不一致，已停止恢复放料。请核对现场分流结果。");
        }

        var existingPlaceTasks = await inspectionRepository
            .ReadPlaceTasksByBarcodeAsync(flow.Id, cancellationToken).ConfigureAwait(false);
        var areaPlaceTasks = existingPlaceTasks
            .Where(task => task.Area == resolvedArea)
            .OrderByDescending(task => task.CreatedAt)
            .ToArray();
        var unproven = areaPlaceTasks.FirstOrDefault(task =>
            task.Status is RobotTaskStatus.Executing or RobotTaskStatus.Unknown);
        if (unproven is not null)
        {
            throw new DomainRuleException(
                "PlaceTaskNeedsReconciliation",
                $"纸箱「{flow.Id}」的放料任务已派发但结果未知，请先按放料任务核对现场托盘、箱位与机械手状态，禁止直接重发。");
        }
        if (areaPlaceTasks.Any(task => task.Status == RobotTaskStatus.Done))
        {
            throw new DomainRuleException(
                "PlaceTaskAlreadyDone",
                $"纸箱「{flow.Id}」的放料任务已完成，无需重新放料。请核对现场后按已完成处理。");
        }
        var resumable = areaPlaceTasks.FirstOrDefault(task => task.Status == RobotTaskStatus.Submitted);
        if (resumable is not null)
        {
            // 已提交但尚未证明下发成功：绝不新建第二条放料任务。但在复用前必须复核
            // 原托盘周期与箱位是否仍然有效——原托盘可能已被更换或箱位已被占用，
            // 盲目复用会把纸箱按已失效的目标发出去。坐标偏移由续派共用的派发前校验拦截。
            var invalid = await RecheckPlaceTargetAsync(
                resumable, flow, resolvedArea, cancellationToken).ConfigureAwait(false);
            if (invalid is not null)
            {
                return await AbandonInvalidPlaceTaskAsync(
                    resumable, flow, resolvedArea, pickTask, invalid, command, cancellationToken).ConfigureAwait(false);
            }
            if (flow.LineStage == LinePassStage.HeldByRobot)
            {
                var expectedHeldVersion = flow.Version;
                flow.BeginPlacing(UtcNow(), resumable.PalletStationId, resumable.PalletCycleId);
                await inspectionRepository.UpdateBarcodeLabelSimpleAsync(
                    flow, expectedHeldVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
            }
            return await DispatchPickChannelAdmissionAsync(
                flow, resolvedArea, resumable, pickTask, command, cancellationToken).ConfigureAwait(false);
        }

        if (flow.LineStage != LinePassStage.HeldByRobot)
        {
            throw new DomainRuleException(
                "HeldByRobotRequired",
                $"纸箱「{flow.Id}」当前处于「{flow.LineStage}」阶段，放料只能在确认持箱后进行。请先核对已有放料任务的结果，再重规划持箱任务。");
        }
        // 通道准入必须能关联已完成的取料任务与抓取位到位周期，否则无法证明上一轮交互已结束。
        var provenPick = await RequireProvenPickTaskAsync(flow, resolvedArea, pickTask, cancellationToken).ConfigureAwait(false);

        var stations = await productionRepository.ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
        var inFlight = await inspectionRepository.ReadInFlightBarcodeLabelsAsync(cancellationToken).ConfigureAwait(false);
        var station = _stationAllocator.SelectTarget(resolvedArea, flow, stations, inFlight, target =>
            PalletStationIndexMap.TryGetIndex(target.Id, out var index) && index == target.Configuration.PlcIndex &&
            (forkliftSafety?.CanRobotEnterStation(target.Id) ?? true))
            ?? throw new DomainRuleException(
                "PlaceTargetUnavailable",
                $"纸箱「{flow.Id}」在本区没有同成品可用工位，请处理离线或满垛工位后重新核对。");
        var opening = station.State == PalletStationState.Empty;
        var stationVersion = station.StateVersion;
        if (opening)
        {
            var now = UtcNow();
            var palletSnapshot = await PalletBindingHelper.ResolveOptionalActivePalletSnapshotAsync(
                palletRepository, station.Configuration.PalletId, cancellationToken).ConfigureAwait(false);
            station.StartCycle(
                Guid.NewGuid(),
                flow.Recipe!,
                new PalletCycleMaterial(null, flow.FinishedMaterialCode!, flow.FinishedMaterialName),
                command.ActorUserId,
                now,
                stationVersion,
                null,
                now.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                palletSnapshot);
        }
        var cycle = station.CurrentCycle!;
        var position = cycle.Recipe.Positions.OrderBy(item => item.GlobalSequence)
            .FirstOrDefault(candidate => cycle.Placements.All(placement => placement.GlobalSequence != candidate.GlobalSequence))
            ?? throw new DomainRuleException(
                "PlaceTargetUnavailable",
                $"工位「{station.Id}」没有可用箱位。请核对托盘容量后重新对账。");
        var calibration = calibrations is null ? null : await calibrations.GetByStationAsync(station.Id, cancellationToken).ConfigureAwait(false);
        if (calibration is null)
        {
            // 恢复路径同样禁止零原点回退：未标定工位不得下发任何坐标。
            throw new DomainRuleException(
                "StationCalibrationMissing",
                $"恢复放料目标工位「{station.Id}」缺少托盘原点标定，已停止恢复派发。请先在标定管理中完成该工位标定。");
        }
        var box = BoxDimensions.TryCreate(provenPick.BoxLengthMm, provenPick.BoxWidthMm, provenPick.BoxHeightMm) ?? flow.BoxDimensions;
        if (box is null)
        {
            throw new DomainRuleException(
                "BoxDimensionRequired",
                $"恢复放料纸箱「{flow.Id}」缺少完整有效箱规，无法计算目标位下探高度，已停止恢复派发。请核对包装规格与 BOM 箱规。");
        }
        var coordinates = (runtimeOptions?.Value.WorkAreaFor(resolvedArea) ?? new PalletizerWorkAreaOptions())
            .CalculatePlacement(resolvedArea, calibration.Origin, position, box.HeightMm, flow.Id, station.Id);
        var suctionCups = provenPick.SuctionCups > 0
            ? provenPick.SuctionCups
            : throw new DomainRuleException(
                "SuctionCupsUnknown",
                $"纸箱「{flow.Id}」缺少有效的吸盘记录，已停止派发。请核对实际持箱状态。");
        var placeTask = PlaceTask.Create(
            Guid.NewGuid(),
            flow.Id,
            resolvedArea,
            resolvedArea == PalletRoute.Upper ? "Robot1" : "Robot2",
            station.Id,
            station.Configuration.RouteDomain,
            position,
            coordinates.PrePlaceCoord,
            coordinates.TargetCoord,
            suctionCups,
            UtcNow(),
            station.Id,
            cycle.Recipe.LayerCount,
            cycle.Recipe.TotalBoxes,
            cycle.Id);
        var heldVersion = flow.Version;
        flow.BeginPlacing(UtcNow(), station.Id, cycle.Id);
        var placeTaskSeq = await inspectionRepository.TryCommitPlaceTaskAsync(
            placeTask, flow, heldVersion, NextCursor(), cancellationToken,
            opening ? new PalletCycleStart(station, stationVersion, NextCursor()) : null).ConfigureAwait(false);
        if (placeTaskSeq == 0)
        {
            throw new DomainRuleException("PlaceTargetUnavailable", "放料任务状态已变化，请重新核对恢复案例。");
        }
        if (opening)
        {
            matrix?.EnqueueStation(station);
        }
        return await DispatchPickChannelAdmissionAsync(
            flow, resolvedArea, placeTask, provenPick, command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 恢复放料必须能关联已完成的取料任务与有效的抓取位到位周期；
    /// 只有这样才能核对输送线回写、机械手请求撤销与回复低电平。
    /// </summary>
    private async ValueTask<PickTask> RequireProvenPickTaskAsync(
        BarcodeLabel flow,
        PalletRoute area,
        PickTask? pickTask,
        CancellationToken cancellationToken)
    {
        pickTask ??= (await inspectionRepository.ReadPickTasksByBarcodeAsync(flow.Id, cancellationToken).ConfigureAwait(false))
            .Where(task => task.Area == area && task.Status == RobotTaskStatus.Done)
            .OrderByDescending(task => task.CreatedAt)
            .FirstOrDefault();
        if (pickTask is null || pickTask.Status != RobotTaskStatus.Done)
        {
            throw new DomainRuleException(
                "PickTaskNotProven",
                $"纸箱「{flow.Id}」缺少已完成的取料任务，无法证明本箱已由机械手取得，已停止恢复放料。请先核对取料完成证据。");
        }
        if (pickTask.Area != area)
        {
            throw new DomainRuleException(
                "RecoveryAreaMismatch",
                $"纸箱「{flow.Id}」的取料任务属于 {pickTask.Area} 区，与恢复案例的执行区 {area} 不一致，已停止恢复放料。");
        }
        if (string.IsNullOrWhiteSpace(pickTask.ArrivalStationPoint) || pickTask.ArrivalCycleId is null)
        {
            throw new DomainRuleException(
                "PickArrivalCycleMissing",
                $"纸箱「{flow.Id}」的取料任务缺少抓取位到位周期关联，无法核对输送线回写与机械手通道复位，已停止恢复放料。请核对取料握手记录后重新恢复。");
        }
        return pickTask;
    }

    /// <summary>
    /// 下发恢复放料通道准入：设备侧按正常路径同一套规则补写/核对输送线回写、
    /// 撤销本区机械手请求并确认回复低电平；成功后由编排续派标准放料任务。
    /// 禁止在恢复路径直接构造命令 15。
    /// </summary>
    private async ValueTask<CommandExecutionResult> DispatchPickChannelAdmissionAsync(
        BarcodeLabel flow,
        PalletRoute area,
        PlaceTask placeTask,
        PickTask? pickTask,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var provenPick = await RequireProvenPickTaskAsync(flow, area, pickTask, cancellationToken).ConfigureAwait(false);
        var cycle = await inspectionRepository
            .FindArrivalCycleAsync(provenPick.ArrivalStationPoint!, provenPick.ArrivalCycleId!.Value, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new DomainRuleException(
                "PickArrivalCycleMissing",
                $"纸箱「{flow.Id}」的抓取位到位周期已不可读，无法核对输送线回写与机械手通道复位，已停止恢复放料。请核对取料握手记录后重新恢复。");
        if (await inspectionRepository.HasPlaceDispatchAsync(placeTask.Id, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainRuleException(
                "PlaceTaskAlreadyDispatched",
                $"纸箱「{flow.Id}」已有放料派发记录，请先核对机械手受理及放料结果，禁止重复派发。");
        }
        // 当前工位上尚未结案的到位周期：用于设备侧核对「当前高电平请求」是否属于原纸箱。
        var openCycle = await inspectionRepository
            .FindOpenArrivalCycleAsync(provenPick.ArrivalStationPoint!, cancellationToken)
            .ConfigureAwait(false);
        var options = runtimeOptions?.Value ?? new InspectionRuntimeOptions();
        var payload = JsonSerializer.Serialize(new
        {
            barcode = flow.Id,
            area = area.ToString(),
            cycleId = cycle.CycleId,
            cycleStatus = cycle.Status.ToString(),
            stationPoint = cycle.StationPoint,
            taskId = provenPick.Id,
            pickTaskId = provenPick.Id,
            placeTaskId = placeTask.Id,
            // 恢复续派身份：设备侧完成后由编排以该身份生成续派信号，
            // 避免命中历史正常续派的幂等记录导致机械手一直持箱。
            recoveryCommandId = command.Id,
            currentOpenCycleId = openCycle?.CycleId,
            currentOpenBarcode = openCycle?.Barcode,
            currentOpenCycleStatus = openCycle?.Status.ToString(),
            writebackPending = cycle.Status is not
                (ArrivalCycleStatus.PickDone or ArrivalCycleStatus.PickChannelReleased or ArrivalCycleStatus.Closed),
        }, JsonOptions);
        var plan = new ProductionSideEffectPlan(
            new ProductionIntent(Guid.NewGuid(), command.Id, "Conveyor.PickChannelAdmission", payload, UtcNow()),
            new DeviceSideEffectIntent(
                Guid.NewGuid(),
                command.Id,
                options.ConveyorDeviceId,
                "Conveyor.V1:Operation.PickChannelAdmission",
                payload,
                $"recovery-admission:{command.Id:N}",
                UtcNow()));
        return CommandExecutionResult.RequiresDispatch(plan);
    }

    private RuntimeEventCursor NextCursor()
    {
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        return new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
    }

    private DateTimeOffset UtcNow() => timeProvider.GetUtcNow();
}
