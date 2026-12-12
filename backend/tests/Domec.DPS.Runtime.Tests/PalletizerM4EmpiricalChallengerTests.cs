#pragma warning disable CA1822 // Mark members as static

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
/// Milestone 4 实证对抗性挑战测试套件 (Empirical Challenger Test Suite for Milestone 4)。
/// 严格独立实证检验：
/// 1. 看门狗计数器边界（32767 回绕行为、int.MaxValue 回绕、优雅退出、写入失败容错自愈）；
/// 2. 20 工位状态矩阵边界（0, 21, -1, 100 越界拦截、A101~A110 与 B101~B110 映射、长度为21数组契约）；
/// 3. 叉车换托安全离线交互（在途避让拦截、离线放料拦截 ErrorCode 180、在位感应缺失 Fail-Closed 判定、多工位高并发隔离）。
/// </summary>
public sealed class PalletizerM4EmpiricalChallengerTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 维度 1: 1Hz 看门狗心跳与边界实证挑战 (PalletizerWatchdogService)
    // =========================================================================

    [Fact]
    public async Task Watchdog_EmpiricallyVerifies_CounterReaches32767_RollsOverToOne()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new ChallengerManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        // 设置心跳计数器为 32767 (short.MaxValue)
        watchdog.SetHeartbeatCounter(32767);

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);

        await timeProvider.WaitForTimerAsync();

        // 推进 1 秒
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        for (var i = 0; i < 250 && channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat) == 0; i++)
        {
            await Task.Delay(10);
        }

        cts.Cancel();
        await runTask;

        var heartbeatWritten = channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat);

        // 实证验证：
        // 达到 32767 (short.MaxValue) 后，下一次递增安全回绕为 1，杜绝 16 位 PLC 寄存器溢出风险
        Assert.Equal(1, heartbeatWritten);
        Assert.Equal(1, watchdog.CurrentHeartbeat);
        Assert.True(watchdog.IsHealthy);
    }

    [Fact]
    public async Task Watchdog_EmpiricallyVerifies_Int32MaxValueRolloverToOne()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new ChallengerManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        // 设置心跳计数器为 int.MaxValue (2,147,483,647)
        watchdog.SetHeartbeatCounter(int.MaxValue);

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);

        await timeProvider.WaitForTimerAsync();

        // 推进 1 秒，触发整型溢出
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        for (var i = 0; i < 250 && channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat) == 0; i++)
        {
            await Task.Delay(10);
        }

        cts.Cancel();
        await runTask;

        var heartbeatWritten = channel.GetLatest(PalletizerRobotProfile.Host.Heartbeat);

        // 溢出后安全回绕为 1，无任何未捕获异常
        Assert.Equal(1, heartbeatWritten);
        Assert.True(watchdog.IsHealthy);
    }

    [Fact]
    public async Task Watchdog_EmpiricallyVerifies_GracefulCancellation_ExitsCleanly()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new ChallengerManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);

        await timeProvider.WaitForTimerAsync();

        // 推进 2 个周期
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await Task.Delay(20);
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await Task.Delay(20);

        // 触发停机取消
        cts.Cancel();

        // 验证 Task 在超时内平稳正常完成，绝不向调用者抛出 TaskCanceledException / OperationCanceledException
        var delayTask = Task.Delay(1000);
        var completed = await Task.WhenAny(runTask, delayTask);
        Assert.Same(runTask, completed);
        Assert.True(runTask.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Watchdog_EmpiricallyVerifies_WriteFailureResilience_AndRecovery()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var timeProvider = new ChallengerManualTimeProvider();
        using var watchdog = new PalletizerWatchdogService(channel, options, NullLogger<PalletizerWatchdogService>.Instance, timeProvider);

        // 注入通信失败
        channel.SimulateWriteFailure = true;

        using var cts = new CancellationTokenSource();
        var runTask = watchdog.StartAsync(cts.Token);

        await timeProvider.WaitForTimerAsync();

        // 推进 3 次周期，均遭遇通信失败
        for (var i = 1; i <= 3; i++)
        {
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            for (var wait = 0; wait < 250 && watchdog.ConsecutiveFailures < i; wait++)
            {
                await Task.Delay(10);
            }
            Assert.Equal(i, watchdog.ConsecutiveFailures);
        }

        // 连续 3 次失败后，健康状态降级为 false
        Assert.False(watchdog.IsHealthy);

        // 恢复通信
        channel.SimulateWriteFailure = false;
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        for (var wait = 0; wait < 250 && watchdog.ConsecutiveFailures > 0; wait++)
        {
            await Task.Delay(10);
        }

        // 自愈恢复后连续失败计数清零，健康状态恢复为 true
        Assert.Equal(0, watchdog.ConsecutiveFailures);
        Assert.True(watchdog.IsHealthy);

        cts.Cancel();
        await runTask;
    }

    // =========================================================================
    // 维度 2: 20 工位状态矩阵边界与映射实证挑战 (PalletStationIndexMap & Synchronizer)
    // =========================================================================

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    [InlineData(-1)]
    [InlineData(100)]
    [InlineData(-999)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void StationMatrix_EmpiricallyVerifies_BoundaryIndices_0_21_Negative1_100_AreStrictlyRejected(int invalidIndex)
    {
        // 验证 IsValidIndex 判定为 false
        Assert.False(PalletStationIndexMap.IsValidIndex(invalidIndex));

        // 验证 GetStationId 抛出 ArgumentOutOfRangeException
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => PalletStationIndexMap.GetStationId(invalidIndex));
        Assert.Equal("index", ex.ParamName);
        Assert.Contains("超出有效范围", ex.Message);
    }

    [Theory]
    [InlineData("A111")]
    [InlineData("B111")]
    [InlineData("C101")]
    [InlineData("A100")]
    [InlineData("B100")]
    [InlineData("0")]
    [InlineData("21")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void StationMatrix_EmpiricallyVerifies_InvalidStationCodes_AreRejected(string? invalidStation)
    {
        Assert.False(PalletStationIndexMap.TryGetIndex(invalidStation, out var index));
        Assert.Equal(0, index);

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => PalletStationIndexMap.GetIndex(invalidStation));
        Assert.Equal("stationId", ex.ParamName);
    }

    [Fact]
    public void StationMatrix_EmpiricallyVerifies_All20Stations_BidirectionalMappingAndPointResolution()
    {
        // 验证 A 区 10 个工位 A101~A110 映射至 1~10
        for (var i = 1; i <= 10; i++)
        {
            var stationId = $"A10{i - 1 + 1}";
            if (i == 10) stationId = "A110";

            Assert.True(PalletStationIndexMap.TryGetIndex(stationId, out var mappedIndex));
            Assert.Equal(i, mappedIndex);
            Assert.Equal(stationId, PalletStationIndexMap.GetStationId(i));

            // 点位映射均非空且合法
            Assert.NotNull(PalletStationIndexMap.GetButtonGreenLightPoint(stationId));
            Assert.NotNull(PalletStationIndexMap.GetPalletPresentPoint(stationId));
            Assert.NotNull(PalletStationIndexMap.GetConfirmButtonPoint(stationId));
            Assert.NotNull(PalletStationIndexMap.GetClearPalletPoint(stationId));
        }

        // 验证 B 区 10 个工位 B101~B110 映射至 11~20
        for (var i = 11; i <= 20; i++)
        {
            var offset = i - 10;
            var stationId = offset == 10 ? "B110" : $"B10{offset}";

            Assert.True(PalletStationIndexMap.TryGetIndex(stationId, out var mappedIndex));
            Assert.Equal(i, mappedIndex);
            Assert.Equal(stationId, PalletStationIndexMap.GetStationId(i));

            Assert.NotNull(PalletStationIndexMap.GetButtonGreenLightPoint(stationId));
            Assert.NotNull(PalletStationIndexMap.GetPalletPresentPoint(stationId));
            Assert.NotNull(PalletStationIndexMap.GetConfirmButtonPoint(stationId));
            Assert.NotNull(PalletStationIndexMap.GetClearPalletPoint(stationId));
        }

        // 验证全量工位集合恰好包含 20 个元素
        Assert.Equal(20, PalletStationIndexMap.AllStationIds.Count);
    }

    [Fact]
    public async Task StationMatrix_EmpiricallyVerifies_ArrayDimensions_AreLength21_WithZeroSlotReserved()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });

        var services = new ServiceCollection();
        var provider = services.BuildServiceProvider();

        using var synchronizer = new PalletStationMatrixSynchronizer(
            provider, channel, options, NullLogger<PalletStationMatrixSynchronizer>.Instance);

        await synchronizer.SyncAllStationsAsync();

        var snapshot = synchronizer.GetMatrixSnapshot();

        // 验证全部 6 大数组长度均为 21
        Assert.Equal(21, snapshot.Codes.Length);
        Assert.Equal(21, snapshot.Statuses.Length);
        Assert.Equal(21, snapshot.TotalLayers.Length);
        Assert.Equal(21, snapshot.TotalBoxes.Length);
        Assert.Equal(21, snapshot.CurrentLayers.Length);
        Assert.Equal(21, snapshot.CurrentBoxes.Length);

        // 验证下标 0 严格保留且为空闲基准值
        Assert.Equal(string.Empty, snapshot.Codes[0]);
        Assert.False(snapshot.Statuses[0]);
        Assert.Equal(0, snapshot.TotalLayers[0]);
        Assert.Equal(0, snapshot.TotalBoxes[0]);
        Assert.Equal(0, snapshot.CurrentLayers[0]);
        Assert.Equal(0, snapshot.CurrentBoxes[0]);
    }

    // =========================================================================
    // 维度 3: 叉车换托安全离线交互实证挑战 (ForkliftOfflineSafetyService)
    // =========================================================================

    [Fact]
    public async Task Forklift_EmpiricallyVerifies_OfflineRequestWithheldWhileRobotPlacingOrBelowSafeHeight()
    {
        var safetyService = new ForkliftOfflineSafetyService();

        // 触发离线申请
        var req = safetyService.RequestOffline("A101");
        Assert.True(req);

        // 场景 1: 机械手在途放置中 (hasActiveTaskForStation = true) -> 必须扣留许可
        var permitDenied1 = await safetyService.TryGrantOfflinePermitAsync(
            "A101", robotZ: 1000m, robotInSafeWaitPosition: true, hasActiveTaskForStation: true);
        Assert.False(permitDenied1);
        Assert.Equal(ForkliftStationLifecycleState.OfflineRequested, safetyService.GetStationState("A101"));

        // 场景 2: 机械手在干涉区低空 (Z = 849.9mm < 850mm 且不在待料位) -> 必须扣留许可
        var permitDenied2 = await safetyService.TryGrantOfflinePermitAsync(
            "A101", robotZ: 849.9m, robotInSafeWaitPosition: false, hasActiveTaskForStation: false);
        Assert.False(permitDenied2);
        Assert.Equal(ForkliftStationLifecycleState.OfflineRequested, safetyService.GetStationState("A101"));

        // 场景 3: 机械手升至安全高度 Z = 850.0mm 且无在途任务 -> 允许放行
        var permitGranted = await safetyService.TryGrantOfflinePermitAsync(
            "A101", robotZ: 850.0m, robotInSafeWaitPosition: false, hasActiveTaskForStation: false);
        Assert.True(permitGranted);
        Assert.Equal(ForkliftStationLifecycleState.OfflinePermitted, safetyService.GetStationState("A101"));
    }

    [Theory]
    [InlineData(ForkliftStationLifecycleState.OfflineRequested)]
    [InlineData(ForkliftStationLifecycleState.OfflinePermitted)]
    [InlineData(ForkliftStationLifecycleState.ChangingPallet)]
    [InlineData(ForkliftStationLifecycleState.StationReset)]
    public void Forklift_EmpiricallyVerifies_PlacementToOfflineStation_RejectedWithErrorCode180(
        ForkliftStationLifecycleState offlineState)
    {
        var safetyService = new ForkliftOfflineSafetyService();
        safetyService.ResetStationLifecycle("A102", offlineState);

        var result = safetyService.ValidatePlacementTarget("A102");

        // 验证离线状态下放料指令必须被拒绝，错误代码为 180 (PalletStationOffline)
        Assert.False(result.IsValid);
        Assert.Equal(180, result.ErrorCode);
        Assert.Equal(PalletizerErrorCodes.PalletStationOffline, result.ErrorCode);
        Assert.Equal("目标垛处于换托离线保护状态", result.ErrorMessage);
    }

    [Fact]
    public async Task Forklift_EmpiricallyVerifies_ConfirmResetWithoutPalletPresent_RejectsWithErrorCode181FailClosed()
    {
        var safetyService = new ForkliftOfflineSafetyService();
        safetyService.ResetStationLifecycle("A103", ForkliftStationLifecycleState.ChangingPallet);

        // 在无托盘情况下按下工位确认按钮
        var confirmResult = await safetyService.ConfirmResetAsync("A103", palletPresentSensor: false);

        // 实证 1: Fail-Closed 互锁行为生效，确认复位失败，状态依然锁定在 ChangingPallet
        Assert.False(confirmResult.IsSuccess);
        Assert.Equal(ForkliftStationLifecycleState.ChangingPallet, safetyService.GetStationState("A103"));
        Assert.Contains("物理托盘在位感应未触发", confirmResult.Message);

        // 实证 2: 严格验证标准错误代码 PalletizerErrorCodes.PalletSensorMissing (181)
        Assert.Equal(181, confirmResult.ErrorCode);
        Assert.Equal(PalletizerErrorCodes.PalletSensorMissing, confirmResult.ErrorCode);
    }

    [Fact]
    public async Task Forklift_EmpiricallyVerifies_ConcurrentMultiStationOperations_StressHarness()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var services = new ServiceCollection();
        var provider = services.BuildServiceProvider();
        using var synchronizer = new PalletStationMatrixSynchronizer(
            provider, channel, options, NullLogger<PalletStationMatrixSynchronizer>.Instance);
        await synchronizer.SyncAllStationsAsync();

        var safetyService = new ForkliftOfflineSafetyService(
            synchronizer, channel, options, NullLogger<ForkliftOfflineSafetyService>.Instance);

        // 并发压测：20 个工位同时触发离线、避让、换托与复位流程
        var tasks = PalletStationIndexMap.AllStationIds.Select(async stationId =>
        {
            // 1. 申请离线
            var req = safetyService.RequestOffline(stationId);
            Assert.True(req);

            // 2. 授权离线 (安全高度 900mm)
            var permit = await safetyService.TryGrantOfflinePermitAsync(stationId, 900m, false, false);
            Assert.True(permit);

            // 3. 移走托盘
            var removed = safetyService.NotifyPalletRemoved(stationId, false);
            Assert.True(removed);

            // 4. 放入新托盘
            var placed = safetyService.NotifyNewPalletPlaced(stationId, true);
            Assert.True(placed);

            // 5. 确认复位
            var confirm = await safetyService.ConfirmResetAsync(stationId, true);
            Assert.True(confirm.IsSuccess);

            // 6. 验证最终状态安全重回 InService
            Assert.Equal(ForkliftStationLifecycleState.InService, safetyService.GetStationState(stationId));
        }).ToList();

        await Task.WhenAll(tasks);

        // 验证 20 工位全部安全重回 InService，矩阵全部在线
        var snapshot = synchronizer.GetMatrixSnapshot();
        for (var i = 1; i <= 20; i++)
        {
            Assert.True(snapshot.Statuses[i]);
            Assert.Equal(0, snapshot.CurrentBoxes[i]);
            Assert.Equal(0, snapshot.CurrentLayers[i]);
        }
    }

    [Theory]
    [InlineData("UNKNOWN_STATION")]
    [InlineData("A999")]
    [InlineData("0")]
    [InlineData("21")]
    public async Task Forklift_EmpiricallyVerifies_InvalidStationAccess_RejectedWithArgumentOutOfRangeException(string invalidStation)
    {
        var safetyService = new ForkliftOfflineSafetyService();

        Assert.Throws<ArgumentOutOfRangeException>(() => safetyService.GetStationState(invalidStation));
        Assert.Throws<ArgumentOutOfRangeException>(() => safetyService.RequestOffline(invalidStation));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await safetyService.TryGrantOfflinePermitAsync(invalidStation, 900m, true, false));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await safetyService.ConfirmResetAsync(invalidStation, true));
    }

    [Fact]
    public async Task StationMatrix_And_Forklift_EmpiricallyVerifies_MixedNon20Stations_HighConcurrency_StressHarness()
    {
        var channel = new ChallengerMockDeviceWriteChannel();
        var options = Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" });
        var services = new ServiceCollection();
        var provider = services.BuildServiceProvider();
        using var synchronizer = new PalletStationMatrixSynchronizer(
            provider, channel, options, NullLogger<PalletStationMatrixSynchronizer>.Instance);
        await synchronizer.SyncAllStationsAsync();

        var safetyService = new ForkliftOfflineSafetyService(
            synchronizer, channel, options, NullLogger<ForkliftOfflineSafetyService>.Instance);

        var non20Stations = new[]
        {
            "P01", "P02", "P03", "P04", "P20",
            "ST-99", "ST-00", "CUSTOM_LINE_#01",
            "特殊字符-@#$%", "工位_中文_100",
            "   ", "", null!
        };

        var allRobotStations = PalletStationIndexMap.AllStationIds.ToArray();

        // 构造高并发混部调用：50 个并发任务，每个执行 20 轮迭代（共 1000 次操作），高频交替访问 20 机器人工位与非 20 工位
        var tasks = Enumerable.Range(0, 50).Select(async taskId =>
        {
            for (var cycle = 0; cycle < 20; cycle++)
            {
                // 1. 测试非 20 工位的矩阵同步防御（绝不能抛出 ArgumentOutOfRangeException，且不破坏内部锁）
                var nonStation = non20Stations[(taskId + cycle) % non20Stations.Length];

                await synchronizer.SyncStationDeltaAsync(nonStation);
                await synchronizer.SyncStationDeltaAsync(nonStation, currentBox: 5, currentLayer: 2);
                await synchronizer.UpdateStationStatusAsync(nonStation, inService: false);
                await synchronizer.ResetStationCountersAsync(nonStation);

                // 2. 测试非 20 工位的叉车安全服务查询（必须安全放行，不抛出异常）
                var inService = safetyService.IsStationInService(nonStation);
                Assert.True(inService);

                var canEnter = safetyService.CanRobotEnterStation(nonStation);
                Assert.True(canEnter);

                var targetValid = safetyService.ValidatePlacementTarget(nonStation);
                Assert.True(targetValid.IsValid);
                Assert.Equal(PalletizerErrorCodes.Success, targetValid.ErrorCode);

                // 验证直接强制查询非 20 工位生命周期状态时严格按照契约抛出 ArgumentOutOfRangeException
                if (!string.IsNullOrWhiteSpace(nonStation))
                {
                    Assert.Throws<ArgumentOutOfRangeException>(() => safetyService.GetStationState(nonStation));
                }

                // 3. 测试 20 机器人工位的正常并发推进
                var robotStation = allRobotStations[(taskId + cycle) % allRobotStations.Length];
                await synchronizer.SyncStationDeltaAsync(robotStation, currentBox: cycle + 1, currentLayer: (cycle % 3) + 1);

                var robotInService = safetyService.IsStationInService(robotStation);
                Assert.True(robotInService);
            }
        }).ToList();

        await Task.WhenAll(tasks);

        // 验证并发压测后，20 工位矩阵状态依然健康一致，未发生内存错乱或死锁
        var snapshot = synchronizer.GetMatrixSnapshot();
        Assert.Equal(21, snapshot.Codes.Length);
        Assert.Equal(21, snapshot.Statuses.Length);
        for (var i = 1; i <= 20; i++)
        {
            Assert.True(snapshot.Statuses[i]);
            Assert.True(snapshot.CurrentBoxes[i] > 0);
            Assert.True(snapshot.CurrentLayers[i] > 0);
        }
    }

    // =========================================================================
    // Mock 辅助装置
    // =========================================================================

    private sealed class ChallengerMockDeviceWriteChannel : IDeviceWriteChannel
    {
        private readonly ConcurrentDictionary<DevicePointKey, object?> _storage = new();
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

    private sealed class ChallengerManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);
        private readonly List<ChallengerManualTimer> _timers = [];

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public async Task WaitForTimerAsync(int timeoutMs = 10_000)
        {
            var sw = global::System.Diagnostics.Stopwatch.StartNew();
            while (_timers.Count == 0 && sw.ElapsedMilliseconds < timeoutMs)
            {
                await Task.Delay(5);
            }
            // 并行测试负载下宿主循环可能尚未进入等待状态；留出调度余量，断言保持不变。
            await Task.Delay(20);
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
            var timer = new ChallengerManualTimer(callback, state);
            _timers.Add(timer);
            return timer;
        }

        private sealed class ChallengerManualTimer : ITimer
        {
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private bool _disposed;

            public ChallengerManualTimer(TimerCallback callback, object? state)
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
