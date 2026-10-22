using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Devices;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// 点动开始执行器 (Device.StartJog)。
/// </summary>
internal sealed class DeviceStartJogCommandExecutor(
    IDeviceWriteChannel channel) : ICommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceStartJog;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<DeviceStartJogIntent>(command.PayloadJson, JsonOptions);
        var robotId = payload?.RobotId ?? "Robot1";

        if (!DeviceWriteChannel.IsRobotA(robotId) && !DeviceWriteChannel.IsRobotB(robotId))
        {
            return CommandExecutionResult.Failed("InvalidRobotId", $"未知机械手/工区标识 '{robotId}'。");
        }

        if (await channel.IsEmergencyStopActiveAsync(robotId, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Failed("EmergencyStopActive", "急停回路处于动作断开状态，阻断所有运动点动。");
        }

        var axis = payload?.Axis ?? "X1";
        var direction = payload?.Direction ?? "Positive";

        var resolution = ResolveJogPoint(robotId, axis, direction);
        if (!resolution.Success)
        {
            return CommandExecutionResult.Failed(resolution.ErrorCode, resolution.ErrorMessage);
        }

        // 寸动参数设置
        if (payload is { IsStepJog: true })
        {
            bool isRobotB = DeviceWriteChannel.IsRobotB(robotId);
            var jogDistPoint = isRobotB
                ? PalletizerRobotProfile.ManualControl.BJogDistance
                : PalletizerRobotProfile.ManualControl.AJogDistance;
            var jogModePoint = isRobotB
                ? PalletizerRobotProfile.ManualControl.BJogMode
                : PalletizerRobotProfile.ManualControl.AJogMode;

            var rDist = await channel.WritePointAsync(robotId, jogDistPoint, (double)payload.StepDistanceMm, command.Id, cancellationToken).ConfigureAwait(false);
            if (rDist.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return CommandExecutionResult.Failed(rDist.TransportStatus.ToString(), rDist.ProtocolStatus ?? "写入寸动距离失败。");
            }

            var rMode = await channel.WritePointAsync(robotId, jogModePoint, true, command.Id, cancellationToken).ConfigureAwait(false);
            if (rMode.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return CommandExecutionResult.Failed(rMode.TransportStatus.ToString(), rMode.ProtocolStatus ?? "切换寸动模式失败。");
            }
        }

        var rJog = await channel.WritePointAsync(robotId, resolution.Point!, resolution.Value, command.Id, cancellationToken).ConfigureAwait(false);
        if (rJog.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return CommandExecutionResult.Failed(rJog.TransportStatus.ToString(), rJog.ProtocolStatus ?? "点动下发失败。");
        }

        // F-01: 注册服务端点动安全看门狗租约（默认 3000ms），防止客户端断网失联造成飞车撞机
        JogWatchdogCoordinator.Register(robotId, channel);

        return CommandExecutionResult.Completed();
    }

    private static (bool Success, DevicePoint<bool>? Point, bool Value, string ErrorCode, string ErrorMessage) ResolveJogPoint(
        string robotId, string axis, string direction)
    {
        bool isRobotB = DeviceWriteChannel.IsRobotB(robotId);
        string normalizedAxis = axis.Trim().ToUpperInvariant();

        // 严格解析点动方向
        bool isNegative;
        if (string.Equals(direction, "Negative", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(direction, "-1", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(direction, "Reverse", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(direction, "-", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(direction, "−", StringComparison.OrdinalIgnoreCase) ||
            normalizedAxis.EndsWith('-') ||
            normalizedAxis.EndsWith('−'))
        {
            isNegative = true;
        }
        else if (string.Equals(direction, "Positive", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(direction, "1", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(direction, "+1", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(direction, "Forward", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(direction, "+", StringComparison.OrdinalIgnoreCase) ||
                 normalizedAxis.EndsWith('+'))
        {
            isNegative = false;
        }
        else
        {
            return (false, null, false, "InvalidDirection", $"无效的点动方向 '{direction}'。");
        }

        normalizedAxis = normalizedAxis.TrimEnd('+', '-', '−');

        // 校验工区与轴名匹配，杜绝静默回退
        if (normalizedAxis is "X1" or "Y1" or "Z1" or "R1" && isRobotB)
        {
            return (false, null, false, "AxisAreaMismatch", "不能向 B 区机械手发送 A 区轴名称。");
        }
        if (normalizedAxis is "X2" or "Y2" or "Z2" or "R2" && !isRobotB)
        {
            return (false, null, false, "AxisAreaMismatch", "不能向 A 区机械手发送 B 区轴名称。");
        }

        if (normalizedAxis is "X" or "X1" or "X2")
        {
            var p = isRobotB
                ? (isNegative ? PalletizerRobotProfile.ManualControl.X2Reverse : PalletizerRobotProfile.ManualControl.X2Forward)
                : (isNegative ? PalletizerRobotProfile.ManualControl.X1Reverse : PalletizerRobotProfile.ManualControl.X1Forward);
            return (true, p, true, string.Empty, string.Empty);
        }
        if (normalizedAxis is "Y" or "Y1" or "Y2")
        {
            var p = isRobotB
                ? (isNegative ? PalletizerRobotProfile.ManualControl.Y2Reverse : PalletizerRobotProfile.ManualControl.Y2Forward)
                : (isNegative ? PalletizerRobotProfile.ManualControl.Y1Reverse : PalletizerRobotProfile.ManualControl.Y1Forward);
            return (true, p, true, string.Empty, string.Empty);
        }
        if (normalizedAxis is "Z" or "Z1" or "Z2")
        {
            var p = isRobotB
                ? (isNegative ? PalletizerRobotProfile.ManualControl.Z2Reverse : PalletizerRobotProfile.ManualControl.Z2Forward)
                : (isNegative ? PalletizerRobotProfile.ManualControl.Z1Reverse : PalletizerRobotProfile.ManualControl.Z1Forward);
            return (true, p, true, string.Empty, string.Empty);
        }
        if (normalizedAxis is "R" or "R1" or "R2")
        {
            var p = isRobotB
                ? (isNegative ? PalletizerRobotProfile.ManualControl.R2Reverse : PalletizerRobotProfile.ManualControl.R2Forward)
                : (isNegative ? PalletizerRobotProfile.ManualControl.R1Reverse : PalletizerRobotProfile.ManualControl.R1Forward);
            return (true, p, true, string.Empty, string.Empty);
        }

        // 非法轴名 Fail-Closed 坚决阻断
        return (false, null, false, "InvalidAxis", $"未识别或不支持的点动轴名称 '{axis}'。");
    }
}

/// <summary>
/// 点动停止执行器 (Device.StopJog)。
/// </summary>
internal sealed class DeviceStopJogCommandExecutor(
    IDeviceWriteChannel channel) : ICommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceStopJog;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<DeviceStopJogIntent>(command.PayloadJson, JsonOptions);
        var robotId = payload?.RobotId ?? "Robot1";

        if (!DeviceWriteChannel.IsRobotA(robotId) && !DeviceWriteChannel.IsRobotB(robotId))
        {
            return CommandExecutionResult.Failed("InvalidRobotId", $"未知机械手/工区标识 '{robotId}'。");
        }

        // F-01: 客户端主动停止点动，立即取消服务端看门狗超时任务
        JogWatchdogCoordinator.Cancel(robotId);

        var result = await channel.ResetAllJogBitsAsync(robotId, command.Id, cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return CommandExecutionResult.Failed(result.TransportStatus.ToString(), result.ProtocolStatus ?? "复位点动状态失败。");
        }

        return CommandExecutionResult.Completed();
    }
}

/// <summary>
/// 吸盘控制执行器 (Device.SetSuction)。
/// </summary>
internal sealed class DeviceSetSuctionCommandExecutor(
    IDeviceWriteChannel channel) : ICommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceSetSuction;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<DeviceSetSuctionIntent>(command.PayloadJson, JsonOptions);
        var robotId = payload?.RobotId ?? "Robot1";
        var cups = payload?.SuctionCups ?? 1;
        var action = payload?.Action ?? "Vacuum";

        if (!DeviceWriteChannel.IsRobotA(robotId) && !DeviceWriteChannel.IsRobotB(robotId))
        {
            return CommandExecutionResult.Failed("InvalidRobotId", $"未知机械手/工区标识 '{robotId}'。");
        }

        if (cups is < 1 or > 7)
        {
            return CommandExecutionResult.Failed("InvalidSuctionCups", "吸盘组态掩码必须在 1..7 之间。");
        }

        var result = await channel.SetSuctionAsync(robotId, cups, action, command.Id, cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return CommandExecutionResult.Failed(result.TransportStatus.ToString(), result.ProtocolStatus ?? "吸盘控制下发失败。");
        }

        return CommandExecutionResult.Completed();
    }
}

/// <summary>
/// MDI 绝对定位执行器 (Device.ManualPosition)。
/// </summary>
internal sealed class DeviceManualPositionCommandExecutor(
    IDeviceWriteChannel channel) : ICommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceManualPosition;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<DeviceManualPositionIntent>(command.PayloadJson, JsonOptions);
        var robotId = payload?.RobotId ?? "Robot1";

        if (!DeviceWriteChannel.IsRobotA(robotId) && !DeviceWriteChannel.IsRobotB(robotId))
        {
            return CommandExecutionResult.Failed("InvalidRobotId", $"未知机械手/工区标识 '{robotId}'。");
        }

        if (await channel.IsEmergencyStopActiveAsync(robotId, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Failed("EmergencyStopActive", "急停回路处于动作断开状态，阻断所有绝对定位。");
        }

        if (payload is null)
        {
            return CommandExecutionResult.Failed("InvalidPayload", "定位参数不能为空。");
        }

        bool isRobotB = DeviceWriteChannel.IsRobotB(robotId);

        // 实施真实物理软限位检查 (X: 0~3000, Y: 0~2000/-2000~2000, Z: 0~1500, R: -180~180)
        if (payload.TargetX is < 0m or > 3000m)
        {
            return CommandExecutionResult.Failed("SoftLimitExceeded", "目标 X 坐标超出软限位范围 (0..3000mm)。");
        }

        var (minY, maxY) = isRobotB ? (-2000m, 2000m) : (0m, 2000m);
        if (payload.TargetY < minY || payload.TargetY > maxY)
        {
            return CommandExecutionResult.Failed("SoftLimitExceeded", $"目标 Y 坐标超出工区软限位范围 ({minY}..{maxY}mm)。");
        }

        if (payload.TargetZ is < 0m or > 1500m)
        {
            return CommandExecutionResult.Failed("SoftLimitExceeded", "目标 Z 坐标超出软限位范围 (0..1500mm)。");
        }

        if (payload.TargetR is < -180m or > 180m)
        {
            return CommandExecutionResult.Failed("SoftLimitExceeded", "目标 R 轴旋转角度超出软限位范围 (-180..180°)。");
        }

        var result = await channel.MoveToPositionAsync(
            robotId,
            payload.TargetX,
            payload.TargetY,
            payload.TargetZ,
            payload.TargetR,
            payload.SpeedPercent,
            command.Id,
            cancellationToken).ConfigureAwait(false);

        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return CommandExecutionResult.Failed(result.TransportStatus.ToString(), result.ProtocolStatus ?? "绝对定位下发失败。");
        }

        return CommandExecutionResult.Completed();
    }
}

/// <summary>
/// 回原点控制执行器 (Device.Home)。
/// </summary>
internal sealed class DeviceHomeCommandExecutor(
    IDeviceWriteChannel channel) : ICommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceHome;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<DeviceHomeIntent>(command.PayloadJson, JsonOptions);
        var robotId = payload?.RobotId ?? "Robot1";

        if (!DeviceWriteChannel.IsRobotA(robotId) && !DeviceWriteChannel.IsRobotB(robotId))
        {
            return CommandExecutionResult.Failed("InvalidRobotId", $"未知机械手/工区标识 '{robotId}'。");
        }

        if (await channel.IsEmergencyStopActiveAsync(robotId, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Failed("EmergencyStopActive", "急停回路处于动作断开状态，阻断回原点动作。");
        }

        var safeHeightZ = payload?.SafeHeightZ ?? 850m;
        if (safeHeightZ is < 0m or > 1500m)
        {
            return CommandExecutionResult.Failed("InvalidSafeHeight", "安全提升高度必须在 0..1500mm 之间。");
        }

        var result = await channel.HomeAsync(robotId, safeHeightZ, command.Id, cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return CommandExecutionResult.Failed(result.TransportStatus.ToString(), result.ProtocolStatus ?? "回原点动作下发失败。");
        }

        return CommandExecutionResult.Completed();
    }
}

/// <summary>
/// 回待料位控制执行器 (Device.Park)。
/// </summary>
internal sealed class DeviceParkCommandExecutor(
    IDeviceWriteChannel channel) : ICommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DevicePark;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<DeviceParkIntent>(command.PayloadJson, JsonOptions);
        var robotId = payload?.RobotId ?? "Robot1";

        if (!DeviceWriteChannel.IsRobotA(robotId) && !DeviceWriteChannel.IsRobotB(robotId))
        {
            return CommandExecutionResult.Failed("InvalidRobotId", $"未知机械手/工区标识 '{robotId}'。");
        }

        if (await channel.IsEmergencyStopActiveAsync(robotId, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Failed("EmergencyStopActive", "急停回路处于动作断开状态，阻断停靠动作。");
        }

        var safeHeightZ = payload?.SafeHeightZ ?? 850m;
        if (safeHeightZ is < 0m or > 1500m)
        {
            return CommandExecutionResult.Failed("InvalidSafeHeight", "安全提升高度必须在 0..1500mm 之间。");
        }

        var result = await channel.ParkAsync(robotId, safeHeightZ, command.Id, cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return CommandExecutionResult.Failed(result.TransportStatus.ToString(), result.ProtocolStatus ?? "回待料位动作下发失败。");
        }

        return CommandExecutionResult.Completed();
    }
}

/// <summary>
/// 示教标定执行器 (Device.Calibrate)。
/// </summary>
internal sealed class DeviceCalibrateCommandExecutor(
    IPalletStationCalibrationRepository repository,
    IDeviceWriteChannel channel,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceCalibrate;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<DeviceCalibrateIntent>(command.PayloadJson, JsonOptions);
            var stationId = payload?.TargetStationId?.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(stationId))
            {
                stationId = "A101";
            }

            var current = await repository.GetByStationAsync(stationId, cancellationToken).ConfigureAwait(false);
            decimal x, y, z, r;
            if (payload?.TaughtX is not null)
            {
                x = payload.TaughtX.Value;
                y = payload.TaughtY ?? (current?.Y ?? 0m);
                z = payload.TaughtZ ?? (current?.Z ?? 0m);
                r = payload.TaughtR ?? (current?.R ?? 0m);
            }
            else
            {
                var curPos = await channel.GetCurrentPositionAsync(payload?.RobotId ?? "Robot1", cancellationToken).ConfigureAwait(false);
                x = curPos.X;
                y = curPos.Y;
                z = curPos.Z;
                r = curPos.R;
            }

            var now = timeProvider.GetUtcNow();
            if (current is not null)
            {
                current.UpdateCoordinates(x, y, z, r, command.ActorUserId, now, payload?.Reason ?? "HMI 手动示教标定");
                await repository.SaveAsync(current, command.ExpectedVersion, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var newCal = PalletStationCalibration.CreateStation(
                    stationId,
                    new StationOrigin(x, y, z, r),
                    command.ActorUserId,
                    now,
                    payload?.Reason ?? "HMI 手动示教新建标定");
                await repository.SaveAsync(newCal, command.ExpectedVersion, cancellationToken).ConfigureAwait(false);
            }

            return CommandExecutionResult.Completed();
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Failed("CalibrationError", ex.Message);
        }
    }
}

/// <summary>
/// 伺服动力使能执行器 (Device.SetAxisEnable)。
/// </summary>
internal sealed class DeviceSetAxisEnableCommandExecutor(
    IDeviceWriteChannel channel) : ICommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceSetAxisEnable;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<DeviceSetAxisEnableIntent>(command.PayloadJson, JsonOptions);
        var robotId = payload?.RobotId ?? "Robot1";

        if (!DeviceWriteChannel.IsRobotA(robotId) && !DeviceWriteChannel.IsRobotB(robotId))
        {
            return CommandExecutionResult.Failed("InvalidRobotId", $"未知机械手/工区标识 '{robotId}'。");
        }

        bool enabled = payload?.Enabled ?? true;
        if (enabled && await channel.IsEmergencyStopActiveAsync(robotId, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Failed("EmergencyStopActive", "急停回路处于动作断开状态，无法开启伺服使能。");
        }

        bool isRobotB = DeviceWriteChannel.IsRobotB(robotId);
        var targetDevice = DeviceWriteChannel.NormalizeRobotKey(robotId);
        var enablePoint = isRobotB
            ? PalletizerRobotProfile.ManualControl.BAxisEnable
            : PalletizerRobotProfile.ManualControl.AAxisEnable;

        var result = await channel.WritePointAsync(targetDevice, enablePoint, enabled, command.Id, cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return CommandExecutionResult.Failed(result.TransportStatus.ToString(), result.ProtocolStatus ?? "伺服使能状态写入失败。");
        }

        return CommandExecutionResult.Completed();
    }
}

/// <summary>
/// 流程步进复位执行器 (Device.ResetFlow)。
/// </summary>
internal sealed class DeviceResetFlowCommandExecutor(
    IDeviceWriteChannel channel) : ICommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceResetFlow;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<DeviceResetFlowIntent>(command.PayloadJson, JsonOptions);
        var robotId = payload?.RobotId ?? "Robot1";

        if (!DeviceWriteChannel.IsRobotA(robotId) && !DeviceWriteChannel.IsRobotB(robotId))
        {
            return CommandExecutionResult.Failed("InvalidRobotId", $"未知机械手/工区标识 '{robotId}'。");
        }

        bool isRobotB = DeviceWriteChannel.IsRobotB(robotId);
        var targetDevice = DeviceWriteChannel.NormalizeRobotKey(robotId);
        var flowResetPoint = isRobotB
            ? PalletizerRobotProfile.ManualControl.BFlowReset
            : PalletizerRobotProfile.ManualControl.AFlowReset;

        var rSet = await channel.WritePointAsync(targetDevice, flowResetPoint, true, command.Id, cancellationToken).ConfigureAwait(false);
        if (rSet.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return CommandExecutionResult.Failed(rSet.TransportStatus.ToString(), rSet.ProtocolStatus ?? "流程复位脉冲触发失败。");
        }

        // 脉冲下跳沿复位
        await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        await channel.WritePointAsync(targetDevice, flowResetPoint, false, command.Id, cancellationToken).ConfigureAwait(false);

        return CommandExecutionResult.Completed();
    }
}

