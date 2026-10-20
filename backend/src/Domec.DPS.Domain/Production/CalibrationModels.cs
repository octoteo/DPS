namespace Domec.DPS.Domain.Production;

/// <summary>
/// 托盘工位物理世界坐标系原点偏置 (X0, Y0, Z0, R0)。
/// </summary>
public sealed record StationOrigin(decimal X0, decimal Y0, decimal Z0, decimal R0)
{
    public static readonly StationOrigin Zero = new(0m, 0m, 0m, 0m);

    public SpatialPoint4D ToPoint() => new(X0, Y0, Z0, R0);
}

/// <summary>
/// 来料输送线抓取点绝对基准坐标 (Xpick, Ypick, Zpick, Rpick)。
/// </summary>
public sealed record PickBaseline(decimal XPick, decimal YPick, decimal ZPick, decimal RPick)
{
    public static readonly PickBaseline Zero = new(0m, 0m, 0m, 0m);

    public SpatialPoint4D ToPoint() => new(XPick, YPick, ZPick, RPick);
}

/// <summary>
/// 标定目标类型。
/// </summary>
public enum CalibrationTargetType
{
    PalletStation = 1,
    PickBaseline = 2,
}

/// <summary>
/// 运动学规划坐标结果输出。
/// </summary>
public sealed record KinematicsResult(
    SpatialPoint4D PrePlaceCoord,
    SpatialPoint4D TargetCoord,
    decimal SafeDeltaZ);
