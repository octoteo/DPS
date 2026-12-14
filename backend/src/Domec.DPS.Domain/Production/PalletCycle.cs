using System.Globalization;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Production;

public sealed class PalletCycle
{
    private readonly List<PalletPlacement> _placements = [];

    private PalletCycle() { }

    public Guid Id { get; private set; }
    public string DocumentNo { get; private set; } = string.Empty;
    public string BusinessDate { get; private set; } = string.Empty;
    public bool NeedsFormalDocumentNumber { get; private set; }
    public string PalletStationId { get; private set; } = string.Empty;
    public PalletCycleMaterial Material { get; private set; } = null!;
    public PalletCyclePalletSnapshot? Pallet { get; private set; }
    public RecipeProductionSnapshot Recipe { get; private set; } = null!;
    public PalletCycleStatus Status { get; private set; }
    public int TotalPlacedCount => _placements.Count;
    public int CurrentLayer => _placements.Count == 0 ? 1 : _placements.Max(item => item.LayerNumber);
    public int CurrentLayerCount => _placements.Count(item => item.LayerNumber == CurrentLayer);
    public IReadOnlyList<PalletPlacement> Placements => _placements;
    public string StartedBy { get; private set; } = string.Empty;
    public string? ClearReason { get; private set; }
    public string? ClearedBy { get; private set; }
    public string? ClearDeviceResult { get; private set; }

    /// <summary>操作员备注（改产原因、特殊说明等）。</summary>
    public string? Remark { get; private set; }

    /// <summary>软删除执行人；未删除时为 null。</summary>
    public string? DeletedBy { get; private set; }

    /// <summary>软删除原因；未删除时为 null。</summary>
    public string? DeleteReason { get; private set; }

    /// <summary>软删除时间；未删除时为 null。</summary>
    public DateTimeOffset? DeletedAt { get; private set; }

    public long Version { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public DateTimeOffset? ClearedAt { get; private set; }

    internal static PalletCycle Create(
        Guid id,
        string palletStationId,
        RecipeProductionSnapshot recipe,
        PalletCycleMaterial material,
        string actorUserId,
        DateTimeOffset now,
        string? documentNo = null,
        string? businessDate = null,
        PalletCyclePalletSnapshot? pallet = null)
    {
        if (id == Guid.Empty)
        {
            throw new DomainRuleException("PalletCycleIdentityRequired", "PalletCycleId is required.");
        }
        var localNow = now.ToLocalTime();
        var resolvedDate = string.IsNullOrWhiteSpace(businessDate)
            ? localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : businessDate.Trim();
        var resolvedDocNo = string.IsNullOrWhiteSpace(documentNo)
            ? $"PO{localNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}{id.ToString("N")[..4].ToUpperInvariant()}"
            : documentNo.Trim();
        return new PalletCycle
        {
            Id = id,
            DocumentNo = resolvedDocNo,
            BusinessDate = resolvedDate,
            NeedsFormalDocumentNumber = string.IsNullOrWhiteSpace(documentNo),
            PalletStationId = palletStationId,
            Material = material,
            Pallet = pallet,
            Recipe = recipe,
            Status = PalletCycleStatus.Active,
            StartedBy = Required(actorUserId, "StartedBy", 128),
            Version = 1,
            StartedAt = now,
            UpdatedAt = now,
        };
    }

    public void AssignDocumentNo(string documentNo)
    {
        DocumentNo = Required(documentNo, "DocumentNo", 64);
        NeedsFormalDocumentNumber = false;
    }

    internal void RecordPlacement(PalletPositionSnapshot position, DateTimeOffset now)
    {
        if (Status != PalletCycleStatus.Active)
        {
            throw new DomainRuleException("ActivePalletCycleRequired", "Only an Active PalletCycle accepts placements.");
        }
        if (_placements.Any(item => item.GlobalSequence == position.GlobalSequence))
        {
            throw new DomainRuleException(
                "PalletPositionAlreadyOccupied",
                $"Pallet position {position.GlobalSequence} is already occupied.");
        }
        _placements.Add(new PalletPlacement(
            position.GlobalSequence,
            position.LayerNumber,
            position.PlacementId,
            now));
        if (_placements.Count == Recipe.TotalBoxes)
        {
            Status = PalletCycleStatus.Completed;
            EndedAt = now;
        }
        UpdatedAt = now;
        Version++;
    }

    internal void RequestClear(string reason, string actorUserId, DateTimeOffset now)
    {
        if (Status is not (PalletCycleStatus.Active or PalletCycleStatus.Completed))
        {
            throw new DomainRuleException("PalletCycleCannotClear", $"PalletCycle in {Status} cannot request clear.");
        }
        ClearReason = Required(reason, "PalletClearReason", 512);
        ClearedBy = Required(actorUserId, "ClearedBy", 128);
        if (Status == PalletCycleStatus.Active)
        {
            Status = PalletCycleStatus.Clearing;
        }
        UpdatedAt = now;
        Version++;
    }

    internal void ConfirmCleared(string plcResult, string actorUserId, DateTimeOffset now)
    {
        if (Status is not (PalletCycleStatus.Clearing or PalletCycleStatus.Completed))
        {
            throw new DomainRuleException("PalletCycleNotClearing", "PalletCycle is not waiting for clear confirmation.");
        }
        if (string.IsNullOrWhiteSpace(ClearReason))
        {
            throw new DomainRuleException("PalletClearRequestRequired", "Clear confirmation requires a prior clear request.");
        }
        ClearedBy = Required(actorUserId, "ClearedBy", 128);
        ClearDeviceResult = Required(plcResult, "PalletClearDeviceResult", 256);
        ClearedAt = now;
        if (Status == PalletCycleStatus.Clearing)
        {
            Status = PalletCycleStatus.ForceEnded;
            EndedAt = now;
        }
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 改绑托盘。
    ///
    /// 为何限制在未码放时：已放箱后改托盘会让实物所在托盘与单据记录的托盘编码不一致，
    /// 直接造成溯洏断裂（MES 上报的托盘编码也是错的）。
    /// </summary>
    public void RebindPallet(PalletCyclePalletSnapshot? pallet, DateTimeOffset now)
    {
        if (Status == PalletCycleStatus.Deleted)
        {
            throw new DomainRuleException("PalletCycleDeleted",
                "该单据已被删除，不可编辑。请刷新台账后重新选择。");
        }
        if (Status is not (PalletCycleStatus.Active or PalletCycleStatus.Clearing))
        {
            throw new DomainRuleException("PalletCycleNotEditable",
                $"单据当前状态为「{DescribeStatus(Status)}」，不可变更托盘。仅码放中或清线中的单据可编辑。");
        }
        if (_placements.Count > 0)
        {
            throw new DomainRuleException("PalletCycleHasPlacements",
                $"该单据已码放 {_placements.Count} 箱，无法变更托盘。如需改托请先删除本单并重新开单。");
        }

        Pallet = pallet;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 变更成品物料与配方快照。
    ///
    /// 为何限制在未码放时：已放箱后改配方会让已存在的箱位与新垛型冲突，
    /// 后续机器人按新坐标码放会与实物堆叠不一致。
    /// </summary>
    public void ChangeMaterial(
        PalletCycleMaterial material,
        RecipeProductionSnapshot recipe,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(recipe);
        if (Status == PalletCycleStatus.Deleted)
        {
            throw new DomainRuleException("PalletCycleDeleted",
                "该单据已被删除，不可编辑。请刷新台账后重新选择。");
        }
        if (Status is not (PalletCycleStatus.Active or PalletCycleStatus.Clearing))
        {
            throw new DomainRuleException("PalletCycleNotEditable",
                $"单据当前状态为「{DescribeStatus(Status)}」，不可变更成品。仅码放中或清线中的单据可编辑。");
        }
        if (_placements.Count > 0)
        {
            throw new DomainRuleException("PalletCycleHasPlacements",
                $"该单据已码放 {_placements.Count} 箱，无法变更成品。如需改产请先删除本单并重新开单。");
        }

        Material = material;
        Recipe = recipe;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 更新操作员备注。
    ///
    /// 为何不限状态：备注是描述性信息，不影响垛型与追溯标识，
    /// 即使单据已完工也允许补充说明（例如事后记录异常情况）。但已删除单据仍拒绝修改。
    /// </summary>
    public void UpdateRemark(string? remark, DateTimeOffset now)
    {
        if (Status == PalletCycleStatus.Deleted)
        {
            throw new DomainRuleException("PalletCycleDeleted",
                "该单据已被删除，不可编辑。请刷新台账后重新选择。");
        }

        var normalized = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim();
        if (normalized is { Length: > 512 })
        {
            throw new DomainRuleException("RemarkTooLong",
                $"备注长度不能超过 512 个字符（当前 {normalized.Length} 个）。");
        }

        Remark = normalized;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 软删除：标记为 Deleted 并记录删除人与原因，业务行保留。
    ///
    /// 幂等设计：已删除的单据重复调用不报错也不自增版本，
    /// 避免批量删除时才出现的“已删除”条目引发整批回滚。
    /// </summary>
    public void MarkDeleted(string actorUserId, string reason, DateTimeOffset now)
    {
        if (Status == PalletCycleStatus.Deleted)
        {
            return;
        }

        DeletedBy = Required(actorUserId, "DeletedBy", 128);
        DeleteReason = Required(reason, "DeleteReason", 512);
        DeletedAt = now;
        Status = PalletCycleStatus.Deleted;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>状态的中文展示名，用于拼装面向操作员的处置提示。</summary>
    public static string DescribeStatus(PalletCycleStatus status) => status switch
    {
        PalletCycleStatus.Active => "码放中",
        PalletCycleStatus.Clearing => "清线中",
        PalletCycleStatus.Completed => "满垛完成",
        PalletCycleStatus.ForceEnded => "提前结垛",
        PalletCycleStatus.Terminated => "已终止",
        PalletCycleStatus.Deleted => "已删除",
        _ => status.ToString(),
    };

    public static PalletCycle Rehydrate(
        Guid id,
        string palletStationId,
        PalletCycleMaterial material,
        RecipeProductionSnapshot recipe,
        PalletCycleStatus status,
        IReadOnlyList<PalletPlacement> placements,
        string startedBy,
        string? clearReason,
        string? clearedBy,
        string? clearDeviceResult,
        long version,
        DateTimeOffset startedAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? endedAt,
        DateTimeOffset? clearedAt,
        string? documentNo = null,
        string? businessDate = null,
        PalletCyclePalletSnapshot? pallet = null,
        string? remark = null,
        string? deletedBy = null,
        string? deleteReason = null,
        DateTimeOffset? deletedAt = null)
    {
        var localStart = startedAt.ToLocalTime();
        var cycle = new PalletCycle
        {
            Id = id,
            DocumentNo = string.IsNullOrWhiteSpace(documentNo)
                ? $"PO{localStart.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}{id.ToString("N")[..4].ToUpperInvariant()}"
                : documentNo.Trim(),
            BusinessDate = string.IsNullOrWhiteSpace(businessDate)
                ? localStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : businessDate.Trim(),
            PalletStationId = palletStationId,
            Material = material,
            Pallet = pallet,
            Recipe = recipe,
            Status = status,
            StartedBy = startedBy,
            ClearReason = clearReason,
            ClearedBy = clearedBy,
            ClearDeviceResult = clearDeviceResult,
            Version = version,
            StartedAt = startedAt,
            UpdatedAt = updatedAt,
            EndedAt = endedAt,
            ClearedAt = clearedAt,
            Remark = remark,
            DeletedBy = deletedBy,
            DeleteReason = deleteReason,
            DeletedAt = deletedAt,
        };
        cycle._placements.AddRange(placements.OrderBy(item => item.GlobalSequence));
        return cycle;
    }

    private static string Required(string value, string field, int maximumLength)
    {
        var normalized = value.Trim();
        if (normalized.Length is 0 || normalized.Length > maximumLength)
        {
            throw new DomainRuleException($"Invalid{field}", $"{field} must contain 1..{maximumLength} characters.");
        }
        return normalized;
    }
}

