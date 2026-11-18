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
        _provider = services.BuildServiceProvider(validateScopes: true);

        _store = _provider.GetRequiredService<IDeviceInteractionLogStore>();
        _telemetryClient = _provider.GetRequiredService<ITelemetrySqlSugarClient>();

        return Task.CompletedTask;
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
            DateTimeOffset.UtcNow);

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
            correlationId: null,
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

        // Act 3: 按 correlationId 检索时序
        var timeline = await _store.GetTimelineByCorrelationIdAsync("CORR-01", CancellationToken.None);
        Assert.Equal(2, timeline.Count);

        // Act 4: 统计与增量真空清理
        var stats = await _store.GetStatisticsAsync(DateTimeOffset.UtcNow.AddMinutes(-1), CancellationToken.None);
        Assert.Equal(2, stats.TodayTotal);
        Assert.Equal(150, stats.AvgScanLatencyMs);

        var vacuumResult = await _store.VacuumIncrementalAsync(100);
        Assert.True(vacuumResult >= 0);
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
