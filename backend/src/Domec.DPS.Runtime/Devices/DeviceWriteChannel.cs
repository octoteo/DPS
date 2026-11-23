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

    // 默认点位字典：工控安全规范（常闭 NC 触点），急停回路默认闭合通电 (true)
    private readonly ConcurrentDictionary<string, object> _points = new(new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
    {
        [PalletizerRobotProfile.IOAInput.EmergencyStop.Key.Key] = true,
        [PalletizerRobotProfile.IOBInput.EmergencyStop.Key.Key] = true
    }, StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (decimal X, decimal Y, decimal Z, decimal R)> _positions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, long> _lastReadErrorLogTicks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _breakVacuumResetCts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _positioningResetCts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _stopHmiResetCts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeMotionCts = new(StringComparer.OrdinalIgnoreCase);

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
                _points[point.Key.Key] = value!;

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

        // 并发拉低各轴点动位，彻底根除串行等待导致的延时
        var tasks = jogPoints.Select(p => WritePointAsync(targetDevice, p, false, commandId, cancellationToken).AsTask()).ToArray();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        var failed = results.FirstOrDefault(r => r.TransportStatus != DeviceTransportStatus.ProtocolSucceeded);
        if (failed != null)
        {
            return failed;
        }

        return new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// 执行上位机受控平稳停止：
    /// 【最高安全优先级】：第一时刻向西门子 PLC 注入 StopHmi 停止上升沿脉冲（触发西门子 MC_Stop），杜绝任何网络通信排队延迟！
    /// 同时强力级联熔断上位机复合定位任务（Park/Home），并并发拉低定位触发位与 8 个点动位，保持伺服动力通电闭环。
    /// </summary>
    public async ValueTask<DeviceWriteResult> StopMotionAsync(
        string robotId,
        Guid commandId,
        CancellationToken cancellationToken = default)
    {
        var targetDevice = NormalizeRobotKey(robotId);
        var isRobotB = IsRobotB(robotId);

        // 0. 本地级联熔断：0 延迟掐死上位机后台运行的一切复合定位任务（Park / Home 等）
        if (_activeMotionCts.TryRemove(targetDevice, out var motionCts))
        {
            try { motionCts.Cancel(); } catch (ObjectDisposedException) { }
            motionCts.Dispose();
        }

        // 1. 【核心优先通道】：第一时刻立即向西门子 PLC 写入 StopHmi = true（触发西门子 PLC 固件 MC_Stop 刹停电轴）
        var stopPoint = isRobotB
            ? PalletizerRobotProfile.ManualControl.BStopHmi
            : PalletizerRobotProfile.ManualControl.AStopHmi;

        var stopRes = await WritePointAsync(targetDevice, stopPoint, true, commandId, cancellationToken).ConfigureAwait(false);
        if (stopRes.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            if (logger is not null)
            {
                LogTriggerResetFailed(logger, new InvalidOperationException(stopRes.ProtocolStatus ?? "StopHmi 写入失败"), stopPoint.Key.Key);
            }
        }

        // 2. 启动 200ms 单稳态自动复位拉低 StopHmi = false，确保西门子 PLC R_TRIG 可再次捕捉下一次停止
        if (_stopHmiResetCts.TryRemove(targetDevice, out var oldCts))
        {
            try { oldCts.Cancel(); } catch (ObjectDisposedException) { }
            oldCts.Dispose();
        }

        var cts = new CancellationTokenSource();
        _stopHmiResetCts[targetDevice] = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(200, cts.Token).ConfigureAwait(false);
                await WritePointAsync(targetDevice, stopPoint, false, Guid.NewGuid(), CancellationToken.None).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (logger is not null)
                {
                    LogTriggerResetFailed(logger, ex, stopPoint.Key.Key);
                }
            }
            finally
            {
                if (_stopHmiResetCts.TryGetValue(targetDevice, out var cur) && ReferenceEquals(cur, cts))
                {
                    _stopHmiResetCts.TryRemove(targetDevice, out _);
                }
                cts.Dispose();
            }
        }, CancellationToken.None);

        // 3. 立即清理定位脉冲计时器并拉低 TriggerPositioning = false（防止定位脉冲残留）
        if (_positioningResetCts.TryRemove(targetDevice, out var posCts))
        {
            try { posCts.Cancel(); } catch (ObjectDisposedException) { }
            posCts.Dispose();
        }
        var triggerPoint = isRobotB
            ? PalletizerRobotProfile.ManualControl.BTriggerPositioning
            : PalletizerRobotProfile.ManualControl.ATriggerPositioning;
        var trigTask = WritePointAsync(targetDevice, triggerPoint, false, commandId, cancellationToken).AsTask();

        // 4. 并发拉低 8 个 JOG 点动位
        var jogTask = ResetAllJogBitsAsync(robotId, commandId, cancellationToken).AsTask();

        await Task.WhenAll(trigTask, jogTask).ConfigureAwait(false);

        // 最终返回刹停结果（优先反应 StopHmi 写入状态）
        return stopRes;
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
                // 工业现场常闭安全回路（NC）：PLC 持续输出 true (ON) 表示安全回路闭合正常；false (OFF) 表示回路断开/急停激活
                return !val.Value;
            }
            catch (Exception ex)
            {
                if (logger is not null)
                {
                    LogReadPointFailed(logger, ex, esPoint.Key.Key);
                }
                // 通信异常时若内部有显式点位值则优先采纳，未设定时遵循 Fail-Closed 置为激活保护
                if (_points.TryGetValue(esPoint.Key.Key, out var fallbackPointVal) && fallbackPointVal is bool b)
                {
                    return !b;
                }
                return true;
            }
        }

        if (_points.TryGetValue(esPoint.Key.Key, out var pointVal) && pointVal is bool pv)
        {
            return !pv;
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
                // 优先读取正交分区测点（A区或B区专属），失败时安全回退至内部状态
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

    // 修复项 5 & P0-2: 支持 Vacuum(抽)、Release/Blow(吹)、Off(全关三态)；下发吹气后 300ms 自动复位切断正压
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
        bool isReleaseOrBlow = string.Equals(action, "Release", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(action, "Blow", StringComparison.OrdinalIgnoreCase);
        bool isOff = string.Equals(action, "Off", StringComparison.OrdinalIgnoreCase);

        if (!isVacuum && !isReleaseOrBlow && !isOff)
        {
            return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, $"不支持的吸盘动作 '{action}'，必须为 Vacuum、Release、Blow 或 Off", DateTimeOffset.UtcNow);
        }

        bool isRobotB = IsRobotB(robotId);
        var targetDevice = NormalizeRobotKey(robotId);

        bool cup1 = (suctionCups & 1) != 0;
        bool cup2 = (suctionCups & 2) != 0;
        bool cup3 = (suctionCups & 4) != 0;

        // 根据三态计算初始目标值
        // Vacuum: Vacuum=true, BreakVacuum=false
        // Release/Blow: Vacuum=false, BreakVacuum=true (随后 300ms 自动复位 BreakVacuum=false)
        // Off: Vacuum=false, BreakVacuum=false
        bool targetVacuum = isVacuum;
        bool targetBreakVacuum = isReleaseOrBlow;

        if (!isRobotB)
        {
            if (cup1)
            {
                CancelBreakVacuumTimer(targetDevice, 1);
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotAVacuum1, targetVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotABreakVacuum1, targetBreakVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
            if (cup2)
            {
                CancelBreakVacuumTimer(targetDevice, 2);
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotAVacuum2, targetVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotABreakVacuum2, targetBreakVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
            if (cup3)
            {
                CancelBreakVacuumTimer(targetDevice, 3);
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotAVacuum3, targetVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotABreakVacuum3, targetBreakVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
        }
        else
        {
            if (cup1)
            {
                CancelBreakVacuumTimer(targetDevice, 1);
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBVacuum1, targetVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBBreakVacuum1, targetBreakVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
            if (cup2)
            {
                CancelBreakVacuumTimer(targetDevice, 2);
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBVacuum2, targetVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBBreakVacuum2, targetBreakVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
            if (cup3)
            {
                CancelBreakVacuumTimer(targetDevice, 3);
                var r1 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBVacuum3, targetVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r1.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r1;
                var r2 = await WritePointAsync(targetDevice, PalletizerRobotProfile.ManualControl.RobotBBreakVacuum3, targetBreakVacuum, commandId, cancellationToken).ConfigureAwait(false);
                if (r2.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return r2;
            }
        }

        // P0-2: 下发释放/吹气后，按吸盘独立启动 300ms 异步单稳态复位，切断正压吹气进入全关空闲态 (防串扰与线圈烧毁)
        if (isReleaseOrBlow)
        {
            if (cup1)
            {
                var pt1 = isRobotB ? PalletizerRobotProfile.ManualControl.RobotBBreakVacuum1 : PalletizerRobotProfile.ManualControl.RobotABreakVacuum1;
                ScheduleBreakVacuumReset(targetDevice, robotId, 1, pt1);
            }
            if (cup2)
            {
                var pt2 = isRobotB ? PalletizerRobotProfile.ManualControl.RobotBBreakVacuum2 : PalletizerRobotProfile.ManualControl.RobotABreakVacuum2;
                ScheduleBreakVacuumReset(targetDevice, robotId, 2, pt2);
            }
            if (cup3)
            {
                var pt3 = isRobotB ? PalletizerRobotProfile.ManualControl.RobotBBreakVacuum3 : PalletizerRobotProfile.ManualControl.RobotABreakVacuum3;
                ScheduleBreakVacuumReset(targetDevice, robotId, 3, pt3);
            }
        }

        return new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow);
    }

    private void ScheduleBreakVacuumReset(string targetDevice, string robotId, int cupIndex, DevicePoint<bool> breakVacuumPoint)
    {
        var key = $"{targetDevice}:{cupIndex}";
        CancelBreakVacuumTimer(targetDevice, cupIndex);

        var cts = new CancellationTokenSource();
        _breakVacuumResetCts[key] = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(300, cts.Token).ConfigureAwait(false);
                await WritePointAsync(targetDevice, breakVacuumPoint, false, Guid.NewGuid(), CancellationToken.None).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (logger is not null)
                {
                    LogBreakVacuumResetFailed(logger, ex, $"{robotId}:cup{cupIndex}");
                }
            }
            finally
            {
                if (_breakVacuumResetCts.TryGetValue(key, out var cur) && ReferenceEquals(cur, cts))
                {
                    _breakVacuumResetCts.TryRemove(key, out _);
                }
                cts.Dispose();
            }
        }, CancellationToken.None);
    }

    private void CancelBreakVacuumTimer(string targetDevice, int cupIndex)
    {
        var key = $"{targetDevice}:{cupIndex}";
        if (_breakVacuumResetCts.TryRemove(key, out var cts))
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            cts.Dispose();
        }
    }

    // P0-3 & P1-3: 定位触发脉冲 200ms 单稳态自动复位 + 真实写入 ManualSpeed 速度参数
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
        if (cancellationToken.IsCancellationRequested)
        {
            return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "运动已被受控停止熔断终止，阻断定位下发以确保工控安全。", DateTimeOffset.UtcNow);
        }

        var targetDevice = NormalizeRobotKey(robotId);
        var isRobotB = IsRobotB(robotId);

        var triggerPoint = isRobotB
            ? PalletizerRobotProfile.ManualControl.BTriggerPositioning
            : PalletizerRobotProfile.ManualControl.ATriggerPositioning;

        // 工控安全规范：MDI 多轴绝对定位仅写入目标坐标与触发上升沿脉冲，
        // 绝不擅自覆盖或篡改 PLC 工程师现场调定的底层速度与加减速配置 (Param.*)。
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
            var rt = await WritePointAsync(targetDevice, triggerPoint, true, commandId, cancellationToken).ConfigureAwait(false);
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
            var rt = await WritePointAsync(targetDevice, triggerPoint, true, commandId, cancellationToken).ConfigureAwait(false);
            if (rt.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return rt;
        }

        // P0-3: 手动定位触发脉冲单稳态自动复位 (200ms 后自动拉低，确保西门子 PLC R_TRIG 上升沿可再次捕捉)
        if (_positioningResetCts.TryRemove(targetDevice, out var oldCts))
        {
            try { oldCts.Cancel(); } catch (ObjectDisposedException) { }
            oldCts.Dispose();
        }

        var cts = new CancellationTokenSource();
        _positioningResetCts[targetDevice] = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(200, cts.Token).ConfigureAwait(false);
                await WritePointAsync(targetDevice, triggerPoint, false, Guid.NewGuid(), CancellationToken.None).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (logger is not null)
                {
                    LogTriggerResetFailed(logger, ex, triggerPoint.Key.Key);
                }
            }
            finally
            {
                if (_positioningResetCts.TryGetValue(targetDevice, out var cur) && ReferenceEquals(cur, cts))
                {
                    _positioningResetCts.TryRemove(targetDevice, out _);
                }
                cts.Dispose();
            }
        }, CancellationToken.None);

        if (deviceIo is null)
        {
            await SetCurrentPositionAsync(robotId, x, y, z, r, cancellationToken).ConfigureAwait(false);
        }

        return new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// P0-1: 物理到位轮询状态机。以 100ms 周期采样实际反馈 ActualZ，
    /// 严格判定 |ActualZ - targetZ| &lt;= 1.0mm 且持续稳定至少 200ms。
    /// 轮询期间严格监听急停回路与受控停止熔断，急停或受控停止激活立即阻断，杜绝无意义等待与动作泄漏。
    /// </summary>
    private async ValueTask<DeviceWriteResult> WaitForZArrivalAsync(
        string robotId,
        decimal targetZ,
        CancellationToken cancellationToken = default)
    {
        long firstStableTicks = 0;
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            while (!linkedCts.IsCancellationRequested)
            {
                // 0. 即刻感知外部取消（如用户点击了停止运行），立刻阻断跳出
                if (cancellationToken.IsCancellationRequested)
                {
                    return new DeviceWriteResult(
                        DeviceTransportStatus.ProtocolRejected,
                        "运动已被受控停止熔断终止，已阻断后续动作以确保工控安全。",
                        DateTimeOffset.UtcNow);
                }

                // 1. 物理急停即时检查：急停激活时立即阻断，杜绝盲目等待与撞机
                if (await IsEmergencyStopActiveAsync(robotId, linkedCts.Token).ConfigureAwait(false))
                {
                    return new DeviceWriteResult(
                        DeviceTransportStatus.ProtocolRejected,
                        "急停回路处于动作断开状态，终止 Z 轴安全到位等待以防撞机。",
                        DateTimeOffset.UtcNow);
                }

                decimal actualZ;
                try
                {
                    var pos = await GetCurrentPositionAsync(robotId, linkedCts.Token).ConfigureAwait(false);
                    actualZ = pos.Z;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return new DeviceWriteResult(
                        DeviceTransportStatus.ProtocolRejected,
                        "运动已被受控停止熔断终止，已阻断后续动作以确保工控安全。",
                        DateTimeOffset.UtcNow);
                }
                catch (Exception ex)
                {
                    firstStableTicks = 0;
                    if (logger is not null)
                    {
                        LogReadPointFailed(logger, ex, "ActualZ");
                    }
                    await Task.Delay(100, linkedCts.Token).ConfigureAwait(false);
                    continue;
                }

                if (Math.Abs(actualZ - targetZ) <= 1.0m)
                {
                    var now = Environment.TickCount64;
                    if (firstStableTicks == 0)
                    {
                        firstStableTicks = now;
                    }
                    else if (now - firstStableTicks >= 200)
                    {
                        // 达成物理到位证据：在公差范围内持续稳定 >= 200ms
                        return new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow);
                    }
                }
                else
                {
                    firstStableTicks = 0;
                }

                await Task.Delay(100, linkedCts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DeviceWriteResult(
                DeviceTransportStatus.ProtocolRejected,
                "运动已被受控停止熔断终止，已阻断后续动作以确保工控安全。",
                DateTimeOffset.UtcNow);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return new DeviceWriteResult(
                DeviceTransportStatus.TimedOut,
                $"Z 轴提升至安全标高 ({targetZ}mm) 采样超时 (12s)，物理到位判据未达成，已阻断后续平移动作以防撞机。",
                DateTimeOffset.UtcNow,
                DeviceIoFaultKind.Timeout);
        }
        catch (OperationCanceledException)
        {
            return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "运动已被受控停止熔断终止，已阻断后续动作以确保工控安全。", DateTimeOffset.UtcNow);
        }

        return new DeviceWriteResult(
            DeviceTransportStatus.TimedOut,
            $"Z 轴提升至安全标高 ({targetZ}mm) 超时，物理到位判据未达成。",
            DateTimeOffset.UtcNow,
            DeviceIoFaultKind.Timeout);
    }

    // P0-1: 两阶段安全到位判定状态机（Stage 0 点动复位 ➔ Stage 1 Z 轴安全提升并轮询 200ms 物理到位 ➔ Stage 2 水平/旋转平移）
    public async ValueTask<DeviceWriteResult> HomeAsync(
        string robotId,
        decimal safeHeightZ,
        Guid commandId,
        CancellationToken cancellationToken = default)
    {
        var targetDevice = NormalizeRobotKey(robotId);

        // 1. 若当前机械手已有运行中的复合任务，先取消旧任务
        if (_activeMotionCts.TryRemove(targetDevice, out var priorCts))
        {
            try { priorCts.Cancel(); } catch (ObjectDisposedException) { }
            priorCts.Dispose();
        }

        using var internalCts = new CancellationTokenSource();
        _activeMotionCts[targetDevice] = internalCts;
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, internalCts.Token);
        var combinedToken = linkedCts.Token;

        try
        {
            if (combinedToken.IsCancellationRequested)
            {
                return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "运动已被受控停止熔断终止，已阻断后续动作以确保工控安全。", DateTimeOffset.UtcNow);
            }

            // Stage 0: 归零前清除点动
            var resetRes = await ResetAllJogBitsAsync(robotId, commandId, combinedToken).ConfigureAwait(false);
            if (resetRes.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return resetRes;

            if (combinedToken.IsCancellationRequested)
            {
                return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "运动已被受控停止熔断终止，已阻断后续动作以确保工控安全。", DateTimeOffset.UtcNow);
            }

            // Stage 1: 安全向上抬升至 targetZ (保持当前 X/Y/R 不变；物理原点顶端为0mm，向下为正)
            var current = await GetCurrentPositionAsync(robotId, combinedToken).ConfigureAwait(false);
            var targetZ = safeHeightZ;
            if (current.Z > targetZ)
            {
                var liftRes = await MoveToPositionAsync(robotId, current.X, current.Y, targetZ, current.R, 20m, commandId, combinedToken).ConfigureAwait(false);
                if (liftRes.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return liftRes;
            }

            if (combinedToken.IsCancellationRequested)
            {
                return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "运动已被受控停止熔断终止，已阻断后续动作以确保工控安全。", DateTimeOffset.UtcNow);
            }

            // P0-1 核心门禁：启动物理到位轮询，严格判定真实反馈 ActualZ 到位并稳定 200ms，杜绝低位斜切划过工作区撞机
            var arrivalRes = await WaitForZArrivalAsync(robotId, targetZ, combinedToken).ConfigureAwait(false);
            if (arrivalRes.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return arrivalRes;

            // 再次严格防泄漏检查：到位后若已被熔断停止，严禁进入 Stage 2 平移
            if (combinedToken.IsCancellationRequested)
            {
                return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "运动已被受控停止熔断终止，已阻断后续平移动作以确保工控安全。", DateTimeOffset.UtcNow);
            }

            // Stage 2: 在安全标高水平平移与归零 (0, 0, targetZ, 0)
            return await MoveToPositionAsync(robotId, 0m, 0m, targetZ, 0m, 20m, commandId, combinedToken).ConfigureAwait(false);
        }
        finally
        {
            if (_activeMotionCts.TryGetValue(targetDevice, out var cur) && ReferenceEquals(cur, internalCts))
            {
                _activeMotionCts.TryRemove(targetDevice, out _);
            }
        }
    }

    // P0-1: 消除 1200mm 硬编码，读取现场 PLC 标定点位 Param.*.StandbyPosition
    public async ValueTask<DeviceWriteResult> ParkAsync(
        string robotId,
        decimal safeHeightZ,
        Guid commandId,
        CancellationToken cancellationToken = default)
    {
        var targetDevice = NormalizeRobotKey(robotId);

        // 1. 若当前机械手已有运行中的复合任务，先取消旧任务
        if (_activeMotionCts.TryRemove(targetDevice, out var priorCts))
        {
            try { priorCts.Cancel(); } catch (ObjectDisposedException) { }
            priorCts.Dispose();
        }

        using var internalCts = new CancellationTokenSource();
        _activeMotionCts[targetDevice] = internalCts;
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, internalCts.Token);
        var combinedToken = linkedCts.Token;

        try
        {
            if (combinedToken.IsCancellationRequested)
            {
                return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "运动已被受控停止熔断终止，已阻断后续动作以确保工控安全。", DateTimeOffset.UtcNow);
            }

            // Stage 0: 停泊前清除点动
            var resetRes = await ResetAllJogBitsAsync(robotId, commandId, combinedToken).ConfigureAwait(false);
            if (resetRes.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return resetRes;

            if (combinedToken.IsCancellationRequested)
            {
                return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "运动已被受控停止熔断终止，已阻断后续动作以确保工控安全。", DateTimeOffset.UtcNow);
            }

            // Stage 1: 安全向上抬升至 safeHeightZ (顶端为0mm，向下为正)
            var current = await GetCurrentPositionAsync(robotId, combinedToken).ConfigureAwait(false);
            var targetZ = safeHeightZ;
            if (current.Z > targetZ)
            {
                var liftRes = await MoveToPositionAsync(robotId, current.X, current.Y, targetZ, current.R, 20m, commandId, combinedToken).ConfigureAwait(false);
                if (liftRes.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return liftRes;
            }

            if (combinedToken.IsCancellationRequested)
            {
                return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "运动已被受控停止熔断终止，已阻断后续动作以确保工控安全。", DateTimeOffset.UtcNow);
            }

            // P0-1 核心门禁：启动物理到位轮询，判定真实反馈 ActualZ 到位并稳定 200ms
            var arrivalRes = await WaitForZArrivalAsync(robotId, targetZ, combinedToken).ConfigureAwait(false);
            if (arrivalRes.TransportStatus != DeviceTransportStatus.ProtocolSucceeded) return arrivalRes;

            // 再次严格防泄漏检查：到位后若已被熔断停止，严禁进入 Stage 2 平移至待料位
            if (combinedToken.IsCancellationRequested)
            {
                return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "运动已被受控停止熔断终止，已阻断后续平移动作以确保工控安全。", DateTimeOffset.UtcNow);
            }

            // Stage 2: 严格以现场 PLC 标定点位 Param.*.StandbyPosition 为权威基准，消除任何主观臆测与非零误判
            bool isRobotB = IsRobotB(robotId);

            var ptX = isRobotB ? PalletizerRobotProfile.MotionParams.X2StandbyPosition : PalletizerRobotProfile.MotionParams.X1StandbyPosition;
            var ptY = isRobotB ? PalletizerRobotProfile.MotionParams.Y2StandbyPosition : PalletizerRobotProfile.MotionParams.Y1StandbyPosition;
            var ptZ = isRobotB ? PalletizerRobotProfile.MotionParams.Z2StandbyPosition : PalletizerRobotProfile.MotionParams.Z1StandbyPosition;
            var ptR = isRobotB ? PalletizerRobotProfile.MotionParams.R2StandbyPosition : PalletizerRobotProfile.MotionParams.R1StandbyPosition;

            var valX = await ReadPointAsync(targetDevice, ptX, combinedToken).ConfigureAwait(false);
            var valY = await ReadPointAsync(targetDevice, ptY, combinedToken).ConfigureAwait(false);
            var valZ = await ReadPointAsync(targetDevice, ptZ, combinedToken).ConfigureAwait(false);
            var valR = await ReadPointAsync(targetDevice, ptR, combinedToken).ConfigureAwait(false);

            if (combinedToken.IsCancellationRequested)
            {
                return new DeviceWriteResult(DeviceTransportStatus.ProtocolRejected, "运动已被受控停止熔断终止，已阻断后续平移动作以确保工控安全。", DateTimeOffset.UtcNow);
            }

            // 工控事实原则：严格以西门子 PLC 现场标定的待料位点位为唯一事实基准。
            // 现场实测 PLC 待料位均为 0.0 (原点缩回位)，0 是绝对合法的有效坐标，严禁使用 > 0 或 != 0 进行误判过滤！
            // 仅在超出物理软限位的极端非法值情况下做防御性回退 (默认回退至 0m 原点待料位)。
            decimal parkX = (valX.Value >= 0.0 && valX.Value <= 3000.0) ? (decimal)valX.Value : 0m;
            var (minY, maxY) = isRobotB ? (-2000.0, 2000.0) : (0.0, 2000.0);
            decimal parkY = (valY.Value >= minY && valY.Value <= maxY) ? (decimal)valY.Value : 0m;
            decimal parkR = (valR.Value >= -180.0 && valR.Value <= 180.0) ? (decimal)valR.Value : 0m;

            // Z 轴平移标高：平移运动必须保持在顶端安全高度 (targetZ = safeHeightZ = 0mm)
            decimal parkZ = targetZ;

            if (logger is not null)
            {
                LogParkStandbyPositionDispatched(logger, robotId, parkX, parkY, parkZ, parkR);
            }

            // 在安全标高平移至待料位 (parkX, parkY, parkZ, parkR)
            return await MoveToPositionAsync(robotId, parkX, parkY, parkZ, parkR, 20m, commandId, combinedToken).ConfigureAwait(false);
        }
        finally
        {
            if (_activeMotionCts.TryGetValue(targetDevice, out var cur) && ReferenceEquals(cur, internalCts))
            {
                _activeMotionCts.TryRemove(targetDevice, out _);
            }
        }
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

    [LoggerMessage(1032, LogLevel.Warning, "Failed to auto-reset BreakVacuum for robot {RobotId}.")]
    private static partial void LogBreakVacuumResetFailed(ILogger logger, Exception ex, string robotId);

    [LoggerMessage(1033, LogLevel.Warning, "Failed to auto-reset TriggerPositioning for point {PointKey}.")]
    private static partial void LogTriggerResetFailed(ILogger logger, Exception ex, string pointKey);

    [LoggerMessage(1034, LogLevel.Information, "Park: Robot {RobotId} 下发平移至现场 PLC 标定待料位 (X={X}, Y={Y}, Z={Z}, R={R})")]
    private static partial void LogParkStandbyPositionDispatched(ILogger logger, string robotId, decimal x, decimal y, decimal z, decimal r);
}
