using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.State;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Communication.Runtime.Tests.State;

public sealed class DeviceStateStoreTests
{
    private readonly DeviceStateStore _store = new(TimeProvider.System, NullLogger<DeviceStateStore>.Instance);
    private static readonly DeviceId Device = new("CONV-01");

    private static DeviceChange Change(
        long epoch,
        long version,
        object? value,
        string pointKey = "Speed",
        DeviceQuality quality = DeviceQuality.Good) =>
        new(
            Device,
            new DevicePointKey(ConveyorProfile.ProfileId, pointKey),
            value,
            quality,
            DeviceFreshness.Fresh,
            SourceTimestamp: DateTimeOffset.UtcNow,
            ReceivedAt: DateTimeOffset.UtcNow,
            epoch,
            version);

    [Fact]
    public async Task UpdateRejectsOlderEpoch()
    {
        Assert.True(await _store.UpdateAsync(Change(epoch: 2, version: 1, 1.0)));
        Assert.False(await _store.UpdateAsync(Change(epoch: 1, version: 5, 2.0)), "旧 Epoch 必须被拒绝（文档 #23）");

        var entry = _store.GetEntry(Device, "Speed");
        Assert.Equal(1.0, entry!.Value);
    }

    [Fact]
    public async Task UpdateRejectsNonMonotonicVersionWithinEpoch()
    {
        Assert.True(await _store.UpdateAsync(Change(epoch: 1, version: 5, 1.0)));
        Assert.False(await _store.UpdateAsync(Change(epoch: 1, version: 5, 2.0)), "重复 Version 必须被拒绝");
        Assert.False(await _store.UpdateAsync(Change(epoch: 1, version: 4, 3.0)), "回退 Version 必须被拒绝");

        Assert.Equal(1.0, _store.GetEntry(Device, "Speed")!.Value);
    }

    [Fact]
    public async Task EpochAdvanceResetsVersionBaseline()
    {
        Assert.True(await _store.UpdateAsync(Change(epoch: 1, version: 100, 1.0)));
        Assert.True(await _store.UpdateAsync(Change(epoch: 2, version: 1, 2.0)), "新会话 Version 重新起算");

        var snapshot = _store.GetSnapshot(Device);
        Assert.Equal(2, snapshot.ConnectionEpoch);
        Assert.Equal(1, snapshot.LastVersion);
        Assert.Equal(2.0, snapshot.Points["Speed"].Value);
    }

    [Fact]
    public void GetSnapshotReturnsEmptyForUnknownDevice()
    {
        var snapshot = _store.GetSnapshot(new DeviceId("UNKNOWN-99"));

        Assert.Empty(snapshot.Points);
        Assert.Equal(0, snapshot.ConnectionEpoch);
    }

    [Fact]
    public async Task SlowSubscriberDropsOldestAndKeepsLatest()
    {
        using var subscription = _store.Subscribe(Device, ["Speed"]);

        // 灌入 300 条更新（订阅通道容量 128）：慢消费者不读取。
        for (var version = 1; version <= 300; version++)
        {
            await _store.UpdateAsync(Change(epoch: 1, version, version));
        }

        await TestKit.WaitForAsync(() => subscription.DroppedCount > 0, context: "慢订阅者触发丢弃计数");

        var received = new List<DeviceChange>();
        while (subscription.Reader.TryRead(out var change))
        {
            received.Add(change);
        }

        Assert.True(received.Count <= 128, $"订阅通道容量 128，实际收到 {received.Count}");
        // 必须保留最新一条（300）。
        Assert.Equal(300, received[^1].Version);
        // 必须丢弃最旧通知：首条不早于第 173 版（300-128+1）。
        Assert.True(received[0].Version >= 300 - 128 + 1, $"首条为第 {received[0].Version} 版，未正确丢旧");
        Assert.True(_store.DroppedTotal > 0);
    }

    [Fact]
    public async Task SubscribeFiltersByDeviceAndPoint()
    {
        using var speedSubscription = _store.Subscribe(Device, ["Speed"]);
        using var otherDeviceSubscription = _store.Subscribe(new DeviceId("OTHER-01"), ["Speed"]);

        await _store.UpdateAsync(Change(epoch: 1, version: 1, true, pointKey: "Status.Running"));
        await _store.UpdateAsync(Change(epoch: 1, version: 2, 9.9, pointKey: "Speed"));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var received = await speedSubscription.Reader.ReadAsync(cts.Token);
        Assert.Equal("Speed", received.Point.Key);
        Assert.Equal(9.9, received.Value);

        Assert.False(speedSubscription.Reader.TryRead(out _), "非订阅点位不得投递");
        Assert.False(otherDeviceSubscription.Reader.TryRead(out _), "其他设备的通知不得投递");
    }

    [Fact]
    public async Task MarkDeviceStale_MarksExistingPointsAsStaleAndPublishesChange()
    {
        using var subscription = _store.Subscribe(Device, ["Speed"]);

        await _store.UpdateAsync(Change(epoch: 1, version: 1, 12.5, pointKey: "Speed"));

        // 验证初态为 Fresh
        var initial = _store.GetEntry(Device, "Speed");
        Assert.NotNull(initial);
        Assert.Equal(DeviceFreshness.Fresh, initial!.Freshness);
        Assert.Equal(12.5, initial.Value);
        Assert.Equal(ConveyorProfile.ProfileId.ToString(), initial.ProfileId);

        // 模拟断线发生时毫秒级失鲜标记
        var staleTime = DateTimeOffset.UtcNow;
        _store.MarkDeviceStale(Device, staleTime, "测试断线失鲜");

        // 验证内存快照已被更新为 Stale，严格保留真实物理采集时间，不篡改 ReceivedAt，且质量标为 Bad
        var stale = _store.GetEntry(Device, "Speed");
        Assert.NotNull(stale);
        Assert.Equal(DeviceFreshness.Stale, stale!.Freshness);
        Assert.Equal(DeviceQuality.Bad, stale.Quality);
        Assert.Equal(initial.ReceivedAt, stale.ReceivedAt);
        Assert.Equal(2, stale.Version); // Version 单调递增
        Assert.Equal(12.5, stale.Value); // 保留最后值

        // 验证订阅者收到失鲜通知
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var initialChange = await subscription.Reader.ReadAsync(cts.Token);
        Assert.Equal(DeviceFreshness.Fresh, initialChange.Freshness);

        var staleChange = await subscription.Reader.ReadAsync(cts.Token);
        Assert.Equal(DeviceFreshness.Stale, staleChange.Freshness);
        Assert.Equal(DeviceQuality.Bad, staleChange.Quality);
        Assert.Equal(ConveyorProfile.ProfileId.ToString(), staleChange.Point.ProfileId);
        Assert.Equal("Speed", staleChange.Point.Key);
        Assert.Equal(2, staleChange.Version);
    }

    [Fact]
    public async Task MarkDeviceStale_SealsEpoch_RejectsLateDataFromSameOrOlderEpoch()
    {
        // 1. 在 Epoch 1 接收正常数据
        await _store.UpdateAsync(Change(epoch: 1, version: 1, 10.0, pointKey: "Speed"));
        var entry1 = _store.GetEntry(Device, "Speed");
        Assert.Equal(DeviceFreshness.Fresh, entry1!.Freshness);

        // 2. 发生断线，显式失鲜并封存 Epoch 1
        _store.MarkDeviceStale(Device, DateTimeOffset.UtcNow, "断线失鲜封存", epoch: 1);
        var entryStale = _store.GetEntry(Device, "Speed");
        Assert.Equal(DeviceFreshness.Stale, entryStale!.Freshness);

        // 3. 并发队列中旧 Epoch 1 的迟到数据（即使版本号更高为 99）到达，必须被严格拒绝
        var lateResult = await _store.UpdateAsync(Change(epoch: 1, version: 99, 99.0, pointKey: "Speed"));
        Assert.False(lateResult, "已封存 Epoch 的迟到数据必须被丢弃");

        // 快照中点位保持 Stale 与原值，杜绝被洗白为 Fresh
        var entryAfterLate = _store.GetEntry(Device, "Speed");
        Assert.Equal(DeviceFreshness.Stale, entryAfterLate!.Freshness);
        Assert.Equal(10.0, entryAfterLate.Value);

        // 4. 新会话重连成功，Epoch 2 数据到达，自动解封并成功写入
        var newSessionResult = await _store.UpdateAsync(Change(epoch: 2, version: 1, 20.0, pointKey: "Speed"));
        Assert.True(newSessionResult, "新会话数据应正常被接收");

        var entryNew = _store.GetEntry(Device, "Speed");
        Assert.Equal(DeviceFreshness.Fresh, entryNew!.Freshness);
        Assert.Equal(20.0, entryNew.Value);
    }

    [Fact]
    public async Task MarkDeviceStale_PartialSyncInNewEpoch_MarksOldPointsStale_RetainsNewPointsFresh()
    {
        // 1. 在 Epoch 1 接收 Speed 和 Status.Running 两个点位
        await _store.UpdateAsync(Change(epoch: 1, version: 1, 15.0, pointKey: "Speed"));
        await _store.UpdateAsync(Change(epoch: 1, version: 2, true, pointKey: "Status.Running"));

        // 2. 突发重连，进入 Epoch 2，但新连接仅部分同步（只有 Status.Running 更新了，Speed 尚未同步）
        await _store.UpdateAsync(Change(epoch: 2, version: 1, false, pointKey: "Status.Running"));

        // 此时设备级 state.Epoch 为 2
        var snapshotBeforeStale = _store.GetSnapshot(Device);
        Assert.Equal(2, snapshotBeforeStale.ConnectionEpoch);
        Assert.Equal(DeviceFreshness.Fresh, snapshotBeforeStale.Points["Status.Running"].Freshness);
        Assert.Equal(DeviceFreshness.Fresh, snapshotBeforeStale.Points["Speed"].Freshness);

        // 3. 消费到 Epoch 1 的失鲜事件（如旧通道延迟报告断线或部分点位失鲜请求）
        _store.MarkDeviceStale(Device, DateTimeOffset.UtcNow, "Epoch 1 断线失鲜", epoch: 1);

        // 4. 断言：属于 Epoch 1 的 Speed 必须被标记为 Stale/Bad，而属于 Epoch 2 的 Status.Running 必须依然保持 Fresh/Good
        var speedEntry = _store.GetEntry(Device, "Speed");
        Assert.NotNull(speedEntry);
        Assert.Equal(DeviceFreshness.Stale, speedEntry!.Freshness);
        Assert.Equal(DeviceQuality.Bad, speedEntry.Quality);
        Assert.Equal(1, speedEntry.ConnectionEpoch);

        var runningEntry = _store.GetEntry(Device, "Status.Running");
        Assert.NotNull(runningEntry);
        Assert.Equal(DeviceFreshness.Fresh, runningEntry!.Freshness);
        Assert.Equal(DeviceQuality.Good, runningEntry.Quality);
        Assert.Equal(2, runningEntry.ConnectionEpoch);
    }

    [Fact]
    public async Task MarkDeviceStale_BeforeAnyDataReceived_SealsEpoch_RejectsLateData()
    {
        var freshDevice = new DeviceId("CONV-EMPTY");

        // 1. 设备刚建连（Epoch 1），但在任何点位数据送达 store 之前发生断线
        _store.MarkDeviceStale(freshDevice, DateTimeOffset.UtcNow, "建连未收数即断线", epoch: 1);

        // 2. 管道中排队的迟到 Epoch 1 数据到达 store
        var lateChange = new DeviceChange(
            freshDevice,
            new DevicePointKey(ConveyorProfile.ProfileId, "Speed"),
            100.0,
            DeviceQuality.Good,
            DeviceFreshness.Fresh,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            ConnectionEpoch: 1,
            Version: 1);

        var updateResult = await _store.UpdateAsync(lateChange);

        // 3. 断言：封存的 Epoch 1 必须生效，迟到数据坚决被丢弃，快照中点位为空
        Assert.False(updateResult, "首次缓存建立前封存的代际也必须拦截同代际迟到数据");
        var snapshot = _store.GetSnapshot(freshDevice);
        Assert.Empty(snapshot.Points);
    }

    [Fact]
    public void MarkDeviceStale_UnknownDevice_DoesNotThrow()
    {
        var unknownDevice = new DeviceId("UNKNOWN-PLC");
        _store.MarkDeviceStale(unknownDevice, DateTimeOffset.UtcNow, "断线");
        var snapshot = _store.GetSnapshot(unknownDevice);
        Assert.Empty(snapshot.Points);
    }
}
