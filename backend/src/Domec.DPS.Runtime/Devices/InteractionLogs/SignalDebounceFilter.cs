using System;

namespace Domec.DPS.Runtime.Devices.InteractionLogs;

/// <summary>
/// 数字量电平跳变类型。
/// </summary>
public enum EdgeTransition
{
    None,
    Rising,
    Falling,
}

/// <summary>
/// 工业物理信号时间窗口消抖滤波器（Signal Debounce Filter）：
/// 针对工控现场光电开关微抖动、包装箱边缘反光毛刺与机械振动（通常持续 20~80ms）。
/// 只有当原始电平在指定的消抖时间窗口内持续稳定为目标值时，才判定为有效跳变；
/// 同时支持断线重连时的基线同步（Reset/SyncBaseline），杜绝冷启动与重连边缘误判。
/// </summary>
public sealed class SignalDebounceFilter
{
    private readonly TimeSpan _debounceWindow;
    private readonly object _lock = new();

    private bool _stableState;
    private bool? _candidateState;
    private DateTimeOffset _candidateSince;

    public SignalDebounceFilter(TimeSpan debounceWindow, bool initialPhysicalState = false)
    {
        _debounceWindow = debounceWindow <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(80) : debounceWindow;
        _stableState = initialPhysicalState;
    }

    /// <summary>
    /// 当前确认的稳定电平。
    /// </summary>
    public bool StableState
    {
        get
        {
            lock (_lock)
            {
                return _stableState;
            }
        }
    }

    /// <summary>
    /// 喂入最新采样电平与时间，经过时间窗口消抖后返回是否确认了边沿跳变。
    /// </summary>
    public EdgeTransition Update(bool rawState, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (rawState != _stableState)
            {
                // 出现了跳变候选
                if (_candidateState != rawState)
                {
                    _candidateState = rawState;
                    _candidateSince = now;
                    return EdgeTransition.None;
                }

                // 候选状态持续存在，检查是否跨越消抖时间窗口
                if (now - _candidateSince >= _debounceWindow)
                {
                    _stableState = rawState;
                    _candidateState = null;
                    return rawState ? EdgeTransition.Rising : EdgeTransition.Falling;
                }

                return EdgeTransition.None;
            }

            // 原始信号与当前稳定值一致，若之前有未决毛刺候选，立即清空滤除
            _candidateState = null;
            return EdgeTransition.None;
        }
    }

    /// <summary>
    /// 断线重连或冷启动时同步基线真实电平，不产生虚假边沿跳变。
    /// </summary>
    public void Reset(bool currentPhysicalState)
    {
        lock (_lock)
        {
            _stableState = currentPhysicalState;
            _candidateState = null;
        }
    }
}
