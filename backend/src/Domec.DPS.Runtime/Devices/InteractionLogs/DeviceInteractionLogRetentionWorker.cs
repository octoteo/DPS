using System;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Devices.InteractionLogs;

/// <summary>
/// 设备通信与交互日志防膨胀滚动淘汰与分级归档后台服务：
/// 1. 每小时自动运行一次，动态从系统参数 (ISystemConfigStore) 读取在线配置；
/// 2. 清理前流式压缩归档 (Cold Archive)：在清理超过 retentionWindow 的日志前，流式压缩导出为 data/archives/telemetry/*.ndjson.gz；
/// 3. 时间窗口清理 (TTL)：默认清除超过 7 天的已归档旧日志；
/// 4. 硬上限容量熔断 (Cap)：限制总行数不超过 100,000 条，超出时分批 FIFO 淘汰，锁定工控机磁盘占用 ≤ 30MB；
/// 5. 增量碎片物理回收 (Incremental Vacuum)：主动向操作系统归还释放的物理磁盘页；
/// 6. 归档包生命周期管理：自动淘汰超过 90 天的冷归档压缩包。
/// </summary>
public sealed class DeviceInteractionLogRetentionWorker : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);
    private const int DefaultRetentionDays = 7;
    private const int DefaultMaxRows = 100000;
    private const int DefaultArchiveRetentionDays = 90;

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<DeviceInteractionLogRetentionWorker> _log;

    public DeviceInteractionLogRetentionWorker(
        IServiceProvider serviceProvider,
        ILogger<DeviceInteractionLogRetentionWorker> log)
    {
        _serviceProvider = serviceProvider;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 启动后延时 30 秒执行首次检查，避免抢占启动临界区
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken).ConfigureAwait(false);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunCleanupCycleAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                RuntimeLog.DeviceInteractionRetentionError(_log, ex);
            }

            await Task.Delay(CheckInterval, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task RunCleanupCycleAsync(CancellationToken cancellationToken)
    {
        using var scope = _serviceProvider.CreateScope();
        var store = scope.ServiceProvider.GetService<IDeviceInteractionLogStore>();
        var configReader = scope.ServiceProvider.GetService<ISystemConfigReader>();
        if (store is null) return;

        int retentionDays = DefaultRetentionDays;
        int maxRows = DefaultMaxRows;
        int archiveRetentionDays = DefaultArchiveRetentionDays;

        if (configReader is not null)
        {
            var days = await configReader.GetValueAsync<int>("device.log.retention.days", cancellationToken).ConfigureAwait(false);
            if (days.HasValue && days.Value > 0)
            {
                retentionDays = Math.Clamp(days.Value, 1, 90);
            }

            var maxRowsVal = await configReader.GetValueAsync<int>("device.log.max.rows", cancellationToken).ConfigureAwait(false);
            if (maxRowsVal.HasValue && maxRowsVal.Value > 0)
            {
                maxRows = Math.Clamp(maxRowsVal.Value, 10000, 500000);
            }

            var archiveDaysVal = await configReader.GetValueAsync<int>("device.log.archive.days", cancellationToken).ConfigureAwait(false);
            if (archiveDaysVal.HasValue && archiveDaysVal.Value > 0)
            {
                archiveRetentionDays = Math.Clamp(archiveDaysVal.Value, 30, 365);
            }
        }

        var retentionWindow = TimeSpan.FromDays(retentionDays);

        // 1. 清理前流式压缩归档 (Archive-Before-Delete)
        await ArchiveExpiredLogsAsync(store, retentionWindow, cancellationToken).ConfigureAwait(false);

        // 2. 时间窗口清理 (TTL)
        var deletedTtl = await store.CleanupExpiredLogsAsync(retentionWindow, cancellationToken).ConfigureAwait(false);

        // 3. 容量硬上限熔断 (Cap)
        var deletedCap = await store.EnforceMaxRowCountAsync(maxRows, 5000, cancellationToken).ConfigureAwait(false);

        if (deletedTtl > 0 || deletedCap > 0)
        {
            RuntimeLog.DeviceInteractionRetentionSummary(_log, deletedTtl, deletedCap, retentionDays, maxRows);
            // 4. 增量整理向操作系统物理归还释放的数据页 (Incremental Vacuum)
            await store.VacuumIncrementalAsync(1000, cancellationToken).ConfigureAwait(false);
        }

        // 5. 冷归档历史压缩包老化淘汰
        CleanupOldArchives(archiveRetentionDays, GetArchiveDirectory());
    }

    private string GetArchiveDirectory()
    {
        var config = _serviceProvider.GetService<Microsoft.Extensions.Configuration.IConfiguration>();
        var dataRoot = config?["Paths:DataRoot"];
        var root = !string.IsNullOrWhiteSpace(dataRoot) ? dataRoot : AppContext.BaseDirectory;
        return Path.Combine(root, "data", "archives", "telemetry");
    }

    private async Task ArchiveExpiredLogsAsync(
        IDeviceInteractionLogStore store,
        TimeSpan retentionWindow,
        CancellationToken cancellationToken)
    {
        try
        {
            var archiveDir = GetArchiveDirectory();
            Directory.CreateDirectory(archiveDir);

            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            var finalFile = Path.Combine(archiveDir, $"telemetry-{timestamp}.ndjson.gz");
            var tmpFile = finalFile + ".tmp";

            int totalArchived = 0;

            await using (var fileStream = new FileStream(tmpFile, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 65536, useAsync: true))
            await using (var gzipStream = new GZipStream(fileStream, CompressionLevel.Optimal))
            await using (var writer = new StreamWriter(gzipStream, System.Text.Encoding.UTF8))
            {
                totalArchived = await store.ExportExpiredLogsAsync(
                    retentionWindow,
                    async chunk =>
                    {
                        foreach (var entry in chunk)
                        {
                            var line = JsonSerializer.Serialize(entry);
                            await writer.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
                        }
                    },
                    cancellationToken).ConfigureAwait(false);

                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (totalArchived > 0)
            {
                if (File.Exists(finalFile)) File.Delete(finalFile);
                File.Move(tmpFile, finalFile);
                var fi = new FileInfo(finalFile);
                RuntimeLog.DeviceInteractionArchived(_log, finalFile, totalArchived, fi.Length);
            }
            else
            {
                if (File.Exists(tmpFile)) File.Delete(tmpFile);
            }
        }
        catch (Exception ex)
        {
            RuntimeLog.DeviceInteractionRetentionError(_log, ex);
        }
    }

    private static void CleanupOldArchives(int archiveRetentionDays, string archiveDir)
    {
        try
        {
            if (!Directory.Exists(archiveDir)) return;

            var cutoff = DateTime.UtcNow.AddDays(-archiveRetentionDays);
            var files = Directory.GetFiles(archiveDir, "telemetry-*.ndjson.gz");
            foreach (var file in files)
            {
                try
                {
                    var fi = new FileInfo(file);
                    if (fi.CreationTimeUtc < cutoff)
                    {
                        fi.Delete();
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }
}
