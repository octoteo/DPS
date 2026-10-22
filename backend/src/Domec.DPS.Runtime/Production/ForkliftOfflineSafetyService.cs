using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Production;

/// <summary>
/// 叉车工位换托全生命周期状态枚举。
/// InService -> OfflineRequested -> OfflinePermitted -> ChangingPallet -> StationReset -> InService
/// </summary>
public enum ForkliftStationLifecycleState
{
    /// <summary>在线正常生产码垛中。</summary>
    InService,

    /// <summary>已触发离线换托申请，等待机械手安全避让。</summary>
    OfflineRequested,

    /// <summary>机械手已完成安全避让，已点亮现场指示灯允许叉车进场作业。</summary>
    OfflinePermitted,

    /// <summary>满托盘已被叉车移走，工位处于换托过程中（托盘在位感应为 false）。</summary>
    ChangingPallet,

    /// <summary>新空托盘已放入工位（托盘在位感应为 true），等待操作员按下确认按钮。</summary>
    StationReset,
}

/// <summary>
/// 叉车安全换托离线交互全生命周期与防冲撞安全互锁服务 (Feature 14)。
/// 构建三层安全防线：
/// 1. 互锁 1（安全避让）：离线申请时校验机械手脱离干涉区（待料位或 Z >= 850mm）方放行离线并点亮按钮绿灯；
/// 2. 互锁 2（放料排他）：工位离线时规划排他，若下发放料强制拦截并报错 ErrorCode 180 (PalletStationOffline)；
/// 3. 互锁 3（在位感应与计数复位）：工位确认按钮触发时强校验托盘在位物理感应（fail-closed），通过后原子复位层箱计数并重回 InService。
/// </summary>
public sealed partial class ForkliftOfflineSafetyService
{
    private readonly IPalletStationMatrixSynchronizer? _matrixSynchronizer;
    private readonly IDeviceWriteChannel? _channel;
    private readonly IOptions<InspectionRuntimeOptions>? _options;
    private readonly ILogger<ForkliftOfflineSafetyService>? _logger;

    private readonly ConcurrentDictionary<string, ForkliftStationLifecycleState> _states =
        new(StringComparer.OrdinalIgnoreCase);

    public ForkliftOfflineSafetyService(
        IPalletStationMatrixSynchronizer? matrixSynchronizer = null,
        IDeviceWriteChannel? channel = null,
        IOptions<InspectionRuntimeOptions>? options = null,
        ILogger<ForkliftOfflineSafetyService>? logger = null)
    {
        _matrixSynchronizer = matrixSynchronizer;
        _channel = channel;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// 获取指定工位的当前离线换托生命周期状态。
    /// 必须为 A101~A110 或 B101~B110，否则抛出 ArgumentOutOfRangeException。
    /// </summary>
    public ForkliftStationLifecycleState GetStationState(string stationId)
    {
        PalletStationIndexMap.GetIndex(stationId); // 严格边界校验
        return _states.GetOrAdd(stationId.Trim().ToUpperInvariant(), ForkliftStationLifecycleState.InService);
    }

    /// <summary>
    /// 判定工位是否处于在线可用状态（InService）。
    /// 非专机 20 工位不受叉车离线状态机互锁约束，默认返回 true。
    /// </summary>
    public bool IsStationInService(string stationId)
    {
        if (string.IsNullOrWhiteSpace(stationId) || !PalletStationIndexMap.TryGetIndex(stationId, out _))
        {
            return true; // 非专机 20 工位默认可用
        }

        return GetStationState(stationId) == ForkliftStationLifecycleState.InService;
    }

    /// <summary>
    /// 判定机械手是否被允许进入该工位（只有 InService 时允许）。
    /// </summary>
    public bool CanRobotEnterStation(string stationId) =>
        IsStationInService(stationId);

    /// <summary>
    /// 互锁 2：校验放料目标工位是否合法。若处于离线状态，立即以 ErrorCode 180 拦截。
    /// </summary>
    public (bool IsValid, int ErrorCode, string ErrorMessage) ValidatePlacementTarget(string stationId)
    {
        if (CanRobotEnterStation(stationId))
        {
            return (true, PalletizerErrorCodes.Success, "工位处于在线状态允许放料");
        }

        return (
            false,
            PalletizerErrorCodes.PalletStationOffline,
            PalletizerErrorCodes.GetDescription(PalletizerErrorCodes.PalletStationOffline));
    }

    /// <summary>
    /// 触发离线申请 (InService -> OfflineRequested)。
    /// </summary>
    public bool RequestOffline(string stationId, string? reason = null)
    {
        var norm = stationId.Trim().ToUpperInvariant();
        PalletStationIndexMap.GetIndex(norm); // 严格边界校验

        var current = GetStationState(norm);
        if (current != ForkliftStationLifecycleState.InService)
        {
            if (_logger is not null)
            {
                LogDuplicateOfflineRequest(_logger, norm, current.ToString());
            }
            return false;
        }

        _states[norm] = ForkliftStationLifecycleState.OfflineRequested;
        if (_logger is not null)
        {
            LogOfflineRequested(_logger, norm, reason ?? "正常满托或人工申请");
        }
        return true;
    }

    /// <summary>
    /// 互锁 1：核验机械手避让并授权离线 (OfflineRequested -> OfflinePermitted)。
    /// 必须满足：针对该工位无在途任务，且机械手处于待料安全位或 Z >= 850mm（脱离托盘干涉区）。
    /// 授权通过后：更新状态矩阵 Statuses[i] = false，并点亮工位按钮绿灯 (ButtonGreenLight = true)。
    /// </summary>
    public async ValueTask<bool> TryGrantOfflinePermitAsync(
        string stationId,
        decimal robotZ,
        bool robotInSafeWaitPosition,
        bool hasActiveTaskForStation,
        CancellationToken cancellationToken = default)
    {
        var norm = stationId.Trim().ToUpperInvariant();
        PalletStationIndexMap.GetIndex(norm); // 严格边界校验

        if (GetStationState(norm) != ForkliftStationLifecycleState.OfflineRequested)
        {
            return false;
        }

        // 安全避让充要条件判定
        var safeToEnter = !hasActiveTaskForStation && (robotInSafeWaitPosition || robotZ >= 850.0m);
        if (!safeToEnter)
        {
            if (_logger is not null)
            {
                LogAvoidanceFailed(_logger, norm, hasActiveTaskForStation, robotInSafeWaitPosition, robotZ);
            }
            return false;
        }

        _states[norm] = ForkliftStationLifecycleState.OfflinePermitted;

        // 1. 同步状态矩阵 Statuses 为 false (离线)
        if (_matrixSynchronizer is not null)
        {
            await _matrixSynchronizer.UpdateStationStatusAsync(norm, false, cancellationToken).ConfigureAwait(false);
        }

        // 2. 点亮现场工位按钮绿灯，指示叉车允许进入
        if (_channel is not null)
        {
            var plc = _options?.Value?.RobotDeviceId ?? "ROBOT-01";
            var lightPoint = PalletStationIndexMap.GetButtonGreenLightPoint(norm);
            await _channel.WritePointAsync(plc, lightPoint, true, Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        }

        if (_logger is not null)
        {
            LogPermitGranted(_logger, norm);
        }
        return true;
    }

    /// <summary>
    /// 叉车取走满托盘感知通知 (OfflinePermitted -> ChangingPallet)。
    /// </summary>
    public bool NotifyPalletRemoved(string stationId, bool palletPresentSensor)
    {
        var norm = stationId.Trim().ToUpperInvariant();
        PalletStationIndexMap.GetIndex(norm); // 严格边界校验

        var current = GetStationState(norm);
        if (current == ForkliftStationLifecycleState.OfflinePermitted && !palletPresentSensor)
        {
            _states[norm] = ForkliftStationLifecycleState.ChangingPallet;
            if (_logger is not null)
            {
                LogPalletRemoved(_logger, norm);
            }
            return true;
        }

        return false;
    }

    /// <summary>
    /// 叉车放入新托盘感知通知 (ChangingPallet -> StationReset)。
    /// </summary>
    public bool NotifyNewPalletPlaced(string stationId, bool palletPresentSensor)
    {
        var norm = stationId.Trim().ToUpperInvariant();
        PalletStationIndexMap.GetIndex(norm); // 严格边界校验

        var current = GetStationState(norm);
        if (current == ForkliftStationLifecycleState.ChangingPallet && palletPresentSensor)
        {
            _states[norm] = ForkliftStationLifecycleState.StationReset;
            if (_logger is not null)
            {
                LogNewPalletPlaced(_logger, norm);
            }
            return true;
        }

        return false;
    }

    /// <summary>
    /// 互锁 3：现场工位确认按钮闭环与复位。
    /// 严格核验托盘在位感应（palletPresentSensor == true，fail-closed 拦截）。
    /// 核验通过后：清零当前层箱数、熄灭按钮绿灯、恢复工位在线 (Statuses[i] = true)，重回 InService。
    /// </summary>
    public async ValueTask<(bool IsSuccess, int? ErrorCode, string Message)> ConfirmResetAsync(
        string stationId,
        bool palletPresentSensor,
        CancellationToken cancellationToken = default)
    {
        var norm = stationId.Trim().ToUpperInvariant();
        PalletStationIndexMap.GetIndex(norm); // 严格边界校验

        var current = GetStationState(norm);
        if (current is not (ForkliftStationLifecycleState.StationReset or ForkliftStationLifecycleState.ChangingPallet or ForkliftStationLifecycleState.OfflinePermitted))
        {
            return (false, null, $"工位当前处于 {current} 状态，无需换托确认。");
        }

        // Fail-Closed 互锁：托盘在位感应必须为 true
        if (!palletPresentSensor)
        {
            if (_logger is not null)
            {
                LogPalletSensorMissing(_logger, norm);
            }
            return (false, PalletizerErrorCodes.PalletSensorMissing, "物理托盘在位感应未触发，拒绝复位！");
        }

        // 1. 复位矩阵层箱计数为 0，恢复状态为在线
        if (_matrixSynchronizer is not null)
        {
            await _matrixSynchronizer.ResetStationCountersAsync(norm, cancellationToken).ConfigureAwait(false);
        }

        // 2. 熄灭工位按钮绿灯
        if (_channel is not null)
        {
            var plc = _options?.Value?.RobotDeviceId ?? "ROBOT-01";
            var lightPoint = PalletStationIndexMap.GetButtonGreenLightPoint(norm);
            await _channel.WritePointAsync(plc, lightPoint, false, Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        }

        // 3. 恢复生命周期至 InService
        _states[norm] = ForkliftStationLifecycleState.InService;
        if (_logger is not null)
        {
            LogResetCompleted(_logger, norm);
        }

        return (true, null, "工位复位成功，已开启新托盘周期");
    }

    /// <summary>
    /// 重置工位状态至指定生命周期（主要用于测试装置初始化）。
    /// </summary>
    public void ResetStationLifecycle(string stationId, ForkliftStationLifecycleState state = ForkliftStationLifecycleState.InService)
    {
        var norm = stationId.Trim().ToUpperInvariant();
        PalletStationIndexMap.GetIndex(norm);
        _states[norm] = state;
    }

    [LoggerMessage(1060, LogLevel.Warning, "工位 {Station} 当前状态为 {State}，拒绝重复申请离线。")]
    private static partial void LogDuplicateOfflineRequest(ILogger logger, string station, string state);

    [LoggerMessage(1061, LogLevel.Information, "工位 {Station} 申请离线换托: {Reason}")]
    private static partial void LogOfflineRequested(ILogger logger, string station, string reason);

    [LoggerMessage(1062, LogLevel.Warning, "工位 {Station} 避让校验未通过（ActiveTask={Task}, SafePos={Pos}, Z={Z}），拒绝允许叉车进入。")]
    private static partial void LogAvoidanceFailed(ILogger logger, string station, bool task, bool pos, decimal z);

    [LoggerMessage(1063, LogLevel.Information, "工位 {Station} 机械手安全避让完成，已授予离线许可并点亮现场按钮绿灯。")]
    private static partial void LogPermitGranted(ILogger logger, string station);

    [LoggerMessage(1064, LogLevel.Information, "工位 {Station} 满托盘已移走，进入换托作业中。")]
    private static partial void LogPalletRemoved(ILogger logger, string station);

    [LoggerMessage(1065, LogLevel.Information, "工位 {Station} 新空托盘已放入，就绪等待工位确认按钮。")]
    private static partial void LogNewPalletPlaced(ILogger logger, string station);

    [LoggerMessage(1066, LogLevel.Warning, "工位 {Station} 现场按下确认按钮，但托盘在位感应为 false，Fail-Closed 拒绝复位！")]
    private static partial void LogPalletSensorMissing(ILogger logger, string station);

    [LoggerMessage(1067, LogLevel.Information, "工位 {Station} 换托确认闭环完成，层箱计数已清零，重回 InService 在线状态。")]
    private static partial void LogResetCompleted(ILogger logger, string station);
}
