using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Inspection;

/// <summary>
/// 码垛机械手（PalletizerRobot.V1）双区（A/B区）任务握手与 Echo 镜像回读防呆校验工作者。
/// 监听 PLC ReplyRequest、TaskStatus 及 ErrorCode，执行 19 项镜像参数比对与状态机推进，并在单次动作完成后复位 Request 信号。
/// </summary>
public sealed class PalletizerOrchestrationWorker(
    IServiceProvider provider,
    IProductionCoordinator coordinator,
    IOptions<InspectionRuntimeOptions> options,
    ILogger<PalletizerOrchestrationWorker> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly DeviceIoOptions FreshReadOptions = new() { ReadMode = ReadMode.RequireFresh };

    public IDeviceIo? DeviceIo => provider.GetService<IDeviceIo>();
    public IInspectionRepository? InspectionRepository => provider.GetService<IInspectionRepository>();
    public IAlarmStore? AlarmStore => provider.GetService<IAlarmStore>();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.OrchestrationEnabled || DeviceIo is not { } deviceIo)
        {
            return;
        }

        var robot1Id = new DeviceId(!string.IsNullOrWhiteSpace(options.Value.RobotDeviceId) ? options.Value.RobotDeviceId : options.Value.PlcDeviceId);
        var robot2Id = new DeviceId(!string.IsNullOrWhiteSpace(options.Value.Robot2DeviceId) ? options.Value.Robot2DeviceId : robot1Id.Value);

        if (robot1Id == robot2Id)
        {
            await ObserveCombinedAsync(deviceIo, robot1Id, stoppingToken).ConfigureAwait(false);
        }
        else
        {
            var taskA = ObserveAreaAAsync(deviceIo, robot1Id, stoppingToken);
            var taskB = ObserveAreaBAsync(deviceIo, robot2Id, stoppingToken);
            await Task.WhenAll(taskA, taskB).ConfigureAwait(false);
        }
    }

    private async Task ObserveCombinedAsync(IDeviceIo deviceIo, DeviceId plc, CancellationToken stoppingToken)
    {
        var keys = new[]
        {
            PalletizerRobotProfile.TaskA.ReplyRequest.Key,
            PalletizerRobotProfile.TaskA.TaskStatus.Key,
            PalletizerRobotProfile.TaskA.ErrorCode.Key,
            PalletizerRobotProfile.TaskB.ReplyRequest.Key,
            PalletizerRobotProfile.TaskB.TaskStatus.Key,
            PalletizerRobotProfile.TaskB.ErrorCode.Key,
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await foreach (var change in deviceIo.ObserveAsync(plc, keys, stoppingToken).ConfigureAwait(false))
                {
                    switch (change.Point.Key)
                    {
                        case "Task.A.ReplyRequest" when IsTrue(change.Value):
                            await HandleReplyRequestAsync(deviceIo, plc, "Upper", "Robot1", stoppingToken).ConfigureAwait(false);
                            break;
                        case "Task.B.ReplyRequest" when IsTrue(change.Value):
                            await HandleReplyRequestAsync(deviceIo, plc, "Lower", "Robot2", stoppingToken).ConfigureAwait(false);
                            break;
                        case "Task.A.TaskStatus" when ToInt(change.Value) is { } status and > 0:
                            await HandleTaskStatusAsync(deviceIo, plc, "Upper", "Robot1", status, stoppingToken).ConfigureAwait(false);
                            break;
                        case "Task.B.TaskStatus" when ToInt(change.Value) is { } statusB and > 0:
                            await HandleTaskStatusAsync(deviceIo, plc, "Lower", "Robot2", statusB, stoppingToken).ConfigureAwait(false);
                            break;
                        case "Task.A.ErrorCode" when ToInt(change.Value) is { } errA and > 0:
                            await HandleErrorCodeAlertAsync("Robot1", errA, stoppingToken).ConfigureAwait(false);
                            break;
                        case "Task.B.ErrorCode" when ToInt(change.Value) is { } errB and > 0:
                            await HandleErrorCodeAlertAsync("Robot2", errB, stoppingToken).ConfigureAwait(false);
                            break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                RuntimeLog.PalletizerObserveError(logger, ex);
                await Task.Delay(3000, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task ObserveAreaAAsync(IDeviceIo deviceIo, DeviceId robot1, CancellationToken stoppingToken)
    {
        var keys = new[]
        {
            PalletizerRobotProfile.TaskA.ReplyRequest.Key,
            PalletizerRobotProfile.TaskA.TaskStatus.Key,
            PalletizerRobotProfile.TaskA.ErrorCode.Key,
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await foreach (var change in deviceIo.ObserveAsync(robot1, keys, stoppingToken).ConfigureAwait(false))
                {
                    switch (change.Point.Key)
                    {
                        case "Task.A.ReplyRequest" when IsTrue(change.Value):
                            await HandleReplyRequestAsync(deviceIo, robot1, "Upper", "Robot1", stoppingToken).ConfigureAwait(false);
                            break;
                        case "Task.A.TaskStatus" when ToInt(change.Value) is { } status and > 0:
                            await HandleTaskStatusAsync(deviceIo, robot1, "Upper", "Robot1", status, stoppingToken).ConfigureAwait(false);
                            break;
                        case "Task.A.ErrorCode" when ToInt(change.Value) is { } errA and > 0:
                            await HandleErrorCodeAlertAsync("Robot1", errA, stoppingToken).ConfigureAwait(false);
                            break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                RuntimeLog.PalletizerObserveError(logger, ex);
                await Task.Delay(3000, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task ObserveAreaBAsync(IDeviceIo deviceIo, DeviceId robot2, CancellationToken stoppingToken)
    {
        var keys = new[]
        {
            PalletizerRobotProfile.TaskB.ReplyRequest.Key,
            PalletizerRobotProfile.TaskB.TaskStatus.Key,
            PalletizerRobotProfile.TaskB.ErrorCode.Key,
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await foreach (var change in deviceIo.ObserveAsync(robot2, keys, stoppingToken).ConfigureAwait(false))
                {
                    switch (change.Point.Key)
                    {
                        case "Task.B.ReplyRequest" when IsTrue(change.Value):
                            await HandleReplyRequestAsync(deviceIo, robot2, "Lower", "Robot2", stoppingToken).ConfigureAwait(false);
                            break;
                        case "Task.B.TaskStatus" when ToInt(change.Value) is { } statusB and > 0:
                            await HandleTaskStatusAsync(deviceIo, robot2, "Lower", "Robot2", statusB, stoppingToken).ConfigureAwait(false);
                            break;
                        case "Task.B.ErrorCode" when ToInt(change.Value) is { } errB and > 0:
                            await HandleErrorCodeAlertAsync("Robot2", errB, stoppingToken).ConfigureAwait(false);
                            break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                RuntimeLog.PalletizerObserveError(logger, ex);
                await Task.Delay(3000, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 处理 PLC ReplyRequest 置位事件：
    /// 1. 检查 ReplyCommandId 是否为 25（错误拒绝）；
    /// 2. 检查 ErrorCode 是否非零；
    /// 3. 读取 PLC 19 项镜像参数并与下发参数严格比对；
    /// 4. 匹配通过则推进任务至 Executing，不匹配或拒绝则报警并阻断。
    /// </summary>
    public async ValueTask HandleReplyRequestAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        string area,
        string robotId,
        CancellationToken cancellationToken)
    {
        var isAreaA = string.Equals(area, "Upper", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(area, "A", StringComparison.OrdinalIgnoreCase);

        // 1. 读取回复命令号与错误代码
        var repCmdPoint = isAreaA ? PalletizerRobotProfile.TaskA.ReplyCommandId : PalletizerRobotProfile.TaskB.ReplyCommandId;
        var errCodePoint = isAreaA ? PalletizerRobotProfile.TaskA.ErrorCode : PalletizerRobotProfile.TaskB.ErrorCode;

        var repCmdVal = await deviceIo.ReadAsync(plc, repCmdPoint, FreshReadOptions, cancellationToken).ConfigureAwait(false);
        var errCodeVal = await deviceIo.ReadAsync(plc, errCodePoint, FreshReadOptions, cancellationToken).ConfigureAwait(false);

        var repCmd = repCmdVal.Value;
        var errCode = errCodeVal.Value;

        var repo = InspectionRepository;
        var pickTask = repo != null ? await repo.FindActivePickTaskForRobotAsync(robotId, cancellationToken).ConfigureAwait(false) : null;
        var placeTask = repo != null ? await repo.FindActivePlaceTaskForRobotAsync(robotId, cancellationToken).ConfigureAwait(false) : null;

        // 2. 指令错误拒绝 (ReplyCommandId == 25) 或 底层报错
        if (repCmd == 25 || errCode != 0)
        {
            var codeName = PalletizerErrorCodes.GetCodeName(errCode);
            var desc = PalletizerErrorCodes.GetDescription(errCode);
            RuntimeLog.PalletizerTaskRejected(logger, robotId, desc, errCode, repCmd);

            await RaiseAlarmAsync(robotId, codeName, $"PLC rejected task for {robotId}: {desc} (code {errCode})", cancellationToken).ConfigureAwait(false);
            await ResetRequestSignalAsync(deviceIo, plc, isAreaA, cancellationToken).ConfigureAwait(false);

            if (pickTask != null && pickTask.Status == RobotTaskStatus.Submitted)
            {
                await SubmitSignalAsync(new InspectionSignalIntent(
                    InspectionSignalKinds.PickDone,
                    pickTask.TaskSeq > 0 ? pickTask.TaskSeq : pickTask.PickReqSeq,
                    Decision: "Fail",
                    Area: area), pickTask?.Id, cancellationToken).ConfigureAwait(false);
            }
            else if (placeTask != null && placeTask.Status == RobotTaskStatus.Submitted)
            {
                await SubmitSignalAsync(new InspectionSignalIntent(
                    InspectionSignalKinds.PlaceDone,
                    placeTask.TaskSeq > 0 ? placeTask.TaskSeq : 1,
                    Decision: "Fail",
                    Area: area), placeTask?.Id, cancellationToken).ConfigureAwait(false);
            }
            return;
        }

        // 3. 读取 19 项镜像参数
        var echoed = await ReadEchoParametersAsync(deviceIo, plc, isAreaA, repCmd, cancellationToken).ConfigureAwait(false);

        // 4. 获取本地发送参数
        EchoParameters? sent = null;
        if (pickTask != null && pickTask.Status == RobotTaskStatus.Submitted)
        {
            sent = new EchoParameters(
                5,
                pickTask.Barcode,
                string.Empty,
                pickTask.PickCoordX,
                pickTask.PickCoordY,
                pickTask.PickCoordZ,
                pickTask.PickCoordR,
                0m, 0m, 0m, 0m,
                0m, 0m, 0m, 0m,
                0, 0, 0, 0,
                pickTask.SuctionCups);
        }
        else if (placeTask != null && placeTask.Status == RobotTaskStatus.Submitted)
        {
            sent = new EchoParameters(
                15,
                placeTask.Barcode,
                placeTask.PalletCode ?? placeTask.PalletStationId,
                0m, 0m, 0m, 0m,
                placeTask.PrePlaceCoordX,
                placeTask.PrePlaceCoordY,
                placeTask.PrePlaceCoordZ,
                placeTask.PrePlaceCoordR,
                placeTask.TargetCoordX,
                placeTask.TargetCoordY,
                placeTask.TargetCoordZ,
                placeTask.TargetCoordR,
                placeTask.TargetLayer,
                placeTask.TargetBox,
                placeTask.TotalLayers,
                placeTask.TotalBoxes,
                placeTask.SuctionCups);
        }

        if (sent is null)
        {
            RuntimeLog.PalletizerNoActiveTask(logger, robotId);
            return;
        }

        // 5. 执行 19 项镜像参数比对
        var verifyResult = PalletizerTaskEchoVerifier.Verify(sent, echoed);
        if (!verifyResult.IsSuccess)
        {
            RuntimeLog.PalletizerEchoMismatch(logger, robotId, verifyResult.ErrorReason ?? string.Empty);
            await RaiseAlarmAsync(robotId, "ECHO_MISMATCH", $"Echo mismatch for {robotId}: {verifyResult.ErrorReason}", cancellationToken).ConfigureAwait(false);
            await ResetRequestSignalAsync(deviceIo, plc, isAreaA, cancellationToken).ConfigureAwait(false);

            if (sent.CommandId == 5 && pickTask != null)
            {
                await SubmitSignalAsync(new InspectionSignalIntent(
                    InspectionSignalKinds.PickDone,
                    pickTask.TaskSeq > 0 ? pickTask.TaskSeq : pickTask.PickReqSeq,
                    Decision: "Fail",
                    Area: area), pickTask?.Id, cancellationToken).ConfigureAwait(false);
            }
            else if (sent.CommandId == 15 && placeTask != null)
            {
                await SubmitSignalAsync(new InspectionSignalIntent(
                    InspectionSignalKinds.PlaceDone,
                    placeTask.TaskSeq > 0 ? placeTask.TaskSeq : 1,
                    Decision: "Fail",
                    Area: area), placeTask?.Id, cancellationToken).ConfigureAwait(false);
            }
            return;
        }

        // 6. 比对通过，推进本地任务状态至 Executing
        RuntimeLog.PalletizerEchoPassed(logger, robotId);
        if (sent.CommandId == 5 && pickTask != null)
        {
            await SubmitSignalAsync(new InspectionSignalIntent(
                InspectionSignalKinds.PickAccepted,
                pickTask.TaskSeq > 0 ? pickTask.TaskSeq : pickTask.PickReqSeq,
                Area: area), pickTask?.Id, cancellationToken).ConfigureAwait(false);
        }
        else if (sent.CommandId == 15 && placeTask != null)
        {
            await SubmitSignalAsync(new InspectionSignalIntent(
                InspectionSignalKinds.PlaceAccepted,
                placeTask.TaskSeq > 0 ? placeTask.TaskSeq : 1,
                Area: area), placeTask?.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 处理 PLC TaskStatus 状态变更事件：
    /// 10: 取料完成 -> 提交 PickDone (Ok)，复位 Request；
    /// 20: 放料完成 -> 提交 PlaceDone (Ok)，复位 Request；
    /// 30: 取料失败 -> 映射错误码，提交 PickDone (Fail)，复位 Request。
    /// </summary>
    public async ValueTask HandleTaskStatusAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        string area,
        string robotId,
        int taskStatus,
        CancellationToken cancellationToken)
    {
        var isAreaA = string.Equals(area, "Upper", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(area, "A", StringComparison.OrdinalIgnoreCase);

        var repo = InspectionRepository;
        var pickTask = repo != null ? await repo.FindActivePickTaskForRobotAsync(robotId, cancellationToken).ConfigureAwait(false) : null;
        var placeTask = repo != null ? await repo.FindActivePlaceTaskForRobotAsync(robotId, cancellationToken).ConfigureAwait(false) : null;

        switch (taskStatus)
        {
            case 10: // 取料完成
                RuntimeLog.PalletizerTaskStatusDone(logger, 10, "PickDone", robotId);
                await SubmitSignalAsync(new InspectionSignalIntent(
                    InspectionSignalKinds.PickDone,
                    pickTask?.TaskSeq > 0 ? pickTask.TaskSeq : (pickTask?.PickReqSeq ?? 1),
                    Decision: "Ok",
                    Area: area), pickTask?.Id, cancellationToken).ConfigureAwait(false);
                await ResetRequestSignalAsync(deviceIo, plc, isAreaA, cancellationToken).ConfigureAwait(false);
                break;

            case 20: // 放料完成
                RuntimeLog.PalletizerTaskStatusDone(logger, 20, "PlaceDone", robotId);
                await SubmitSignalAsync(new InspectionSignalIntent(
                    InspectionSignalKinds.PlaceDone,
                    placeTask?.TaskSeq > 0 ? placeTask.TaskSeq : 1,
                    Decision: "Ok",
                    Area: area), placeTask?.Id, cancellationToken).ConfigureAwait(false);
                await ResetRequestSignalAsync(deviceIo, plc, isAreaA, cancellationToken).ConfigureAwait(false);
                break;

            case 30: // 取料失败
                var errCodePoint = isAreaA ? PalletizerRobotProfile.TaskA.ErrorCode : PalletizerRobotProfile.TaskB.ErrorCode;
                var errCodeVal = await deviceIo.ReadAsync(plc, errCodePoint, FreshReadOptions, cancellationToken).ConfigureAwait(false);
                var errDesc = PalletizerErrorCodes.GetDescription(errCodeVal.Value);

                RuntimeLog.PalletizerTaskStatusFailed(logger, robotId, errDesc);
                await SubmitSignalAsync(new InspectionSignalIntent(
                    InspectionSignalKinds.PickDone,
                    pickTask?.TaskSeq > 0 ? pickTask.TaskSeq : (pickTask?.PickReqSeq ?? 1),
                    Decision: "Fail",
                    Area: area), pickTask?.Id, cancellationToken).ConfigureAwait(false);
                await ResetRequestSignalAsync(deviceIo, plc, isAreaA, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// 复位 PC 发送命令请求信号 (Request = false)，完成握手闭环。
    /// </summary>
    public async ValueTask ResetRequestSignalAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        bool isAreaA,
        CancellationToken cancellationToken)
    {
        var reqPoint = isAreaA ? PalletizerRobotProfile.TaskA.Request : PalletizerRobotProfile.TaskB.Request;
        await deviceIo.WriteAsync(plc, reqPoint, false, new DeviceIoContext(CommandId: Guid.NewGuid()), cancellationToken).ConfigureAwait(false);
        RuntimeLog.PalletizerRequestReset(logger, isAreaA ? "Zone A" : "Zone B");
    }

    private async ValueTask HandleErrorCodeAlertAsync(string robotId, int errCode, CancellationToken cancellationToken)
    {
        var codeName = PalletizerErrorCodes.GetCodeName(errCode);
        var desc = PalletizerErrorCodes.GetDescription(errCode);
        RuntimeLog.PalletizerAlert(logger, robotId, desc, errCode);
        await RaiseAlarmAsync(robotId, codeName, $"PLC fault on {robotId}: {desc} ({codeName})", cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask RaiseAlarmAsync(string deviceId, string code, string message, CancellationToken cancellationToken)
    {
        if (AlarmStore is { } alarmStore)
        {
            var alarm = new AlarmRecord(
                Guid.NewGuid().ToString("N"),
                code,
                "Critical",
                message,
                deviceId,
                DateTimeOffset.UtcNow,
                null, null, null, null,
                AlarmStates.Active,
                1);
            await alarmStore.RaiseAsync(alarm, new RuntimeEventCursor("palletizer-alarms", 0, 0), cancellationToken).ConfigureAwait(false);
        }
    }

    private async ValueTask<CommandReceipt> SubmitSignalAsync(
        InspectionSignalIntent intent,
        Guid? taskId,
        CancellationToken cancellationToken)
    {
        intent = intent with { RobotTaskId = taskId ?? Guid.Empty };
        var submission = new CommandSubmission(
            InspectionSignalIdentity.CommandId("system:palletizer", intent),
            CommandTypes.InspectionProcessSignal,
            null,
            $"Palletizer robot signal {intent.Kind} seq {intent.Seq}",
            DateTimeOffset.UtcNow,
            JsonSerializer.Serialize(intent, JsonOptions),
            "system:palletizer",
            Guid.NewGuid().ToString("N"));
        return await coordinator.SubmitAsync(submission, cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask<EchoParameters> ReadEchoParametersAsync(
        IDeviceIo deviceIo,
        DeviceId plc,
        bool isAreaA,
        int commandId,
        CancellationToken cancellationToken)
    {
        if (isAreaA)
        {
            var pickX = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoPickCoordX, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var pickY = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoPickCoordY, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var pickZ = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoPickCoordZ, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var pickR = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoPickCoordR, FreshReadOptions, cancellationToken).ConfigureAwait(false);

            var prePlaceX = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoPrePlaceCoordX, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var prePlaceY = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoPrePlaceCoordY, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var prePlaceZ = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoPrePlaceCoordZ, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var prePlaceR = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoPrePlaceCoordR, FreshReadOptions, cancellationToken).ConfigureAwait(false);

            var targetX = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoTargetCoordX, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var targetY = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoTargetCoordY, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var targetZ = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoTargetCoordZ, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var targetR = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoTargetCoordR, FreshReadOptions, cancellationToken).ConfigureAwait(false);

            var boxCode = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoBoxCode, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var palletCode = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoPalletCode, FreshReadOptions, cancellationToken).ConfigureAwait(false);

            var targetLayer = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoTargetLayer, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var targetBox = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoTargetBox, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var totalLayers = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoTotalLayers, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var totalBoxes = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoTotalBoxes, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var suctionCups = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskA.EchoSuctionCups, FreshReadOptions, cancellationToken).ConfigureAwait(false);

            return new EchoParameters(
                commandId,
                boxCode.Value ?? string.Empty,
                palletCode.Value,
                PalletizerTaskEchoVerifier.SafeToDecimal(pickX.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(pickY.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(pickZ.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(pickR.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(prePlaceX.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(prePlaceY.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(prePlaceZ.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(prePlaceR.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(targetX.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(targetY.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(targetZ.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(targetR.Value),
                targetLayer.Value, targetBox.Value, totalLayers.Value, totalBoxes.Value,
                suctionCups.Value);
        }
        else
        {
            var pickX = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoPickCoordX, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var pickY = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoPickCoordY, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var pickZ = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoPickCoordZ, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var pickR = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoPickCoordR, FreshReadOptions, cancellationToken).ConfigureAwait(false);

            var prePlaceX = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoPrePlaceCoordX, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var prePlaceY = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoPrePlaceCoordY, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var prePlaceZ = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoPrePlaceCoordZ, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var prePlaceR = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoPrePlaceCoordR, FreshReadOptions, cancellationToken).ConfigureAwait(false);

            var targetX = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoTargetCoordX, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var targetY = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoTargetCoordY, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var targetZ = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoTargetCoordZ, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var targetR = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoTargetCoordR, FreshReadOptions, cancellationToken).ConfigureAwait(false);

            var boxCode = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoBoxCode, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var palletCode = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoPalletCode, FreshReadOptions, cancellationToken).ConfigureAwait(false);

            var targetLayer = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoTargetLayer, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var targetBox = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoTargetBox, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var totalLayers = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoTotalLayers, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var totalBoxes = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoTotalBoxes, FreshReadOptions, cancellationToken).ConfigureAwait(false);
            var suctionCups = await deviceIo.ReadAsync(plc, PalletizerRobotProfile.TaskB.EchoSuctionCups, FreshReadOptions, cancellationToken).ConfigureAwait(false);

            return new EchoParameters(
                commandId,
                boxCode.Value ?? string.Empty,
                palletCode.Value,
                PalletizerTaskEchoVerifier.SafeToDecimal(pickX.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(pickY.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(pickZ.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(pickR.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(prePlaceX.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(prePlaceY.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(prePlaceZ.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(prePlaceR.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(targetX.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(targetY.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(targetZ.Value),
                PalletizerTaskEchoVerifier.SafeToDecimal(targetR.Value),
                targetLayer.Value, targetBox.Value, totalLayers.Value, totalBoxes.Value,
                suctionCups.Value);
        }
    }

    private static bool IsTrue(object? val) => val switch
    {
        bool b => b,
        int i => i != 0,
        short s => s != 0,
        _ => false,
    };

    private static int? ToInt(object? val) => val switch
    {
        int i => i,
        short s => s,
        long l => (int)l,
        _ => null,
    };
}
