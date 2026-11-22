using System.Globalization;
using Domec.DPS.Communication.Abstractions.Io;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Devices;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// 点动开始执行器 (Device.StartJog)。
/// </summary>
internal sealed class DeviceStartJogCommandExecutor(
    IDeviceWriteChannel channel,
    ILogger<DeviceStartJogCommandExecutor>? logger = null) : ICommandExecutor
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
        bool isRobotB = DeviceWriteChannel.IsRobotB(robotId);
        var jogModePoint = isRobotB
            ? PalletizerRobotProfile.ManualControl.BJogMode
            : PalletizerRobotProfile.ManualControl.AJogMode;

        if (payload is { IsStepJog: true })
        {
            var jogDistPoint = isRobotB
                ? PalletizerRobotProfile.ManualControl.BJogDistance
                : PalletizerRobotProfile.ManualControl.AJogDistance;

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
        else
        {
            // P1-1: 寸动切回连续点动 JogMode 复位，显式写入 JogMode=false，消除单步锁死
            var rMode = await channel.WritePointAsync(robotId, jogModePoint, false, command.Id, cancellationToken).ConfigureAwait(false);
            if (rMode.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return CommandExecutionResult.Failed(rMode.TransportStatus.ToString(), rMode.ProtocolStatus ?? "复位连续点动模式失败。");
            }
        }

        // 运动学动力学参数计算：根据各轴物理特性将界面百分比换算为真实工程速度、加速度与减速度
        double currentZ = double.MaxValue;
        try
        {
            var pos = await channel.GetCurrentPositionAsync(robotId, cancellationToken).ConfigureAwait(false);
            currentZ = (double)pos.Z;
        }
        catch
        {
            // 忽略坐标异常，安全回退至无干涉高位假设
        }

        var kinematic = AxisJogSpeedGovernor.Calculate(
            axis,
            payload?.SpeedPercent ?? 25m,
            currentZ,
            allowHighSpeedT2: true);

        // 1. 写入点动工程速度 (ManualSpeed)
        var speedPoint = ResolveManualSpeedPoint(robotId, axis);
        if (speedPoint is not null)
        {
            var rSpeed = await channel.WritePointAsync(robotId, speedPoint, kinematic.Speed, command.Id, cancellationToken).ConfigureAwait(false);
            if (rSpeed.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return CommandExecutionResult.Failed(rSpeed.TransportStatus.ToString(), rSpeed.ProtocolStatus ?? "写入点动速度参数失败。");
            }
        }

        // 2. 写入点动加速度 (Acceleration)
        var accelPoint = ResolveAccelerationPoint(robotId, axis);
        if (accelPoint is not null)
        {
            var rAcc = await channel.WritePointAsync(robotId, accelPoint, kinematic.Acceleration, command.Id, cancellationToken).ConfigureAwait(false);
            if (rAcc.TransportStatus != DeviceTransportStatus.ProtocolSucceeded && logger is not null)
            {
                DeviceCommandExecutorLogs.LogJogAccelWarning(logger, rAcc.TransportStatus.ToString(), rAcc.ProtocolStatus);
            }
        }

        // 3. 写入点动减速度 (Deceleration，实现松手即停且防机械冲击)
        var decelPoint = ResolveDecelerationPoint(robotId, axis);
        if (decelPoint is not null)
        {
            var rDec = await channel.WritePointAsync(robotId, decelPoint, kinematic.Deceleration, command.Id, cancellationToken).ConfigureAwait(false);
            if (rDec.TransportStatus != DeviceTransportStatus.ProtocolSucceeded && logger is not null)
            {
                DeviceCommandExecutorLogs.LogJogDecelWarning(logger, rDec.TransportStatus.ToString(), rDec.ProtocolStatus);
            }
        }

        if (logger is not null)
        {
            DeviceCommandExecutorLogs.LogJogKinematicConfigured(
                logger,
                robotId,
                axis,
                payload?.SpeedPercent ?? 25m,
                kinematic.Speed,
                kinematic.Unit,
                kinematic.Acceleration,
                kinematic.Deceleration,
                kinematic.IsClamped,
                kinematic.ClampReason ?? "正常");
        }

        var rJog = await channel.WritePointAsync(robotId, resolution.Point!, resolution.Value, command.Id, cancellationToken).ConfigureAwait(false);
        if (rJog.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return CommandExecutionResult.Failed(rJog.TransportStatus.ToString(), rJog.ProtocolStatus ?? "点动下发失败。");
        }

        // F-01: 注册服务端点动安全看门狗租约（默认 3000ms），防止客户端断网失联造成飞车撞机
        JogWatchdogCoordinator.Register(robotId, channel, logger: logger);

        return CommandExecutionResult.Completed();
    }

    private static DevicePoint<double>? ResolveManualSpeedPoint(string robotId, string axis)
    {
        bool isRobotB = DeviceWriteChannel.IsRobotB(robotId);
        string norm = axis.Trim().TrimEnd('+', '-', '−').ToUpperInvariant();
        if (norm is "X" or "X1" or "X2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.X2ManualSpeed : PalletizerRobotProfile.MotionParams.X1ManualSpeed;
        }
        if (norm is "Y" or "Y1" or "Y2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.Y2ManualSpeed : PalletizerRobotProfile.MotionParams.Y1ManualSpeed;
        }
        if (norm is "Z" or "Z1" or "Z2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.Z2ManualSpeed : PalletizerRobotProfile.MotionParams.Z1ManualSpeed;
        }
        if (norm is "R" or "R1" or "R2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.R2ManualSpeed : PalletizerRobotProfile.MotionParams.R1ManualSpeed;
        }
        return null;
    }

    private static DevicePoint<double>? ResolveAccelerationPoint(string robotId, string axis)
    {
        bool isRobotB = DeviceWriteChannel.IsRobotB(robotId);
        string norm = axis.Trim().TrimEnd('+', '-', '−').ToUpperInvariant();
        if (norm is "X" or "X1" or "X2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.X2Acceleration : PalletizerRobotProfile.MotionParams.X1Acceleration;
        }
        if (norm is "Y" or "Y1" or "Y2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.Y2Acceleration : PalletizerRobotProfile.MotionParams.Y1Acceleration;
        }
        if (norm is "Z" or "Z1" or "Z2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.Z2Acceleration : PalletizerRobotProfile.MotionParams.Z1Acceleration;
        }
        if (norm is "R" or "R1" or "R2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.R2Acceleration : PalletizerRobotProfile.MotionParams.R1Acceleration;
        }
        return null;
    }

    private static DevicePoint<double>? ResolveDecelerationPoint(string robotId, string axis)
    {
        bool isRobotB = DeviceWriteChannel.IsRobotB(robotId);
        string norm = axis.Trim().TrimEnd('+', '-', '−').ToUpperInvariant();
        if (norm is "X" or "X1" or "X2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.X2Deceleration : PalletizerRobotProfile.MotionParams.X1Deceleration;
        }
        if (norm is "Y" or "Y1" or "Y2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.Y2Deceleration : PalletizerRobotProfile.MotionParams.Y1Deceleration;
        }
        if (norm is "Z" or "Z1" or "Z2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.Z2Deceleration : PalletizerRobotProfile.MotionParams.Z1Deceleration;
        }
        if (norm is "R" or "R1" or "R2")
        {
            return isRobotB ? PalletizerRobotProfile.MotionParams.R2Deceleration : PalletizerRobotProfile.MotionParams.R1Deceleration;
        }
        return null;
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

        var safeHeightZ = payload?.SafeHeightZ ?? 0m;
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

        var safeHeightZ = payload?.SafeHeightZ ?? 0m;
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

        // 现场西门子 PLC 物理反逻辑对齐：0 (False) 为开启使能，1 (True) 为切断使能
        bool plcValue = !enabled;
        var result = await channel.WritePointAsync(targetDevice, enablePoint, plcValue, command.Id, cancellationToken).ConfigureAwait(false);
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

/// <summary>
/// 手动控制台单点受控写入执行器 (Device.WritePoint)。
/// </summary>
internal sealed class DeviceWritePointCommandExecutor(
    IDeviceWriteChannel channel) : ICommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.DeviceWritePoint;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<DeviceWritePointIntent>(command.PayloadJson, JsonOptions);
        if (payload is null || string.IsNullOrWhiteSpace(payload.DeviceId) || string.IsNullOrWhiteSpace(payload.EffectiveKey))
        {
            return CommandExecutionResult.Failed("InvalidPayload", "设备编号与逻辑点位标识不能为空。");
        }

        var deviceId = payload.DeviceId.Trim();
        var logicalKey = payload.EffectiveKey.Trim();
        var valueText = payload.EffectiveValueText.Trim();

        var targetDevice = DeviceWriteChannel.NormalizeRobotKey(deviceId);

        // 从 PalletizerRobotProfile 查找点位定义 (匹配 Key)
        var pointDef = PalletizerRobotProfile.Descriptor.Points.FirstOrDefault(p =>
            string.Equals(p.Key, logicalKey, StringComparison.OrdinalIgnoreCase));

        if (pointDef is null)
        {
            return CommandExecutionResult.Failed("PointNotFound", $"未在码垛机械手点位字典中找到逻辑标识 '{logicalKey}'。");
        }

        if (pointDef.Access is DeviceAccess.Read or DeviceAccess.ReadObserve)
        {
            return CommandExecutionResult.Failed("PointReadOnly", $"点位 '{logicalKey}' 为只读点位，禁止写入。");
        }

        var profileId = PalletizerRobotProfile.ProfileId;
        var key = new DevicePointKey(profileId, pointDef.Key);

        DeviceWriteResult writeResult;
        try
        {
            if (pointDef.Type == typeof(bool))
            {
                if (!bool.TryParse(valueText, out var bVal))
                {
                    bVal = valueText == "1" || string.Equals(valueText, "true", StringComparison.OrdinalIgnoreCase);
                }
                var p = new DevicePoint<bool>(key, pointDef.Access);
                writeResult = await channel.WritePointAsync(targetDevice, p, bVal, command.Id, cancellationToken).ConfigureAwait(false);
            }
            else if (pointDef.Type == typeof(short))
            {
                if (!short.TryParse(valueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sVal))
                {
                    return CommandExecutionResult.Failed("InvalidDataType", $"点位 '{logicalKey}' 期望 Int16 数值，无法解析 '{valueText}'。");
                }
                var p = new DevicePoint<short>(key, pointDef.Access);
                writeResult = await channel.WritePointAsync(targetDevice, p, sVal, command.Id, cancellationToken).ConfigureAwait(false);
            }
            else if (pointDef.Type == typeof(int))
            {
                if (!int.TryParse(valueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iVal))
                {
                    return CommandExecutionResult.Failed("InvalidDataType", $"点位 '{logicalKey}' 期望 Int32 数值，无法解析 '{valueText}'。");
                }
                var p = new DevicePoint<int>(key, pointDef.Access);
                writeResult = await channel.WritePointAsync(targetDevice, p, iVal, command.Id, cancellationToken).ConfigureAwait(false);
            }
            else if (pointDef.Type == typeof(float))
            {
                if (!float.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var fVal))
                {
                    return CommandExecutionResult.Failed("InvalidDataType", $"点位 '{logicalKey}' 期望 Single 浮点值，无法解析 '{valueText}'。");
                }
                var p = new DevicePoint<float>(key, pointDef.Access);
                writeResult = await channel.WritePointAsync(targetDevice, p, fVal, command.Id, cancellationToken).ConfigureAwait(false);
            }
            else if (pointDef.Type == typeof(double))
            {
                if (!double.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var dVal))
                {
                    return CommandExecutionResult.Failed("InvalidDataType", $"点位 '{logicalKey}' 期望 Double 浮点值，无法解析 '{valueText}'。");
                }
                var p = new DevicePoint<double>(key, pointDef.Access);
                writeResult = await channel.WritePointAsync(targetDevice, p, dVal, command.Id, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var p = new DevicePoint<string>(key, pointDef.Access);
                writeResult = await channel.WritePointAsync(targetDevice, p, valueText, command.Id, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Failed("WriteExecutionError", $"执行写入发生异常: {ex.Message}");
        }

        if (writeResult.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return CommandExecutionResult.Failed(
                writeResult.TransportStatus.ToString(),
                writeResult.ProtocolStatus ?? $"点位 '{logicalKey}' 写入未成功 ({writeResult.TransportStatus})。");
        }

        return CommandExecutionResult.Completed();
    }
}

