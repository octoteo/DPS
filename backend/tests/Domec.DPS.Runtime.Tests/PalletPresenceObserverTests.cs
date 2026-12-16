using System.Reflection;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// 针对**真实** <see cref="PalletPresenceObserver"/> 的行为测试。
///
/// 存在理由（Why）：审查指出此前只覆盖了领域写入边界（PalletStation.SetPalletPresence），
/// 完全没有覆盖观察器本身的读取、质量判断与命令提交逻辑。而这些恰恰是「读不到 ≠ 无托盘」
/// 这条安全约束的实现位置——一旦写错，通信抖动就会把现场已放的托盘误清。
///
/// 本测试通过 <c>SynchronizeOnceAsync</c> 驱动真实观察器，断言：
/// 1. PLC 读到 true 且状态为 false → 提交一条在位同步命令；
/// 2. 读值与已持久化状态一致 → 不提交任何命令（避免刷爆命令台账）；
/// 3. 质量非 Good → 不提交命令，保留既有事实；
/// 4. 读取抛异常 → 不提交命令，且不影响其余工位；
/// 5. 工位非空闲（Active）→ 不提交命令（在位语义由作业流程主导）。
/// </summary>
public sealed class PalletPresenceObserverTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 8, 0, 0, TimeSpan.Zero);

    /// <summary>可编程的 IDeviceIo 替身：按点位键返回预设值或抛出预设异常。</summary>
    private sealed class StubDeviceIo : IDeviceIo
    {
        public Dictionary<string, object> Values { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, DeviceQuality> Qualities { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, DeviceFreshness> Freshnesses { get; } = new(StringComparer.Ordinal);
        public HashSet<string> ThrowingPoints { get; } = new(StringComparer.Ordinal);
        public List<string> ReadPointKeys { get; } = [];

        public void SetStatus(string stationId, bool value)
        {
            var key = PalletStationIndexMap.GetPalletStatusesPoint().Key.Key;
            if (!Values.TryGetValue(key, out var raw) || raw is not bool[] statuses)
            {
                statuses = new bool[PalletStationIndexMap.MatrixLength];
                Values[key] = statuses;
            }

            statuses[PalletStationIndexMap.GetIndex(stationId)] = value;
        }

        public DeviceValue<T> Read<T>(
            DeviceId device, DevicePoint<T> point, DeviceIoOptions? options = null,
            CancellationToken cancellationToken = default) =>
            ReadAsync(device, point, options ?? DeviceIoOptions.Default, cancellationToken)
                .AsTask().GetAwaiter().GetResult();

        public ValueTask<DeviceValue<T>> ReadAsync<T>(
            DeviceId device, DevicePoint<T> point, CancellationToken cancellationToken = default) =>
            ReadAsync(device, point, DeviceIoOptions.Default, cancellationToken);

        public ValueTask<DeviceValue<T>> ReadAsync<T>(
            DeviceId device, DevicePoint<T> point, DeviceIoOptions options,
            CancellationToken cancellationToken = default)
        {
            var key = point.Key.Key;
            ReadPointKeys.Add(key);

            if (ThrowingPoints.Contains(key))
            {
                throw new DeviceIoException(DeviceIoFaultKind.Disconnected, "模拟通信中断");
            }

            object? raw = Values.TryGetValue(key, out var stored) ? stored : default(T);
            var quality = Qualities.TryGetValue(key, out var q) ? q : DeviceQuality.Good;
            var freshness = Freshnesses.TryGetValue(key, out var f) ? f : DeviceFreshness.Fresh;
            var typed = raw is T value ? value : default;

            return ValueTask.FromResult(new DeviceValue<T>(
                typed, quality, freshness, Now, Now, 1, 1, null));
        }

        public DeviceWriteResult Write<T>(
            DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context,
            DeviceIoOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<DeviceWriteResult> WriteAsync<T>(
            DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<DeviceWriteResult> WriteAsync<T>(
            DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context,
            DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IDisposable Observe(
            DeviceId device, IReadOnlyCollection<DevicePointKey> points,
            Action<DeviceChange> callback, DeviceIoOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<DeviceChange> ObserveAsync(
            DeviceId device, IReadOnlyCollection<DevicePointKey> points,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<DeviceChange> ObserveAsync(
            DeviceId device, IReadOnlyCollection<DevicePointKey> points,
            DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public DeviceInvokeResult<TResponse> Invoke<TRequest, TResponse>(
            DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request,
            DeviceIoContext context, DeviceIoOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
            DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request,
            DeviceIoContext context, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
            DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request,
            DeviceIoContext context, DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>记录提交命令的协调器替身。</summary>
    private sealed class RecordingCoordinator : IProductionCoordinator
    {
        public List<CommandSubmission> Submissions { get; } = [];

        public ValueTask<CommandReceipt> SubmitAsync(CommandSubmission submission, CancellationToken cancellationToken)
        {
            Submissions.Add(submission);
            return ValueTask.FromResult(new CommandReceipt(
                submission.CommandId, submission.CorrelationId, ProductionCommandStatus.Accepted, Now, 1, false));
        }

        public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<ProductionCommand?>(null);

        public ValueTask<CommandExecutionResult> ExecuteCommandAsync(Guid commandId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask RecordOutcomeAsync(Guid commandId, CommandExecutionResult result, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask RecordSideEffectResultAsync(SideEffectDispatchResult result, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    /// <summary>固定返回一组工位投影的仓储替身。</summary>
    private sealed class StubProductionRepository(params PalletStation[] stations) : IProductionRepository
    {
        public ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PalletStation>>(stations);

        public ValueTask<PalletStation?> FindPalletStationAsync(string palletStationId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<PalletStation?>(stations.FirstOrDefault(
                station => string.Equals(station.Id, palletStationId, StringComparison.OrdinalIgnoreCase)));

        public ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<PalletCycle?>(null);

        public ValueTask<PalletCyclePage> ReadCompletedPalletCyclesAsync(int page, int pageSize, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new PalletCyclePage([], page, pageSize, 0, []));

        public ValueTask RegisterPalletStationAsync(PalletStation station, Application.Runtime.RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask StartPalletCycleAsync(PalletStation station, long expectedStateVersion, Application.Runtime.RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask UpdatePalletStationAsync(PalletStation station, long expectedStateVersion, Application.Runtime.RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    private static PalletStation CreateStation(string id, bool isPresent, bool enabled = true, int? plcIndex = null) =>
        PalletStation.Rehydrate(
            id,
            PalletStationState.Empty,
            stateVersion: 5,
            currentCycle: null,
            blockedReason: null,
            createdAt: Now,
            updatedAt: Now,
            configuration: new PalletStationConfiguration(
                PalletRouteDomain.Upper,
                "A区",
                DisplayOrder: 1,
                PlcIndex: plcIndex ?? PalletStationIndexMap.GetIndex(id),
                IsEnabled: enabled,
                PalletDispatchMode.Auto,
                LockedMaterialCode: null,
                PalletId: Guid.Parse("01920000-0000-7000-8000-000000000101")),
            isPalletPresent: isPresent);

    private static PalletPresenceObserver CreateObserver(
        StubDeviceIo deviceIo,
        RecordingCoordinator coordinator,
        StubProductionRepository repository,
        IPalletPresenceObservationStore? observationStore = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo>(deviceIo);
        services.AddSingleton<IProductionRepository>(repository);
        var provider = services.BuildServiceProvider();

        return new PalletPresenceObserver(
            provider,
            coordinator,
            Options.Create(new InspectionRuntimeOptions()),
            NullLogger<PalletPresenceObserver>.Instance,
            TimeProvider.System,
            observationStore);
    }

    private static Task RunOnceAsync(PalletPresenceObserver observer) =>
        (Task)observer.GetType()
            .GetMethod("SynchronizeOnceAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(observer, [CancellationToken.None])!;

    [Fact]
    public async Task RisingPresenceSubmitsSyncCommand()
    {
        var deviceIo = new StubDeviceIo();
        deviceIo.SetStatus("A101", true);
        var coordinator = new RecordingCoordinator();
        var observer = CreateObserver(deviceIo, coordinator, new StubProductionRepository(CreateStation("A101", false)));

        await RunOnceAsync(observer);

        var submission = Assert.Single(coordinator.Submissions);
        Assert.Equal(CommandTypes.StationSetPalletPresence, submission.CommandType);
        Assert.Equal(5, submission.ExpectedVersion);
        Assert.Contains("A101", submission.PayloadJson, StringComparison.Ordinal);
        Assert.Contains("true", submission.PayloadJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnchangedPresenceSubmitsNothing()
    {
        var deviceIo = new StubDeviceIo();
        deviceIo.SetStatus("A101", true);
        var coordinator = new RecordingCoordinator();
        var observer = CreateObserver(deviceIo, coordinator, new StubProductionRepository(CreateStation("A101", true)));

        await RunOnceAsync(observer);

        Assert.Empty(coordinator.Submissions);
    }

    [Fact]
    public async Task BadQualityDoesNotClearExistingPresence()
    {
        // 通信抖动导致质量不合格时，绝不能把「读不到」当成「无托盘」。
        var deviceIo = new StubDeviceIo();
        var key = PalletStationIndexMap.GetPalletStatusesPoint().Key.Key;
        deviceIo.SetStatus("A101", false);
        deviceIo.Qualities[key] = DeviceQuality.Bad;
        var coordinator = new RecordingCoordinator();
        var observer = CreateObserver(deviceIo, coordinator, new StubProductionRepository(CreateStation("A101", true)));

        await RunOnceAsync(observer);

        Assert.Empty(coordinator.Submissions);
    }

    [Fact]
    public async Task ReadFailureDoesNotClearPresence()
    {
        var deviceIo = new StubDeviceIo();
        var key = PalletStationIndexMap.GetPalletStatusesPoint().Key.Key;
        deviceIo.ThrowingPoints.Add(key);
        deviceIo.SetStatus("A101", true);
        var coordinator = new RecordingCoordinator();
        var observer = CreateObserver(
            deviceIo,
            coordinator,
            new StubProductionRepository(
                CreateStation("A101", true)));

        await RunOnceAsync(observer);

        // 整组读取异常：保持原值，不提交。
        Assert.Empty(coordinator.Submissions);
    }

    [Fact]
    public async Task NonEmptyStationIsSkipped()
    {
        // 工位处于 Active（已开工）时，在位语义由作业流程主导，回读不得介入。
        var deviceIo = new StubDeviceIo();
        deviceIo.SetStatus("A101", false);
        var coordinator = new RecordingCoordinator();
        var active = CreateStation("A101", true);
        typeof(PalletStation)
            .GetProperty(nameof(PalletStation.State))!
            .SetValue(active, PalletStationState.Active);
        var observer = CreateObserver(deviceIo, coordinator, new StubProductionRepository(active));

        await RunOnceAsync(observer);

        Assert.Empty(coordinator.Submissions);
    }

    [Fact]
    public async Task NonEmptyStationStillRefreshesLiveObservationWithoutChangingConfirmedPresence()
    {
        var deviceIo = new StubDeviceIo();
        var key = PalletStationIndexMap.GetPalletStatusesPoint().Key.Key;
        deviceIo.SetStatus("A101", false);
        var coordinator = new RecordingCoordinator();
        var store = new PalletPresenceObservationStore(TimeProvider.System);
        var active = CreateStation("A101", true);
        typeof(PalletStation)
            .GetProperty(nameof(PalletStation.State))!
            .SetValue(active, PalletStationState.Active);
        var observer = CreateObserver(deviceIo, coordinator, new StubProductionRepository(active), store);

        await RunOnceAsync(observer);

        Assert.False(store.GetObservedPresent("A101"));
        Assert.True(active.IsPalletPresent);
        Assert.Empty(coordinator.Submissions);
    }

    [Fact]
    public async Task StaleReadingIsUnknownAndDoesNotChangePresence()
    {
        var deviceIo = new StubDeviceIo();
        var key = PalletStationIndexMap.GetPalletStatusesPoint().Key.Key;
        deviceIo.SetStatus("A101", true);
        deviceIo.Freshnesses[key] = DeviceFreshness.Stale;
        var coordinator = new RecordingCoordinator();
        var store = new PalletPresenceObservationStore(TimeProvider.System);
        var observer = CreateObserver(
            deviceIo,
            coordinator,
            new StubProductionRepository(CreateStation("A101", false)),
            store);

        await RunOnceAsync(observer);

        Assert.Null(store.GetObservedPresent("A101"));
        Assert.Empty(coordinator.Submissions);
    }

    [Fact]
    public async Task QualityFailureRecordsUnknownObservationAndKeepsConfirmedPresence()
    {
        var deviceIo = new StubDeviceIo();
        var key = PalletStationIndexMap.GetPalletStatusesPoint().Key.Key;
        deviceIo.SetStatus("A101", false);
        deviceIo.Qualities[key] = DeviceQuality.Bad;
        var coordinator = new RecordingCoordinator();
        var store = new PalletPresenceObservationStore(TimeProvider.System);
        var observer = CreateObserver(
            deviceIo,
            coordinator,
            new StubProductionRepository(CreateStation("A101", true)),
            store);

        await RunOnceAsync(observer);

        Assert.Null(store.GetObservedPresent("A101"));
        Assert.Empty(coordinator.Submissions);
    }

    [Fact]
    public async Task ConflictingConfiguredIndexIsNotUsedForPresenceOrDisplay()
    {
        var deviceIo = new StubDeviceIo();
        deviceIo.SetStatus("A101", true);
        var coordinator = new RecordingCoordinator();
        var store = new PalletPresenceObservationStore(TimeProvider.System);
        var observer = CreateObserver(
            deviceIo,
            coordinator,
            new StubProductionRepository(CreateStation("A101", false, plcIndex: 2)),
            store);

        await RunOnceAsync(observer);

        Assert.Null(store.GetObservedPresent("A101"));
        Assert.Empty(coordinator.Submissions);
        Assert.Empty(deviceIo.ReadPointKeys);
    }

    [Fact]
    public void StatusArrayUsesOneBasedIndexForBothZones()
    {
        var point = PalletStationIndexMap.GetPalletStatusesPoint();
        Assert.Equal("PalletStation.Statuses", point.Key.Key);
        Assert.Equal("ns=3;s=\"上位机读写变量\".\"垛状态\"", PalletizerRobotProfile.DefaultOpcUaNodeIds[point.Key.Key]);
        Assert.Equal(21, PalletStationIndexMap.MatrixLength);
        for (var index = 1; index <= 20; index++)
        {
            var stationId = PalletStationIndexMap.GetStationId(index);
            Assert.Equal(index, PalletStationIndexMap.GetIndex(stationId));
        }

        Assert.Equal("A101", PalletStationIndexMap.GetStationId(1));
        Assert.Equal("A110", PalletStationIndexMap.GetStationId(10));
        Assert.Equal("B101", PalletStationIndexMap.GetStationId(11));
        Assert.Equal("B110", PalletStationIndexMap.GetStationId(20));
    }

    [Fact]
    public async Task ArrayReservedZeroSlotIsIgnoredAndB110ReadsIndexTwenty()
    {
        var deviceIo = new StubDeviceIo();
        deviceIo.SetStatus("B110", true);
        var statuses = (bool[])deviceIo.Values[PalletStationIndexMap.GetPalletStatusesPoint().Key.Key];
        statuses[0] = true;
        var coordinator = new RecordingCoordinator();
        var observer = CreateObserver(
            deviceIo,
            coordinator,
            new StubProductionRepository(
                CreateStation("A101", false),
                CreateStation("B110", false)));

        await RunOnceAsync(observer);

        var submission = Assert.Single(coordinator.Submissions);
        Assert.Contains("B110", submission.PayloadJson, StringComparison.Ordinal);
        Assert.True(submission.PayloadJson.Contains("true", StringComparison.OrdinalIgnoreCase));
    }
}
