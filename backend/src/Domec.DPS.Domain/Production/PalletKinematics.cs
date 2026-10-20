using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Production;

/// <summary>
/// 码垛运动学纯数学与几何变换引擎：
/// 1. 托盘局部坐标至世界坐标矢量叠加（平移与平面旋转变换）；
/// 2. 预放位安全抬升高度 Delta Z 决策；
/// 3. 四轴机械手 R 轴 [-180.0°, +180.0°] 最短就近旋转角度归一化；
/// 4. 纸箱尺寸与重量吸盘开启数决策 (1~3)。
/// </summary>
public static class PalletKinematics
{
    public const decimal MinSafeDeltaZ = 150m; // 预放位安全抬升高度下限 150mm
    public const decimal DefaultSafeDeltaZ = 200m; // 默认抬升高度 200mm

    /// <summary>
    /// 将正交/任意旋转角归一化至 [-180.0°, +180.0°] 物理最短就近旋转区间。
    /// 例如：270° 映射为 -90°，保护吸盘气管与最高作业节拍。
    /// </summary>
    public static decimal NormalizeShortestAngle(decimal angleDegrees)
    {
        var normalized = angleDegrees % 360m;
        if (normalized > 180m)
        {
            normalized -= 360m;
        }
        else if (normalized < -180m)
        {
            normalized += 360m;
        }
        return normalized;
    }

    /// <summary>
    /// 结合工位标定原点与配方箱位局部坐标，进行空间矢量叠加变换并计算预放位与绝对目标位。
    /// </summary>
    public static KinematicsResult CalculatePlacement(
        StationOrigin origin,
        PalletPositionSnapshot position,
        decimal safeDeltaZ = DefaultSafeDeltaZ)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(position);

        if (safeDeltaZ < MinSafeDeltaZ)
        {
            throw new DomainRuleException("InvalidSafeDeltaZ", $"Safe lift Delta Z must be at least {MinSafeDeltaZ}mm, got {safeDeltaZ}mm.");
        }

        var boxRotationDeg = (decimal)(int)position.Rotation;
        var (prePlace, target) = Transform(
            origin.X0, origin.Y0, origin.Z0, origin.R0,
            position.XMm, position.YMm, position.ZMm, boxRotationDeg,
            safeDeltaZ);

        return new KinematicsResult(prePlace, target, safeDeltaZ);
    }

    /// <summary>
    /// 基础 4 自由度矢量叠加变换：
    /// X_target = X0 + X_rel * cos(R0) - Y_rel * sin(R0)
    /// Y_target = Y0 + X_rel * sin(R0) + Y_rel * cos(R0)
    /// Z_target = Z0 + Z_rel
    /// R_target = NormalizeShortestAngle(R0 + R_rel)
    /// Z_pre = Z_target + DeltaZ_safe
    /// </summary>
    public static (SpatialPoint4D PrePlace, SpatialPoint4D Target) Transform(
        decimal x0, decimal y0, decimal z0, decimal r0,
        decimal xRel, decimal yRel, decimal zRel, decimal rRel,
        decimal safeDeltaZ)
    {
        // 计算正交/任意角度旋转分量
        var (cosR, sinR) = GetTrigComponents(r0);

        var targetX = x0 + (xRel * cosR - yRel * sinR);
        var targetY = y0 + (xRel * sinR + yRel * cosR);
        var targetZ = z0 + zRel;
        var targetR = NormalizeShortestAngle(r0 + rRel);

        var targetPoint = new SpatialPoint4D(targetX, targetY, targetZ, targetR);
        var prePlacePoint = new SpatialPoint4D(targetX, targetY, targetZ + safeDeltaZ, targetR);

        return (prePlacePoint, targetPoint);
    }

    /// <summary>
    /// 根据包装纸箱尺寸与重量，决策吸盘开启数量 (1~3)。
    /// </summary>
    public static int DecideSuctionCups(decimal lengthMm, decimal widthMm, decimal weightKg)
    {
        if (weightKg <= 0m || lengthMm <= 0m || widthMm <= 0m)
        {
            return 1;
        }

        // 大件或重件：开启 1+2+3 全部三吸盘
        if (weightKg > 15m || lengthMm > 500m || widthMm > 400m)
        {
            return 3;
        }

        // 中件或中等重量：开启 1+2 双吸盘
        if (weightKg > 5m || lengthMm > 300m || widthMm > 250m)
        {
            return 2;
        }

        // 小件或轻量件：单吸盘
        return 1;
    }

    private static (decimal Cos, decimal Sin) GetTrigComponents(decimal degrees)
    {
        var normalized = ((degrees % 360m) + 360m) % 360m;
        return normalized switch
        {
            0m => (1m, 0m),
            90m => (0m, 1m),
            180m => (-1m, 0m),
            270m => (0m, -1m),
            _ =>
            (
                Math.Round((decimal)Math.Cos((double)degrees * Math.PI / 180.0), 8),
                Math.Round((decimal)Math.Sin((double)degrees * Math.PI / 180.0), 8)
            ),
        };
    }
}
