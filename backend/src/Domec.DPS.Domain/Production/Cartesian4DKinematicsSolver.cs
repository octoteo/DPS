using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Production;

/// <summary>
/// 直角坐标系四轴码垛机械手运动学默认求解器实现。
/// </summary>
public sealed class Cartesian4DKinematicsSolver : IKinematicsSolver
{
    /// <summary>
    /// 全局单例实例。
    /// </summary>
    public static readonly Cartesian4DKinematicsSolver Instance = new();

    public decimal NormalizeShortestAngle(decimal angleDegrees) =>
        PalletKinematics.NormalizeShortestAngle(angleDegrees);

    public KinematicsResult CalculatePlacement(
        StationOrigin origin,
        PalletPositionSnapshot position,
        decimal boxHeightMm,
        decimal safeDeltaZ = PalletKinematics.DefaultSafeDeltaZ) =>
        PalletKinematics.CalculatePlacement(origin, position, boxHeightMm, safeDeltaZ);

    public (SpatialPoint4D PrePlace, SpatialPoint4D Target) Transform(
        decimal x0, decimal y0, decimal z0, decimal r0,
        decimal xRel, decimal yRel, decimal zRel, decimal rRel,
        decimal safeDeltaZ) =>
        PalletKinematics.Transform(x0, y0, z0, r0, xRel, yRel, zRel, rRel, safeDeltaZ);

    public int DecideSuctionCups(decimal lengthMm, decimal widthMm, decimal weightKg) =>
        PalletKinematics.DecideSuctionCups(lengthMm, widthMm, weightKg);
}
