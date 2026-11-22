using System;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 轴动力学基准能力规约。
/// </summary>
/// <param name="Axis">标准化轴代号（X, Y, Z, R）。</param>
/// <param name="RatedManualSpeed">标称手动基准速度（工程物理单位：mm/s 或 °/s）。</param>
/// <param name="SafeMaxSpeed">T1 示教安全限速上限（通常为 250 mm/s）。</param>
/// <param name="MaxAllowedSpeed">物理允许的最大高速上限（突破 T1 时的极值，如 500 mm/s）。</param>
/// <param name="BaseAcceleration">标称基准加速度（mm/s² 或 °/s²）。</param>
/// <param name="BaseDeceleration">标称基准减速度（mm/s² 或 °/s²，通常设定为加速度的 1.25 倍以实现松手即停且防冲击）。</param>
/// <param name="Unit">物理量纲单位（"mm/s" 或 "°/s"）。</param>
public sealed record AxisMotionProfile(
    string Axis,
    double RatedManualSpeed,
    double SafeMaxSpeed,
    double MaxAllowedSpeed,
    double BaseAcceleration,
    double BaseDeceleration,
    string Unit);

/// <summary>
/// 点动动力学校验与换算结果。
/// </summary>
/// <param name="Speed">计算后实际应下发至 PLC 的物理工程速度（mm/s 或 °/s）。</param>
/// <param name="Acceleration">计算后实际应下发至 PLC 的物理加速度（mm/s² 或 °/s²）。</param>
/// <param name="Deceleration">计算后实际应下发至 PLC 的物理减速度（mm/s² 或 °/s²）。</param>
/// <param name="Unit">物理工程量单位。</param>
/// <param name="IsClamped">是否触发安全限速钳位。</param>
/// <param name="ClampReason">安全钳位或调整的原因说明（若未钳位则为空）。</param>
public sealed record JogKinematicResult(
    double Speed,
    double Acceleration,
    double Deceleration,
    string Unit,
    bool IsClamped,
    string? ClampReason);

/// <summary>
/// 工业码垛机器人四轴运动学速度与加减速控制器。
/// 彻底解决界面百分比直接作为物理量下发导致的低速蠕动，依据四轴物理惯量与行程执行科学换算，
/// 并提供 ISO 10218 T1 模式限速、Z 轴干涉区限速与滑行制动防护。
/// </summary>
public static class AxisJogSpeedGovernor
{
    // 各轴运动学能力基线（依据码垛单元 1920×1080 机械尺寸与伺服标称参数制定）
    private static readonly AxisMotionProfile ProfileX = new(
        Axis: "X",
        RatedManualSpeed: 500.0,    // 额定基准速度 500 mm/s
        SafeMaxSpeed: 250.0,        // T1 默认安全上限 250 mm/s
        MaxAllowedSpeed: 500.0,     // 允许全速巡航上限 500 mm/s
        BaseAcceleration: 800.0,    // 标称加速度 800 mm/s²
        BaseDeceleration: 1000.0,   // 标称减速度 1000 mm/s² (1.25 倍 a)
        Unit: "mm/s"
    );

    private static readonly AxisMotionProfile ProfileY = new(
        Axis: "Y",
        RatedManualSpeed: 400.0,    // 额定基准速度 400 mm/s
        SafeMaxSpeed: 250.0,        // T1 默认安全上限 250 mm/s
        MaxAllowedSpeed: 400.0,     // 允许全速巡航上限 400 mm/s
        BaseAcceleration: 600.0,    // 标称加速度 600 mm/s²
        BaseDeceleration: 750.0,    // 标称减速度 750 mm/s²
        Unit: "mm/s"
    );

    private static readonly AxisMotionProfile ProfileZ = new(
        Axis: "Z",
        RatedManualSpeed: 300.0,    // 垂直提升轴额定速度 300 mm/s (重力负载考量)
        SafeMaxSpeed: 200.0,        // 垂直轴安全上限 200 mm/s
        MaxAllowedSpeed: 300.0,     // 允许全速上限 300 mm/s
        BaseAcceleration: 400.0,    // 标称加速度 400 mm/s²
        BaseDeceleration: 500.0,    // 标称减速度 500 mm/s²
        Unit: "mm/s"
    );

    private static readonly AxisMotionProfile ProfileR = new(
        Axis: "R",
        RatedManualSpeed: 90.0,     // 转腕旋转轴额定转速 90 °/s
        SafeMaxSpeed: 180.0,        // 旋转轴安全上限 180 °/s
        MaxAllowedSpeed: 180.0,     // 允许全速旋转上限 180 °/s
        BaseAcceleration: 180.0,    // 标称角加速度 180 °/s²
        BaseDeceleration: 225.0,    // 标称角减速度 225 °/s²
        Unit: "°/s"
    );

    /// <summary>
    /// 标准化轴名称为单字符主轴代号（X, Y, Z, R）。
    /// </summary>
    public static string NormalizeAxisKey(string rawAxis)
    {
        if (string.IsNullOrWhiteSpace(rawAxis))
        {
            return "X";
        }

        string clean = rawAxis.Trim().TrimEnd('+', '-', '−').ToUpperInvariant();
        if (clean.StartsWith('X')) return "X";
        if (clean.StartsWith('Y')) return "Y";
        if (clean.StartsWith('Z')) return "Z";
        if (clean.StartsWith('R')) return "R";
        return "X";
    }

    /// <summary>
    /// 获取指定轴的动力学基础配置。
    /// </summary>
    public static AxisMotionProfile GetProfile(string axis)
    {
        return NormalizeAxisKey(axis) switch
        {
            "Y" => ProfileY,
            "Z" => ProfileZ,
            "R" => ProfileR,
            _ => ProfileX,
        };
    }

    /// <summary>
    /// 计算换算后的物理工程速度、加速度与减速度。
    /// </summary>
    /// <param name="axis">轴标识（如 X, X1, Y, Z2 等）。</param>
    /// <param name="speedPercent">前端滑块传入的速度百分比（1 ~ 100）。</param>
    /// <param name="currentZPosition">当前机械臂 Z 轴实时物理高度（用于干涉区判断，未知时传 double.MaxValue）。</param>
    /// <param name="allowHighSpeedT2">是否允许突破 250mm/s 安全上限（用户明确开启全速授权）。</param>
    public static JogKinematicResult Calculate(
        string axis,
        decimal speedPercent,
        double currentZPosition = double.MaxValue,
        bool allowHighSpeedT2 = true)
    {
        var profile = GetProfile(axis);
        string normAxis = profile.Axis;

        // 1. 百分比合法性防呆收敛：限制在 [1.0, 100.0] 范围内
        double percent = (double)speedPercent;
        if (percent <= 0) percent = 10.0;
        if (percent > 100.0) percent = 100.0;
        double ratio = percent / 100.0;

        // 2. 基础速度换算：基准额定速度 * 设定比率
        double calculatedSpeed = profile.RatedManualSpeed * ratio;
        bool isClamped = false;
        string? clampReason = null;

        // 3. 干涉区安全降速互锁：若 Z 轴低于 500mm（进入托盘工件作业低区），水平移动强制降速至 20% 以内
        if (currentZPosition < 500.0 && normAxis is "X" or "Y")
        {
            double interferenceMaxSpeed = profile.RatedManualSpeed * 0.20;
            if (calculatedSpeed > interferenceMaxSpeed)
            {
                calculatedSpeed = interferenceMaxSpeed;
                isClamped = true;
                clampReason = $"Z轴标高({currentZPosition:F1}mm)低于500mm干涉线，触发低空防撞降速(限速至 20%)";
            }
        }

        // 4. 安全速度上限裁切
        // 若未开启全速授权，严格限制在 T1 默认安全上限；若开启，则限制在物理允许的最大全速上限
        double speedCeiling = allowHighSpeedT2 ? profile.MaxAllowedSpeed : profile.SafeMaxSpeed;
        if (calculatedSpeed > speedCeiling)
        {
            calculatedSpeed = speedCeiling;
            isClamped = true;
            clampReason = allowHighSpeedT2
                ? $"已达到物理全速保护上限({speedCeiling} {profile.Unit})"
                : $"触发 ISO 10218 T1 模式安全限速({speedCeiling} {profile.Unit})";
        }

        // 确保速度至少具备可观测的微步位移能力（不低于 1.0 mm/s 或 °/s）
        calculatedSpeed = Math.Max(1.0, Math.Round(calculatedSpeed, 1));

        // 5. 加速度与减速度动力学计算
        // 采用平方根平滑衰减，确保全速时达到标称加速度，微调时平缓细腻不顿挫
        double effectiveRatio = Math.Clamp(calculatedSpeed / profile.RatedManualSpeed, 0.05, 1.0);
        double sqrtRatio = Math.Sqrt(effectiveRatio);

        double calculatedAcc = Math.Max(50.0, Math.Round(profile.BaseAcceleration * sqrtRatio, 1));
        double calculatedDec = Math.Max(60.0, Math.Round(profile.BaseDeceleration * sqrtRatio, 1));

        return new JogKinematicResult(
            Speed: calculatedSpeed,
            Acceleration: calculatedAcc,
            Deceleration: calculatedDec,
            Unit: profile.Unit,
            IsClamped: isClamped,
            ClampReason: clampReason);
    }
}
