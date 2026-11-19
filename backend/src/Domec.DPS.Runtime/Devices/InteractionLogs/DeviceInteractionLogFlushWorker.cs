using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Application.Devices;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Devices.InteractionLogs;

/// <summary>
/// 设备通信与交互日志异步批量落库后台服务：
/// 1. 每 500ms 或达到 100 条执行一次单事务批量插入，将磁盘 I/O 放大降至最低；
/// 2. 宿主优雅停机时清空通道中剩余日志，保证数据完整不丢。
/// </summary>
public sealed class DeviceInteractionLogFlushWorker : BackgroundService
{
    private const int BatchSizeThreshold = 100;
    private static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(500);

    private readonly IDeviceInteractionLogger _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<DeviceInteractionLogFlushWorker> _log;

    public DeviceInteractionLogFlushWorker(
        IDeviceInteractionLogger logger,
        IServiceProvider serviceProvider,
        ILogger<DeviceInteractionLogFlushWorker> log)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<DeviceInteractionEntry>(BatchSizeThreshold);
        var sw = Stopwatch.StartNew();

        // 启动时优先尝试补偿回补上次异常停机残留的本地转储日志
        await TryReplaySpilloverFilesAsync(stoppingToken).ConfigureAwait(false);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // 等待有日志可读或超时刷盘
                while (_logger.Reader.TryRead(out var item))
                {
                    batch.Add(item);
                    if (batch.Count >= BatchSizeThreshold)
                    {
                        break;
                    }
                }

                if (batch.Count >= BatchSizeThreshold || (batch.Count > 0 && sw.Elapsed >= FlushInterval))
                {
                    await FlushBatchAsync(batch, stoppingToken).ConfigureAwait(false);
                    sw.Restart();
                }

                if (batch.Count == 0)
                {
                    using var timeoutCts = new CancellationTokenSource(FlushInterval);
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeoutCts.Token);
                    try
                    {
                        if (await _logger.Reader.WaitToReadAsync(linked.Token).ConfigureAwait(false))
                        {
                            // 唤醒后直接进入下一轮读取
                            continue;
                        }
                    }
                    catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
                    {
                        // 周期性超时唤醒检测
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                RuntimeLog.DeviceInteractionFlushError(_log, ex);
                await Task.Delay(1000, stoppingToken).ConfigureAwait(false);
            }
        }

        // 停机最终清刷 (Drain remaining logs)
        while (_logger.Reader.TryRead(out var remaining))
        {
            batch.Add(remaining);
            if (batch.Count >= BatchSizeThreshold)
            {
                await FlushBatchAsync(batch, CancellationToken.None).ConfigureAwait(false);
            }
        }

        if (batch.Count > 0)
        {
            await FlushBatchAsync(batch, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async ValueTask FlushBatchAsync(List<DeviceInteractionEntry> batch, CancellationToken cancellationToken)
    {
        if (batch.Count == 0) return;

        const int maxRetries = 3;
        var delay = TimeSpan.FromMilliseconds(50);
        bool persisted = false;

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var store = scope.ServiceProvider.GetService<IDeviceInteractionLogStore>();
                if (store is not null)
                {
                    await store.AppendBatchAsync(batch, cancellationToken).ConfigureAwait(false);
                    persisted = true;
                    break;
                }
            }
            catch (Exception ex) when (attempt < maxRetries && !cancellationToken.IsCancellationRequested)
            {
                RuntimeLog.DeviceInteractionFlushError(_log, ex);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                delay *= 2; // 指数退避：50ms -> 100ms -> 200ms
            }
            catch (Exception ex)
            {
                RuntimeLog.DeviceInteractionFlushError(_log, ex);
                break;
            }
        }

        if (persisted)
        {
            // 写入正常后，检查并流式回补本地遗留的转储容灾文件
            await TryReplaySpilloverFilesAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // 数据库重试耗尽，紧急转储本地 NDJSON 磁盘文件，绝不丢失数据
            await SpilloverToLocalDiskAsync(batch).ConfigureAwait(false);
        }

        batch.Clear();
    }

    private string GetSpilloverDirectory()
    {
        var config = _serviceProvider.GetService<Microsoft.Extensions.Configuration.IConfiguration>();
        var dataRoot = config?["Paths:DataRoot"];
        var root = !string.IsNullOrWhiteSpace(dataRoot) ? dataRoot : AppContext.BaseDirectory;
        return Path.Combine(root, "data", "spillover");
    }

    private async Task SpilloverToLocalDiskAsync(List<DeviceInteractionEntry> entries)
    {
        try
        {
            var dir = GetSpilloverDirectory();
            Directory.CreateDirectory(dir);
            var filePath = Path.Combine(dir, $"telemetry-{DateTime.UtcNow:yyyyMMdd}.ndjson");
            var lines = new List<string>(entries.Count);
            foreach (var item in entries)
            {
                lines.Add(JsonSerializer.Serialize(item));
            }
            await File.AppendAllLinesAsync(filePath, lines).ConfigureAwait(false);
            RuntimeLog.DeviceInteractionSpilloverSaved(_log, entries.Count, filePath);
        }
        catch (Exception ex)
        {
            RuntimeLog.DeviceInteractionSpilloverError(_log, ex);
        }
    }

    private async ValueTask TryReplaySpilloverFilesAsync(CancellationToken cancellationToken)
    {
        try
        {
            var dir = GetSpilloverDirectory();
            if (!Directory.Exists(dir)) return;

            var files = Directory.GetFiles(dir, "telemetry-*.ndjson");
            if (files.Length == 0) return;

            using var scope = _serviceProvider.CreateScope();
            var store = scope.ServiceProvider.GetService<IDeviceInteractionLogStore>();
            if (store is null) return;

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var lines = await File.ReadAllLinesAsync(file, cancellationToken).ConfigureAwait(false);
                if (lines.Length == 0)
                {
                    File.Delete(file);
                    continue;
                }

                var entries = new List<DeviceInteractionEntry>(lines.Length);
                foreach (var line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        var entry = JsonSerializer.Deserialize<DeviceInteractionEntry>(line);
                        if (entry is not null)
                        {
                            entries.Add(entry);
                        }
                    }
                    catch
                    {
                        // 忽略损坏单行，确保健康数据最大化回补
                    }
                }

                if (entries.Count > 0)
                {
                    await store.AppendBatchAsync(entries, cancellationToken).ConfigureAwait(false);
                    RuntimeLog.DeviceInteractionSpilloverReplayed(_log, entries.Count, file);
                }

                File.Delete(file);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            RuntimeLog.DeviceInteractionFlushError(_log, ex);
        }
    }
}
