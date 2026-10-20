using Domec.DPS.Application.Production;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 20 托盘工位基线状态矩阵同步器实现类 (Feature 13)。
/// 负责在系统初始化及单箱码放完成、层满换层、换托离线等状态迁移时，将 6 大状态数组原子同步至 PLC。
/// </summary>
public sealed partial class PalletStationMatrixSynchronizer : BackgroundService, IPalletStationMatrixSynchronizer
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IDeviceWriteChannel _channel;
    private readonly IOptions<InspectionRuntimeOptions> _options;
    private readonly ILogger<PalletStationMatrixSynchronizer> _logger;

    // 内部镜像缓存（长度 21，1-based 索引，0 下标保留不对应物理工位）
    private readonly string[] _codes = new string[21];
    private readonly bool[] _statuses = new bool[21];
    private readonly int[] _totalLayers = new int[21];
    private readonly int[] _totalBoxes = new int[21];
    private readonly int[] _currentLayers = new int[21];
    private readonly int[] _currentBoxes = new int[21];
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public PalletStationMatrixSynchronizer(
        IServiceProvider serviceProvider,
        IDeviceWriteChannel channel,
        IOptions<InspectionRuntimeOptions> options,
        ILogger<PalletStationMatrixSynchronizer> logger)
    {
        _serviceProvider = serviceProvider;
        _channel = channel;
        _options = options;
        _logger = logger;

        for (var i = 0; i < 21; i++)
        {
            _codes[i] = string.Empty;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(_logger);
        try
        {
            await SyncAllStationsAsync(stoppingToken).ConfigureAwait(false);
            LogSyncSuccess(_logger);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 正常停机取消
        }
        catch (Exception ex)
        {
            LogSyncError(_logger, ex);
        }
    }

    public async ValueTask SyncAllStationsAsync(CancellationToken cancellationToken = default)
    {
        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetService<IProductionRepository>();

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (repo is not null)
            {
                var stations = await repo.ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
                foreach (var station in stations)
                {
                    if (PalletStationIndexMap.TryGetIndex(station.Id, out var index))
                    {
                        UpdateMemorySlot(index, station);
                    }
                }
            }
            else
            {
                // 无仓储时按 20 工位标准命名初始化默认基线（用于独立测试模式）
                for (var i = 1; i <= 20; i++)
                {
                    var id = PalletStationIndexMap.GetStationId(i);
                    _codes[i] = id;
                    _statuses[i] = true;
                }
            }

            await WriteMatrixToPlcAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async ValueTask SyncStationDeltaAsync(string stationId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stationId) || !PalletStationIndexMap.TryGetIndex(stationId, out var index))
        {
            return; // 非专机 20 工位（如普通线体工位），安全跳过 PLC 矩阵同步
        }

        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetService<IProductionRepository>();
        if (repo is null)
        {
            return;
        }

        var station = await repo.FindPalletStationAsync(stationId, cancellationToken).ConfigureAwait(false);
        if (station is null)
        {
            return;
        }

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            UpdateMemorySlot(index, station);
            await WriteMatrixToPlcAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async ValueTask SyncStationDeltaAsync(
        string stationId,
        int currentBox,
        int currentLayer,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stationId) || !PalletStationIndexMap.TryGetIndex(stationId, out var index))
        {
            return; // 非专机 20 工位，安全跳过
        }

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _currentBoxes[index] = currentBox;
            _currentLayers[index] = currentLayer;
            await WriteMatrixToPlcAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async ValueTask UpdateStationStatusAsync(
        string stationId,
        bool inService,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stationId) || !PalletStationIndexMap.TryGetIndex(stationId, out var index))
        {
            return; // 非专机 20 工位，安全跳过
        }

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _statuses[index] = inService;
            await WriteMatrixToPlcAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async ValueTask ResetStationCountersAsync(
        string stationId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stationId) || !PalletStationIndexMap.TryGetIndex(stationId, out var index))
        {
            return; // 非专机 20 工位，安全跳过
        }

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _currentBoxes[index] = 0;
            _currentLayers[index] = 0;
            _statuses[index] = true;
            await WriteMatrixToPlcAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public StationMatrixSnapshot GetMatrixSnapshot()
    {
        return new StationMatrixSnapshot(
            (string[])_codes.Clone(),
            (bool[])_statuses.Clone(),
            (int[])_totalLayers.Clone(),
            (int[])_totalBoxes.Clone(),
            (int[])_currentLayers.Clone(),
            (int[])_currentBoxes.Clone());
    }

    private void UpdateMemorySlot(int index, PalletStation station)
    {
        var cycle = station.CurrentCycle;
        _codes[index] = cycle?.Recipe.FinishedMaterialId.ToString() ?? station.Id;
        _statuses[index] = station.State is PalletStationState.Active or PalletStationState.Full;
        _totalLayers[index] = cycle?.Recipe.LayerCount ?? (cycle?.Recipe.Positions.Count > 0 ? cycle.Recipe.Positions.Max(p => p.LayerNumber) : 0);
        _totalBoxes[index] = cycle?.Recipe.TotalBoxes ?? (cycle?.Recipe.Positions.Count ?? 0);
        _currentLayers[index] = cycle?.Placements.Count > 0 ? cycle.Placements.Max(p => p.LayerNumber) : 0;
        _currentBoxes[index] = cycle?.Placements.Count ?? 0;
    }

    private async Task WriteMatrixToPlcAsync(CancellationToken cancellationToken)
    {
        var plcDeviceId = _options.Value?.PlcDeviceId ?? "PLC-01";
        var cmd = Guid.NewGuid();

        // 批量向 PLC 上位机读写区同步 6 组 21 元素数组
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletCodes, (string[])_codes.Clone(), cmd, cancellationToken).ConfigureAwait(false);
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletStatuses, (bool[])_statuses.Clone(), cmd, cancellationToken).ConfigureAwait(false);
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletTotalLayers, (int[])_totalLayers.Clone(), cmd, cancellationToken).ConfigureAwait(false);
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletTotalBoxes, (int[])_totalBoxes.Clone(), cmd, cancellationToken).ConfigureAwait(false);
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletCurrentLayers, (int[])_currentLayers.Clone(), cmd, cancellationToken).ConfigureAwait(false);
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletCurrentBoxes, (int[])_currentBoxes.Clone(), cmd, cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(1050, LogLevel.Information, "PalletStationMatrixSynchronizer 启动，执行基线全量同步。")]
    private static partial void LogStarted(ILogger logger);

    [LoggerMessage(1051, LogLevel.Information, "20 工位基线状态矩阵全量同步成功。")]
    private static partial void LogSyncSuccess(ILogger logger);

    [LoggerMessage(1052, LogLevel.Error, "20 工位基线状态矩阵初始同步异常。")]
    private static partial void LogSyncError(ILogger logger, Exception ex);
}
