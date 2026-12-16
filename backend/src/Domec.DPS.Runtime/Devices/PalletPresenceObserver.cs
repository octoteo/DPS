using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Production;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 20 托盘工位「托盘在位」垛状态只读观察器。
///
/// 业务背景（Why）：现场以 PLC 维护的 <c>上位机读写变量.垛状态[1..20]</c> 作为托盘在位事实。
/// DPS 只读这 20 个元素，不再用物理托盘感应作业务判断，也不再覆盖写入垛状态。
///
/// 设计约束：
/// 1. 严格 Single Writer：状态落库必须经 <see cref="IProductionCoordinator"/> 提交
///    <c>Station.SetPalletPresence</c> 命令，由命令执行队列唯一串行写入；本类绝不直接调用仓储写方法。
/// 2. 通信失败不误清托盘：读取异常、质量非 Good 或失鲜时保留既有开工资格，现场观察记为未知。此约束尤其关键——
///    <see cref="IDeviceWriteChannel.ReadPointAsync"/> 在异常时会回退为 default + Good，
///    因此这里直接使用 <see cref="IDeviceIo"/>，确保「读不到 ≠ 无托盘」。
/// 3. 无变化不写库：仅当读值与已持久化状态不一致时才提交命令，避免 500ms 轮询刷爆命令台账。
/// 4. 非空闲工位只刷新现场观察：工位已有在途托盘作业（State != Empty）时，开工资格由作业流程主导，
///    不能由外部读数直接改写业务状态。
/// </summary>
public sealed partial class PalletPresenceObserver : BackgroundService
{
    /// <summary>轮询周期。500ms 供现场监视刷新，且远低于 OPC UA 会话压力阈值。</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// 读取选项：优先命中 OPC UA 订阅缓存（20 个感应点均登记为 ReadObserve，订阅推送即写入缓存），
    /// 仅当缓存失鲜时才发起一次真实读，避免每个周期击穿总线。
    /// </summary>
    private static readonly DeviceIoOptions PresenceReadOptions = new()
    {
        ReadMode = ReadMode.PreferCache,
        MaxDataAge = TimeSpan.FromSeconds(3),
        Timeout = TimeSpan.FromSeconds(2),
        RequestClass = DeviceIoRequestClass.Observation,
    };

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>回读命令的固定操作员标识，用于命令台账追溯「来源为设备回读而非人工操作」。</summary>
    private const string ActorUserId = "system:pallet-presence";

    private const string Reason = "PLC 垛状态回读自动同步";

    /// <summary>连续失败累计达到该值才告警一次，避免单点抖动刷屏。</summary>
    private const int DegradedFailureThreshold = 40;

    private readonly IServiceProvider _provider;
    private readonly IProductionCoordinator _coordinator;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PalletPresenceObserver> _logger;
    private readonly IPalletPresenceObservationStore _observationStore;

    /// <summary>工位编号 → 所属物理 PLC 逻辑设备（A 区 ROBOT-01，B 区 ROBOT-02）。</summary>
    private readonly Dictionary<string, DeviceId> _stationDevices;

    private int _consecutiveReadFailures;
    private int _degraded;
    private int _mappingMismatchLogged;

    public PalletPresenceObserver(
        IServiceProvider provider,
        IProductionCoordinator coordinator,
        IOptions<InspectionRuntimeOptions> options,
        ILogger<PalletPresenceObserver> logger,
        TimeProvider? timeProvider = null,
        IPalletPresenceObservationStore? observationStore = null)
    {
        _provider = provider;
        _coordinator = coordinator;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _observationStore = observationStore ?? new PalletPresenceObservationStore(_timeProvider);

        var robot1 = new DeviceId(ResolveDeviceId(options.Value?.RobotDeviceId, "ROBOT-01"));
        var robot2 = new DeviceId(ResolveDeviceId(options.Value?.Robot2DeviceId, "ROBOT-02"));

        // 索引 1~10（A101~A110）属一层 A 区机械手，11~20（B101~B110）属二层 B 区机械手。
        // 同一物理 PLC 承载双区点位，但设备台账登记为两个 LogicalDevice，因此按区分别寻址。
        _stationDevices = PalletStationIndexMap.AllStationIds.ToDictionary(
            stationId => stationId,
            stationId => PalletStationIndexMap.GetIndex(stationId) <= 10 ? robot1 : robot2,
            StringComparer.OrdinalIgnoreCase);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 无真实设备 I/O（最小容器、纯领域测试宿主）时整体跳过，绝不伪造托盘在位事实。
        if (_provider.GetService<IDeviceIo>() is null)
        {
            LogSkippedNoDeviceIo(_logger);
            return;
        }

        LogStarted(_logger, _stationDevices.Count);

        using var timer = new PeriodicTimer(PollInterval, _timeProvider);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
                {
                    break;
                }

                await SynchronizeOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // 单周期异常不得终止观察器：记录后等待下一周期自愈。
                LogCycleFailure(_logger, exception);
            }
        }

        LogStopped(_logger);
    }

    /// <summary>
    /// 执行一次全量回读：读取两组垛状态数组并按 1~20 下标取值，记录现场观察，并仅在允许的状态下提交业务同步命令。
    /// </summary>
    internal async Task SynchronizeOnceAsync(CancellationToken cancellationToken)
    {
        var deviceIo = _provider.GetService<IDeviceIo>();
        var repository = _provider.GetService<IProductionRepository>();
        if (deviceIo is null || repository is null)
        {
            return;
        }

        // 每周期只读一次工位投影，避免 20 次独立查询。
        var stations = await repository.ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
        if (stations.Count == 0)
        {
            return;
        }

        var byId = new Dictionary<string, PalletStation>(StringComparer.OrdinalIgnoreCase);
        foreach (var station in stations)
        {
            if (PalletStationIndexMap.TryGetIndex(station.Id, out _))
            {
                byId[station.Id] = station;
            }
        }

        // 叉车离线换托期间的工位由换托状态机主导，跳过以免提交必然被拒绝的命令。
        var forklift = _provider.GetService<ForkliftOfflineSafetyService>();

        var readFailures = 0;
        var statusArrays = new Dictionary<DeviceId, bool[]?>();
        foreach (var (stationId, deviceId) in _stationDevices)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!byId.TryGetValue(stationId, out var station))
            {
                continue;
            }

            // 业务状态只能按数据库登记的标准下标绑定到同一个物理槽位，不能仅凭工位名称猜点位。
            if (!PalletStationIndexMap.TryGetIndex(station.Id, out var index) ||
                station.Configuration.PlcIndex != index)
            {
                if (Interlocked.Exchange(ref _mappingMismatchLogged, 1) == 0)
                {
                    LogMappingMismatch(_logger, station.Id, station.Configuration.PlcIndex, index);
                }
                _observationStore.Record(stationId, null, _timeProvider.GetUtcNow());
                continue;
            }

            if (!statusArrays.TryGetValue(deviceId, out var statuses))
            {
                statuses = await TryReadStatusesAsync(deviceIo, deviceId, cancellationToken)
                    .ConfigureAwait(false);
                statusArrays[deviceId] = statuses;
            }

            bool? sensed = statuses is null ? null : statuses[index];
            _observationStore.Record(stationId, sensed, _timeProvider.GetUtcNow());
            if (sensed is null)
            {
                readFailures++;
                continue;
            }

            // 非空闲或换托流程中的工位仍更新现场观察，但业务开工资格由各自流程主导。
            if (station.State != PalletStationState.Empty ||
                (forklift is not null && !forklift.IsStationInService(station.Id)))
            {
                continue;
            }

            if (station.IsPalletPresent == sensed.Value)
            {
                continue;
            }

            await SubmitPresenceCommandAsync(station, sensed.Value, cancellationToken).ConfigureAwait(false);
        }

        TrackReadHealth(readFailures);
    }

    /// <summary>
    /// 读取完整垛状态数组。<c>null</c> 表示不可采信（通信异常、质量不合格、失鲜或长度不符）。
    /// </summary>
    private static async ValueTask<bool[]?> TryReadStatusesAsync(
        IDeviceIo deviceIo,
        DeviceId deviceId,
        CancellationToken cancellationToken)
    {
        try
        {
            var point = PalletStationIndexMap.GetPalletStatusesPoint();
            var value = await deviceIo
                .ReadAsync(deviceId, point, PresenceReadOptions, cancellationToken)
                .ConfigureAwait(false);

            // 质量不合格或失鲜等同于「读不到」，既不置位也不清位。
            return value.Quality == DeviceQuality.Good &&
                   value.Freshness == DeviceFreshness.Fresh &&
                   value.Value is { Length: var length } &&
                   length == PalletStationIndexMap.MatrixLength
                ? value.Value
                : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // 单点读失败不阻塞其余工位，也不改变该工位既有事实。
            return null;
        }
    }

    /// <summary>
    /// 经命令队列提交托盘在位同步命令（Single Writer 唯一写入口）。
    /// </summary>
    private async ValueTask SubmitPresenceCommandAsync(
        PalletStation station,
        bool isPresent,
        CancellationToken cancellationToken)
    {
        var intent = new StationSetPalletPresenceIntent(station.Id, isPresent);
        var submission = new CommandSubmission(
            Guid.NewGuid(),
            CommandTypes.StationSetPalletPresence,
            station.StateVersion,
            Reason,
            _timeProvider.GetUtcNow(),
            JsonSerializer.Serialize(intent, JsonOptions),
            ActorUserId,
            Guid.NewGuid().ToString("N"));

        try
        {
            var receipt = await _coordinator.SubmitAsync(submission, cancellationToken).ConfigureAwait(false);
            LogPresenceSubmitted(_logger, station.Id, isPresent, receipt.Duplicate);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // 常见于版本冲突（操作员同时手工修改）或工位被预占；下一周期将基于最新投影重试。
            LogSubmitFailed(_logger, station.Id, isPresent, exception.Message);
        }
    }

    /// <summary>
    /// 维护读取健康度：恢复时清零并提示，连续失败达到阈值才告警一次。
    /// </summary>
    private void TrackReadHealth(int failureCount)
    {
        if (failureCount == 0)
        {
            if (Volatile.Read(ref _consecutiveReadFailures) > 0)
            {
                Volatile.Write(ref _consecutiveReadFailures, 0);
                if (Interlocked.Exchange(ref _degraded, 0) != 0)
                {
                    LogReadRecovered(_logger);
                }
            }

            return;
        }

        var total = Interlocked.Add(ref _consecutiveReadFailures, failureCount);
        if (total >= DegradedFailureThreshold && Interlocked.Exchange(ref _degraded, 1) == 0)
        {
            LogReadDegraded(_logger, total);
        }
    }

    private static string ResolveDeviceId(string? configured, string fallback) =>
        string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();

    [LoggerMessage(1070, LogLevel.Information, "垛状态读取观察器启动，周期 500ms，覆盖 {StationCount} 个工位。")]
    private static partial void LogStarted(ILogger logger, int stationCount);

    [LoggerMessage(1071, LogLevel.Information, "垛状态读取观察器已停止。")]
    private static partial void LogStopped(ILogger logger);

    [LoggerMessage(1072, LogLevel.Warning, "未注册设备 I/O，垛状态读取观察器跳过启动（不伪造托盘在位事实）。")]
    private static partial void LogSkippedNoDeviceIo(ILogger logger);

    [LoggerMessage(1073, LogLevel.Information, "已提交托盘在位同步命令：工位 {StationId} → 在位 {IsPresent}（重复 {Duplicate}）。")]
    private static partial void LogPresenceSubmitted(ILogger logger, string stationId, bool isPresent, bool duplicate);

    [LoggerMessage(1074, LogLevel.Warning, "提交工位 {StationId} 托盘在位同步命令（目标 {IsPresent}）被拒绝，将在下一周期重试: {Error}")]
    private static partial void LogSubmitFailed(ILogger logger, string stationId, bool isPresent, string error);

    [LoggerMessage(1075, LogLevel.Warning, "垛状态连续读取失败累计 {Failures} 次，工位已确认在位暂按既有值保持，现场观察显示未知。")]
    private static partial void LogReadDegraded(ILogger logger, int failures);

    [LoggerMessage(1076, LogLevel.Information, "垛状态读取已恢复正常。")]
    private static partial void LogReadRecovered(ILogger logger);

    [LoggerMessage(1077, LogLevel.Error, "垛状态读取周期发生未捕获异常，等待下一周期自愈。")]
    private static partial void LogCycleFailure(ILogger logger, Exception exception);

    [LoggerMessage(1078, LogLevel.Warning, "工位 {StationId} 的设备下标配置 {ConfiguredIndex} 与标准垛状态下标 {ExpectedIndex} 不一致，已跳过读取和同步。")]
    private static partial void LogMappingMismatch(ILogger logger, string stationId, int? configuredIndex, int expectedIndex);
}
