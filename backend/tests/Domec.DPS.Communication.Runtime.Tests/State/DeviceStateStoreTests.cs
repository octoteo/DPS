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
        string pointKey = "Recipe.BoxLength",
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

        var entry = _store.GetEntry(Device, "Recipe.BoxLength");
        Assert.Equal(1.0, entry!.Value);
    }

    [Fact]
    public async Task UpdateRejectsNonMonotonicVersionWithinEpoch()
    {
        Assert.True(await _store.UpdateAsync(Change(epoch: 1, version: 5, 1.0)));
        Assert.False(await _store.UpdateAsync(Change(epoch: 1, version: 5, 2.0)), "重复 Version 必须被拒绝");
        Assert.False(await _store.UpdateAsync(Change(epoch: 1, version: 4, 3.0)), "回退 Version 必须被拒绝");

        Assert.Equal(1.0, _store.GetEntry(Device, "Recipe.BoxLength")!.Value);
    }

    [Fact]
    public async Task EpochAdvanceResetsVersionBaseline()
    {
        Assert.True(await _store.UpdateAsync(Change(epoch: 1, version: 100, 1.0)));
        Assert.True(await _store.UpdateAsync(Change(epoch: 2, version: 1, 2.0)), "新会话 Version 重新起算");

        var snapshot = _store.GetSnapshot(Device);
        Assert.Equal(2, snapshot.ConnectionEpoch);
        Assert.Equal(1, snapshot.LastVersion);
        Assert.Equal(2.0, snapshot.Points["Recipe.BoxLength"].Value);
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
        using var subscription = _store.Subscribe(Device, ["Recipe.BoxLength"]);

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
        using var speedSubscription = _store.Subscribe(Device, ["Recipe.BoxLength"]);
        using var otherDeviceSubscription = _store.Subscribe(new DeviceId("OTHER-01"), ["Recipe.BoxLength"]);

        await _store.UpdateAsync(Change(epoch: 1, version: 1, true, pointKey: "Status.Running"));
        await _store.UpdateAsync(Change(epoch: 1, version: 2, 9.9, pointKey: "Recipe.BoxLength"));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var received = await speedSubscription.Reader.ReadAsync(cts.Token);
        Assert.Equal("Recipe.BoxLength", received.Point.Key);
        Assert.Equal(9.9, received.Value);

        Assert.False(speedSubscription.Reader.TryRead(out _), "非订阅点位不得投递");
        Assert.False(otherDeviceSubscription.Reader.TryRead(out _), "其他设备的通知不得投递");
    }

    [Fact]
    public async Task MarkDeviceStale_MarksExistingPointsAsStaleAndPublishesChange()
    {
        using var subscription = _store.Subscribe(Device, ["Recipe.BoxLength"]);

        await _store.UpdateAsync(Change(epoch: 1, version: 1, 12.5, pointKey: "Recipe.BoxLength"));

        // 验证初态为 Fresh
        var initial = _store.GetEntry(Device, "Recipe.BoxLength");
        Assert.NotNull(initial);
        Assert.Equal(DeviceFreshness.Fresh, initial!.Freshness);
        Assert.Equal(12.5, initial.Value);
        Assert.Equal(ConveyorProfile.ProfileId.ToString(), initial.ProfileId);

        // 模拟断线发生时毫秒级失鲜标记
        var staleTime = DateTimeOffset.UtcNow;
        _store.MarkDeviceStale(Device, staleTime, "测试断线失鲜");

        // 验证内存快照已被更新为 Stale，严格保留真实物理采集时间，不篡改 ReceivedAt，且质量标为 Bad
        var stale = _store.GetEntry(Device, "Recipe.BoxLength");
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
        Assert.Equal("Recipe.BoxLength", staleChange.Point.Key);
        Assert.Equal(2, staleChange.Version);
    }

    [Fact]
    public async Task MarkDeviceStale_SealsEpoch_RejectsLateDataFromSameOrOlderEpoch()
    {
        // 1. 在 Epoch 1 接收正常数据
        await _store.UpdateAsync(Change(epoch: 1, version: 1, 10.0, pointKey: "Recipe.BoxLength"));
        var entry1 = _store.GetEntry(Device, "Recipe.BoxLength");
        Assert.Equal(DeviceFreshness.Fresh, entry1!.Freshness);

        // 2. 发生断线，显式失鲜并封存 Epoch 1
        _store.MarkDeviceStale(Device, DateTimeOffset.UtcNow, "断线失鲜封存", epoch: 1);
        var entryStale = _store.GetEntry(Device, "Recipe.BoxLength");
        Assert.Equal(DeviceFreshness.Stale, entryStale!.Freshness);

        // 3. 并发队列中旧 Epoch 1 的迟到数据（即使版本号更高为 99）到达，必须被严格拒绝
        var lateResult = await _store.UpdateAsync(Change(epoch: 1, version: 99, 99.0, pointKey: "Recipe.BoxLength"));
        Assert.False(lateResult, "已封存 Epoch 的迟到数据必须被丢弃");

        // 快照中点位保持 Stale 与原值，杜绝被洗白为 Fresh
        var entryAfterLate = _store.GetEntry(Device, "Recipe.BoxLength");
        Assert.Equal(DeviceFreshness.Stale, entryAfterLate!.Freshness);
        Assert.Equal(10.0, entryAfterLate.Value);

        // 4. 新会话重连成功，Epoch 2 数据到达，自动解封并成功写入
        var newSessionResult = await _store.UpdateAsync(Change(epoch: 2, version: 1, 20.0, pointKey: "Recipe.BoxLength"));
        Assert.True(newSessionResult, "新会话数据应正常被接收");

        var entryNew = _store.GetEntry(Device, "Recipe.BoxLength");
        Assert.Equal(DeviceFreshness.Fresh, entryNew!.Freshness);
        Assert.Equal(20.0, entryNew.Value);
    }

    [Fact]
    public async Task MarkDeviceStale_PartialSyncInNewEpoch_MarksOldPointsStale_RetainsNewPointsFresh()
    {
        // 1. 在 Epoch 1 接收 Recipe.BoxLength 和 Watchdog.RemoteHeartbeat 两个点位
        await _store.UpdateAsync(Change(epoch: 1, version: 1, 15.0, pointKey: "Recipe.BoxLength"));
        await _store.UpdateAsync(Change(epoch: 1, version: 2, true, pointKey: "Watchdog.RemoteHeartbeat"));

        // 2. 突发重连，进入 Epoch 2，但新连接仅部分同步（只有 Watchdog.RemoteHeartbeat 更新了，Recipe.BoxLength 尚未同步）
        await _store.UpdateAsync(Change(epoch: 2, version: 1, false, pointKey: "Watchdog.RemoteHeartbeat"));

        // 此时设备级 state.Epoch 为 2
        var snapshotBeforeStale = _store.GetSnapshot(Device);
        Assert.Equal(2, snapshotBeforeStale.ConnectionEpoch);
        Assert.Equal(DeviceFreshness.Fresh, snapshotBeforeStale.Points["Watchdog.RemoteHeartbeat"].Freshness);
        Assert.Equal(DeviceFreshness.Fresh, snapshotBeforeStale.Points["Recipe.BoxLength"].Freshness);

        // 3. 消费到 Epoch 1 的失鲜事件（如旧通道延迟报告断线或部分点位失鲜请求）
        _store.MarkDeviceStale(Device, DateTimeOffset.UtcNow, "Epoch 1 断线失鲜", epoch: 1);

        // 4. 断言：属于 Epoch 1 的 Recipe.BoxLength 必须被标记为 Stale/Bad，而属于 Epoch 2 的 Watchdog.RemoteHeartbeat 必须依然保持 Fresh/Good
        var speedEntry = _store.GetEntry(Device, "Recipe.BoxLength");
        Assert.NotNull(speedEntry);
        Assert.Equal(DeviceFreshness.Stale, speedEntry!.Freshness);
        Assert.Equal(DeviceQuality.Bad, speedEntry.Quality);
        Assert.Equal(1, speedEntry.ConnectionEpoch);

        var runningEntry = _store.GetEntry(Device, "Watchdog.RemoteHeartbeat");
        Assert.NotNull(runningEntry);
        Assert.Equal(DeviceFreshness.Fresh, runningEntry!.Freshness);
        Assert.Equal(DeviceQuality.Good, runningEntry.Quality);
        Assert.Equal(2, runningEntry.ConnectionEpoch);

        // 5. 续传断言（验证 P1 缺陷彻底根除）：
        // 旧代际（Epoch 1）失鲜严禁推进当前/新代际（Epoch 2）的入站版本基线（LastVersion）。
        // 随后的合法恢复同步数据（如 Recipe.BoxLength 在 Epoch 2 同步恢复，version: 2）必须被成功接收，绝不可被误判为版本回退或重复而拒绝。
        var speedResumed = await _store.UpdateAsync(Change(epoch: 2, version: 2, 25.0, pointKey: "Recipe.BoxLength"));
        Assert.True(speedResumed, "新代际合法续传数据必须成功接收，不得被旧代际失鲜污染的版本基线拒绝");

        var speedAfterResume = _store.GetEntry(Device, "Recipe.BoxLength");
        Assert.NotNull(speedAfterResume);
        Assert.Equal(DeviceFreshness.Fresh, speedAfterResume!.Freshness);
        Assert.Equal(DeviceQuality.Good, speedAfterResume.Quality);
        Assert.Equal(2, speedAfterResume.ConnectionEpoch);
        Assert.Equal(2, speedAfterResume.Version);
        Assert.Equal(25.0, speedAfterResume.Value);

        var snapshotAfterResume = _store.GetSnapshot(Device);
        Assert.Equal(2, snapshotAfterResume.ConnectionEpoch);
        Assert.Equal(2, snapshotAfterResume.LastVersion);
        Assert.Equal(DeviceFreshness.Fresh, snapshotAfterResume.Points["Recipe.BoxLength"].Freshness);
        Assert.Equal(DeviceFreshness.Fresh, snapshotAfterResume.Points["Watchdog.RemoteHeartbeat"].Freshness);
    }

    [Fact]
    public async Task MarkDeviceStale_OldEpochStaleWithManyPoints_DoesNotPolluteNewEpochVersionBaseline_AcceptsLegitimateUpdates()
    {
        // 探针全场景复现与防护断言：模拟 28 个点位的工业设备场景
        // 1. 在 Epoch 1 接收 28 个点位的初始数据（版本 1..28）
        for (var i = 1; i <= 28; i++)
        {
            await _store.UpdateAsync(Change(epoch: 1, version: i, (double)i, pointKey: $"Point_{i}"));
        }

        // 2. 重连进入 Epoch 2，首条同步点位 Point_1 成功入库（版本 29）
        var firstSyncResult = await _store.UpdateAsync(Change(epoch: 2, version: 29, 100.0, pointKey: "Point_1"));
        Assert.True(firstSyncResult);

        var snapshotBeforeStale = _store.GetSnapshot(Device);
        Assert.Equal(2, snapshotBeforeStale.ConnectionEpoch);
        Assert.Equal(29, snapshotBeforeStale.LastVersion);

        // 3. 消费到迟到的 Epoch 1 断线失鲜事件（剩余 27 个旧点位被标记为 Stale）
        _store.MarkDeviceStale(Device, DateTimeOffset.UtcNow, "迟到的 Epoch 1 断线失鲜", epoch: 1);

        // 断言：Store 的 LastVersion 必须严格保持在 29，严禁被 27 个旧点位失鲜推进到 56！
        var snapshotAfterStale = _store.GetSnapshot(Device);
        Assert.Equal(2, snapshotAfterStale.ConnectionEpoch);
        Assert.Equal(29, snapshotAfterStale.LastVersion);

        // 4. Epoch 2 后续 27 个点位的合法同步数据（版本 30..56）陆续到达，必须全量被接收，绝不得被拒绝！
        for (var i = 2; i <= 28; i++)
        {
            var syncVersion = 28 + i; // 30..56
            var updateResult = await _store.UpdateAsync(Change(epoch: 2, version: syncVersion, 100.0 + i, pointKey: $"Point_{i}"));
            Assert.True(updateResult, $"点位 Point_{i} 的版本 {syncVersion} 必须被合法接收");
        }

        // 5. 断言：最终快照中 28 个点位全量为 Fresh/Good，无任何残留 Stale 点位
        var finalSnapshot = _store.GetSnapshot(Device);
        Assert.Equal(2, finalSnapshot.ConnectionEpoch);
        Assert.Equal(56, finalSnapshot.LastVersion);
        Assert.Equal(28, finalSnapshot.Points.Count);
        Assert.All(finalSnapshot.Points.Values, entry =>
        {
            Assert.Equal(DeviceFreshness.Fresh, entry.Freshness);
            Assert.Equal(DeviceQuality.Good, entry.Quality);
            Assert.Equal(2, entry.ConnectionEpoch);
        });
    }

    [Fact]
    public async Task MarkDeviceStale_CurrentEpochStaleBeforeReconnect_DoesNotPolluteVersionBaseline_AcceptsSubsequentEpochUpdates()
    {
        // 覆盖在真实生产环境中最普遍的时序：断线失鲜事件在重连建立前即已到达 Store 处理
        // 1. 在 Epoch 1 接收 28 个点位的初始数据（版本 1..28）
        for (var i = 1; i <= 28; i++)
        {
            await _store.UpdateAsync(Change(epoch: 1, version: i, (double)i, pointKey: $"Point_{i}"));
        }

        var snapshotBeforeStale = _store.GetSnapshot(Device);
        Assert.Equal(1, snapshotBeforeStale.ConnectionEpoch);
        Assert.Equal(28, snapshotBeforeStale.LastVersion);

        // 2. 在重连前触发当前 Epoch 1 的断线失鲜
        _store.MarkDeviceStale(Device, DateTimeOffset.UtcNow, "当前 Epoch 1 断线失鲜", epoch: 1);

        // 断言：Store 的 LastVersion 必须严格保持在 28，坚决不可被 28 个点位失鲜推进到 56！
        var snapshotAfterStale = _store.GetSnapshot(Device);
        Assert.Equal(1, snapshotAfterStale.ConnectionEpoch);
        Assert.Equal(28, snapshotAfterStale.LastVersion);

        // 点位本身版本单调递增为 i + 1（例如 Point_1 为 2，Point_28 为 29）
        Assert.Equal(2, snapshotAfterStale.Points["Point_1"].Version);
        Assert.Equal(29, snapshotAfterStale.Points["Point_28"].Version);

        // 3. 重连进入 Epoch 2，后续 28 个点位数据（版本 29..56）全部合法到达
        for (var i = 1; i <= 28; i++)
        {
            var syncVersion = 28 + i; // 29..56
            var updateResult = await _store.UpdateAsync(Change(epoch: 2, version: syncVersion, 200.0 + i, pointKey: $"Point_{i}"));
            Assert.True(updateResult, $"重连后点位 Point_{i} 的版本 {syncVersion} 必须被合法接收");
        }

        // 4. 断言：最终 28 个点位全部恢复为 Fresh/Good，LastVersion 准确对齐 56
        var finalSnapshot = _store.GetSnapshot(Device);
        Assert.Equal(2, finalSnapshot.ConnectionEpoch);
        Assert.Equal(56, finalSnapshot.LastVersion);
        Assert.Equal(28, finalSnapshot.Points.Count);
        Assert.All(finalSnapshot.Points.Values, entry =>
        {
            Assert.Equal(DeviceFreshness.Fresh, entry.Freshness);
            Assert.Equal(DeviceQuality.Good, entry.Quality);
            Assert.Equal(2, entry.ConnectionEpoch);
        });
    }

    [Fact]
    public async Task MarkDeviceStale_FlappingEpochsWithoutData_RetainsMonotonicityAndAcceptsFutureData()
    {
        // 覆盖极端网络抖动边界：连续代际跳跃且中间代际未同步任何数据即断线
        // 1. Epoch 1 接收 10 个点位数据（版本 1..10）
        for (var i = 1; i <= 10; i++)
        {
            await _store.UpdateAsync(Change(epoch: 1, version: i, (double)i, pointKey: $"Point_{i}"));
        }

        // 2. Epoch 1 断线失鲜
        _store.MarkDeviceStale(Device, DateTimeOffset.UtcNow, "Epoch 1 断线", epoch: 1);
        Assert.Equal(10, _store.GetSnapshot(Device).LastVersion);

        // 3. 突发重连至 Epoch 2，但尚未接收任何点位数据网络立即又中断，触发 Epoch 2 失鲜
        _store.MarkDeviceStale(Device, DateTimeOffset.UtcNow, "Epoch 2 空数据断线", epoch: 2);
        Assert.Equal(10, _store.GetSnapshot(Device).LastVersion);

        // 4. 重连至 Epoch 3，10 个点位正常同步（版本 11..20）
        for (var i = 1; i <= 10; i++)
        {
            var updateResult = await _store.UpdateAsync(Change(epoch: 3, version: 10 + i, 300.0 + i, pointKey: $"Point_{i}"));
            Assert.True(updateResult, $"Epoch 3 点位 Point_{i} 必须成功接收");
        }

        var finalSnapshot = _store.GetSnapshot(Device);
        Assert.Equal(3, finalSnapshot.ConnectionEpoch);
        Assert.Equal(20, finalSnapshot.LastVersion);
        Assert.All(finalSnapshot.Points.Values, entry =>
        {
            Assert.Equal(DeviceFreshness.Fresh, entry.Freshness);
            Assert.Equal(3, entry.ConnectionEpoch);
        });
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
            new DevicePointKey(ConveyorProfile.ProfileId, "Recipe.BoxLength"),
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
