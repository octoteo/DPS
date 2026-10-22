using System.Collections.Concurrent;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

public sealed class PalletizerAlarmParserServiceTests
{
    private sealed class TestAlarmStore : IAlarmStore
    {
        public ConcurrentDictionary<string, AlarmRecord> Alarms { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask RaiseAsync(AlarmRecord alarm, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Alarms.AddOrUpdate(
                alarm.AlarmId,
                alarm,
                (_, existing) =>
                {
                    if (existing.State != AlarmStates.Reset)
                    {
                        return existing;
                    }
                    return existing with
                    {
                        Severity = alarm.Severity,
                        Message = alarm.Message,
                        Source = alarm.Source,
                        RaisedAt = alarm.RaisedAt,
                        AcknowledgedAt = null,
                        AcknowledgedBy = null,
                        ResetAt = null,
                        ResetBy = null,
                        State = AlarmStates.Active,
                        Version = existing.Version + 1,
                    };
                });
            return ValueTask.CompletedTask;
        }

        public ValueTask<AlarmRecord?> FindAsync(string alarmId, CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(Alarms.TryGetValue(alarmId, out var record) ? record : null);
        }

        public ValueTask<IReadOnlyList<AlarmRecord>> ListActiveAsync(int limit, CancellationToken cancellationToken)
        {
            var active = Alarms.Values
                .Where(a => a.State == AlarmStates.Active || a.State == AlarmStates.Acknowledged)
                .OrderByDescending(a => a.RaisedAt)
                .Take(limit)
                .ToList();
            return ValueTask.FromResult<IReadOnlyList<AlarmRecord>>(active);
        }

        public ValueTask UpdateAsync(AlarmRecord alarm, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Alarms[alarm.AlarmId] = alarm;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class MockDeviceChannel : IDeviceWriteChannel
    {
        private readonly ConcurrentDictionary<DevicePointKey, object?> _storage = new();

        public void SetPointValue<T>(DevicePoint<T> point, T value)
        {
            _storage[point.Key] = value;
        }

        public ValueTask<DeviceWriteResult> WritePointAsync<T>(
            string deviceId,
            DevicePoint<T> point,
            T value,
            Guid commandId,
            CancellationToken cancellationToken = default)
        {
            _storage[point.Key] = value;
            return ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));
        }

        public ValueTask<DeviceValue<T>> ReadPointAsync<T>(
            string deviceId,
            DevicePoint<T> point,
            CancellationToken cancellationToken = default)
        {
            if (_storage.TryGetValue(point.Key, out var val))
            {
                return ValueTask.FromResult(new DeviceValue<T>((T)val!, DeviceQuality.Good, DeviceFreshness.Fresh, null, DateTimeOffset.UtcNow, 1, 1, null));
            }
            return ValueTask.FromResult(new DeviceValue<T>(default!, DeviceQuality.Bad, DeviceFreshness.Stale, null, DateTimeOffset.UtcNow, 1, 1, null));
        }

        public ValueTask<DeviceWriteResult> ResetAllJogBitsAsync(string robotId, Guid commandId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));

        public ValueTask<bool> IsEmergencyStopActiveAsync(string robotId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        public ValueTask<(decimal X, decimal Y, decimal Z, decimal R)> GetCurrentPositionAsync(string robotId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult((1000m, 500m, 850m, 0m));

        public ValueTask SetCurrentPositionAsync(string robotId, decimal x, decimal y, decimal z, decimal r, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<DeviceWriteResult> SetSuctionAsync(string robotId, int suctionCups, string action, Guid commandId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));

        public ValueTask<DeviceWriteResult> MoveToPositionAsync(string robotId, decimal x, decimal y, decimal z, decimal r, decimal speed, Guid commandId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));

        public ValueTask<DeviceWriteResult> HomeAsync(string robotId, decimal safeHeightZ, Guid commandId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));

        public ValueTask<DeviceWriteResult> ParkAsync(string robotId, decimal safeHeightZ, Guid commandId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task ScanAlarms_WarningAlarms_AutoResetOnFallingEdge()
    {
        var channel = new MockDeviceChannel();
        var store = new TestAlarmStore();
        var clock = new RuntimeVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "ROBOT-01" });
        using var parser = new PalletizerAlarmParserService(
            channel, store, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        // 1. 上升沿：A区 Warning 报警触发 (WARN-A-05)
        var bitsRising = new bool[50];
        bitsRising[5] = true;
        channel.SetPointValue(PalletizerRobotProfile.Status.AWarningAlarms, bitsRising);
        await parser.ScanAlarmsAsync(CancellationToken.None);

        var alarmId = "ALM-PLC-A-WARNING-005";
        var raised = await store.FindAsync(alarmId, CancellationToken.None);
        Assert.NotNull(raised);
        Assert.Equal(AlarmStates.Active, raised.State);
        Assert.Equal("Warning", raised.Severity);

        // 2. 下降沿：Warning 报警随硬件低电平自动自愈归档
        var bitsFalling = new bool[50];
        channel.SetPointValue(PalletizerRobotProfile.Status.AWarningAlarms, bitsFalling);
        await parser.ScanAlarmsAsync(CancellationToken.None);

        var cleared = await store.FindAsync(alarmId, CancellationToken.None);
        Assert.NotNull(cleared);
        Assert.Equal(AlarmStates.Reset, cleared.State);
        Assert.Equal("PLC-HARDWARE-AUTO-CLEARED", cleared.ResetBy);
        Assert.Equal(2, cleared.Version);
    }

    [Fact]
    public async Task ScanAlarms_StopAlarms_AutoResetOnHardwareFallingEdge_AndReactivateOnNextRisingEdge()
    {
        var channel = new MockDeviceChannel();
        var store = new TestAlarmStore();
        var clock = new RuntimeVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "ROBOT-01" });
        using var parser = new PalletizerAlarmParserService(
            channel, store, clock, options, NullLogger<PalletizerAlarmParserService>.Instance);

        // 1. 上升沿：A区停机报警触发 (STOP-A-100)
        var bitsRising = new bool[101];
        bitsRising[100] = true;
        channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, bitsRising);
        await parser.ScanAlarmsAsync(CancellationToken.None);

        var alarmId = "ALM-PLC-A-STOP-100";
        var raised = await store.FindAsync(alarmId, CancellationToken.None);
        Assert.NotNull(raised);
        Assert.Equal(AlarmStates.Active, raised.State);
        Assert.Equal("Critical", raised.Severity);

        // 2. 下降沿：硬件电平恢复为 0，触发自动自愈归档
        var bitsFalling = new bool[101];
        channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, bitsFalling);
        await parser.ScanAlarmsAsync(CancellationToken.None);

        var cleared = await store.FindAsync(alarmId, CancellationToken.None);
        Assert.NotNull(cleared);
        Assert.Equal(AlarmStates.Reset, cleared.State);
        Assert.Equal("PLC-HARDWARE-AUTO-CLEARED", cleared.ResetBy);

        // 3. 再次发生同一点位故障（二次上升沿） -> 必须重新激活 (Reactivate)，防止生产失显
        channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, bitsRising);
        await parser.ScanAlarmsAsync(CancellationToken.None);

        var reactivated = await store.FindAsync(alarmId, CancellationToken.None);
        Assert.NotNull(reactivated);
        Assert.Equal(AlarmStates.Active, reactivated.State);
        Assert.True(reactivated.Version > cleared.Version);
        Assert.Null(reactivated.ResetAt);
        Assert.Null(reactivated.ResetBy);
    }
}
