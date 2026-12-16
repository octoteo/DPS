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

    /// <summary>
    /// 抓取位点位号 → 所属区。抓取位是输送线点位（3028/3032），不是托盘工位号，
    /// 不能套用 A101~A110 / B101~B110 的工位映射。
    /// </summary>
    public static readonly IReadOnlyDictionary<string, PalletRoute> PickStationAreas =
        new Dictionary<string, PalletRoute>(StringComparer.OrdinalIgnoreCase)
        {
            ["3028"] = PalletRoute.Upper,
            ["3032"] = PalletRoute.Lower,
        };

    /// <summary>把抓取位点位号解析为所属区；无法识别时返回 false。</summary>
    public static bool TryParsePickStationArea(string? pickStationId, out PalletRoute area)
    {
        area = default;
        if (string.IsNullOrWhiteSpace(pickStationId))
        {
            return false;
        }
        if (PickStationAreas.TryGetValue(pickStationId.Trim().ToUpperInvariant(), out var parsed))
        {
            area = parsed;
            return true;
        }
        return false;
    }

    // 物理行程与旋转角统一安全包络边界（Domain 与 Gate 共享单一事实源）
    public const decimal MinXYMm = -10000m;
    public const decimal MaxXYMm = 10000m;
    public const decimal MinZMm = 0m;
    public const decimal MaxZMm = 10000m;
    public const decimal MinRDeg = -360m;
    public const decimal MaxRDeg = 360m;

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

    /// <summary>抓取位坐标基准语义；工位标定恒为 <see cref="PickFrameKind.LegacyTeachPoint"/>。</summary>
    public PickFrameKind FrameKind { get; private set; } = PickFrameKind.LegacyTeachPoint;

    /// <summary>本标定是否已按定位面语义确认（三面交点 + 箱内方向）。</summary>
    public bool IsLocatingFrame => FrameKind == PickFrameKind.LocatingFaces;

    /// <summary>从定位面指向箱内的水平单位向量角度（度），仅抓取位有效。</summary>
    public decimal? InwardUDeg { get; private set; }

    /// <inheritdoc cref="InwardUDeg"/>
    public decimal? InwardVDeg { get; private set; }

    /// <summary>入口抓取姿态基准角（度），仅抓取位有效。</summary>
    public decimal? ApproachRDeg { get; private set; }

    /// <summary>入口方向旋转 90° 时长宽投影需交换。</summary>
    public bool EntrySwapLengthWidth { get; private set; }

    public StationOrigin Origin => new(X, Y, Z, R);
    public PickBaseline PickBaseline => new(X, Y, Z, R, FrameKind, InwardUDeg, InwardVDeg, ApproachRDeg, EntrySwapLengthWidth);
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
        ValidateInwardDirection(baseline);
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
            FrameKind = baseline.FrameKind,
            InwardUDeg = baseline.InwardUDeg,
            InwardVDeg = baseline.InwardVDeg,
            ApproachRDeg = baseline.ApproachRDeg,
            EntrySwapLengthWidth = baseline.EntrySwapLengthWidth,
            Version = 1,
            UpdatedBy = ValidateUser(updatedBy),
            CreatedAt = now,
            UpdatedAt = now,
            Notes = notes?.Trim(),
        };
    }

    /// <summary>
    /// 将抓取位标定升级为「定位面」语义，并写入三面交点、箱内方向与入口姿态。
    /// </summary>
    public void ConfirmLocatingFaces(
        PickBaseline baseline,
        string operatorId,
        DateTimeOffset now,
        string? notes = null)
    {
        if (TargetType != CalibrationTargetType.PickBaseline)
        {
            throw new DomainRuleException(
                "PickBaselineRequired",
                "只有输送线抓取位标定可以声明定位面语义，工位标定请使用工位原点维护。");
        }
        if (baseline.FrameKind != PickFrameKind.LocatingFaces)
        {
            throw new DomainRuleException(
                "LocatingFacesFrameRequired",
                "定位面确认必须显式选择「定位面」语义，不能沿用历史示教点。");
        }
        ValidateCoordinates(baseline.XPick, baseline.YPick, baseline.ZPick, baseline.RPick);
        ValidateInwardDirection(baseline);
        X = baseline.XPick;
        Y = baseline.YPick;
        Z = baseline.ZPick;
        R = PalletKinematics.NormalizeShortestAngle(baseline.RPick);
        FrameKind = PickFrameKind.LocatingFaces;
        InwardUDeg = baseline.InwardUDeg;
        InwardVDeg = baseline.InwardVDeg;
        ApproachRDeg = baseline.ApproachRDeg;
        EntrySwapLengthWidth = baseline.EntrySwapLengthWidth;
        UpdatedBy = ValidateUser(operatorId);
        UpdatedAt = now;
        if (!string.IsNullOrWhiteSpace(notes))
        {
            Notes = notes.Trim();
        }
        Version++;
    }

    /// <summary>
    /// 抓住位一旦按定位面确认，后续纯坐标示教不得把语义静默退回历史示教点。
    /// </summary>
    public void AssertLocatingFrameUsable()
    {
        if (TargetType == CalibrationTargetType.PickBaseline && !PickBaseline.IsLocatingFrame)
        {
            throw new DomainRuleException(
                "PickBaselineFrameUnconfirmed",
                $"抓取位「{TargetId}」的标定仍为历史示教点语义，未按「挡停端面 + 单侧靠边面 + 输送承载面」三面交点确认，禁止用于生产取料坐标规划。请先在标定管理中完成定位面确认。");
        }
    }

    private static void ValidateInwardDirection(PickBaseline baseline)
    {
        if (baseline.FrameKind != PickFrameKind.LocatingFaces)
        {
            return;
        }
        if (baseline.InwardUDeg is null || baseline.InwardVDeg is null || baseline.ApproachRDeg is null)
        {
            throw new DomainRuleException(
                "PickBaselineDirectionRequired",
                "定位面标定必须同时提供两个箱内方向角与入口抓取姿态角。请补齐后再保存。");
        }
        var delta = ((baseline.InwardUDeg.Value - baseline.InwardVDeg.Value) % 360m + 360m) % 360m;
        if (delta is not (90m or 270m))
        {
            throw new DomainRuleException(
                "PickBaselineDirectionNotOrthogonal",
                $"两个箱内方向必须正交（相差 90° 或 270°），当前相差 {delta}°。请核对定位面方向。");
        }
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
    /// 已按定位面确认的抓取位不得被旧示教操作覆盖原点：
    /// 旧示教写入的是工具坐标，与「三面交点」语义不同，覆盖后取料会从错误原点叠加半箱尺寸。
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
        if (IsLocatingFrame)
        {
            throw new DomainRuleException(
                "PickBaselineLocatingFrameProtected",
                $"抓取位「{TargetId}」已按「挡停端面 + 单侧靠边面 + 输送承载面」三面交点确认，旧示教操作会覆盖该原点语义，已拒绝保存。请使用定位面确认入口更新该标定。");
        }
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
            throw new DomainRuleException(
                "InvalidStationId",
                "托盘工位编号不能为空，请选择有效的工位（A101~A110 或 B101~B110）。");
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
        throw new DomainRuleException(
            "UnknownStationId",
            $"工位编号「{stationId}」不在系统支持的 20 个标准工位（A101~A110、B101~B110）范围内，请核对后重新选择。");
    }

    /// <summary>
    /// 校验标定坐标是否处于物理安全包络范围内。
    /// </summary>
    public static void ValidateCoordinates(decimal x, decimal y, decimal z, decimal r)
    {
        if (x is < MinXYMm or > MaxXYMm ||
            y is < MinXYMm or > MaxXYMm ||
            z is < MinZMm or > MaxZMm)
        {
            throw new DomainRuleException(
                "InvalidCalibrationCoordinate",
                $"标定坐标超出物理安全包络范围：X/Y 须在 {MinXYMm}~{MaxXYMm} mm 之间，Z 须在 {MinZMm}~{MaxZMm} mm 之间（当前输入 X={x}, Y={y}, Z={z}）。请修正后重试。");
        }

        if (r is < MinRDeg or > MaxRDeg)
        {
            throw new DomainRuleException(
                "InvalidCalibrationRotation",
                $"标定旋转角 R 超出安全范围（{MinRDeg}°~{MaxRDeg}°），当前输入为 {r}°。请修正后重试。");
        }
    }

    private static string ValidateUser(string user)
    {
        if (string.IsNullOrWhiteSpace(user))
        {
            throw new DomainRuleException(
                "InvalidAuditUser",
                "标定审计操作员标识不能为空，请重新登录后再试。");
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
        string? notes,
        PickFrameKind frameKind = PickFrameKind.LegacyTeachPoint,
        decimal? inwardUDeg = null,
        decimal? inwardVDeg = null,
        decimal? approachRDeg = null,
        bool entrySwapLengthWidth = false) => new()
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
        FrameKind = frameKind,
        InwardUDeg = inwardUDeg,
        InwardVDeg = inwardVDeg,
        ApproachRDeg = approachRDeg,
        EntrySwapLengthWidth = entrySwapLengthWidth,
    };
}
