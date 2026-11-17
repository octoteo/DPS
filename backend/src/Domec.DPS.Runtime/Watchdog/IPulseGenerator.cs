namespace Domec.DPS.Runtime.Watchdog;

/// <summary>
/// 脉冲值生成策略接口。
/// </summary>
/// <typeparam name="T">点位值数据类型。</typeparam>
public interface IPulseGenerator<out T>
{
    /// <summary>
    /// 获取下一个脉冲周期应写入的点位值。
    /// </summary>
    T NextValue();

    /// <summary>
    /// 重置生成器状态。
    /// </summary>
    void Reset();
}

/// <summary>
/// 固定常数脉冲生成器（适用于 PLC 消费后自动清零的 Pulse-Ack / 握手重置看门狗模式，如码垛机器人每秒写 1）。
/// </summary>
/// <typeparam name="T">值类型。</typeparam>
/// <param name="value">每秒固定下发的脉冲数值。</param>
public sealed class ConstantPulseGenerator<T>(T value) : IPulseGenerator<T>
{
    public T Value => value;

    public T NextValue() => value;

    public void Reset()
    {
        // 常数脉冲无内部可变状态
    }
}

/// <summary>
/// 布尔交替翻转脉冲生成器（适用于 PLC 边沿检测触发的方波看门狗模式，如输送线每秒 true/false 交替翻转）。
/// </summary>
public sealed class BooleanToggleGenerator : IPulseGenerator<bool>
{
    private readonly bool _initial;
    private bool _state;

    public BooleanToggleGenerator(bool initial = false)
    {
        _initial = initial;
        _state = initial;
    }

    public bool CurrentState => Volatile.Read(ref _state);

    public bool NextValue()
    {
        var next = !_state;
        _state = next;
        return next;
    }

    public void Reset()
    {
        _state = _initial;
    }
}
