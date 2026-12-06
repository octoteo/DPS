using System.Threading.Channels;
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
/// 依据高可用架构规范 (F-03, F-04)：
/// 1. 内部数组更新与快照克隆由 _stateLock 严格互斥保护，杜绝并发读写产生撕裂；
/// 2. 状态变动推送至后台有界 Channel 异步派发，Single Writer 生产链路零 I/O 阻塞；
/// 3. 后台消费具备合批（Coalescing）机制，高频更新时仅写最新快照，大幅减轻现场 OPC UA 总线负载。
/// </summary>
public sealed partial class PalletStationMatrixSynchronizer : BackgroundService, IPalletStationMatrixSynchronizer
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IDeviceWriteChannel _channel;
    private readonly IOptions<InspectionRuntimeOptions> _options;
    private readonly ILogger<PalletStationMatrixSynchronizer> _logger;

    // 矩阵尺寸来自当前设备契约，逻辑扩展工位不会占用 PLC 槽位。
    private readonly string[] _codes = new string[PalletStationIndexMap.MatrixLength];
    private readonly bool[] _statuses = new bool[PalletStationIndexMap.MatrixLength];
    private readonly int[] _totalLayers = new int[PalletStationIndexMap.MatrixLength];
    private readonly int[] _totalBoxes = new int[PalletStationIndexMap.MatrixLength];
    private readonly int[] _currentLayers = new int[PalletStationIndexMap.MatrixLength];
    private readonly int[] _currentBoxes = new int[PalletStationIndexMap.MatrixLength];

    // F-04: 内存状态更新与快照克隆互斥锁（纳秒级操作，零死锁风险）
    private readonly object _stateLock = new();

    // F-03: 后台异步写入队列（有界 10 帧，溢出时丢弃最旧帧，保留最新状态）
    private readonly Channel<StationMatrixSnapshot> _writeQueue;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _backgroundConsumerTask;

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

        Array.Fill(_codes, string.Empty);

        _writeQueue = Channel.CreateBounded<StationMatrixSnapshot>(
            new BoundedChannelOptions(10)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });

        _backgroundConsumerTask = Task.Run(ProcessWriteQueueAsync);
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

        StationMatrixSnapshot snapshot;
        if (repo is not null)
        {
            var stations = await repo.ReadBoundPalletStationsAsync(cancellationToken).ConfigureAwait(false);
            lock (_stateLock)
            {
                foreach (var station in stations)
                {
                    if (TryGetPhysicalIndex(station, out var index))
                    {
                        UpdateMemorySlot(index, station);
                    }
                }

                snapshot = CloneSnapshotCore();
            }
        }
        else
        {
            lock (_stateLock)
            {
                // 无仓储时按 20 工位标准命名初始化默认基线（用于独立测试模式）
                for (var i = 1; i < PalletStationIndexMap.MatrixLength; i++)
                {
                    var id = PalletStationIndexMap.GetStationId(i);
                    _codes[i] = id;
                    _statuses[i] = true;
                }

                snapshot = CloneSnapshotCore();
            }
        }

        // 基线全量初始化时直接同步一次，确保系统就绪且测试立即可见
        await WriteSnapshotToPlcAsync(snapshot, cancellationToken).ConfigureAwait(false);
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

        EnqueueStation(station);
    }

    public void EnqueueStation(PalletStation station)
    {
        if (!TryGetPhysicalIndex(station, out var index)) return;
        lock (_stateLock)
        {
            UpdateMemorySlot(index, station);
            _writeQueue.Writer.TryWrite(CloneSnapshotCore());
        }
    }

    private static bool TryGetPhysicalIndex(PalletStation station, out int index) =>
        PalletStationIndexMap.TryGetIndex(station.Id, out index) && station.Configuration.PlcIndex == index;

    public ValueTask SyncStationDeltaAsync(
        string stationId,
        int currentBox,
        int currentLayer,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stationId) || !PalletStationIndexMap.TryGetIndex(stationId, out var index))
        {
            return ValueTask.CompletedTask; // 非专机 20 工位，安全跳过
        }

        StationMatrixSnapshot snapshot;
        lock (_stateLock)
        {
            _currentBoxes[index] = currentBox;
            _currentLayers[index] = currentLayer;
            snapshot = CloneSnapshotCore();
        }

        _writeQueue.Writer.TryWrite(snapshot);
        return ValueTask.CompletedTask;
    }

    public ValueTask UpdateStationStatusAsync(
        string stationId,
        bool inService,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stationId) || !PalletStationIndexMap.TryGetIndex(stationId, out var index))
        {
            return ValueTask.CompletedTask; // 非专机 20 工位，安全跳过
        }

        StationMatrixSnapshot snapshot;
        lock (_stateLock)
        {
            _statuses[index] = inService;
            snapshot = CloneSnapshotCore();
        }

        _writeQueue.Writer.TryWrite(snapshot);
        return ValueTask.CompletedTask;
    }

    public ValueTask ResetStationCountersAsync(
        string stationId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stationId) || !PalletStationIndexMap.TryGetIndex(stationId, out var index))
        {
            return ValueTask.CompletedTask; // 非专机 20 工位，安全跳过
        }

        StationMatrixSnapshot snapshot;
        lock (_stateLock)
        {
            _currentBoxes[index] = 0;
            _currentLayers[index] = 0;
            _statuses[index] = true;
            snapshot = CloneSnapshotCore();
        }

        _writeQueue.Writer.TryWrite(snapshot);
        return ValueTask.CompletedTask;
    }

    public StationMatrixSnapshot GetMatrixSnapshot()
    {
        lock (_stateLock)
        {
            return CloneSnapshotCore();
        }
    }

    private StationMatrixSnapshot CloneSnapshotCore()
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
        var cycle = station.State == PalletStationState.Empty ? null : station.CurrentCycle;
        _codes[index] = cycle?.Recipe.RecipeCode ?? station.Id;
        _statuses[index] = station.Configuration.IsEnabled && station.IsPalletPresent &&
            station.State is PalletStationState.Active or PalletStationState.Full;
        _totalLayers[index] = cycle?.Recipe.LayerCount ?? (cycle?.Recipe.Positions.Count > 0 ? cycle.Recipe.Positions.Max(p => p.LayerNumber) : 0);
        _totalBoxes[index] = cycle?.Recipe.TotalBoxes ?? (cycle?.Recipe.Positions.Count ?? 0);
        _currentLayers[index] = cycle?.Placements.Count > 0 ? cycle.Placements.Max(p => p.LayerNumber) : 0;
        _currentBoxes[index] = cycle?.Placements.Count ?? 0;
    }

    private async Task ProcessWriteQueueAsync()
    {
        var token = _cts.Token;
        try
        {
            var reader = _writeQueue.Reader;
            while (await reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                while (reader.TryRead(out var snapshot))
                {
                    // 合批优化：若当前队列中有更新的快照，直接折叠至最新帧
                    while (reader.TryRead(out var newer))
                    {
                        snapshot = newer;
                    }

                    try
                    {
                        await WriteSnapshotToPlcAsync(snapshot, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        LogAsyncWriteFailure(_logger, ex);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // 正常取消
        }
        catch (Exception ex)
        {
            LogConsumerUnhandledError(_logger, ex);
        }
    }

    private async Task WriteSnapshotToPlcAsync(StationMatrixSnapshot snapshot, CancellationToken cancellationToken)
    {
        var plcDeviceId = _options.Value?.RobotDeviceId ?? "ROBOT-01";
        var cmd = Guid.NewGuid();

        // 按设备契约批量同步六组物理工位状态数组。
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletCodes, snapshot.Codes, cmd, cancellationToken).ConfigureAwait(false);
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletStatuses, snapshot.Statuses, cmd, cancellationToken).ConfigureAwait(false);
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletTotalLayers, snapshot.TotalLayers, cmd, cancellationToken).ConfigureAwait(false);
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletTotalBoxes, snapshot.TotalBoxes, cmd, cancellationToken).ConfigureAwait(false);
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletCurrentLayers, snapshot.CurrentLayers, cmd, cancellationToken).ConfigureAwait(false);
        await _channel.WritePointAsync(plcDeviceId, PalletizerRobotProfile.Host.PalletCurrentBoxes, snapshot.CurrentBoxes, cmd, cancellationToken).ConfigureAwait(false);
    }

    private int _disposed;

    public override void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _writeQueue.Writer.TryComplete();
        try
        {
            if (!_cts.IsCancellationRequested)
            {
                _cts.Cancel();
            }
        }
        catch (ObjectDisposedException)
        {
            // 已被释放，忽略
        }

        try
        {
            _backgroundConsumerTask.GetAwaiter().GetResult();
        }
        catch
        {
            // 忽略取消异常
        }

        try
        {
            _cts.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // 忽略
        }

        base.Dispose();
    }

    [LoggerMessage(1050, LogLevel.Information, "PalletStationMatrixSynchronizer 启动，执行基线全量同步。")]
    private static partial void LogStarted(ILogger logger);

    [LoggerMessage(1051, LogLevel.Information, "20 工位基线状态矩阵全量同步成功。")]
    private static partial void LogSyncSuccess(ILogger logger);

    [LoggerMessage(1052, LogLevel.Error, "20 工位基线状态矩阵初始同步异常。")]
    private static partial void LogSyncError(ILogger logger, Exception ex);

    [LoggerMessage(1053, LogLevel.Warning, "后台异步同步 20 工位矩阵至 PLC 写入失败。")]
    private static partial void LogAsyncWriteFailure(ILogger logger, Exception ex);

    [LoggerMessage(1054, LogLevel.Error, "20 工位矩阵同步后台消费者发生未捕获异常。")]
    private static partial void LogConsumerUnhandledError(ILogger logger, Exception ex);
}
