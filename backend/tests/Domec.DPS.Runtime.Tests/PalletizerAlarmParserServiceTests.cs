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
            Alarms.TryAdd(alarm.AlarmId, alarm);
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
    public async Task ScanAlarms_RisingAndFallingEdge_SynchronizesStoreCorrectly()
    {
        // 1. Arrange
        var channel = new MockDeviceChannel();
        var store = new TestAlarmStore();
        var clock = new RuntimeVersionClock();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "ROBOT-01" });
        using var parser = new PalletizerAlarmParserService(
            channel,
            store,
            clock,
            options,
            NullLogger<PalletizerAlarmParserService>.Instance);

        // 2. 模拟上升沿：A区第 100 位停机报警触发 (STOP-A-100)
        var bitsRising = new bool[101];
        bitsRising[100] = true;
        channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, bitsRising);

        await parser.ScanAlarmsAsync(CancellationToken.None);

        // 3. 验证上升沿：已持久化至 store，状态为 Active，版本为 1
        var alarmId = "ALM-PLC-A-STOP-100";
        var raisedAlarm = await store.FindAsync(alarmId, CancellationToken.None);
        Assert.NotNull(raisedAlarm);
        Assert.Equal("STOP-A-100", raisedAlarm.Code);
        Assert.Equal("Critical", raisedAlarm.Severity);
        Assert.Equal(AlarmStates.Active, raisedAlarm.State);
        Assert.Equal(1, raisedAlarm.Version);

        var activeList = await store.ListActiveAsync(50, CancellationToken.None);
        Assert.Single(activeList);
        Assert.Equal("STOP-A-100", activeList[0].Code);

        // 4. 模拟下降沿：10秒后 PLC 硬件点位全区恢复为 false (0)
        var bitsFalling = new bool[101]; // 全 false
        channel.SetPointValue(PalletizerRobotProfile.Status.AStopAlarms, bitsFalling);

        await parser.ScanAlarmsAsync(CancellationToken.None);

        // 5. 验证下降沿：持久层 store 必须自动同步推进为 Reset 终态，从活动快照消失！
        var clearedAlarm = await store.FindAsync(alarmId, CancellationToken.None);
        Assert.NotNull(clearedAlarm);
        Assert.Equal(AlarmStates.Reset, clearedAlarm.State);
        Assert.Equal("PLC-HARDWARE-AUTO-CLEARED", clearedAlarm.ResetBy);
        Assert.Equal(2, clearedAlarm.Version);

        // 活动快照必须为空，彻底解除死锁！
        var activeAfterFalling = await store.ListActiveAsync(50, CancellationToken.None);
        Assert.Empty(activeAfterFalling);
    }
}
