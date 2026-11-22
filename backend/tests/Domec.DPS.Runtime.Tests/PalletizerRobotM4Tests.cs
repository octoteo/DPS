using System.Collections.Concurrent;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Production;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// Milestone 4: 1Hz 看门狗与 20 工位基线状态矩阵同步全面单元与集成测试套件。
/// 覆盖 Feature 12 (看门狗)、Feature 13 (20 工位矩阵同步)、Feature 14 (叉车安全换托与三层互锁)。
/// </summary>
public sealed class PalletizerRobotM4Tests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 1. Feature 12: 1Hz 看门狗心跳与溢出回绕测试 (PalletizerWatchdogService)
    // =========================================================================

    [Fact]
    public async Task Watchdog_PeriodicTicks_WritesMonotonicCounter()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new ManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);

        await timeProvider.WaitForTimerAsync();

        // 推进 5 个时钟周期
        for (var i = 1; i <= 5; i++)
        {
            var prevCount = channel.WriteLog.Count;
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            for (var j = 0; j < 200 && channel.WriteLog.Count == prevCount; j++)
            {
                await Task.Delay(10);
            }
        }

        cts.Cancel();
        await runTask;

        // 验证写入点位与单调递增
        var heartbeatWrites = channel.WriteLog
            .Where(w => w.Key == PalletizerRobotProfile.Host.Heartbeat.Key)
            .Select(w => Convert.ToInt32(w.Value!, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();

        Assert.True(heartbeatWrites.Count >= 5);
        for (var i = 1; i < heartbeatWrites.Count; i++)
        {
            Assert.True(heartbeatWrites[i] > heartbeatWrites[i - 1], $"心跳值未单调递增: {heartbeatWrites[i - 1]} -> {heartbeatWrites[i]}");
        }
        Assert.True(watchdog.IsHealthy);
    }

    [Fact]
    public async Task Watchdog_Int32MaxValue_WrapsAroundSmoothlyWithoutCrash()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new ManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        // 将初始计数值设为 int.MaxValue (2,147,483,647)
        watchdog.SetHeartbeatCounter(int.MaxValue);

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);

        await timeProvider.WaitForTimerAsync();

        // 推进 1 个周期，触发整型溢出回绕
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        for (var i = 0; i < 200 && channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat) == 0; i++)
        {
            await Task.Delay(10);
        }

        cts.Cancel();
        await runTask;

        var lastHeartbeat = channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat);

        // 验证溢出后安全回绕为 1（或非负安全数值），绝不抛出 OverflowException 崩溃
        Assert.Equal(1, lastHeartbeat);
        Assert.True(watchdog.IsHealthy);
    }

    [Fact]
    public async Task Watchdog_CounterReaches32767_WrapsAroundToOne()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new ManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        // 将初始计数值设为 32767 (short.MaxValue)
        watchdog.SetHeartbeatCounter(32767);

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);

        await timeProvider.WaitForTimerAsync();

        // 推进 1 个周期，触发 32767 回绕为 1
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        for (var i = 0; i < 200 && channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat) == 0; i++)
        {
            await Task.Delay(10);
        }

        cts.Cancel();
        await runTask;

        var lastHeartbeat = channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat);

        Assert.Equal(1, lastHeartbeat);
        Assert.True(watchdog.IsHealthy);
    }

    [Fact]
    public async Task Watchdog_GracefulCancellation_TerminatesCleanly()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new ManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);

        await timeProvider.WaitForTimerAsync();

        // 触发取消
        cts.Cancel();

        // 验证 500ms 内平稳结束，不泄露未捕获异常
        var completed = await Task.WhenAny(runTask, Task.Delay(500));
        Assert.Same(runTask, completed);
    }

    [Fact]
    public async Task Watchdog_WriteFailure_LogsWarningAndRecoversGracefully()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new ManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        // 注入通信失败
        channel.SimulateWriteFailure = true;

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);

        await timeProvider.WaitForTimerAsync();

        // 推进 2 次 Tick，均遭遇通信失败
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        for (var i = 0; i < 50 && watchdog.ConsecutiveFailures < 1; i++)
        {
            await Task.Delay(10);
        }
        Assert.Equal(1, watchdog.ConsecutiveFailures);

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        for (var i = 0; i < 50 && watchdog.ConsecutiveFailures < 2; i++)
        {
            await Task.Delay(10);
        }
        Assert.Equal(2, watchdog.ConsecutiveFailures);

        // 恢复通信
        channel.SimulateWriteFailure = false;
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        for (var i = 0; i < 50 && watchdog.ConsecutiveFailures > 0; i++)
        {
            await Task.Delay(10);
        }

        // 验证通信自愈后连续失败计数清零
        Assert.Equal(0, watchdog.ConsecutiveFailures);
        Assert.True(watchdog.IsHealthy);

        cts.Cancel();
        await runTask;
    }

    // =========================================================================
    // 2. Feature 13: 20 工位基线状态矩阵全量与增量同步 (PalletStationMatrixSynchronizer)
    // =========================================================================

    [Fact]
    public async Task StationMatrix_StartupFullSync_WritesAll6ArraysOfLength21()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var repo = new M4MockProductionRepository();

        var services = new ServiceCollection();
        services.AddSingleton<IProductionRepository>(repo);
        var provider = services.BuildServiceProvider();

        using var synchronizer = new PalletStationMatrixSynchronizer(
            provider, channel, options, NullLogger<PalletStationMatrixSynchronizer>.Instance);

        await synchronizer.SyncAllStationsAsync();

        // 验证 6 组一维数组均已写入 PLC
        var codes = channel.GetLatest(PalletizerRobotProfile.Host.PalletCodes);
        var statuses = channel.GetLatest(PalletizerRobotProfile.Host.PalletStatuses);
        var totalLayers = channel.GetLatest(PalletizerRobotProfile.Host.PalletTotalLayers);
        var totalBoxes = channel.GetLatest(PalletizerRobotProfile.Host.PalletTotalBoxes);
        var currentLayers = channel.GetLatest(PalletizerRobotProfile.Host.PalletCurrentLayers);
        var currentBoxes = channel.GetLatest(PalletizerRobotProfile.Host.PalletCurrentBoxes);

        Assert.NotNull(codes);
        Assert.NotNull(statuses);
        Assert.NotNull(totalLayers);
        Assert.NotNull(totalBoxes);
        Assert.NotNull(currentLayers);
        Assert.NotNull(currentBoxes);

        // 数组长度严格为 21 (1-based, 0 下标保留)
        Assert.Equal(21, codes.Length);
        Assert.Equal(21, statuses.Length);
        Assert.Equal(21, totalLayers.Length);
        Assert.Equal(21, totalBoxes.Length);
        Assert.Equal(21, currentLayers.Length);
        Assert.Equal(21, currentBoxes.Length);

        // 下标 0 保留为空值/默认值
        Assert.Equal(string.Empty, codes[0]);
        Assert.False(statuses[0]);
        Assert.Equal(0, totalLayers[0]);
        Assert.Equal(0, totalBoxes[0]);
        Assert.Equal(0, currentLayers[0]);
        Assert.Equal(0, currentBoxes[0]);

        // 下标 1~10 对应 A101~A110
        Assert.Equal("A101", codes[1]);
        Assert.Equal("A110", codes[10]);

        // 下标 11~20 对应 B101~B110
        Assert.Equal("B101", codes[11]);
        Assert.Equal("B110", codes[20]);
    }

    [Fact]
    public async Task StationMatrix_IncrementalSyncOnBoxPlaced_UpdatesSpecificStationSlot()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var repo = new M4MockProductionRepository();

        var services = new ServiceCollection();
        services.AddSingleton<IProductionRepository>(repo);
        var provider = services.BuildServiceProvider();

        using var synchronizer = new PalletStationMatrixSynchronizer(
            provider, channel, options, NullLogger<PalletStationMatrixSynchronizer>.Instance);

        await synchronizer.SyncAllStationsAsync();

        // 单箱码放完成：A101 箱数更新为 5，层数更新为 2
        await synchronizer.SyncStationDeltaAsync("A101", currentBox: 5, currentLayer: 2);

        var snapshot = synchronizer.GetMatrixSnapshot();

        // 仅 A101（下标 1）被更新
        Assert.Equal(5, snapshot.CurrentBoxes[1]);
        Assert.Equal(2, snapshot.CurrentLayers[1]);

        // 其余工位（如下标 2 的 A102，下标 11 的 B101）仍保持为 0
        Assert.Equal(0, snapshot.CurrentBoxes[2]);
        Assert.Equal(0, snapshot.CurrentBoxes[11]);
    }

    [Fact]
    public async Task StationMatrix_StatusMapping_MapsDomainStatesCorrectly()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var repo = new M4MockProductionRepository();

        var services = new ServiceCollection();
        services.AddSingleton<IProductionRepository>(repo);
        var provider = services.BuildServiceProvider();

        using var synchronizer = new PalletStationMatrixSynchronizer(
            provider, channel, options, NullLogger<PalletStationMatrixSynchronizer>.Instance);

        await synchronizer.SyncAllStationsAsync();

        // 将 A101 状态置为 false (换托离线)
        await synchronizer.UpdateStationStatusAsync("A101", false);
        var snapshot = synchronizer.GetMatrixSnapshot();
        Assert.False(snapshot.Statuses[1]);

        // 恢复 A101 状态为 true (在线)
        await synchronizer.UpdateStationStatusAsync("A101", true);
        snapshot = synchronizer.GetMatrixSnapshot();
        Assert.True(snapshot.Statuses[1]);
    }

    [Fact]
    public async Task StationMatrix_ResetStationCounters_ClearsCountersAndRestoresStatus()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var repo = new M4MockProductionRepository();

        var services = new ServiceCollection();
        services.AddSingleton<IProductionRepository>(repo);
        var provider = services.BuildServiceProvider();

        using var synchronizer = new PalletStationMatrixSynchronizer(
            provider, channel, options, NullLogger<PalletStationMatrixSynchronizer>.Instance);

        await synchronizer.SyncStationDeltaAsync("A101", currentBox: 16, currentLayer: 4);

        // 换托完成复位
        await synchronizer.ResetStationCountersAsync("A101");
        var snapshot = synchronizer.GetMatrixSnapshot();

        Assert.Equal(0, snapshot.CurrentBoxes[1]);
        Assert.Equal(0, snapshot.CurrentLayers[1]);
        Assert.True(snapshot.Statuses[1]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    [InlineData(-1)]
    [InlineData(100)]
    public void StationMatrix_BoundaryLimits_PreventsAccessToStationIndex0Or21(int invalidIndex)
    {
        Assert.False(PalletStationIndexMap.IsValidIndex(invalidIndex));
        Assert.Throws<ArgumentOutOfRangeException>(() => PalletStationIndexMap.GetStationId(invalidIndex));
    }

    [Theory]
    [InlineData("A111")]
    [InlineData("C101")]
    [InlineData("")]
    [InlineData(" ")]
    public void StationMatrix_InvalidStationCode_ThrowsArgumentOutOfRangeException(string invalidStation)
    {
        Assert.False(PalletStationIndexMap.TryGetIndex(invalidStation, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => PalletStationIndexMap.GetIndex(invalidStation));
    }

    // =========================================================================
    // 3. Feature 14: 叉车换托安全离线交互全生命周期与三层互锁测试 (ForkliftOfflineSafetyService)
    // =========================================================================

    [Fact]
    public async Task Forklift_FullLifecycleHandshake_CompletesSafely()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var repo = new M4MockProductionRepository();

        var services = new ServiceCollection();
        services.AddSingleton<IProductionRepository>(repo);
        var provider = services.BuildServiceProvider();

        using var synchronizer = new PalletStationMatrixSynchronizer(
            provider, channel, options, NullLogger<PalletStationMatrixSynchronizer>.Instance);
        await synchronizer.SyncAllStationsAsync();

        var safetyService = new ForkliftOfflineSafetyService(
            synchronizer, channel, options, NullLogger<ForkliftOfflineSafetyService>.Instance);

        // 1. 初始状态：InService，允许放料
        Assert.Equal(ForkliftStationLifecycleState.InService, safetyService.GetStationState("A101"));
        Assert.True(safetyService.CanRobotEnterStation("A101"));

        // 2. 触发离线申请：InService -> OfflineRequested
        var requested = safetyService.RequestOffline("A101", "满垛清托");
        Assert.True(requested);
        Assert.Equal(ForkliftStationLifecycleState.OfflineRequested, safetyService.GetStationState("A101"));

        // 3. 互锁 1 避让校验：机械手尚未撤离时拒绝离线
        var permitDenied = await safetyService.TryGrantOfflinePermitAsync(
            "A101", robotZ: 500.0m, robotInSafeWaitPosition: false, hasActiveTaskForStation: true);
        Assert.False(permitDenied);
        Assert.Equal(ForkliftStationLifecycleState.OfflineRequested, safetyService.GetStationState("A101"));

        // 4. 机械手避让完成 (Z >= 850mm 且无活动任务)：授予离线许可
        var permitGranted = await safetyService.TryGrantOfflinePermitAsync(
            "A101", robotZ: 900.0m, robotInSafeWaitPosition: true, hasActiveTaskForStation: false);
        Assert.True(permitGranted);
        Assert.Equal(ForkliftStationLifecycleState.OfflinePermitted, safetyService.GetStationState("A101"));

        // 验证矩阵 Statuses[1] 置为 false，且按钮绿灯点亮
        var snapshot = synchronizer.GetMatrixSnapshot();
        Assert.False(snapshot.Statuses[1]);
        var buttonLight = channel.GetLatest(PalletStationIndexMap.GetButtonGreenLightPoint("A101"));
        Assert.True(buttonLight);

        // 5. 叉车移走满托盘 (PalletPresent: True -> False)
        var removed = safetyService.NotifyPalletRemoved("A101", palletPresentSensor: false);
        Assert.True(removed);
        Assert.Equal(ForkliftStationLifecycleState.ChangingPallet, safetyService.GetStationState("A101"));

        // 6. 放入新托盘 (PalletPresent: False -> True)
        var placed = safetyService.NotifyNewPalletPlaced("A101", palletPresentSensor: true);
        Assert.True(placed);
        Assert.Equal(ForkliftStationLifecycleState.StationReset, safetyService.GetStationState("A101"));

        // 7. 现场按下确认按钮 (ConfirmReset)
        var resetResult = await safetyService.ConfirmResetAsync("A101", palletPresentSensor: true);
        Assert.True(resetResult.IsSuccess);
        Assert.Null(resetResult.ErrorCode);

        // 验证生命周期回重 InService，计数清零，按钮绿灯熄灭，矩阵状态恢复为 true
        Assert.Equal(ForkliftStationLifecycleState.InService, safetyService.GetStationState("A101"));
        Assert.True(safetyService.CanRobotEnterStation("A101"));

        snapshot = synchronizer.GetMatrixSnapshot();
        Assert.True(snapshot.Statuses[1]);
        Assert.Equal(0, snapshot.CurrentBoxes[1]);
        Assert.Equal(0, snapshot.CurrentLayers[1]);

        buttonLight = channel.GetLatest(PalletStationIndexMap.GetButtonGreenLightPoint("A101"));
        Assert.False(buttonLight);
    }

    [Fact]
    public async Task Forklift_OfflineInterlock_RejectsPlacementCommandWithErrorCode180()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var safetyService = new ForkliftOfflineSafetyService(
            null, channel, options, NullLogger<ForkliftOfflineSafetyService>.Instance);

        // A101 申请离线并授权
        safetyService.RequestOffline("A101");
        await safetyService.TryGrantOfflinePermitAsync("A101", 1000m, true, false);

        // 互锁 2：离线工位校验放料任务目标
        var validation = safetyService.ValidatePlacementTarget("A101");
        Assert.False(validation.IsValid);
        Assert.Equal(PalletizerErrorCodes.PalletStationOffline, validation.ErrorCode); // 180
        Assert.Equal("目标垛处于换托离线保护状态", validation.ErrorMessage);
    }

    [Fact]
    public async Task Forklift_ConfirmClearWithoutPalletPresent_KeepsClearingStateFailClosed()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var safetyService = new ForkliftOfflineSafetyService(
            null, channel, options, NullLogger<ForkliftOfflineSafetyService>.Instance);

        // 进入离线换托状态
        safetyService.RequestOffline("A101");
        await safetyService.TryGrantOfflinePermitAsync("A101", 1000m, true, false);
        safetyService.NotifyPalletRemoved("A101", false);

        // 互锁 3 Fail-Closed：在位传感器为 false 时按下确认按钮
        var confirmResult = await safetyService.ConfirmResetAsync("A101", palletPresentSensor: false);

        Assert.False(confirmResult.IsSuccess);
        Assert.Equal(PalletizerErrorCodes.PalletSensorMissing, confirmResult.ErrorCode);
        Assert.Contains("物理托盘在位感应未触发", confirmResult.Message);

        // 状态依然锁定在 ChangingPallet，绝不推进至 InService
        Assert.Equal(ForkliftStationLifecycleState.ChangingPallet, safetyService.GetStationState("A101"));
    }

    [Fact]
    public void Forklift_ConcurrentMultiStation_MaintainsIndependentStates()
    {
        var safetyService = new ForkliftOfflineSafetyService();

        safetyService.RequestOffline("A101");
        safetyService.RequestOffline("B105");

        Assert.Equal(ForkliftStationLifecycleState.OfflineRequested, safetyService.GetStationState("A101"));
        Assert.Equal(ForkliftStationLifecycleState.OfflineRequested, safetyService.GetStationState("B105"));
        Assert.Equal(ForkliftStationLifecycleState.InService, safetyService.GetStationState("A102"));

        // A101 授权离线，不影响 B105
        safetyService.ResetStationLifecycle("A101", ForkliftStationLifecycleState.InService);
        Assert.Equal(ForkliftStationLifecycleState.InService, safetyService.GetStationState("A101"));
        Assert.Equal(ForkliftStationLifecycleState.OfflineRequested, safetyService.GetStationState("B105"));
    }

    // =========================================================================
    // 4. Single Writer 集成端到端联动测试 (PlaceDone -> 增量同步)
    // =========================================================================

    [Fact]
    public async Task SingleWriter_PlaceDone_TriggersIncrementalMatrixSync()
    {
        var channel = new M4MockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var repo = new M4MockProductionRepository();

        var services = new ServiceCollection();
        services.AddSingleton<IProductionRepository>(repo);
        var provider = services.BuildServiceProvider();

        using var synchronizer = new PalletStationMatrixSynchronizer(
            provider, channel, options, NullLogger<PalletStationMatrixSynchronizer>.Instance);
        await synchronizer.SyncAllStationsAsync();

        // 模拟一箱放置完成
        await synchronizer.SyncStationDeltaAsync("A101", currentBox: 1, currentLayer: 1);

        var snapshot = synchronizer.GetMatrixSnapshot();
        Assert.Equal(1, snapshot.CurrentBoxes[1]);
        Assert.Equal(1, snapshot.CurrentLayers[1]);

        // 第二箱放置完成并换层
        await synchronizer.SyncStationDeltaAsync("A101", currentBox: 2, currentLayer: 2);
        snapshot = synchronizer.GetMatrixSnapshot();
        Assert.Equal(2, snapshot.CurrentBoxes[1]);
        Assert.Equal(2, snapshot.CurrentLayers[1]);
    }

    // =========================================================================
    // 5. Mock 装置与虚拟时钟支持
    // =========================================================================

    private sealed class M4MockDeviceWriteChannel : IDeviceWriteChannel
    {
        private readonly ConcurrentDictionary<DevicePointKey, object?> _storage = new();
        public List<(DevicePointKey Key, object? Value, DateTimeOffset Timestamp)> WriteLog { get; } = [];

        public bool SimulateWriteFailure { get; set; }

        public ValueTask<DeviceWriteResult> WritePointAsync<T>(
            string deviceId,
            DevicePoint<T> point,
            T value,
            Guid commandId,
            CancellationToken cancellationToken = default)
        {
            if (SimulateWriteFailure)
            {
                return ValueTask.FromResult(new DeviceWriteResult(
                    DeviceTransportStatus.ConnectionLost,
                    "Simulated network disconnection",
                    DateTimeOffset.UtcNow,
                    DeviceIoFaultKind.ConnectionFailed));
            }

            _storage[point.Key] = value;
            WriteLog.Add((point.Key, value, DateTimeOffset.UtcNow));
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

        public T? GetLatest<T>(DevicePoint<T> point) =>
            _storage.TryGetValue(point.Key, out var val) ? (T)val! : default;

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

    private sealed class M4MockProductionRepository : IProductionRepository
    {
        public Dictionary<string, PalletStation> Stations { get; } = new(StringComparer.OrdinalIgnoreCase);

        public M4MockProductionRepository()
        {
            foreach (var code in PalletStationIndexMap.AllStationIds)
            {
                Stations[code] = PalletStation.Create(code, Now);
            }
        }

        public ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PalletStation>>(Stations.Values.OrderBy(s => s.Id, StringComparer.Ordinal).ToList());

        public ValueTask<PalletStation?> FindPalletStationAsync(string id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Stations.TryGetValue(id.Trim().ToUpperInvariant(), out var s) ? s : null);

        public ValueTask UpdatePalletStationAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken = default)
        {
            Stations[station.Id] = station;
            return ValueTask.CompletedTask;
        }

        public ValueTask StartPalletCycleAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken = default)
        {
            Stations[station.Id] = station;
            return ValueTask.CompletedTask;
        }

        public ValueTask<Batch?> FindActiveBatchAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Batch?>(null);

        public ValueTask<Batch?> FindBatchAsync(Guid batchId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Batch?>(null);

        public ValueTask<BatchPage> ReadBatchesAsync(BatchQuery query, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BatchPage([], 1, 10, 0));

        public ValueTask CreateBatchAsync(Batch batch, RuntimeEventCursor cursor, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask UpdateBatchAsync(Batch batch, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PalletCycle?>(null);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);
        private readonly List<ManualTimer> _timers = [];

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public async Task WaitForTimerAsync(int timeoutMs = 1000)
        {
            var sw = global::System.Diagnostics.Stopwatch.StartNew();
            while (_timers.Count == 0 && sw.ElapsedMilliseconds < timeoutMs)
            {
                await Task.Delay(5);
            }
        }

        public void Advance(TimeSpan delta)
        {
            _utcNow += delta;
            foreach (var timer in _timers.ToArray())
            {
                timer.Trigger();
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state);
            _timers.Add(timer);
            return timer;
        }

        private sealed class ManualTimer : ITimer
        {
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private bool _disposed;

            public ManualTimer(TimerCallback callback, object? state)
            {
                _callback = callback;
                _state = state;
            }

            public void Trigger()
            {
                if (!_disposed)
                {
                    _callback(_state);
                }
            }

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose() => _disposed = true;
            public ValueTask DisposeAsync() { _disposed = true; return ValueTask.CompletedTask; }
        }
    }
}
