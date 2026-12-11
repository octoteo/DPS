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
    IPalletRepository? palletRepository = null) : ISingleWriterCommandExecutor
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
                task.FailureDetail ?? "recovered: still at pick station", NextCursor(), cancellationToken).ConfigureAwait(false);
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

    /// <summary>重规划并在同一物理执行域创建放料任务。</summary>
    private async ValueTask<CommandExecutionResult> ReplanPlaceTaskAsync(
        BarcodeLabel flow,
        PalletRoute area,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (flow.LineStage != LinePassStage.HeldByRobot)
            throw new DomainRuleException("HeldByRobotRequired", "请先核对已有放料任务的结果，再重规划持箱任务。");
        var stations = await productionRepository.ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
        var inFlight = await inspectionRepository.ReadInFlightBarcodeLabelsAsync(cancellationToken).ConfigureAwait(false);
        var station = _stationAllocator.SelectTarget(area, flow, stations, inFlight, target =>
            PalletStationIndexMap.TryGetIndex(target.Id, out var index) && index == target.Configuration.PlcIndex &&
            (forkliftSafety?.CanRobotEnterStation(target.Id) ?? true))
            ?? throw new DomainRuleException("PlaceTargetUnavailable", "本区没有同成品可用工位，请处理离线或满垛工位后重新核对。");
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
            .First(candidate => cycle.Placements.All(placement => placement.GlobalSequence != candidate.GlobalSequence));
        var calibration = calibrations is null ? null : await calibrations.GetByStationAsync(station.Id, cancellationToken).ConfigureAwait(false);
        if (calibration is null)
        {
            // 恢复路径同样禁止零原点回退：未标定工位不得下发任何坐标。
            throw new DomainRuleException(
                "StationCalibrationMissing",
                $"恢复放料目标工位「{station.Id}」缺少托盘原点标定，已停止恢复派发。请先在标定管理中完成该工位标定。");
        }
        var box = flow.BoxDimensions;
        if (box is null)
        {
            throw new DomainRuleException(
                "BoxDimensionRequired",
                $"恢复放料纸箱「{flow.Id}」缺少完整有效箱规，无法计算目标位下探高度，已停止恢复派发。请核对包装规格与 BOM 箱规。");
        }
        var coordinates = PalletKinematics.CalculatePlacement(
            calibration.Origin, position, box.HeightMm, PalletKinematics.DefaultSafeDeltaZ);
        var placeTask = PlaceTask.Create(Guid.NewGuid(), flow.Id, area, area == PalletRoute.Upper ? "Robot1" : "Robot2",
            station.Id, station.Configuration.RouteDomain, position, coordinates.PrePlaceCoord, coordinates.TargetCoord,
            flow.DecideSuctionCups(), UtcNow(), station.Id, cycle.Recipe.LayerCount, cycle.Recipe.TotalBoxes,
            cycle.Id);
        var heldVersion = flow.Version;
        flow.BeginPlacing(UtcNow(), station.Id);
        var placeTaskSeq = await inspectionRepository.TryCommitPlaceTaskAsync(
            placeTask, flow, heldVersion, NextCursor(), cancellationToken,
            opening ? new PlaceTaskCycleStart(station, stationVersion, NextCursor()) : null).ConfigureAwait(false);
        if (placeTaskSeq == 0) throw new DomainRuleException("PlaceTargetUnavailable", "放料任务状态已变化，请重新核对恢复案例。");
        if (opening) matrix?.EnqueueStation(station);
        // 恢复放料必须复用标准放料载荷：缺坐标时设备处理器会补零并置请求位，
        // 机器人将按错误坐标下探，等同于把恢复变成新的故障。
        var payload = JsonSerializer.Serialize(new
        {
            taskId = placeTask.Id,
            taskSeq = placeTaskSeq,
            barcode = placeTask.Barcode,
            stationId = placeTask.PalletStationId,
            palletCode = placeTask.PalletCode ?? placeTask.PalletStationId,
            placementId = placeTask.PlacementId,
            route = placeTask.Area.ToString(),
            prePlaceCoordX = placeTask.PrePlaceCoordX,
            prePlaceCoordY = placeTask.PrePlaceCoordY,
            prePlaceCoordZ = placeTask.PrePlaceCoordZ,
            prePlaceCoordR = placeTask.PrePlaceCoordR,
            targetCoordX = placeTask.TargetCoordX,
            targetCoordY = placeTask.TargetCoordY,
            targetCoordZ = placeTask.TargetCoordZ,
            targetCoordR = placeTask.TargetCoordR,
            targetLayer = placeTask.TargetLayer,
            targetBox = placeTask.TargetBox,
            totalLayers = placeTask.TotalLayers,
            totalBoxes = placeTask.TotalBoxes,
            suctionCups = placeTask.SuctionCups,
        }, JsonOptions);
        var plan = new ProductionSideEffectPlan(
            new ProductionIntent(Guid.NewGuid(), command.Id, "Inspection.PlaceTaskWriteback", payload, UtcNow()),
            new DeviceSideEffectIntent(
                Guid.NewGuid(),
                command.Id,
                "PLC-01",
                "PalletizerRobot.V1:Operation.WritePlaceTask",
                payload,
                $"recovery:{command.Id:N}",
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
