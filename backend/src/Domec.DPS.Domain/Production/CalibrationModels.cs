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
/// 抓取位坐标基准语义。
/// 历史示教点只有 XYZR，没有证据表明它代表「两定位面与承载面的交点」；
/// 新算法只使用 <see cref="LocatingFaces"/>，历史值保留原含义但不得用于生产坐标规划。
/// </summary>
public enum PickFrameKind
{
    /// <summary>历史示教点：仅有 XYZR，语义未按定位面确认。</summary>
    LegacyTeachPoint = 1,

    /// <summary>定位面基准：挡停端面、单侧靠边面与输送承载面的交点，附带箱内方向。</summary>
    LocatingFaces = 2,
}

/// <summary>
/// 输送线抓取位「定位面」标定。
/// O 为挡停端面、单侧靠边面与输送承载面的交点；
/// InwardUDeg / InwardVDeg 为从两定位面指向箱内的水平单位向量角度；
/// ApproachRDeg 为入口抓取姿态基准角；
/// EntrySwapLengthWidth 表示入口方向旋转 90°，长宽投影需交换。
/// </summary>
public sealed record PickBaseline(
    decimal XPick,
    decimal YPick,
    decimal ZPick,
    decimal RPick,
    PickFrameKind FrameKind = PickFrameKind.LegacyTeachPoint,
    decimal? InwardUDeg = null,
    decimal? InwardVDeg = null,
    decimal? ApproachRDeg = null,
    bool EntrySwapLengthWidth = false)
{
    public static readonly PickBaseline Zero = new(0m, 0m, 0m, 0m);

    public SpatialPoint4D ToPoint() => new(XPick, YPick, ZPick, RPick);

    /// <summary>只有按定位面语义确认的标定才能用于生产取料坐标规划。</summary>
    public bool IsLocatingFrame => FrameKind == PickFrameKind.LocatingFaces
        && InwardUDeg.HasValue
        && InwardVDeg.HasValue
        && ApproachRDeg.HasValue;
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
