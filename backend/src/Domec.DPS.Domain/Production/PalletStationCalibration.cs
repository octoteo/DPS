using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Production;

/// <summary>
/// 托盘工位与输送线抓取点标定聚合根。
/// 严格与配方解耦，维护 20 个托盘工位（A101~A110, B101~B110）物理原点及 A/B 区进料抓取基准。
/// 支持示教（Teach-in）、版本追溯与防篡改审计。
/// </summary>
public sealed class PalletStationCalibration
{
    public static readonly string[] ValidStationIdsAreaA =
        ["A101", "A102", "A103", "A104", "A105", "A106", "A107", "A108", "A109", "A110"];

    public static readonly string[] ValidStationIdsAreaB =
        ["B101", "B102", "B103", "B104", "B105", "B106", "B107", "B108", "B109", "B110"];

    public const string PickBaselineAreaA = "PICK_A";
    public const string PickBaselineAreaB = "PICK_B";

    private PalletStationCalibration() { }

    public Guid Id { get; private set; }
    public string TargetId { get; private set; } = string.Empty;
    public CalibrationTargetType TargetType { get; private set; }
    public PalletRoute Area { get; private set; }
    public string? StationId { get; private set; }
    public decimal X { get; private set; }
    public decimal Y { get; private set; }
    public decimal Z { get; private set; }
    public decimal R { get; private set; }
    public long Version { get; private set; }
    public string UpdatedBy { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public string? Notes { get; private set; }

    public StationOrigin Origin => new(X, Y, Z, R);
    public PickBaseline PickBaseline => new(X, Y, Z, R);
    public SpatialPoint4D Coordinates => new(X, Y, Z, R);

    /// <summary>
    /// 创建工位原点标定。
    /// </summary>
    public static PalletStationCalibration CreateStation(
        string stationId,
        StationOrigin origin,
        string updatedBy,
        DateTimeOffset now,
        string? notes = null,
        Guid? id = null)
    {
        var normalizedId = ValidateAndNormalizeStationId(stationId, out var area);
        ValidateCoordinates(origin.X0, origin.Y0, origin.Z0, origin.R0);

        return new PalletStationCalibration
        {
            Id = id ?? Guid.NewGuid(),
            TargetId = normalizedId,
            TargetType = CalibrationTargetType.PalletStation,
            Area = area,
            StationId = normalizedId,
            X = origin.X0,
            Y = origin.Y0,
            Z = origin.Z0,
            R = PalletKinematics.NormalizeShortestAngle(origin.R0),
            Version = 1,
            UpdatedBy = ValidateUser(updatedBy),
            CreatedAt = now,
            UpdatedAt = now,
            Notes = notes?.Trim(),
        };
    }

    /// <summary>
    /// 创建抓取基准标定。
    /// </summary>
    public static PalletStationCalibration CreatePickBaseline(
        PalletRoute area,
        PickBaseline baseline,
        string updatedBy,
        DateTimeOffset now,
        string? notes = null,
        Guid? id = null)
    {
        ValidateCoordinates(baseline.XPick, baseline.YPick, baseline.ZPick, baseline.RPick);
        var targetId = area == PalletRoute.Upper ? PickBaselineAreaA : PickBaselineAreaB;

        return new PalletStationCalibration
        {
            Id = id ?? Guid.NewGuid(),
            TargetId = targetId,
            TargetType = CalibrationTargetType.PickBaseline,
            Area = area,
            StationId = null,
            X = baseline.XPick,
            Y = baseline.YPick,
            Z = baseline.ZPick,
            R = PalletKinematics.NormalizeShortestAngle(baseline.RPick),
            Version = 1,
            UpdatedBy = ValidateUser(updatedBy),
            CreatedAt = now,
            UpdatedAt = now,
            Notes = notes?.Trim(),
        };
    }

    /// <summary>
    /// 从机器人实时坐标示教保存当前点（Teach-in）。
    /// </summary>
    public void TeachIn(
        decimal x,
        decimal y,
        decimal z,
        decimal r,
        string operatorId,
        DateTimeOffset now)
    {
        UpdateCoordinates(x, y, z, r, operatorId, now, "示教当前点更新 (Teach-in)");
    }

    /// <summary>
    /// 参数手工编辑或示教更新坐标。
    /// </summary>
    public void UpdateCoordinates(
        decimal x,
        decimal y,
        decimal z,
        decimal r,
        string operatorId,
        DateTimeOffset now,
        string? notes = null)
    {
        ValidateCoordinates(x, y, z, r);
        X = x;
        Y = y;
        Z = z;
        R = PalletKinematics.NormalizeShortestAngle(r);
        UpdatedBy = ValidateUser(operatorId);
        UpdatedAt = now;
        if (!string.IsNullOrWhiteSpace(notes))
        {
            Notes = notes.Trim();
        }
        Version++;
    }

    private static string ValidateAndNormalizeStationId(string stationId, out PalletRoute area)
    {
        if (string.IsNullOrWhiteSpace(stationId))
        {
            throw new DomainRuleException("InvalidStationId", "StationId is required for calibration.");
        }
        var normalized = stationId.Trim().ToUpperInvariant();
        if (ValidStationIdsAreaA.Contains(normalized, StringComparer.Ordinal))
        {
            area = PalletRoute.Upper;
            return normalized;
        }
        if (ValidStationIdsAreaB.Contains(normalized, StringComparer.Ordinal))
        {
            area = PalletRoute.Lower;
            return normalized;
        }
        throw new DomainRuleException("UnknownStationId", $"StationId '{stationId}' is not among the 20 valid stations (A101~A110, B101~B110).");
    }

    private static void ValidateCoordinates(decimal x, decimal y, decimal z, decimal r)
    {
        if (z < 0m)
        {
            throw new DomainRuleException("InvalidCalibrationCoordinate", $"Calibration Z coordinate cannot be negative (got {z}mm).");
        }
    }

    private static string ValidateUser(string user)
    {
        if (string.IsNullOrWhiteSpace(user))
        {
            throw new DomainRuleException("InvalidAuditUser", "UpdatedBy operator is required for calibration audit.");
        }
        return user.Trim();
    }

    public static PalletStationCalibration Rehydrate(
        Guid id,
        string targetId,
        CalibrationTargetType targetType,
        PalletRoute area,
        string? stationId,
        decimal x,
        decimal y,
        decimal z,
        decimal r,
        long version,
        string updatedBy,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        string? notes) => new()
    {
        Id = id,
        TargetId = targetId,
        TargetType = targetType,
        Area = area,
        StationId = stationId,
        X = x,
        Y = y,
        Z = z,
        R = r,
        Version = version,
        UpdatedBy = updatedBy,
        CreatedAt = createdAt,
        UpdatedAt = updatedAt,
        Notes = notes,
    };
}
