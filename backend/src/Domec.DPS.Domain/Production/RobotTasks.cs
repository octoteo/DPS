using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Production;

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

    public static PickTask Create(
        Guid id,
        string barcode,
        PalletRoute area,
        string robotId,
        long pickReqSeq,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(barcode) || string.IsNullOrWhiteSpace(robotId))
        {
            throw new DomainRuleException("InvalidRobotTaskIdentity", "PickTask requires a Barcode and a RobotId.");
        }
        return new PickTask
        {
            Id = id,
            Barcode = barcode.Trim(),
            Area = area,
            RobotId = robotId.Trim(),
            PickReqSeq = pickReqSeq,
            Status = RobotTaskStatus.Planned,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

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
        EnsureStage(RobotTaskStatus.Executing);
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

    /// <summary>Dispatch 不可证明时任务停留 Submitted 并标记 Unknown（PLZ-008）。</summary>
    public void MarkUnknown(string detail, DateTimeOffset now)
    {
        EnsureStage(RobotTaskStatus.Submitted);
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
        DateTimeOffset? finishedAt) => new()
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

    public static PlaceTask Create(
        Guid id,
        string barcode,
        PalletRoute area,
        string robotId,
        string palletStationId,
        PalletPositionSnapshot position,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(barcode) || string.IsNullOrWhiteSpace(palletStationId))
        {
            throw new DomainRuleException("InvalidRobotTaskIdentity", "PlaceTask requires a Barcode and a PalletStationId.");
        }
        var expectedLayer = area == PalletRoute.Upper ? 2 : 1;
        if (position.LayerNumber != expectedLayer)
        {
            throw new DomainRuleException(
                "RobotDomainViolation",
                $"Robot for {area} may only place Layer {expectedLayer}; got Layer {position.LayerNumber}.");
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
            PlacementId = position.PlacementId,
            Status = RobotTaskStatus.Planned,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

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
        EnsureStage(RobotTaskStatus.Executing);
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

    public void MarkUnknown(string detail, DateTimeOffset now)
    {
        EnsureStage(RobotTaskStatus.Submitted);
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
        DateTimeOffset? finishedAt) => new()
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
    };
}
