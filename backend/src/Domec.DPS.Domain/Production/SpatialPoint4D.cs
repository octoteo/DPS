namespace Domec.DPS.Domain.Production;

/// <summary>
/// 四轴码垛机械手空间坐标不可变值对象（X, Y, Z, R）。
/// 单位：位置为毫米 (mm)，角度为度 (°)。
/// </summary>
public readonly record struct SpatialPoint4D(decimal X, decimal Y, decimal Z, decimal R)
{
    public static readonly SpatialPoint4D Zero = new(0m, 0m, 0m, 0m);

    public double XDouble => (double)X;
    public double YDouble => (double)Y;
    public double ZDouble => (double)Z;
    public double RDouble => (double)R;

    public override string ToString() => $"({X:F2}, {Y:F2}, {Z:F2}, {R:F2}°)";
}
