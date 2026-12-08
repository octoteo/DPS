using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Application.Devices;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Runtime.Devices.InteractionLogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

public sealed class DeviceInteractionLogTests
{
    [Fact]
    public void DeviceInteractionLogger_ShouldLogAndMaintainHotBuffer()
    {
        // Arrange
        var registry = new TraceRegistry();
        var logger = new DeviceInteractionLogger(registry);

        logger.Log("CONVEYOR-01", DeviceInteractionType.IoPointRead, InteractionDirection.Inbound, InteractionStatus.Success, stationId: "3011");
        Assert.Empty(logger.GetRecentInMemory());
        Assert.False(logger.Reader.TryRead(out _));

        var traceId = registry.CreateTraceId("3011");
        logger.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Success, stationId: "3011", correlationId: traceId);
        logger.Log("CAM-01", DeviceInteractionType.TriggerRead, InteractionDirection.Outbound, InteractionStatus.Success, stationId: "3011", correlationId: traceId, barcode: "BOX-01");
        registry.Close("3011", traceId);
        logger.Log("CONVEYOR-01", DeviceInteractionType.IoPointRead, InteractionDirection.Inbound, InteractionStatus.Success, stationId: "3011", correlationId: traceId);
        logger.Log("CONVEYOR-01", DeviceInteractionType.IoPointRead, InteractionDirection.Inbound, InteractionStatus.Success, stationId: "3011");

        var recent = logger.GetRecentInMemory(10);
        Assert.Equal(2, recent.Count);
        Assert.All(recent, item => Assert.Equal(traceId, item.CorrelationId));
        Assert.Equal("BOX-01", recent[0].Barcode);
        Assert.Null(recent[1].Barcode);
    }

    [Fact]
    public void DeviceInteractionLogger_ShouldLimitHotBufferCapacity()
    {
        var registry = new TraceRegistry();
        var logger = new DeviceInteractionLogger(registry);
        for (int i = 0; i < 250; i++)
        {
            var traceId = registry.CreateTraceId("3011");
            logger.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Success, i, "3011", traceId, barcode: $"BOX-{i}");
        }

        var recent = logger.GetRecentInMemory(200);
        Assert.Equal(200, recent.Count);
        Assert.Equal("BOX-249", recent[0].Barcode);
        Assert.Equal("BOX-50", recent[^1].Barcode);
    }

    [Fact]
    public async Task DeviceInteractionLogFlushWorker_ShouldFlushBatchToStore()
    {
        // Arrange
        var registry = new TraceRegistry();
        var logger = new DeviceInteractionLogger(registry);
        var mockStore = new FakeDeviceInteractionLogStore();
        var services = new ServiceCollection();
        services.AddSingleton<IDeviceInteractionLogStore>(mockStore);
        var provider = services.BuildServiceProvider();

        using var worker = new DeviceInteractionLogFlushWorker(logger, provider, NullLogger<DeviceInteractionLogFlushWorker>.Instance);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        registry.CreateTraceId("3011");
        // Act
        logger.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Success, 10, "3011", barcode: "FLUSH-01");
        registry.CreateTraceId("3012");
        logger.Log("SCALE-01", DeviceInteractionType.ScaleAcquire, InteractionDirection.Outbound, InteractionStatus.Success, 50, "3012", barcode: "FLUSH-01");

        // 启动 Worker 并动态等待批量刷盘（超时 3000ms 防御高并发调度抖动）
        await worker.StartAsync(cts.Token);
        var sw = global::System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 3000 && mockStore.AppendedEntries.Count < 2)
        {
            await Task.Delay(25, cts.Token);
        }
        await worker.StopAsync(CancellationToken.None);

        // Assert
        Assert.True(mockStore.AppendedEntries.Count >= 2);
        Assert.Contains(mockStore.AppendedEntries, e => e.Barcode == "FLUSH-01" && e.InteractionType == DeviceInteractionType.ArrivalRequest);
        Assert.Contains(mockStore.AppendedEntries, e => e.Barcode == "FLUSH-01" && e.InteractionType == DeviceInteractionType.ScaleAcquire);
    }

    [Fact]
    public async Task DeviceInteractionLogFlushWorker_ShouldRetryAndSpilloverOnPersistentFailure()
    {
        // Arrange
        var registry = new TraceRegistry();
        var logger = new DeviceInteractionLogger(registry);
        var failingStore = new FailingDeviceInteractionLogStore();
        var services = new ServiceCollection();
        services.AddSingleton<IDeviceInteractionLogStore>(failingStore);
        var provider = services.BuildServiceProvider();

        using var worker = new DeviceInteractionLogFlushWorker(logger, provider, NullLogger<DeviceInteractionLogFlushWorker>.Instance);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        var spilloverDir = System.IO.Path.Combine(AppContext.BaseDirectory, "data", "spillover");
        var expectedFile = System.IO.Path.Combine(spilloverDir, $"telemetry-{DateTime.UtcNow:yyyyMMdd}.ndjson");
        if (System.IO.File.Exists(expectedFile))
        {
            try { System.IO.File.Delete(expectedFile); } catch { }
        }

        registry.CreateTraceId("3011");
        // Act
        logger.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Success, 10, "3011", barcode: "SPILLOVER-TEST-01");

        await worker.StartAsync(cts.Token);
        await Task.Delay(1200, cts.Token); // 等待重试退避 50+100+200ms 并写入 NDJSON
        await worker.StopAsync(CancellationToken.None);

        // Assert: 验证重试了 3 次，且本地 NDJSON 文件生成，内容包含 SPILLOVER-TEST-01
        Assert.True(failingStore.AttemptCount >= 3, $"Expected at least 3 attempts, got {failingStore.AttemptCount}");
        Assert.True(System.IO.File.Exists(expectedFile), $"Expected spillover file to exist at {expectedFile}");
        var content = await System.IO.File.ReadAllTextAsync(expectedFile);
        Assert.Contains("SPILLOVER-TEST-01", content);

        // Cleanup
        try { System.IO.File.Delete(expectedFile); } catch { }
    }

    [Fact]
    public async Task DeviceInteractionLogFlushWorker_ShouldReplaySpilloverFilesOnStartup()
    {
        // Arrange: 预先在 spillover 目录放置一个容灾 ndjson 文件
        var spilloverDir = System.IO.Path.Combine(AppContext.BaseDirectory, "data", "spillover");
        System.IO.Directory.CreateDirectory(spilloverDir);
        var testFile = System.IO.Path.Combine(spilloverDir, "telemetry-startup-replay.ndjson");

        var dummyEntry = new DeviceInteractionEntry(
            LogId: 999,
            CorrelationId: "REPLAY-STARTUP-01",
            DeviceId: "CONVEYOR-01",
            StationId: "3011",
            InteractionType: DeviceInteractionType.ArrivalRequest,
            Direction: InteractionDirection.Inbound,
            Status: InteractionStatus.Success,
            DurationMs: 0,
            PayloadSummary: null,
            Detail: "启动前遗留的容灾日志",
            OccurredAtUtc: DateTimeOffset.UtcNow);

        await System.IO.File.WriteAllLinesAsync(testFile, [System.Text.Json.JsonSerializer.Serialize(dummyEntry)]);

        var logger = new DeviceInteractionLogger();
        var mockStore = new FakeDeviceInteractionLogStore();
        var services = new ServiceCollection();
        services.AddSingleton<IDeviceInteractionLogStore>(mockStore);
        var provider = services.BuildServiceProvider();

        using var worker = new DeviceInteractionLogFlushWorker(logger, provider, NullLogger<DeviceInteractionLogFlushWorker>.Instance);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        // Act: 启动 FlushWorker，触发启动补偿重放
        await worker.StartAsync(cts.Token);
        await Task.Delay(500, cts.Token);
        await worker.StopAsync(CancellationToken.None);

        // Assert: 验证遗留数据已被补入数据库，且磁盘上的 ndjson 文件已被安全清理
        Assert.Contains(mockStore.AppendedEntries, e => e.CorrelationId == "REPLAY-STARTUP-01");
        Assert.False(System.IO.File.Exists(testFile), "Spillover file should be deleted after successful replay");
    }

    [Fact]
    public void SignalDebounceFilter_ShouldFilterGlitchesAndDetectValidEdges()
    {
        // Arrange: 设置 80ms 消抖窗口
        var filter = new SignalDebounceFilter(TimeSpan.FromMilliseconds(80), initialPhysicalState: false);
        var baseTime = DateTimeOffset.UtcNow;

        // Act & Assert 1: 瞬态毛刺 (高电平持续 30ms 后恢复为低电平)
        var edge1 = filter.Update(true, baseTime);
        Assert.Equal(EdgeTransition.None, edge1);
        Assert.False(filter.StableState);

        var edge2 = filter.Update(true, baseTime.AddMilliseconds(30));
        Assert.Equal(EdgeTransition.None, edge2); // 未达 80ms，消抖中

        var edge3 = filter.Update(false, baseTime.AddMilliseconds(40));
        Assert.Equal(EdgeTransition.None, edge3); // 毛刺消失，恢复为稳定低电平
        Assert.False(filter.StableState);

        // Act & Assert 2: 真实有效上升沿 (高电平持续超过 80ms)
        var edge4 = filter.Update(true, baseTime.AddMilliseconds(100));
        Assert.Equal(EdgeTransition.None, edge4); // 首次检测到候选高电平

        var edge5 = filter.Update(true, baseTime.AddMilliseconds(150));
        Assert.Equal(EdgeTransition.None, edge5); // 持续 50ms，未达 80ms

        var edge6 = filter.Update(true, baseTime.AddMilliseconds(190));
        Assert.Equal(EdgeTransition.Rising, edge6); // 持续 90ms (>= 80ms)，确认上升沿翻转！
        Assert.True(filter.StableState);

        // Act & Assert 3: 基线重置同步
        filter.Reset(false);
        Assert.False(filter.StableState);
    }

    [Fact]
    public void SlidingFingerprintDeduplicator_ShouldSuppressDuplicateEventsInWindow()
    {
        // Arrange
        var deduplicator = new SlidingFingerprintDeduplicator();
        var now = DateTimeOffset.UtcNow;
        var window = TimeSpan.FromMilliseconds(300);

        // Act & Assert 1: 首次事件放行
        bool suppressed1 = deduplicator.ShouldSuppress("CONVEYOR-01", "3011", "ArrivalRequest", "BOX-01", "Success", now, window);
        Assert.False(suppressed1);
        Assert.Equal(0, deduplicator.SuppressedCount);

        // Act & Assert 2: 50ms 内完全相同的事件予以抑制
        bool suppressed2 = deduplicator.ShouldSuppress("CONVEYOR-01", "3011", "ArrivalRequest", "BOX-01", "Success", now.AddMilliseconds(50), window);
        Assert.True(suppressed2);
        Assert.Equal(1, deduplicator.SuppressedCount);

        // Act & Assert 3: 状态改变（如变成 Failed），即使在窗口内也放行
        bool suppressed3 = deduplicator.ShouldSuppress("CONVEYOR-01", "3011", "ArrivalRequest", "BOX-01", "Failed", now.AddMilliseconds(100), window);
        Assert.False(suppressed3);

        // Act & Assert 4: 超过 300ms 窗口后再次发送相同事件，放行
        bool suppressed4 = deduplicator.ShouldSuppress("CONVEYOR-01", "3011", "ArrivalRequest", "BOX-01", "Success", now.AddMilliseconds(350), window);
        Assert.False(suppressed4);
    }

    [Fact]
    public void TraceRegistry_ShouldCreateAndResolveTraceWithAliases()
    {
        // Arrange
        var registry = new TraceRegistry();

        // Act 1: 创建工位周期追踪号
        var traceId = registry.CreateTraceId("3011");
        Assert.StartsWith("TRC-3011-", traceId);

        // Act 2: 绑定业务条码别名
        registry.BindAlias(traceId, "690123456789");

        // Assert: 双向检索
        var resolvedTraceId = registry.GetTraceIdByAlias("690123456789");
        Assert.Equal(traceId, resolvedTraceId);

        var aliases = registry.GetAliasesByTraceId(traceId);
        Assert.Single(aliases);
        Assert.Equal("690123456789", aliases[0]);
    }

    private sealed class FailingDeviceInteractionLogStore : IDeviceInteractionLogStore
    {
        public int AttemptCount { get; private set; }

        public ValueTask AppendBatchAsync(IReadOnlyList<DeviceInteractionEntry> entries, CancellationToken cancellationToken)
        {
            AttemptCount++;
            throw new InvalidOperationException("Simulated SQLite database lock failure (SQLITE_BUSY)");
        }

        public ValueTask<(IReadOnlyList<DeviceInteractionEntry> Items, int TotalCount)> QueryLogsAsync(
            string? deviceId, string? stationId, string? correlationId, string? barcode, string? status,
            DateTimeOffset? fromUtc, DateTimeOffset? toUtc, int page, int pageSize, CancellationToken cancellationToken)
            => throw new NotImplementedException();

        public ValueTask<IReadOnlyList<DeviceInteractionEntry>> GetTimelineByCorrelationIdAsync(string correlationId, CancellationToken cancellationToken)
            => throw new NotImplementedException();

        public ValueTask<int> CleanupExpiredLogsAsync(TimeSpan retentionWindow, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<int> ExportExpiredLogsAsync(
            TimeSpan retentionWindow,
            Func<IReadOnlyList<DeviceInteractionEntry>, Task> chunkHandler,
            CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<int> EnforceMaxRowCountAsync(int maxRows, int batchDeleteCount, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<int> VacuumIncrementalAsync(int pageCount = 1000, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
        public ValueTask<DeviceLogStatistics> GetStatisticsAsync(DateTimeOffset todayStartUtc, CancellationToken cancellationToken)
            => throw new NotImplementedException();
    }

    private sealed class FakeDeviceInteractionLogStore : IDeviceInteractionLogStore
    {
        public List<DeviceInteractionEntry> AppendedEntries { get; } = [];

        public ValueTask AppendBatchAsync(IReadOnlyList<DeviceInteractionEntry> entries, CancellationToken cancellationToken)
        {
            AppendedEntries.AddRange(entries);
            return ValueTask.CompletedTask;
        }

        public ValueTask<(IReadOnlyList<DeviceInteractionEntry> Items, int TotalCount)> QueryLogsAsync(
            string? deviceId, string? stationId, string? correlationId, string? barcode, string? status,
            DateTimeOffset? fromUtc, DateTimeOffset? toUtc, int page, int pageSize, CancellationToken cancellationToken)
        {
            return ValueTask.FromResult<(IReadOnlyList<DeviceInteractionEntry>, int)>((AppendedEntries, AppendedEntries.Count));
        }

        public ValueTask<IReadOnlyList<DeviceInteractionEntry>> GetTimelineByCorrelationIdAsync(string correlationId, CancellationToken cancellationToken)
        {
            var matched = AppendedEntries.Where(e => e.CorrelationId == correlationId).ToList();
            return ValueTask.FromResult<IReadOnlyList<DeviceInteractionEntry>>(matched);
        }

        public ValueTask<int> CleanupExpiredLogsAsync(TimeSpan retentionWindow, CancellationToken cancellationToken) => ValueTask.FromResult(0);

        public async ValueTask<int> ExportExpiredLogsAsync(
            TimeSpan retentionWindow,
            Func<IReadOnlyList<DeviceInteractionEntry>, Task> chunkHandler,
            CancellationToken cancellationToken)
        {
            if (AppendedEntries.Count > 0 && chunkHandler is not null)
            {
                await chunkHandler(AppendedEntries).ConfigureAwait(false);
                return AppendedEntries.Count;
            }
            return 0;
        }

        public ValueTask<int> EnforceMaxRowCountAsync(int maxRows, int batchDeleteCount, CancellationToken cancellationToken) => ValueTask.FromResult(0);

        public ValueTask<int> VacuumIncrementalAsync(int pageCount = 1000, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        public ValueTask<DeviceLogStatistics> GetStatisticsAsync(DateTimeOffset todayStartUtc, CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(new DeviceLogStatistics(AppendedEntries.Count, 120, 500, 0));
        }
    }
}
