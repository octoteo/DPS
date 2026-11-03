using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Runtime.Devices;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// PLC 模态报警弹窗双向确认受控命令执行器 (Device.AcknowledgePlcDialog)。
/// 负责向 PLC 发送 500ms 高电平正脉冲，支持 300ms 防抖与 finally 低电平强制保底。
/// </summary>
public sealed class DeviceAcknowledgePlcDialogCommandExecutor : ICommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IDeviceWriteChannel _channel;
    private readonly IPlcDialogCoordinator _dialogCoordinator;
    private readonly IOptions<InspectionRuntimeOptions> _options;

    public DeviceAcknowledgePlcDialogCommandExecutor(
        IDeviceWriteChannel channel,
        IPlcDialogCoordinator dialogCoordinator,
        IOptions<InspectionRuntimeOptions> options)
    {
        _channel = channel;
        _dialogCoordinator = dialogCoordinator;
        _options = options;
    }

    public string CommandType => CommandTypes.DeviceAcknowledgePlcDialog;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.PayloadJson))
        {
            return CommandExecutionResult.Failed("InvalidCommandPayload", "命令负载为空。");
        }

        DeviceAcknowledgePlcDialogIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<DeviceAcknowledgePlcDialogIntent>(command.PayloadJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return CommandExecutionResult.Failed("InvalidCommandPayload", $"命令负载 JSON 反序列化失败: {ex.Message}");
        }

        if (payload is null)
        {
            return CommandExecutionResult.Failed("InvalidCommandPayload", "命令负载反序列化结果为空。");
        }

        var area = payload.Area;
        bool confirmed = payload.Confirmed;

        // 1. 规范化工区标识与边界检查
        bool isAreaB = string.Equals(area, "Lower", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(area, "Robot2", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(area, "B", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(area, "ZoneB", StringComparison.OrdinalIgnoreCase);

        bool isAreaA = string.Equals(area, "Upper", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(area, "Robot1", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(area, "A", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(area, "ZoneA", StringComparison.OrdinalIgnoreCase);

        if (!isAreaA && !isAreaB)
        {
            return CommandExecutionResult.Failed("InvalidArea", $"未知的报警弹窗工区标识 '{area}'。");
        }

        string normalizedArea = isAreaB ? "Lower" : "Upper";
        string plcDeviceId = isAreaB
            ? (_options.Value?.Robot2DeviceId ?? "ROBOT-02")
            : (_options.Value?.RobotDeviceId ?? "ROBOT-01");

        // 2. 防抖校验 (满足 T2_R6_04)
        if (!_dialogCoordinator.TryBeginPulse(normalizedArea))
        {
            return CommandExecutionResult.Failed("DuplicateClickDebounced", "操作员高频重复点击，已被防抖窗口安全滤除。");
        }

        var confirmBtnPoint = isAreaB
            ? PalletizerRobotProfile.Status.BConfirmBtn
            : PalletizerRobotProfile.Status.AConfirmBtn;

        var cancelBtnPoint = isAreaB
            ? PalletizerRobotProfile.Status.BCancelBtn
            : PalletizerRobotProfile.Status.ACancelBtn;

        var dialogReqPoint = isAreaB
            ? PalletizerRobotProfile.Status.BDialog
            : PalletizerRobotProfile.Status.ADialog;

        var targetBtnPoint = confirmed ? confirmBtnPoint : cancelBtnPoint;

        bool pulseActive = false;
        try
        {
            // 3. 置高对应按钮 (正脉冲前沿)
            var writeHigh = await _channel.WritePointAsync(plcDeviceId, targetBtnPoint, true, command.Id, cancellationToken).ConfigureAwait(false);
            if (writeHigh.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return CommandExecutionResult.Failed(writeHigh.TransportStatus.ToString(), writeHigh.ProtocolStatus ?? "写入弹窗确认高电平脉冲失败。");
            }
            pulseActive = true;

            // 4. 保持 500ms 脉冲宽度，同时兼顾 PLC 握手撤回
            using var pulseCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            pulseCts.CancelAfter(TimeSpan.FromMilliseconds(500));
            try
            {
                while (!pulseCts.IsCancellationRequested)
                {
                    var reqVal = await _channel.ReadPointAsync(plcDeviceId, dialogReqPoint, pulseCts.Token).ConfigureAwait(false);
                    if (reqVal.Value == false)
                    {
                        // PLC 已检测到脉冲并撤销弹窗请求
                        break;
                    }
                    await Task.Delay(50, pulseCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // 500ms 脉冲时间到期
            }

            // 5. 复位按钮为低电平 (脉冲后沿，使用全新 CommandId 杜绝底层驱动幂等过滤，仅在成功后解除 pulseActive 状态)
            var writeLow = await _channel.WritePointAsync(plcDeviceId, targetBtnPoint, false, Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
            if (writeLow.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return CommandExecutionResult.Failed(writeLow.TransportStatus.ToString(), writeLow.ProtocolStatus ?? "复位弹窗确认低电平脉冲失败。");
            }
            pulseActive = false;

            // 6. 通知协调器完成操作员响应
            _dialogCoordinator.CompleteOperatorResponse(normalizedArea, confirmed);

            return CommandExecutionResult.Completed();
        }
        finally
        {
            if (pulseActive)
            {
                // 异常兜底：确保按钮不会保持高电平锁死，使用全新 CommandId 保底拉低
                try
                {
                    await _channel.WritePointAsync(plcDeviceId, targetBtnPoint, false, Guid.NewGuid(), CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    // 保底忽略
                }
            }

            _dialogCoordinator.EndPulse(normalizedArea);
        }
    }
}
