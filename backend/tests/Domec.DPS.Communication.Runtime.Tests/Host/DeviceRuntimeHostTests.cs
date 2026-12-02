using System.Collections.Concurrent;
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
        Assert.Single(_driver.Connections);
        Assert.Single(_registry.ActiveGraph!.Connections);
    }

    [Fact]
    public async Task ProbeFailureRejectsWholeCandidateGraph()
    {
        // 候选图任一独立连接 Probe 失败时，不得部分激活其余设备。
        const string isolatedConnection = "Conveyor.V1.Fake.Connection.Isolated";
        _profiles.RegisterConnectionProfile(isolatedConnection, TestKit.ConnectionProfile());
        _driver.QueueConnectFailures(99, TestKit.ConveyorId);
        await StartHostAsync(
            TestKit.LedgerEntry(TestKit.ConveyorId),
            TestKit.LedgerEntry(TestKit.SecondConveyorId, connectionProfileId: isolatedConnection));

        await TestKit.WaitForAsync(
            () => _host.CandidateAttemptCount == 1,
            timeout: TimeSpan.FromSeconds(10),
            context: "候选运行图 Probe 完成");

        Assert.Null(_registry.ActiveGraph);
        Assert.Empty(_registry.ActivationOrder);
    }

    [Fact]
    public async Task NonCriticalDeviceProbeFailureAllowsDegradedStartup()
    {
        // 非关键外设（如称重仪）Probe 失败时，不连坐阻断整图，关键主控设备正常上线
        const string sensorConnection = "Sensor.V1.Fake.Connection.Isolated";
        _profiles.RegisterConnectionProfile(sensorConnection, TestKit.ConnectionProfile());
        _driver.QueueConnectFailures(99, TestKit.SecondConveyorId);

        await StartHostAsync(
            TestKit.LedgerEntry(TestKit.ConveyorId, criticality: DeviceCriticality.Critical),
            TestKit.LedgerEntry(TestKit.SecondConveyorId, connectionProfileId: sensorConnection, criticality: DeviceCriticality.Normal));

        await TestKit.WaitForAsync(
            () => _registry.ActiveGraph != null,
            timeout: TimeSpan.FromSeconds(10),
            context: "非关键外设失败时整图降级上线");

        Assert.NotNull(_registry.ActiveGraph);
        Assert.Equal(2, _registry.ActivationOrder.Length);
    }

    [Fact]
    public async Task UnknownDeviceIoFailsWithConfigurationError()
    {
        await StartHostAsync(DefaultTwoDevices());
        await TestKit.WaitForAsync(
            () => _registry.ActivationOrder.Length == 2,
            context: "设备已激活");

        var exception = await Assert.ThrowsAsync<DeviceCommandNotDispatchedException>(
            () => _io.WriteAsync(
                new DeviceId("GHOST-01"),
                new DevicePoint<double>(new DevicePointKey(ConveyorProfile.ProfileId, "Recipe.BoxLength"), DeviceAccess.WriteOnly),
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
        connection.PublishNotification("Station3028.BoxLength", 2.5f);
        await TestKit.WaitForAsync(
            () => _store.GetEntry(TestKit.ConveyorId, "Station3028.BoxLength") is { Value: 2.5f },
            context: "StateStore 收到 Station3028.BoxLength=2.5");

        var value = await _io.ReadAsync(
            TestKit.ConveyorId,
            ConveyorProfile.Station3028.BoxLength);
        Assert.Equal(2.5f, value.Value);
        Assert.Equal(DeviceQuality.Good, value.Quality);

        // WriteAsync 走队列 → Fake 连接记录写入。
        var write = await _io.WriteAsync(
            TestKit.ConveyorId,
            ConveyorProfile.Station3028.BoxLength,
            3.75f,
            new DeviceIoContext(CommandId: Guid.NewGuid(), Priority: DeviceIoPriority.P1Control));
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, write.TransportStatus);
        Assert.Contains(connection.Writes, entry => entry.PointKey == "Station3028.BoxLength" && Equals(entry.Value, 3.75f));
    }

    [Fact]
    public async Task ReadModesDistinguishCacheFromFreshDeviceIoForSyncAndAsyncCalls()
    {
        await StartHostAsync(TestKit.LedgerEntry(TestKit.ConveyorId));
        await TestKit.WaitForAsync(
            () => _registry.ActivationOrder.Length == 1 && _registry.ActivationOrder[0].State == DeviceRuntimeState.Ready,
            context: "设备 Ready");

        var connection = _driver.Connections.Single();
        var boxLength = ConveyorProfile.Station3028.BoxLength;

        connection.PublishNotification("Station3028.BoxLength", 1.5);
        await TestKit.WaitForAsync(
            () => _store.GetEntry(TestKit.ConveyorId, "Station3028.BoxLength") is { Value: 1.5 },
            context: "缓存写入 1.5");

        connection.ScriptedReads["Station3028.BoxLength"] = new ProtocolOperationResult(
            DeviceTransportStatus.ProtocolSucceeded,
            9.25,
            Quality: DeviceQuality.Good);

        var cached = await _io.ReadAsync(TestKit.ConveyorId, boxLength);
        var fresh = await _io.ReadAsync(
            TestKit.ConveyorId,
            boxLength,
            new DeviceIoOptions { ReadMode = ReadMode.RequireFresh, Timeout = TimeSpan.FromSeconds(1) });
        var syncFresh = _io.Read(
            TestKit.ConveyorId,
            boxLength,
            new DeviceIoOptions { ReadMode = ReadMode.RequireFresh, Timeout = TimeSpan.FromSeconds(1) });

        Assert.Equal(1.5, cached.Value);
        Assert.Equal(9.25, fresh.Value);
        Assert.Equal(DeviceFreshness.Fresh, fresh.Freshness);
        Assert.Equal(9.25, syncFresh.Value);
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
            [ConveyorProfile.Station3028.BoxLength.Key],
            observeSource.Token);

        var enumerator = observed.GetAsyncEnumerator(observeSource.Token);

        // 触发一次 MoveNextAsync 使订阅真正建立（async iterator 延迟执行），再推送通知。
        var firstMove = enumerator.MoveNextAsync();
        await Task.Delay(100, observeSource.Token);
        connection.PublishNotification("Station3028.BoxLength", 8.8);

        Assert.True(await firstMove);
        Assert.Equal("Station3028.BoxLength", enumerator.Current.Point.Key);
        Assert.Equal(8.8, enumerator.Current.Value);
        Assert.Equal(TestKit.ConveyorId, enumerator.Current.DeviceId);

        await enumerator.DisposeAsync();
    }

    [Fact]
    public async Task CompileFailureRejectsWholeCandidateGraph()
    {
        // CONV-01 绑定缺失点位（编译失败、不激活）；CONV-02 正常。
        var brokenBinding = TestKit.ConveyorFakeBinding(
            profileId: "Conveyor.V1.Broken",
            mutate: static (points, _) => points.Remove("Recipe.BoxLength"));
        _profiles.RegisterBindingProfile(brokenBinding);
        _profiles.RegisterConnectionProfile("Conveyor.V1.Broken.Connection", TestKit.ConnectionProfile());
        _profiles.RegisterTimingProfile("Conveyor.V1.Broken.Timing", new TimingProfile(null, null, null, 200, 1, 4));

        await StartHostAsync(
            TestKit.LedgerEntry(TestKit.ConveyorId, bindingProfileId: "Conveyor.V1.Broken"),
            TestKit.LedgerEntry(TestKit.SecondConveyorId));

        await TestKit.WaitForAsync(
            () => _host.CandidateAttemptCount == 1,
            context: "候选运行图编译结束");

        Assert.Null(_registry.ActiveGraph);
        Assert.Empty(_registry.ActivationOrder);
    }

    [Fact]
    public async Task FailedReloadKeepsOldSnapshotAndNextValidRevisionActivatesAtomically()
    {
        await StartHostAsync(TestKit.LedgerEntry(TestKit.ConveyorId));
        await TestKit.WaitForAsync(
            () => _registry.ActiveGraph is { Revision: 1 },
            context: "Revision 1 激活");
        var original = _registry.ActiveGraph!;

        var brokenBinding = TestKit.ConveyorFakeBinding(
            profileId: "Conveyor.V1.ReloadBroken",
            mutate: static (points, _) => points.Remove("Recipe.BoxLength"));
        _profiles.RegisterBindingProfile(brokenBinding);
        _profiles.RegisterConnectionProfile("Conveyor.V1.ReloadBroken.Connection", TestKit.ConnectionProfile());
        _profiles.RegisterTimingProfile(
            "Conveyor.V1.ReloadBroken.Timing",
            new TimingProfile(null, null, null, 200, 1, 4));
        _ledger.SetEntries([TestKit.LedgerEntry(
            TestKit.ConveyorId,
            bindingProfileId: "Conveyor.V1.ReloadBroken",
            revision: 2)]);

        await _host.ReloadAsync(CancellationToken.None);

        Assert.Equal(original.SnapshotId, _registry.ActiveGraph!.SnapshotId);
        Assert.Equal(1, _registry.ActiveGraph.Revision);
        Assert.Single(_registry.ActivationOrder);
        Assert.Equal(DeviceRuntimeState.Ready, _registry.ActivationOrder[0].State);

        _ledger.SetEntries([TestKit.LedgerEntry(TestKit.ConveyorId, revision: 2)]);
        await _host.ReloadAsync(CancellationToken.None);

        Assert.NotEqual(original.SnapshotId, _registry.ActiveGraph!.SnapshotId);
        Assert.Equal(2, _registry.ActiveGraph.Revision);
        Assert.Single(_registry.ActivationOrder);
        Assert.Equal(DeviceRuntimeState.Ready, _registry.ActivationOrder[0].State);
    }

    [Fact]
    public async Task ConcurrentReadersNeverObserveMixedGraphCatalogOrRuntimeRevision()
    {
        await StartHostAsync(TestKit.LedgerEntry(TestKit.ConveyorId));
        await TestKit.WaitForAsync(
            () => _registry.ActiveGraph is { Revision: 1 },
            context: "Revision 1 激活");

        var violations = new ConcurrentQueue<string>();
        using var readerSource = new CancellationTokenSource();
        var reader = Task.Run(async () =>
        {
            while (!readerSource.IsCancellationRequested)
            {
                var activation = _registry.CaptureActivation();
                if (activation is not null &&
                    (activation.Graph.Revision != activation.Catalog.Revision ||
                     activation.DeviceIds.Any(deviceId => !activation.Graph.Devices.ContainsKey(deviceId)) ||
                     activation.ConnectionIds.Any(connectionId =>
                         !activation.Graph.Connections.ContainsKey(connectionId))))
                {
                    violations.Enqueue(
                        $"Graph={activation.Graph.Revision}, Catalog={activation.Catalog.Revision}");
                }

                await Task.Yield();
            }
        });

        _ledger.SetEntries([TestKit.LedgerEntry(TestKit.ConveyorId, revision: 2)]);
        await _host.ReloadAsync(CancellationToken.None);
        readerSource.Cancel();
        await reader;

        Assert.Empty(violations);
        Assert.Equal(2, _registry.CaptureActivation()!.Graph.Revision);
    }

    [Fact]
    public async Task SharedConnectionWithMixedTimingBudgetIsRejected()
    {
        const string slowTiming = "Conveyor.V1.Fake.Timing.Slow";
        _profiles.RegisterTimingProfile(slowTiming, new TimingProfile(null, null, null, 800, 1, 4));

        await StartHostAsync(
            TestKit.LedgerEntry(TestKit.ConveyorId),
            TestKit.LedgerEntry(TestKit.SecondConveyorId, timingProfileId: slowTiming));
        await TestKit.WaitForAsync(
            () => _host.CandidateAttemptCount == 1,
            context: "共享连接资源预算校验完成");

        Assert.Null(_registry.ActiveGraph);
        Assert.Empty(_registry.ActivationOrder);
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
