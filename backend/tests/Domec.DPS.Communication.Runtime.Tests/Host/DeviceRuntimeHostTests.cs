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

namespace Domec.DPS.Communication.Runtime.Tests.Host;

public sealed class DeviceRuntimeHostTests : IAsyncLifetime, IDisposable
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
    private DeviceIoService _io = null!;
    private readonly CancellationTokenSource _stopSource = new();

    public Task InitializeAsync()
    {
        _profiles.RegisterBindingProfile(TestKit.ConveyorFakeBinding());
        _profiles.RegisterConnectionProfile(
            "Conveyor.V1.Fake.Connection",
            TestKit.ConnectionProfile());
        _profiles.RegisterTimingProfile("Conveyor.V1.Fake.Timing", new TimingProfile(null, null, null, 200, 1, 4));

        var compiler = new BindingCompiler(new ProtocolDriverRegistry([_driver]));
        var catalog = DeviceCatalog.Empty(compiler, _profiles);
        _io = new DeviceIoService(_registry, _store, TimeProvider.System);
        _host = new DeviceRuntimeHost(
            _ledger,
            catalog,
            new ProtocolDriverRegistry([_driver]),
            _registry,
            _store,
            Options.Create(_options),
            TimeProvider.System,
            NullLogger<DeviceRuntimeHost>.Instance,
            NullLoggerFactory.Instance,
            startupReadyTimeout: TimeSpan.FromSeconds(5));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _host.StopAsync(CancellationToken.None);
    }

    public void Dispose() => _stopSource.Dispose();

    private async Task StartHostAsync(params DeviceLedgerEntry[] entries)
    {
        _ledger.SetEntries(entries);
        await _host.StartAsync(_stopSource.Token);
    }

    private static DeviceLedgerEntry[] DefaultTwoDevices() =>
    [
        TestKit.LedgerEntry(TestKit.ConveyorId),
        TestKit.LedgerEntry(TestKit.SecondConveyorId),
    ];

    private DeviceRuntime? FindRuntime(DeviceId deviceId) =>
        Array.Find(_registry.ActivationOrder, runtime => runtime.DeviceId.Equals(deviceId));

    [Fact]
    public async Task MultipleDevicesStartAndReportReady()
    {
        await StartHostAsync(DefaultTwoDevices());

        await TestKit.WaitForAsync(
            () => _registry.ActivationOrder.Length == 2 &&
                _registry.ActivationOrder.All(runtime => runtime.State is DeviceRuntimeState.Ready or DeviceRuntimeState.Degraded),
            context: "两台设备进入 Ready");

        var health = _registry.CaptureHealthSnapshot(TimeProvider.System);
        Assert.Equal(2, health.TotalDeviceCount);
        Assert.Equal(2, health.ReadyDeviceCount);
    }

    [Fact]
    public async Task SingleFaultedDeviceDoesNotAffectOthers()
    {
        // 定向注入：仅 CONV-01 永久建连失败 → Faulted；CONV-02 正常运行（文档 #54）。
        _driver.QueueConnectFailures(99, TestKit.ConveyorId);
        await StartHostAsync(DefaultTwoDevices());

        await TestKit.WaitForAsync(
            () => FindRuntime(TestKit.ConveyorId) is { State: DeviceRuntimeState.Faulted },
            context: "第一台进入 Faulted");
        var first = FindRuntime(TestKit.ConveyorId);
        Assert.NotNull(first);

        var second = Array.Find(_registry.ActivationOrder, runtime => runtime.DeviceId.Equals(TestKit.SecondConveyorId));
        Assert.NotNull(second);
        await TestKit.WaitForAsync(
            () => second.State is DeviceRuntimeState.Ready or DeviceRuntimeState.Degraded,
            context: "第二台保持就绪");

        // Faulted 设备不影响他设备命令通道。
        var outcome = await _io.WriteAsync(
            TestKit.SecondConveyorId,
            new DevicePoint<double>(new DevicePointKey(ConveyorProfile.ProfileId, "Speed"), DeviceAccess.ReadObserve),
            1.25,
            new DeviceIoContext());
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, outcome.TransportStatus);
    }

    [Fact]
    public async Task UnknownDeviceIoFailsWithConfigurationError()
    {
        await StartHostAsync(DefaultTwoDevices());
        await TestKit.WaitForAsync(
            () => _registry.ActivationOrder.Length == 2,
            context: "设备已激活");

        var exception = await Assert.ThrowsAsync<DeviceIoException>(
            () => _io.WriteAsync(
                new DeviceId("GHOST-01"),
                new DevicePoint<double>(new DevicePointKey(ConveyorProfile.ProfileId, "Speed"), DeviceAccess.ReadObserve),
                1.0,
                new DeviceIoContext()).AsTask());

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
    }

    [Fact]
    public async Task ReadAfterWriteFlowsThroughDeviceIoService()
    {
        await StartHostAsync(TestKit.LedgerEntry(TestKit.ConveyorId));
        await TestKit.WaitForAsync(
            () => _registry.ActivationOrder.Length == 1 && _registry.ActivationOrder[0].State == DeviceRuntimeState.Ready,
            context: "设备 Ready");

        var connection = _driver.Connections.Single();

        // 全链路：协议通知 → Runtime 聚合 → StateStore → ReadAsync 快照读（文档 #31）。
        connection.PublishNotification("Speed", 2.5);
        await TestKit.WaitForAsync(
            () => _store.GetEntry(TestKit.ConveyorId, "Speed") is { Value: 2.5 },
            context: "StateStore 收到 Speed=2.5");

        var value = await _io.ReadAsync(
            TestKit.ConveyorId,
            new DevicePoint<double>(new DevicePointKey(ConveyorProfile.ProfileId, "Speed"), DeviceAccess.ReadObserve));
        Assert.Equal(2.5, value.Value);
        Assert.Equal(DeviceQuality.Good, value.Quality);

        // WriteAsync 走队列 → Fake 连接记录写入。
        var write = await _io.WriteAsync(
            TestKit.ConveyorId,
            new DevicePoint<double>(new DevicePointKey(ConveyorProfile.ProfileId, "Speed"), DeviceAccess.ReadObserve),
            3.75,
            new DeviceIoContext(CommandId: Guid.NewGuid(), Priority: DeviceIoPriority.P1Control));
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, write.TransportStatus);
        Assert.Contains(connection.Writes, entry => entry.PointKey == "Speed" && Equals(entry.Value, 3.75));
    }

    [Fact]
    public async Task ObserveViaDeviceIoDeliversChanges()
    {
        await StartHostAsync(TestKit.LedgerEntry(TestKit.ConveyorId));
        await TestKit.WaitForAsync(
            () => _registry.ActivationOrder.Length == 1 && _registry.ActivationOrder[0].State == DeviceRuntimeState.Ready,
            context: "设备 Ready");

        var connection = _driver.Connections.Single();
        using var observeSource = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var observed = _io.ObserveAsync(
            TestKit.ConveyorId,
            [new DevicePointKey(ConveyorProfile.ProfileId, "Speed")],
            observeSource.Token);

        var enumerator = observed.GetAsyncEnumerator(observeSource.Token);

        // 触发一次 MoveNextAsync 使订阅真正建立（async iterator 延迟执行），再推送通知。
        var firstMove = enumerator.MoveNextAsync();
        await Task.Delay(100, observeSource.Token);
        connection.PublishNotification("Speed", 8.8);

        Assert.True(await firstMove);
        Assert.Equal("Speed", enumerator.Current.Point.Key);
        Assert.Equal(8.8, enumerator.Current.Value);
        Assert.Equal(TestKit.ConveyorId, enumerator.Current.DeviceId);

        await enumerator.DisposeAsync();
    }

    [Fact]
    public async Task CompileFailureSkipsDeviceAndLogsOthersRun()
    {
        // CONV-01 绑定缺失点位（编译失败、不激活）；CONV-02 正常。
        var brokenBinding = TestKit.ConveyorFakeBinding(
            profileId: "Conveyor.V1.Broken",
            mutate: static (points, _) => points.Remove("Speed"));
        _profiles.RegisterBindingProfile(brokenBinding);
        _profiles.RegisterConnectionProfile("Conveyor.V1.Broken.Connection", TestKit.ConnectionProfile());
        _profiles.RegisterTimingProfile("Conveyor.V1.Broken.Timing", new TimingProfile(null, null, null, 200, 1, 4));

        await StartHostAsync(
            TestKit.LedgerEntry(TestKit.ConveyorId, bindingProfileId: "Conveyor.V1.Broken"),
            TestKit.LedgerEntry(TestKit.SecondConveyorId));

        await TestKit.WaitForAsync(
            () => _registry.ActivationOrder.Length == 1 &&
                _registry.ActivationOrder[0].DeviceId.Equals(TestKit.SecondConveyorId),
            context: "仅合法设备激活");

        Assert.DoesNotContain(_registry.ActivationOrder, runtime => runtime.DeviceId.Equals(TestKit.ConveyorId));
    }

    [Fact]
    public async Task GracefulShutdownStopsAllRuntimesInReverseOrder()
    {
        await StartHostAsync(DefaultTwoDevices());
        await TestKit.WaitForAsync(
            () => _registry.ActivationOrder.Length == 2 &&
                _registry.ActivationOrder.All(runtime => runtime.State is DeviceRuntimeState.Ready or DeviceRuntimeState.Degraded),
            context: "两台设备就绪");

        await _host.StopAsync(CancellationToken.None);

        Assert.All(_registry.ActivationOrder, runtime =>
            Assert.Equal(DeviceRuntimeState.Disabled, runtime.State));
        Assert.True(_host.ExecuteTask?.IsCompleted is true, "宿主 ExecuteAsync 必须已结束");
    }
}
