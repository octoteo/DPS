using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Production;

/// <summary>
/// 本箱参与整箱坐标规划的长、宽、高（毫米）。三项必须同时有效，缺一即无法规划。
/// </summary>
public sealed record BoxDimensions(decimal LengthMm, decimal WidthMm, decimal HeightMm)
{
    public bool IsComplete => LengthMm > 0m && WidthMm > 0m && HeightMm > 0m;

    /// <summary>取抓取位读数与已绑定包装规格的汇合结果；尺寸冲突时保留两份读数交由上层提示核对。</summary>
    public static BoxDimensions? TryCreate(decimal? lengthMm, decimal? widthMm, decimal? heightMm) =>
        lengthMm is > 0m && widthMm is > 0m && heightMm is > 0m
            ? new BoxDimensions(lengthMm.Value, widthMm.Value, heightMm.Value)
            : null;
}

/// <summary>
/// 命令 5 派发前锁定的整箱放料规划。
/// 取料前一次算出目标工位、托盘周期、箱位与预放/目标坐标，
/// 持箱后直接据此下发命令 15，避免重规划时选到别的托盘或箱位。
/// </summary>
public sealed record PlacePlan(
    string PalletStationId,
    Guid? PalletCycleId,
    PalletPositionSnapshot Position,
    SpatialPoint4D PrePlaceCoord,
    SpatialPoint4D TargetCoord,
    int SuctionCups,
    int TotalLayers,
    int TotalBoxes);

/// <summary>
/// 取箱任务（PLZ-002/003/004）：与 PlaceTask 完全独立的状态、序号与审计。
/// Robot 固定区域映射（ROB-001/002）：Robot1 只服务上层/Layer2，Robot2 只服务下层/Layer1。
/// </summary>
public sealed class PickTask
{
    private PickTask() { }

    public Guid Id { get; private set; }
    public string Barcode { get; private set; } = string.Empty;
    public PalletRoute Area { get; private set; }
    public string RobotId { get; private set; } = string.Empty;
    public long PickReqSeq { get; private set; }
    public long TaskSeq { get; private set; }
    public RobotTaskStatus Status { get; private set; }
    public long Version { get; private set; }
    public string? FailureDetail { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    public decimal PickCoordX { get; private set; }
    public decimal PickCoordY { get; private set; }
    public decimal PickCoordZ { get; private set; }
    public decimal PickCoordR { get; private set; }
    public int SuctionCups { get; private set; } = 1;

    /// <summary>本箱实际参与取料规划的长、宽、高（毫米）。</summary>
    public decimal? BoxLengthMm { get; private set; }
    public decimal? BoxWidthMm { get; private set; }
    public decimal? BoxHeightMm { get; private set; }

    /// <summary>本箱已锁定的托盘工位；由 S2 分流决策确定，此处记录以便断线核对。</summary>
    public string? StationId { get; private set; }

    /// <summary>
    /// 本箱关联的抓取位到位点位与周期。
    /// 取料完成回写输送线 PickDone 时必须能恢复这条关联，
    /// 因为机械手状态 10 的信号本身不带抓取位周期。
    /// </summary>
    public string? ArrivalStationPoint { get; private set; }
    public Guid? ArrivalCycleId { get; private set; }

    /// <summary>命令 5 前锁定的整箱放料规划；为空表示按持箱后现状重规划（历史路径）。</summary>
    public PlacePlan? PlacePlan { get; private set; }

    public SpatialPoint4D PickCoord => new(PickCoordX, PickCoordY, PickCoordZ, PickCoordR);

    public static PickTask Create(
        Guid id,
        string barcode,
        PalletRoute area,
        string robotId,
        long pickReqSeq,
        SpatialPoint4D pickCoord,
        int suctionCups,
        DateTimeOffset now,
        BoxDimensions? box = null,
        string? stationId = null,
        string? arrivalStationPoint = null,
        Guid? arrivalCycleId = null,
        PlacePlan? placePlan = null)
    {
        if (string.IsNullOrWhiteSpace(barcode) || string.IsNullOrWhiteSpace(robotId))
        {
            throw new DomainRuleException("InvalidRobotTaskIdentity", "PickTask requires a Barcode and a RobotId.");
        }
        if (suctionCups is < 1 or > 3)
        {
            throw new DomainRuleException("InvalidSuctionCups", $"SuctionCups must be between 1 and 3, got {suctionCups}.");
        }
        return new PickTask
        {
            Id = id,
            Barcode = barcode.Trim(),
            Area = area,
            RobotId = robotId.Trim(),
            PickReqSeq = pickReqSeq,
            PickCoordX = pickCoord.X,
            PickCoordY = pickCoord.Y,
            PickCoordZ = pickCoord.Z,
            PickCoordR = pickCoord.R,
            SuctionCups = suctionCups,
            BoxLengthMm = box?.LengthMm,
            BoxWidthMm = box?.WidthMm,
            BoxHeightMm = box?.HeightMm,
            StationId = string.IsNullOrWhiteSpace(stationId) ? null : stationId.Trim(),
            ArrivalStationPoint = string.IsNullOrWhiteSpace(arrivalStationPoint) ? null : arrivalStationPoint.Trim(),
            ArrivalCycleId = arrivalCycleId,
            PlacePlan = placePlan,
            Status = RobotTaskStatus.Planned,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public static PickTask Create(
        Guid id,
        string barcode,
        PalletRoute area,
        string robotId,
        long pickReqSeq,
        DateTimeOffset now) =>
        Create(id, barcode, area, robotId, pickReqSeq, SpatialPoint4D.Zero, 1, now);

    /// <summary>任务写 PLC 时分配提交序号并进入 Submitted。</summary>
    public void MarkSubmitted(long taskSeq, DateTimeOffset now)
    {
        EnsureStage(RobotTaskStatus.Planned);
        TaskSeq = taskSeq;
        Status = RobotTaskStatus.Submitted;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>PLC Accepted 后本地进入 Executing（PLZ-003）。</summary>
    public void MarkExecuting(DateTimeOffset now)
    {
        EnsureStage(RobotTaskStatus.Submitted);
        Status = RobotTaskStatus.Executing;
        UpdatedAt = now;
        Version++;
    }

    public void MarkDone(DateTimeOffset now)
    {
        if (Status is not (RobotTaskStatus.Executing or RobotTaskStatus.Unknown))
        {
            throw new DomainRuleException(
                "RobotTaskStatusConflict",
                $"PickTask '{Id}' is {Status}, expected Executing or Unknown.");
        }
        Status = RobotTaskStatus.Done;
        FailureDetail = null;
        FinishedAt = now;
        UpdatedAt = now;
        Version++;
    }

    public void MarkFailed(string detail, DateTimeOffset now)
    {
        // R8 恢复语义：Unknown 任务经 Recovery 处置可确认为 Failed（Submitted 仍不可直接 Failed）。
        if (Status is not (RobotTaskStatus.Executing or RobotTaskStatus.Unknown))
        {
            throw new DomainRuleException(
                "RobotTaskStatusConflict",
                $"PickTask '{Id}' is {Status}, expected Executing or Unknown.");
        }
        Status = RobotTaskStatus.Failed;
        FailureDetail = detail;
        FinishedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Dispatch 不可证明或断电重启自愈时任务标记 Unknown（PLZ-008）。</summary>
    public void MarkUnknown(string detail, DateTimeOffset now)
    {
        if (Status is not (RobotTaskStatus.Submitted or RobotTaskStatus.Executing))
        {
            throw new DomainRuleException(
                "RobotTaskStatusConflict",
                $"PickTask '{Id}' is {Status}, expected Submitted or Executing.");
        }
        Status = RobotTaskStatus.Unknown;
        FailureDetail = detail;
        UpdatedAt = now;
        Version++;
    }

    public bool IsUnfinished => Status is RobotTaskStatus.Planned or RobotTaskStatus.Submitted or RobotTaskStatus.Executing;

    private void EnsureStage(RobotTaskStatus expected)
    {
        if (Status != expected)
        {
            throw new DomainRuleException(
                "RobotTaskStatusConflict",
                $"PickTask '{Id}' is {Status}, expected {expected}.");
        }
    }

    public static PickTask Rehydrate(
        Guid id,
        string barcode,
        PalletRoute area,
        string robotId,
        long pickReqSeq,
        long taskSeq,
        RobotTaskStatus status,
        long version,
        string? failureDetail,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? finishedAt) =>
        Rehydrate(id, barcode, area, robotId, pickReqSeq, taskSeq, status, version, failureDetail, createdAt, updatedAt, finishedAt, 0m, 0m, 0m, 0m, 1);

    public static PickTask Rehydrate(
        Guid id,
        string barcode,
        PalletRoute area,
        string robotId,
        long pickReqSeq,
        long taskSeq,
        RobotTaskStatus status,
        long version,
        string? failureDetail,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? finishedAt,
        decimal pickCoordX,
        decimal pickCoordY,
        decimal pickCoordZ,
        decimal pickCoordR,
        int suctionCups,
        decimal? boxLengthMm = null,
        decimal? boxWidthMm = null,
        decimal? boxHeightMm = null,
        string? stationId = null,
        string? arrivalStationPoint = null,
        Guid? arrivalCycleId = null,
        PlacePlan? placePlan = null) => new()
    {
        Id = id,
        Barcode = barcode,
        Area = area,
        RobotId = robotId,
        PickReqSeq = pickReqSeq,
        TaskSeq = taskSeq,
        Status = status,
        Version = version,
        FailureDetail = failureDetail,
        CreatedAt = createdAt,
        UpdatedAt = updatedAt,
        FinishedAt = finishedAt,
        PickCoordX = pickCoordX,
        PickCoordY = pickCoordY,
        PickCoordZ = pickCoordZ,
        PickCoordR = pickCoordR,
        SuctionCups = suctionCups,
        BoxLengthMm = boxLengthMm,
        BoxWidthMm = boxWidthMm,
        BoxHeightMm = boxHeightMm,
        StationId = stationId,
        ArrivalStationPoint = arrivalStationPoint,
        ArrivalCycleId = arrivalCycleId,
        PlacePlan = placePlan,
    };
}

/// <summary>
/// 放箱任务（PLZ-005/006/007）：目标在提交前基于最新占用重新规划；
/// 对 PLC 只暴露 `PalletStationId` 与位置，不暴露内部 `PalletCycleId`。
/// </summary>
public sealed class PlaceTask
{
    private PlaceTask() { }

    public Guid Id { get; private set; }
    public string Barcode { get; private set; } = string.Empty;
    public PalletRoute Area { get; private set; }
    public string RobotId { get; private set; } = string.Empty;
    public string PalletStationId { get; private set; } = string.Empty;
    public int GlobalSequence { get; private set; }
    public int LayerNumber { get; private set; }
    public Guid PlacementId { get; private set; }
    public long TaskSeq { get; private set; }
    public RobotTaskStatus Status { get; private set; }
    public long Version { get; private set; }
    public string? FailureDetail { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    public decimal PrePlaceCoordX { get; private set; }
    public decimal PrePlaceCoordY { get; private set; }
    public decimal PrePlaceCoordZ { get; private set; }
    public decimal PrePlaceCoordR { get; private set; }

    public decimal TargetCoordX { get; private set; }
    public decimal TargetCoordY { get; private set; }
    public decimal TargetCoordZ { get; private set; }
    public decimal TargetCoordR { get; private set; }

    public int SuctionCups { get; private set; } = 1;
    public string? PalletCode { get; private set; }
    public int TotalLayers { get; private set; }
    public int TotalBoxes { get; private set; }
    public int LayerSequence { get; private set; }

    /// <summary>本箱目标托盘周期；PLC 只接收工位号，周期用于区分同一工位换托前后的两块实物托盘。</summary>
    public Guid? PalletCycleId { get; private set; }

    public int TargetLayer => LayerNumber;
    public int TargetBox => LayerSequence > 0 ? LayerSequence : GlobalSequence;

    public SpatialPoint4D PrePlaceCoord => new(PrePlaceCoordX, PrePlaceCoordY, PrePlaceCoordZ, PrePlaceCoordR);
    public SpatialPoint4D TargetCoord => new(TargetCoordX, TargetCoordY, TargetCoordZ, TargetCoordR);

    public static PlaceTask Create(
        Guid id,
        string barcode,
        PalletRoute area,
        string robotId,
        string palletStationId,
        PalletRouteDomain stationDomain,
        PalletPositionSnapshot position,
        SpatialPoint4D prePlaceCoord,
        SpatialPoint4D targetCoord,
        int suctionCups,
        DateTimeOffset now,
        string? palletCode = null,
        int totalLayers = 0,
        int totalBoxes = 0,
        Guid? palletCycleId = null)
    {
        if (string.IsNullOrWhiteSpace(barcode) || string.IsNullOrWhiteSpace(palletStationId))
        {
            throw new DomainRuleException("InvalidRobotTaskIdentity", "PlaceTask requires a Barcode and a PalletStationId.");
        }
        var matchingDomain = (area, stationDomain) is (PalletRoute.Upper, PalletRouteDomain.Upper) or
            (PalletRoute.Lower, PalletRouteDomain.Lower);
        if (!matchingDomain)
        {
            throw new DomainRuleException(
                "RobotDomainViolation",
                "放料目标不在当前机械手的执行域，请核对工位物理绑定。");
        }
        if (suctionCups is < 1 or > 3)
        {
            throw new DomainRuleException("InvalidSuctionCups", $"SuctionCups must be between 1 and 3, got {suctionCups}.");
        }

        return new PlaceTask
        {
            Id = id,
            Barcode = barcode.Trim(),
            Area = area,
            RobotId = robotId.Trim(),
            PalletStationId = palletStationId.Trim(),
            GlobalSequence = position.GlobalSequence,
            LayerNumber = position.LayerNumber,
            LayerSequence = position.LayerSequence,
            PlacementId = position.PlacementId,
            PrePlaceCoordX = prePlaceCoord.X,
            PrePlaceCoordY = prePlaceCoord.Y,
            PrePlaceCoordZ = prePlaceCoord.Z,
            PrePlaceCoordR = prePlaceCoord.R,
            TargetCoordX = targetCoord.X,
            TargetCoordY = targetCoord.Y,
            TargetCoordZ = targetCoord.Z,
            TargetCoordR = targetCoord.R,
            SuctionCups = suctionCups,
            PalletCode = palletCode?.Trim(),
            TotalLayers = totalLayers,
            TotalBoxes = totalBoxes,
            PalletCycleId = palletCycleId,
            Status = RobotTaskStatus.Planned,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public static PlaceTask Create(
        Guid id,
        string barcode,
        PalletRoute area,
        string robotId,
        string palletStationId,
        PalletRouteDomain stationDomain,
        PalletPositionSnapshot position,
        DateTimeOffset now) =>
        Create(id, barcode, area, robotId, palletStationId, stationDomain, position, SpatialPoint4D.Zero, SpatialPoint4D.Zero, 1, now);

    public void MarkSubmitted(long taskSeq, DateTimeOffset now)
    {
        EnsureStage(RobotTaskStatus.Planned);
        TaskSeq = taskSeq;
        Status = RobotTaskStatus.Submitted;
        UpdatedAt = now;
        Version++;
    }

    public void MarkExecuting(DateTimeOffset now)
    {
        EnsureStage(RobotTaskStatus.Submitted);
        Status = RobotTaskStatus.Executing;
        UpdatedAt = now;
        Version++;
    }

    public void MarkDone(DateTimeOffset now)
    {
        if (Status is not (RobotTaskStatus.Executing or RobotTaskStatus.Unknown))
        {
            throw new DomainRuleException(
                "RobotTaskStatusConflict",
                $"PlaceTask '{Id}' is {Status}, expected Executing or Unknown.");
        }
        Status = RobotTaskStatus.Done;
        FailureDetail = null;
        FinishedAt = now;
        UpdatedAt = now;
        Version++;
    }

    public void MarkFailed(string detail, DateTimeOffset now)
    {
        // R8 恢复语义：Unknown 任务经 Recovery 处置可确认为 Failed（Submitted 仍不可直接 Failed）。
        if (Status is not (RobotTaskStatus.Executing or RobotTaskStatus.Unknown))
        {
            throw new DomainRuleException(
                "RobotTaskStatusConflict",
                $"PlaceTask '{Id}' is {Status}, expected Executing or Unknown.");
        }
        Status = RobotTaskStatus.Failed;
        FailureDetail = detail;
        FinishedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 已提交放料任务在原目标失效时终止：可证明尚未下发（无派发记录）才允许调用。
    /// 与 <see cref="MarkFailed"/> 区分：Submitted 是「等待下发」，必须显式标记为已作废，
    /// 否则放料恢复会反复复用失效目标，形成无法推进的恢复循环。
    /// </summary>
    public void MarkAbandonedBeforeDispatch(string detail, DateTimeOffset now)
    {
        if (Status != RobotTaskStatus.Submitted)
        {
            throw new DomainRuleException(
                "RobotTaskStatusConflict",
                $"PlaceTask '{Id}' is {Status}, expected Submitted.");
        }
        Status = RobotTaskStatus.Failed;
        FailureDetail = detail;
        FinishedAt = now;
        UpdatedAt = now;
        Version++;
    }

    public void MarkUnknown(string detail, DateTimeOffset now)
    {
        if (Status is not (RobotTaskStatus.Submitted or RobotTaskStatus.Executing))
        {
            throw new DomainRuleException(
                "RobotTaskStatusConflict",
                $"PlaceTask '{Id}' is {Status}, expected Submitted or Executing.");
        }
        Status = RobotTaskStatus.Unknown;
        FailureDetail = detail;
        UpdatedAt = now;
        Version++;
    }

    public bool IsUnfinished => Status is RobotTaskStatus.Planned or RobotTaskStatus.Submitted or RobotTaskStatus.Executing;

    private void EnsureStage(RobotTaskStatus expected)
    {
        if (Status != expected)
        {
            throw new DomainRuleException(
                "RobotTaskStatusConflict",
                $"PlaceTask '{Id}' is {Status}, expected {expected}.");
        }
    }

    public static PlaceTask Rehydrate(
        Guid id,
        string barcode,
        PalletRoute area,
        string robotId,
        string palletStationId,
        int globalSequence,
        int layerNumber,
        Guid placementId,
        long taskSeq,
        RobotTaskStatus status,
        long version,
        string? failureDetail,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? finishedAt) =>
        Rehydrate(
            id, barcode, area, robotId, palletStationId, globalSequence, layerNumber, placementId,
            taskSeq, status, version, failureDetail, createdAt, updatedAt, finishedAt,
            0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 1, null, 0, 0);

    public static PlaceTask Rehydrate(
        Guid id,
        string barcode,
        PalletRoute area,
        string robotId,
        string palletStationId,
        int globalSequence,
        int layerNumber,
        Guid placementId,
        long taskSeq,
        RobotTaskStatus status,
        long version,
        string? failureDetail,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? finishedAt,
        decimal prePlaceCoordX,
        decimal prePlaceCoordY,
        decimal prePlaceCoordZ,
        decimal prePlaceCoordR,
        decimal targetCoordX,
        decimal targetCoordY,
        decimal targetCoordZ,
        decimal targetCoordR,
        int suctionCups,
        string? palletCode,
        int totalLayers,
        int totalBoxes,
        Guid? palletCycleId = null,
        int layerSequence = 0) => new()
    {
        Id = id,
        Barcode = barcode,
        Area = area,
        RobotId = robotId,
        PalletStationId = palletStationId,
        GlobalSequence = globalSequence,
        LayerNumber = layerNumber,
        PlacementId = placementId,
        TaskSeq = taskSeq,
        Status = status,
        Version = version,
        FailureDetail = failureDetail,
        CreatedAt = createdAt,
        UpdatedAt = updatedAt,
        FinishedAt = finishedAt,
        PrePlaceCoordX = prePlaceCoordX,
        PrePlaceCoordY = prePlaceCoordY,
        PrePlaceCoordZ = prePlaceCoordZ,
        PrePlaceCoordR = prePlaceCoordR,
        TargetCoordX = targetCoordX,
        TargetCoordY = targetCoordY,
        TargetCoordZ = targetCoordZ,
        TargetCoordR = targetCoordR,
        SuctionCups = suctionCups,
        PalletCode = palletCode,
        TotalLayers = totalLayers,
        TotalBoxes = totalBoxes,
        PalletCycleId = palletCycleId,
        LayerSequence = layerSequence,
    };
}
