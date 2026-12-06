using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Bindings;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Communication.Runtime.Io;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Communication.Runtime.State;
using Domec.DPS.Communication.Runtime.Tests.Fakes;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using DeviceRuntimeState = Domec.DPS.Communication.Runtime.Runtime.DeviceRuntimeState;

namespace Domec.DPS.Communication.Runtime.Tests.Io;

/// <summary>
/// IDeviceIo 缓存读取与失鲜防护单测（验证 P1 缺陷防线：失鲜缓存绝对禁止返回 Good/Fresh）。
/// </summary>
public sealed class DeviceIoServiceTests : IAsyncLifetime, IDisposable
{
    private readonly FakeProtocolDriver _driver = new();
    private readonly InMemoryDeviceLedgerSource _ledger = new();
    private readonly InMemoryCommunicationProfileSource _profiles = new();
    private readonly DeviceRuntimeRegistry _registry = new();
    private readonly DeviceStateStore _store = new(TimeProvider.System, NullLogger<DeviceStateStore>.Instance);
    private readonly DeviceRuntimeOptions _options = new()
    {
        ReconnectMinMs = 1,
        ReconnectMaxMs = 4,
        MaxConsecutiveReconnects = 2,
        SyncTimeoutMs = 1000,
    };
    private DeviceRuntimeHost _host = null!;
    private DeviceIoService _service = null!;
    private static readonly DeviceId Device = TestKit.ConveyorId;
    private static readonly DevicePoint<float> BoxLengthPoint = ConveyorProfile.Recipe.BoxLength;

    public async Task InitializeAsync()
    {
        _profiles.RegisterBindingProfile(TestKit.ConveyorFakeBinding());
        _profiles.RegisterConnectionProfile("Conveyor.V1.Fake.Connection", TestKit.ConnectionProfile());
        _profiles.RegisterTimingProfile("Conveyor.V1.Fake.Timing", new TimingProfile(null, null, null, 200, 1, 4));

        var compiler = new BindingCompiler(new ProtocolDriverRegistry([_driver]));
        var catalog = DeviceCatalog.Empty(compiler, _profiles);
        // 缓存用例自行写入快照，后台设备只写独立的宿主存储。
        _service = new DeviceIoService(_registry, _store, TimeProvider.System);
        _host = new DeviceRuntimeHost(
            _ledger,
            catalog,
            new ProtocolDriverRegistry([_driver]),
            _registry,
            new DeviceStateStore(TimeProvider.System, NullLogger<DeviceStateStore>.Instance),
            Options.Create(_options),
            TimeProvider.System,
            NullLogger<DeviceRuntimeHost>.Instance,
            NullLoggerFactory.Instance,
            startupReadyTimeout: TimeSpan.FromSeconds(5));

        _ledger.SetEntries([TestKit.LedgerEntry(Device)]);
        await _host.StartAsync(CancellationToken.None);

        await TestKit.WaitForAsync(
            () => _registry.ActivationOrder.Length == 1 &&
                  _registry.ActivationOrder.All(runtime => runtime.State is DeviceRuntimeState.Ready or DeviceRuntimeState.Degraded),
            context: "设备进入 Ready");
    }

    public async Task DisposeAsync()
    {
        await _host.StopAsync(CancellationToken.None);
        _host.Dispose();
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task ReadFromCache_WhenEntryIsStale_ThrowsStaleFaultKind_NeverReturnsGoodFresh()
    {
        var snapshot = _store.GetSnapshot(Device);
        var currentEpoch = snapshot.ConnectionEpoch;
        var nextVersion = snapshot.LastVersion + 1;

        // 1. 写入初态点位快照
        var updated = await _store.UpdateAsync(new DeviceChange(
            Device,
            BoxLengthPoint.Key,
            12.5f,
            DeviceQuality.Good,
            DeviceFreshness.Fresh,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            currentEpoch,
            nextVersion));
        Assert.True(updated, "初态快照应写入成功");

        // 验证初态正常读取
        var freshRead = await _service.ReadAsync(Device, BoxLengthPoint, new DeviceIoOptions { ReadMode = ReadMode.CacheOnly }, CancellationToken.None);
        Assert.Equal(12.5f, freshRead.Value);
        Assert.Equal(DeviceFreshness.Fresh, freshRead.Freshness);
        Assert.Equal(DeviceQuality.Good, freshRead.Quality);

        // 2. 模拟断线失鲜标记
        _store.MarkDeviceStale(Device, DateTimeOffset.UtcNow, "测试断线失鲜", epoch: currentEpoch);

        // 3. 通过 IDeviceIo 缓存读取，必须坚决抛出 Stale 异常，绝不能因为时间差小而洗白为 Good/Fresh
        var exception = await Assert.ThrowsAsync<DeviceIoException>(() =>
            _service.ReadAsync(Device, BoxLengthPoint, new DeviceIoOptions { ReadMode = ReadMode.CacheOnly }, CancellationToken.None).AsTask());

        Assert.Equal(DeviceIoFaultKind.Stale, exception.FaultKind);
        Assert.Contains("失鲜状态", exception.Message);
    }

    [Fact]
    public async Task ReadFromCache_WhenEntryIsFresh_ReturnsValidGoodValue()
    {
        var snapshot = _store.GetSnapshot(Device);
        var currentEpoch = snapshot.ConnectionEpoch;
        var nextVersion = snapshot.LastVersion + 1;
        var now = DateTimeOffset.UtcNow;

        var updated = await _store.UpdateAsync(new DeviceChange(
            Device,
            BoxLengthPoint.Key,
            25.0f,
            DeviceQuality.Good,
            DeviceFreshness.Fresh,
            now,
            now,
            currentEpoch,
            nextVersion));
        Assert.True(updated, "初态快照应写入成功");

        var result = await _service.ReadAsync(Device, BoxLengthPoint, new DeviceIoOptions { ReadMode = ReadMode.CacheOnly }, CancellationToken.None);

        Assert.Equal(25.0f, result.Value);
        Assert.Equal(DeviceQuality.Good, result.Quality);
        Assert.Equal(DeviceFreshness.Fresh, result.Freshness);
    }
}
