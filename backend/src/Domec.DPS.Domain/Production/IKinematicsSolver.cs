using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Production;

/// <summary>
/// 码垛机械手运动学求解器接口。
/// 抽象空间矢量叠加变换、预放位安全抬升高度计算、四轴最短旋转角度归一化与吸盘组态决策。
/// 支持未来多机型（如直角坐标系四轴、六轴串联关节臂、龙门机械手）的动态多态扩展。
/// </summary>
public interface IKinematicsSolver
{
    /// <summary>
    /// 将正交/任意旋转角归一化至物理最短就近旋转区间（通常为 [-180.0°, +180.0°]）。
    /// </summary>
    decimal NormalizeShortestAngle(decimal angleDegrees);

    /// <summary>
    /// 结合工位标定原点与配方箱位局部坐标，进行空间矢量叠加变换并计算预放位与绝对目标位。
    /// <paramref name="boxHeightMm"/> 必须为本箱有效箱高，用于把目标 Z 抬到箱底面之上。
    /// </summary>
    KinematicsResult CalculatePlacement(
        StationOrigin origin,
        PalletPositionSnapshot position,
        decimal boxHeightMm,
        decimal safeDeltaZ = PalletKinematics.DefaultSafeDeltaZ);

    /// <summary>
    /// 基础多自由度空间矢量叠加变换。
    /// </summary>
    (SpatialPoint4D PrePlace, SpatialPoint4D Target) Transform(
        decimal x0, decimal y0, decimal z0, decimal r0,
        decimal xRel, decimal yRel, decimal zRel, decimal rRel,
        decimal safeDeltaZ);

    /// <summary>
    /// 根据包装箱长宽高尺寸与单箱重量，决策开启的真空吸盘组态掩码 (1~3)。
    /// </summary>
    int DecideSuctionCups(decimal lengthMm, decimal widthMm, decimal weightKg);
}
