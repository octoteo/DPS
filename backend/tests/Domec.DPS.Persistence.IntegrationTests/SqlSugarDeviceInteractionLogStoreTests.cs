using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Application.Devices;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Devices;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarDeviceInteractionLogStoreTests : IAsyncLifetime
{
    private readonly string _testDir = Path.Combine(Path.GetTempPath(), "dps-telemetry-test-" + Guid.NewGuid().ToString("N"));
    private ServiceProvider? _provider;
    private IDeviceInteractionLogStore _store = default!;
    private ITelemetrySqlSugarClient _telemetryClient = default!;
    private string _telemetryDbPath = default!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_testDir);
        var prodDbPath = Path.Combine(_testDir, "production.db");
        _telemetryDbPath = Path.Combine(_testDir, "telemetry.db");

        _provider = CreateProvider(prodDbPath);
        _store = _provider.GetRequiredService<IDeviceInteractionLogStore>();
        _telemetryClient = _provider.GetRequiredService<ITelemetrySqlSugarClient>();

        return Task.CompletedTask;
    }

    private static ServiceProvider CreateProvider(string prodDbPath)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = prodDbPath,
                ["Persistence:Dps:TelemetryDatabasePath"] = "telemetry.db",
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddDpsPersistence(config);
        return services.BuildServiceProvider(validateScopes: true);
    }

    [Fact]
    public async Task ExistingTelemetryDatabase_UpgradesWithoutChangingHistoricalIdentifiers()
    {
        var legacyRoot = Path.Combine(_testDir, "legacy");
        Directory.CreateDirectory(legacyRoot);
        await using (var connection = new SqliteConnection($"Data Source={Path.Combine(legacyRoot, "telemetry.db")}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE device_interaction_logs (
                    log_id INTEGER PRIMARY KEY AUTOINCREMENT, correlation_id TEXT, device_id TEXT NOT NULL,
                    station_id TEXT, interaction_type TEXT NOT NULL, direction TEXT NOT NULL,
                    status TEXT NOT NULL, duration_ms INTEGER NOT NULL DEFAULT 0, payload_summary TEXT,
                    detail TEXT, occurred_at_utc TEXT NOT NULL);
                INSERT INTO device_interaction_logs
                    (correlation_id, device_id, interaction_type, direction, status, occurred_at_utc)
                    VALUES ('LEGACY-01', 'CONVEYOR-01', 'ArrivalRequest', 'Inbound', 'Success', '2026-01-01T00:00:00.0000000+00:00');
                """;
            await command.ExecuteNonQueryAsync();
        }

        var productionPath = Path.Combine(legacyRoot, "production.db");
        await using (var firstStartup = CreateProvider(productionPath))
        {
            _ = firstStartup.GetRequiredService<ITelemetrySqlSugarClient>();
        }

        await using var secondStartup = CreateProvider(productionPath);
        var store = secondStartup.GetRequiredService<IDeviceInteractionLogStore>();
        var historical = Assert.Single(await store.GetTimelineByCorrelationIdAsync("LEGACY-01", CancellationToken.None));
        Assert.Equal("LEGACY-01", historical.CorrelationId);
        Assert.Null(historical.Barcode);
        Assert.Null(historical.RawData);

        var current = historical with { CorrelationId = "TRC-3011-NEW", Barcode = "BOX-01", RawData = "{\"value\":true}" };
        await store.AppendBatchAsync([current], CancellationToken.None);
        var persisted = Assert.Single(await store.GetTimelineByCorrelationIdAsync("BOX-01", CancellationToken.None));
        Assert.Equal(current.RawData, persisted.RawData);
    }

    [Fact]
    public async Task AppendBatch_And_QueryLogs_ShouldWorkOnIsolatedTelemetryDatabase()
    {
        // 验证 telemetry.db 物理文件已被创建
        Assert.True(File.Exists(_telemetryDbPath), "telemetry.db 物理文件应当已由 ITelemetrySqlSugarClient 初始化并就绪");

        // Arrange
        var entry1 = new DeviceInteractionEntry(
            1, "CORR-01", "CAM-01", "3011",
            DeviceInteractionType.TriggerRead,
            InteractionDirection.Outbound,
            InteractionStatus.Success,
            150, "{\"barcode\":\"CORR-01\"}", "识读成功",
            DateTimeOffset.UtcNow, "BOX-01", "{\"pointKey\":\"Station3011.ScanRequest\",\"value\":true}");

        var entry2 = new DeviceInteractionEntry(
            2, "CORR-01", "CONVEYOR-01", "3011",
            DeviceInteractionType.ResultWriteback,
            InteractionDirection.Outbound,
            InteractionStatus.Success,
            12, "{\"barcode\":\"CORR-01\",\"success\":true}", "回写成功",
            DateTimeOffset.UtcNow);

        // Act 1: 写入独立 telemetry 库
        await _store.AppendBatchAsync([entry1, entry2], CancellationToken.None);

        // Act 2: 分页查询
        var (items, total) = await _store.QueryLogsAsync(
            deviceId: "CAM-01",
            stationId: null,
            correlationId: "CORR-01",
            barcode: "BOX-01",
            status: null,
            fromUtc: null,
            toUtc: null,
            page: 1,
            pageSize: 20,
            CancellationToken.None);

        // Assert 2
        Assert.Equal(1, total);
        Assert.Single(items);
        Assert.Equal("CAM-01", items[0].DeviceId);
        Assert.Equal(entry1.RawData, items[0].RawData);

        // Act 3: 按 correlationId 检索时序
        var timeline = await _store.GetTimelineByCorrelationIdAsync("CORR-01", CancellationToken.None);
        Assert.Equal(2, timeline.Count);
        Assert.Equal(timeline, await _store.GetTimelineByCorrelationIdAsync("BOX-01", CancellationToken.None));

        // Act 4: 统计与增量真空清理
        var stats = await _store.GetStatisticsAsync(DateTimeOffset.UtcNow.AddMinutes(-1), CancellationToken.None);
        Assert.Equal(2, stats.TodayTotal);
        Assert.Equal(150, stats.AvgScanLatencyMs);

        var vacuumResult = await _store.VacuumIncrementalAsync(100);
        Assert.True(vacuumResult >= 0);
    }

    [Fact]
    public async Task ExportExpiredLogsAsync_ShouldStreamOutExpiredRecords_AndSupportGzipArchiving()
    {
        // Arrange: 插入 8 天前的过期数据与今天的活跃数据
        var oldEntry = new DeviceInteractionEntry(
            101, "OLD-01", "ROBOT-01", "ZoneA",
            DeviceInteractionType.RobotCommand,
            InteractionDirection.Outbound,
            InteractionStatus.Success,
            25, "{\"coordX\":100.5}", "机械手坐标",
            DateTimeOffset.UtcNow.AddDays(-8));

        var freshEntry = new DeviceInteractionEntry(
            102, "FRESH-01", "ROBOT-02", "ZoneB",
            DeviceInteractionType.RobotFeedback,
            InteractionDirection.Inbound,
            InteractionStatus.Success,
            10, "{\"status\":\"Ready\"}", "机械手状态",
            DateTimeOffset.UtcNow);

        await _store.AppendBatchAsync([oldEntry, freshEntry], CancellationToken.None);

        // Act 1: 流式导出保留期为 7 天的过期记录
        var exportedList = new List<DeviceInteractionEntry>();
        var gzFile = Path.Combine(_testDir, "test-archive.ndjson.gz");

        await using (var fs = new FileStream(gzFile, FileMode.Create, FileAccess.Write))
        await using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionLevel.Optimal))
        await using (var sw = new StreamWriter(gz, System.Text.Encoding.UTF8))
        {
            var count = await _store.ExportExpiredLogsAsync(
                TimeSpan.FromDays(7),
                async chunk =>
                {
                    exportedList.AddRange(chunk);
                    foreach (var item in chunk)
                    {
                        var json = System.Text.Json.JsonSerializer.Serialize(item);
                        await sw.WriteLineAsync(json).ConfigureAwait(false);
                    }
                },
                CancellationToken.None);

            Assert.Equal(1, count);
        }

        // Assert 1: 仅 8 天前记录被导出
        Assert.Single(exportedList);
        Assert.Equal("OLD-01", exportedList[0].CorrelationId);
        Assert.True(File.Exists(gzFile));
        Assert.True(new FileInfo(gzFile).Length > 0);

        // Act 2: 清理并执行空间回收
        var deleted = await _store.CleanupExpiredLogsAsync(TimeSpan.FromDays(7), CancellationToken.None);
        Assert.Equal(1, deleted);

        var vacuum = await _store.VacuumIncrementalAsync(100);
        Assert.True(vacuum >= 0);
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();

        try
        {
            if (Directory.Exists(_testDir))
            {
                Directory.Delete(_testDir, recursive: true);
            }
        }
        catch
        {
        }
    }
}
