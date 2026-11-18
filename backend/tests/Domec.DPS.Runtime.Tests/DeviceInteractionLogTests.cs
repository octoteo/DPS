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
        var logger = new DeviceInteractionLogger();

        // Act
        logger.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Success, 0, "3011", "TEST-BARCODE-01", null, "纸箱到位");
        logger.Log("CAM-01", DeviceInteractionType.TriggerRead, InteractionDirection.Outbound, InteractionStatus.Success, 120, "3011", "TEST-BARCODE-01", "{\"barcode\":\"TEST-BARCODE-01\"}", "拍读成功");

        // Assert
        var recent = logger.GetRecentInMemory(10);
        Assert.Equal(2, recent.Count);
        Assert.Equal(DeviceInteractionType.TriggerRead, recent[0].InteractionType);
        Assert.Equal(DeviceInteractionType.ArrivalRequest, recent[1].InteractionType);
        Assert.Equal("TEST-BARCODE-01", recent[0].CorrelationId);
    }

    [Fact]
    public void DeviceInteractionLogger_ShouldLimitHotBufferCapacity()
    {
        // Arrange
        var logger = new DeviceInteractionLogger();

        // Act: 写入 250 条日志（超过 200 条上限）
        for (int i = 0; i < 250; i++)
        {
            logger.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Success, i, "3011", $"BOX-{i}");
        }

        // Assert: 内存热区缓冲严格截断在 200 条，并且获取最新的是 BOX-249
        var recent = logger.GetRecentInMemory(200);
        Assert.Equal(200, recent.Count);
        Assert.Equal("BOX-249", recent[0].CorrelationId);
        Assert.Equal("BOX-50", recent[^1].CorrelationId);
    }

    [Fact]
    public async Task DeviceInteractionLogFlushWorker_ShouldFlushBatchToStore()
    {
        // Arrange
        var logger = new DeviceInteractionLogger();
        var mockStore = new FakeDeviceInteractionLogStore();
        var services = new ServiceCollection();
        services.AddSingleton<IDeviceInteractionLogStore>(mockStore);
        var provider = services.BuildServiceProvider();

        using var worker = new DeviceInteractionLogFlushWorker(logger, provider, NullLogger<DeviceInteractionLogFlushWorker>.Instance);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        // Act
        logger.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Success, 10, "3011", "FLUSH-01");
        logger.Log("SCALE-01", DeviceInteractionType.ScaleAcquire, InteractionDirection.Outbound, InteractionStatus.Success, 50, "3012", "FLUSH-01");

        // 启动 Worker
        await worker.StartAsync(cts.Token);
        await Task.Delay(600, cts.Token); // 等待超过 500ms 触发批量刷盘
        await worker.StopAsync(CancellationToken.None);

        // Assert
        Assert.True(mockStore.AppendedEntries.Count >= 2);
        Assert.Contains(mockStore.AppendedEntries, e => e.CorrelationId == "FLUSH-01" && e.InteractionType == DeviceInteractionType.ArrivalRequest);
        Assert.Contains(mockStore.AppendedEntries, e => e.CorrelationId == "FLUSH-01" && e.InteractionType == DeviceInteractionType.ScaleAcquire);
    }

    [Fact]
    public async Task DeviceInteractionLogFlushWorker_ShouldRetryAndSpilloverOnPersistentFailure()
    {
        // Arrange
        var logger = new DeviceInteractionLogger();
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

        // Act
        logger.Log("CONVEYOR-01", DeviceInteractionType.ArrivalRequest, InteractionDirection.Inbound, InteractionStatus.Success, 10, "3011", "SPILLOVER-TEST-01");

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

    private sealed class FailingDeviceInteractionLogStore : IDeviceInteractionLogStore
    {
        public int AttemptCount { get; private set; }

        public ValueTask AppendBatchAsync(IReadOnlyList<DeviceInteractionEntry> entries, CancellationToken cancellationToken)
        {
            AttemptCount++;
            throw new InvalidOperationException("Simulated SQLite database lock failure (SQLITE_BUSY)");
        }

        public ValueTask<(IReadOnlyList<DeviceInteractionEntry> Items, int TotalCount)> QueryLogsAsync(
            string? deviceId, string? stationId, string? correlationId, string? status,
            DateTimeOffset? fromUtc, DateTimeOffset? toUtc, int page, int pageSize, CancellationToken cancellationToken)
            => throw new NotImplementedException();

        public ValueTask<IReadOnlyList<DeviceInteractionEntry>> GetTimelineByCorrelationIdAsync(string correlationId, CancellationToken cancellationToken)
            => throw new NotImplementedException();

        public ValueTask<int> CleanupExpiredLogsAsync(TimeSpan retentionWindow, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<int> EnforceMaxRowCountAsync(int maxRows, int batchDeleteCount, CancellationToken cancellationToken) => ValueTask.FromResult(0);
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
            string? deviceId, string? stationId, string? correlationId, string? status,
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

        public ValueTask<int> EnforceMaxRowCountAsync(int maxRows, int batchDeleteCount, CancellationToken cancellationToken) => ValueTask.FromResult(0);

        public ValueTask<DeviceLogStatistics> GetStatisticsAsync(DateTimeOffset todayStartUtc, CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(new DeviceLogStatistics(AppendedEntries.Count, 120, 500, 0));
        }
    }
}
