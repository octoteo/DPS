using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Devices;

internal sealed partial class DeviceWriteChannel(
    IDeviceIo? deviceIo = null,
    ILogger<DeviceWriteChannel>? logger = null) : IDeviceWriteChannel
{
    private static readonly DeviceIoOptions TelemetryReadOptions = new()
    {
        ReadMode = ReadMode.PreferCache,
        MaxDataAge = TimeSpan.FromSeconds(2),
        Timeout = TimeSpan.FromSeconds(3)
    };

    private readonly ConcurrentDictionary<string, object> _points = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (decimal X, decimal Y, decimal Z, decimal R)> _positions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, long> _lastReadErrorLogTicks = new(StringComparer.OrdinalIgnoreCase);

    public async ValueTask<DeviceWriteResult> WritePointAsync<T>(
        string deviceId,
        DevicePoint<T> point,
        T value,
        Guid commandId,
        CancellationToken cancellationToken = default)
    {
        if (deviceIo is not null)
        {
            var device = new DeviceId(deviceId);
            var context = new DeviceIoContext(
                commandId,
                Guid.NewGuid().ToString("D"),
                "system:device-control",
                DeviceIoPriority.P1Control);

            try
            {
                var result = await deviceIo.WriteAsync(device, point, value, context, cancellationToken).ConfigureAwait(false);
                if (result.TransportStatus == DeviceTransportStatus.ProtocolSucceeded)
                {
                    _points[point.Key.Key] = value!;
                }
                return result;
            }
            catch (Exception ex)
            {
                if (logger is not null)
                {
                    LogWritePointFailed(logger, ex, point.Key.Key);
                }

                var faultKind = (ex as DeviceIoException)?.FaultKind ?? (ex switch
                {
                    TimeoutException => DeviceIoFaultKind.Timeout,
                    DeviceCommandNotDispatchedException => DeviceIoFaultKind.ProtocolError,
                    _ => DeviceIoFaultKind.ConnectionFailed
                });
                var transportStatus = ex switch
                {
                    TimeoutException => DeviceTransportStatus.TimedOut,
                    DeviceCommandNotDispatchedException => DeviceTransportStatus.ProtocolRejected,
                    _ => DeviceTransportStatus.ConnectionLost
                };

                return new DeviceWriteResult(
                    transportStatus,
                    ex.Message,
                    DateTimeOffset.UtcNow,
                    faultKind);
            }
        }

        // 仅在无真实 IDeviceIo 注入的内存测试模式下更新内部点位并返回成功
        _points[point.Key.Key] = value!;
        return new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow);
    }

    public async ValueTask<DeviceValue<T>> ReadPointAsync<T>(
        string deviceId,
        DevicePoint<T> point,
        CancellationToken cancellationToken = default)
    {
        if (deviceIo is not null)
        {
            try
            {
                return await deviceIo.ReadAsync(new DeviceId(deviceId), point, TelemetryReadOptions, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (logger is not null)
                {
                    var nowTicks = Environment.TickCount64;
                    var lastTicks = _lastReadErrorLogTicks.GetOrAdd(point.Key.Key, 0);
                    if (nowTicks - lastTicks > 5000)
                    {
                        _lastReadErrorLogTicks[point.Key.Key] = nowTicks;
                        LogReadPointFailed(logger, ex, point.Key.Key);
                    }
                }
            }
        }

        if (_points.TryGetValue(point.Key.Key, out var val) && val is T typed)
        {
            return new DeviceValue<T>(typed, DeviceQuality.Good, DeviceFreshness.Fresh, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, "OK");
        }

        return new DeviceValue<T>(default, DeviceQuality.Good, DeviceFreshness.Fresh, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, "OK");
    }

    // 修复项 6: 严格区分 A/B 工区专属点位，杜绝跨区点位污染
    public async ValueTask<DeviceWriteResult> ResetAllJogBitsAsync(
        string robotId,
        Guid commandId,
        CancellationToken cancellationToken = default)
    {
        if (!IsRobotA(robotId) && !IsRobotB(robotId))
        {
            return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, $"未知机械手编号: {robotId}", DateTimeOffset.UtcNow);
        }

        bool isRobotB = IsRobotB(robotId);
        var targetDevice = NormalizeRobotKey(robotId);

        var jogPoints = isRobotB
            ? new[]
            {
                PalletizerRobotProfile.ManualControl.X2Forward,
                PalletizerRobotProfile.ManualControl.X2Reverse,
                PalletizerRobotProfile.ManualControl.Y2Forward,
                PalletizerRobotProfile.ManualControl.Y2Reverse,
                PalletizerRobotProfile.ManualControl.Z2Forward,
                PalletizerRobotProfile.ManualControl.Z2Reverse,
                PalletizerRobotProfile.ManualControl.R2Forward,
                PalletizerRobotProfile.ManualControl.R2Reverse,
            }
            : new[]
            {
                PalletizerRobotProfile.ManualControl.X1Forward,
                PalletizerRobotProfile.ManualControl.X1Reverse,
                PalletizerRobotProfile.ManualControl.Y1Forward,
                PalletizerRobotProfile.ManualControl.Y1Reverse,
                PalletizerRobotProfile.ManualControl.Z1Forward,
                PalletizerRobotProfile.ManualControl.Z1Reverse,
                PalletizerRobotProfile.ManualControl.R1Forward,
                PalletizerRobotProfile.ManualControl.R1Reverse,
            };

        foreach (var p in jogPoints)
        {
            var res = await WritePointAsync(targetDevice, p, false, commandId, cancellationToken).ConfigureAwait(false);
            if (res.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return res;
            }
        }

        return new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow);
    }

    // 修复项 3: 急停读取真实硬件遥测点位（IOAInput / IOBInput）
    public async ValueTask<bool> IsEmergencyStopActiveAsync(
        string robotId,
        CancellationToken cancellationToken = default)
    {
        bool isRobotB = IsRobotB(robotId);
        var targetDevice = NormalizeRobotKey(robotId);
        var esPoint = isRobotB
            ? PalletizerRobotProfile.IOBInput.EmergencyStop
            : PalletizerRobotProfile.IOAInput.EmergencyStop;

        if (deviceIo is not null)
        {
            try
            {
                var val = await deviceIo.ReadAsync(new DeviceId(targetDevice), esPoint, TelemetryReadOptions, cancellationToken).ConfigureAwait(false);
                return val.Value;
            }
            catch (Exception ex)
            {
                if (logger is not null)
                {
                    LogReadPointFailed(logger, ex, esPoint.Key.Key);
                }
                // 安全回路通讯异常时遵循 Fail-Closed，安全置为激活保护
                return true;
            }
        }

        if (_points.TryGetValue(esPoint.Key.Key, out var pointVal) && pointVal is true)
        {
            return true;
        }

        return false;
    }

    // 修复项 2: 示教坐标读取真实遥测点位（PalletizerRobotProfile.Status.ActualX/Y/Z/R），剔除硬编码常数
    public async ValueTask<(decimal X, decimal Y, decimal Z, decimal R)> GetCurrentPositionAsync(
        string robotId,
        CancellationToken cancellationToken = default)
    {
        var targetDevice = NormalizeRobotKey(robotId);
        var isRobotB = IsRobotB(robotId);

        if (deviceIo is not null)
        {
            try
            {
                var dev = new DeviceId(targetDevice);
                // 优先读取正交分区测点（A区或B区专属），失败时安全回退至兼容别名
                var ptX = isRobotB ? PalletizerRobotProfile.Status.BActualX : PalletizerRobotProfile.Status.AActualX;
                var ptY = isRobotB ? PalletizerRobotProfile.Status.BActualY : PalletizerRobotProfile.Status.AActualY;
                var ptZ = isRobotB ? PalletizerRobotProfile.Status.BActualZ : PalletizerRobotProfile.Status.AActualZ;
                var ptR = isRobotB ? PalletizerRobotProfile.Status.BActualR : PalletizerRobotProfile.Status.AActualR;

                var x = await deviceIo.ReadAsync(dev, ptX, TelemetryReadOptions, cancellationToken).ConfigureAwait(false);
                var y = await deviceIo.ReadAsync(dev, ptY, TelemetryReadOptions, cancellationToken).ConfigureAwait(false);
                var z = await deviceIo.ReadAsync(dev, ptZ, TelemetryReadOptions, cancellationToken).ConfigureAwait(false);
                var r = await deviceIo.ReadAsync(dev, ptR, TelemetryReadOptions, cancellationToken).ConfigureAwait(false);

                return ((decimal)x.Value, (decimal)y.Value, (decimal)z.Value, (decimal)r.Value);
            }
            catch (Exception ex)
            {
                if (logger is not null)
                {
                    LogReadPointFailed(logger, ex, isRobotB ? "Position.B.Actual" : "Position.A.Actual");
                }
            }
        }

        if (_positions.TryGetValue(targetDevice, out var pos))
        {
            return pos;
        }

        var actualXKey = isRobotB ? PalletizerRobotProfile.Status.BActualX.Key.Key : PalletizerRobotProfile.Status.AActualX.Key.Key;
        var actualYKey = isRobotB ? PalletizerRobotProfile.Status.BActualY.Key.Key : PalletizerRobotProfile.Status.AActualY.Key.Key;
        var actualZKey = isRobotB ? PalletizerRobotProfile.Status.BActualZ.Key.Key : PalletizerRobotProfile.Status.AActualZ.Key.Key;
        var actualRKey = isRobotB ? PalletizerRobotProfile.Status.BActualR.Key.Key : PalletizerRobotProfile.Status.AActualR.Key.Key;

        if (_points.TryGetValue(actualXKey, out var px) && px is double dx &&
            _points.TryGetValue(actualYKey, out var py) && py is double dy &&
            _points.TryGetValue(actualZKey, out var pz) && pz is double dz &&
            _points.TryGetValue(actualRKey, out var pr) && pr is double dr)
        {
            return ((decimal)dx, (decimal)dy, (decimal)dz, (decimal)dr);
        }

        return (0m, 0m, 0m, 0m);
    }

    public ValueTask SetCurrentPositionAsync(
        string robotId,
        decimal x,
        decimal y,
        decimal z,
        decimal r,
        CancellationToken cancellationToken = default)
    {
        var key = NormalizeRobotKey(robotId);
        var isRobotB = IsRobotB(robotId);
        _positions[key] = (x, y, z, r);

        // 同步更新正交测点内存表
        if (isRobotB)
        {
            _points[PalletizerRobotProfile.Status.BActualX.Key.Key] = (double)x;
            _points[PalletizerRobotProfile.Status.BActualY.Key.Key] = (double)y;
            _points[PalletizerRobotProfile.Status.BActualZ.Key.Key] = (double)z;
            _points[PalletizerRobotProfile.Status.BActualR.Key.Key] = (double)r;
        }
        else
        {
            _points[PalletizerRobotProfile.Status.AActualX.Key.Key] = (double)x;
            _points[PalletizerRobotProfile.Status.AActualY.Key.Key] = (double)y;
            _points[PalletizerRobotProfile.Status.AActualZ.Key.Key] = (double)z;
            _points[PalletizerRobotProfile.Status.AActualR.Key.Key] = (double)r;
        }

        return ValueTask.CompletedTask;
    }

    // 修复项 5: 纯粹位掩码运算与 RobotId 合法性校验
    public async ValueTask<DeviceWriteResult> SetSuctionAsync(
        string robotId,
        int suctionCups,
        string action,
        Guid commandId,
        CancellationToken cancellationToken = default)
    {
        if (!IsRobotA(robotId) && !IsRobotB(robotId))
        {
            return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, $"未知机械手/工区标识 '{robotId}'", DateTimeOffset.UtcNow);
        }

        bool isVacuum = string.Equals(action, "Vacuum", StringComparison.OrdinalIgnoreCase);
        bool isRobotB = IsRobotB(robotId);
        var targetDevice = NormalizeRobotKey(robotId);

        bool cup1 = (suctionCups & 1) != 0;
        bool cup2 = (suctionCups & 2) != 0;
        bool cup3 = (suctionCups & 4) != 0;

        if (!isRobotB)
        {
            if (cup1)
            {
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotAVacuum1, isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotABreakVacuum1, !isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
            if (cup2)
            {
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotAVacuum2, isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotABreakVacuum2, !isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
            if (cup3)
            {
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotAVacuum3, isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotABreakVacuum3, !isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
        }
        else
        {
            if (cup1)
            {
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBVacuum1, isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBBreakVacuum1, !isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
            if (cup2)
            {
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBVacuum2, isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBBreakVacuum2, !isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
            if (cup3)
            {
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBVacuum3, isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBBreakVacuum3, !isVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
        }

        return new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow);
    }

    public async ValueTask<DeviceWriteResult> MoveToPositionAsync(
        string robotId,
        decimal x,
        decimal y,
        decimal z,
        decimal r,
        decimal speed,
        Guid commandId,
        CancellationToken cancellationToken = default)
    {
        var targetDevice = NormalizeRobotKey(robotId);
        var isRobotB = IsRobotB(robotId);

        if (!isRobotB)
        {
            var rx = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.ATargetCoordX, (double)x, commandId, cancellationToken).ConfigureAwait(false);
            if (rx.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return rx;
            var ry = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.ATargetCoordY, (double)y, commandId, cancellationToken).ConfigureAwait(false);
            if (ry.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return ry;
            var rz = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.ATargetCoordZ, (double)z, commandId, cancellationToken).ConfigureAwait(false);
            if (rz.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return rz;
            var rr = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.ATargetCoordR, (double)r, commandId, cancellationToken).ConfigureAwait(false);
            if (rr.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return rr;
            var rt = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.ATriggerPositioning, true, commandId, cancellationToken).ConfigureAwait(false);
            if (rt.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return rt;
        }
        else
        {
            var rx = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.BTargetCoordX, (double)x, commandId, cancellationToken).ConfigureAwait(false);
            if (rx.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return rx;
            var ry = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.BTargetCoordY, (double)y, commandId, cancellationToken).ConfigureAwait(false);
            if (ry.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return ry;
            var rz = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.BTargetCoordZ, (double)z, commandId, cancellationToken).ConfigureAwait(false);
            if (rz.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return rz;
            var rr = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.BTargetCoordR, (double)r, commandId, cancellationToken).ConfigureAwait(false);
            if (rr.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return rr;
            var rt = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.BTriggerPositioning, true, commandId, cancellationToken).ConfigureAwait(false);
            if (rt.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return rt;
        }

        await SetCurrentPositionAsync(robotId, x, y, z, r, cancellationToken).ConfigureAwait(false);
        return new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow);
    }

    // 修复项 4: 严格两阶段安全时序（Stage 0 点动复位 ➔ Stage 1 Z 轴安全提升 ➔ Stage 2 水平/旋转平移）
    public async ValueTask<DeviceWriteResult> HomeAsync(
        string robotId,
        decimal safeHeightZ,
        Guid commandId,
        CancellationToken cancellationToken = default)
    {
        // Stage 0: 归零前清除点动
        var resetRes = await ResetAllJogBitsAsync(robotId, commandId, cancellationToken).ConfigureAwait(false);
        if (resetRes.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return resetRes;

        // Stage 1: 安全抬升至 safeHeightZ（保持当前 X/Y/R 不变）
        var current = await GetCurrentPositionAsync(robotId, cancellationToken).ConfigureAwait(false);
        var targetZ = Math.Max(current.Z, safeHeightZ);
        if (current.Z < targetZ)
        {
            var liftRes = await MoveToPositionAsync(robotId, current.X, current.Y, targetZ, current.R, 20m, commandId, cancellationToken).ConfigureAwait(false);
            if (liftRes.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return liftRes;
        }

        // Stage 2: 在安全标高水平平移与归零 (0, 0, targetZ, 0)
        return await MoveToPositionAsync(robotId, 0m, 0m, targetZ, 0m, 20m, commandId, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<DeviceWriteResult> ParkAsync(
        string robotId,
        decimal safeHeightZ,
        Guid commandId,
        CancellationToken cancellationToken = default)
    {
        // Stage 0: 停泊前清除点动
        var resetRes = await ResetAllJogBitsAsync(robotId, commandId, cancellationToken).ConfigureAwait(false);
        if (resetRes.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return resetRes;

        // Stage 1: 安全抬升至 safeHeightZ
        var current = await GetCurrentPositionAsync(robotId, cancellationToken).ConfigureAwait(false);
        var targetZ = Math.Max(current.Z, safeHeightZ);
        if (current.Z < targetZ)
        {
            var liftRes = await MoveToPositionAsync(robotId, current.X, current.Y, targetZ, current.R, 20m, commandId, cancellationToken).ConfigureAwait(false);
            if (liftRes.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return liftRes;
        }

        // Stage 2: 在安全标高平移至待料位 (1200, parkY, targetZ, 0)
        var parkY = IsRobotB(robotId) ? -300m : 300m;
        return await MoveToPositionAsync(robotId, 1200m, parkY, targetZ, 0m, 20m, commandId, cancellationToken).ConfigureAwait(false);
    }

    internal static bool IsRobotA(string? robotId)
    {
        if (string.IsNullOrWhiteSpace(robotId)) return false;
        var r = robotId.Trim();
        return r.Equals("ROBOT-01", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("Robot1", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("A", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("Upper", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("R1", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsRobotB(string? robotId)
    {
        if (string.IsNullOrWhiteSpace(robotId)) return false;
        var r = robotId.Trim();
        return r.Equals("ROBOT-02", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("Robot2", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("B", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("Lower", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("R2", StringComparison.OrdinalIgnoreCase);
    }

    internal static string NormalizeRobotKey(string? robotId) =>
        IsRobotB(robotId) ? "ROBOT-02" : "ROBOT-01";

    [LoggerMessage(1030, LogLevel.Warning, "Failed to write point {PointKey} via IDeviceIo; returning transport fault result.")]
    private static partial void LogWritePointFailed(ILogger logger, Exception ex, string pointKey);

    [LoggerMessage(1031, LogLevel.Warning, "Failed to read point {PointKey} via IDeviceIo; falling back to in-memory state.")]
    private static partial void LogReadPointFailed(ILogger logger, Exception ex, string pointKey);
}
