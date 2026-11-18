using System;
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
/// 设备通信与交互日志防膨胀滚动淘汰后台服务：
/// 1. 每小时自动运行一次，动态从系统参数 (ISystemConfigStore) 读取在线配置；
/// 2. 时间窗口清理 (TTL)：默认清除超过 7 天的旧日志；
/// 3. 硬上限容量熔断 (Cap)：限制总行数不超过 100,000 条，超出时分批 FIFO 淘汰，锁定工控机磁盘占用 ≤ 30MB。
/// </summary>
public sealed class DeviceInteractionLogRetentionWorker : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);
    private const int DefaultRetentionDays = 7;
    private const int DefaultMaxRows = 100000;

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
        }

        // 1. 时间窗口清理 (TTL)
        var deletedTtl = await store.CleanupExpiredLogsAsync(TimeSpan.FromDays(retentionDays), cancellationToken).ConfigureAwait(false);

        // 2. 容量硬上限熔断 (Cap)
        var deletedCap = await store.EnforceMaxRowCountAsync(maxRows, 5000, cancellationToken).ConfigureAwait(false);

        if (deletedTtl > 0 || deletedCap > 0)
        {
            RuntimeLog.DeviceInteractionRetentionSummary(_log, deletedTtl, deletedCap, retentionDays, maxRows);
            // 3. 增量整理向操作系统物理归还释放的数据页 (Incremental Vacuum)
            await store.VacuumIncrementalAsync(1000, cancellationToken).ConfigureAwait(false);
        }
    }
}
