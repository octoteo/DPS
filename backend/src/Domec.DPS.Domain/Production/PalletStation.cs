using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Production;

public sealed class PalletStation
{
    private PalletStation() { }

    public PalletStationConfiguration Configuration { get; private set; } = null!;
    public PalletStationPalletBinding? BoundPallet { get; private set; }
    public bool IsPalletPresent { get; private set; }

    public string Id { get; private set; } = string.Empty;
    public PalletStationState State { get; private set; }
    public long StateVersion { get; private set; }
    public PalletCycle? CurrentCycle { get; private set; }
    public string? BlockedReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static PalletStation Create(
        string palletStationId, PalletStationConfiguration configuration, DateTimeOffset now) => new()
    {
        Id = NormalizeStationId(palletStationId),
        Configuration = configuration.Normalize(),
        State = PalletStationState.Empty,
        StateVersion = 1,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public void StartCycle(
        Guid palletCycleId,
        RecipeProductionSnapshot recipe,
        PalletCycleMaterial material,
        string actorUserId,
        DateTimeOffset now,
        long expectedStateVersion,
        string? documentNo = null,
        string? businessDate = null,
        PalletCyclePalletSnapshot? pallet = null)
    {
        EnsureVersion(expectedStateVersion);
        if (State != PalletStationState.Empty)
        {
            throw new DomainRuleException("EmptyPalletStationRequired", "工位须处于空闲状态才能开工，请先完成当前托盘作业。");
        }
        if (!Configuration.IsEnabled || !IsPalletPresent)
        {
            throw new DomainRuleException("PalletStationNotReady", "请启用工位并确认空托盘已放到位后再开工。");
        }
        if (!AcceptsMaterial(material.Code))
        {
            throw new DomainRuleException("LockedMaterialMismatch", "工位已锁定其他成品，请核对工位调度设置。");
        }

        if (pallet?.PalletId is { } activePalletId)
        {
            Configuration = Configuration with { PalletId = activePalletId };
        }

        CurrentCycle = PalletCycle.Create(
            palletCycleId,
            Id,
            recipe,
            material,
            actorUserId,
            now,
            documentNo,
            businessDate,
            pallet);
        State = PalletStationState.Active;
        BlockedReason = null;
        Touch(now);
    }

    public void RecordPlacement(int globalSequence, DateTimeOffset now, long expectedStateVersion)
    {
        EnsureVersion(expectedStateVersion);
        if (State != PalletStationState.Active || CurrentCycle is null)
        {
            throw new DomainRuleException("ActivePalletStationRequired", "工位当前无法码放，请查看托盘状态。 ");
        }
        var position = CurrentCycle.Recipe.Positions.SingleOrDefault(item => item.GlobalSequence == globalSequence)
            ?? throw new DomainRuleException(
                "PalletPositionNotInRecipe",
                $"GlobalSequence {globalSequence} does not exist in the bound RecipeVersion snapshot.");
        CurrentCycle.RecordPlacement(position, now);
        if (CurrentCycle.Status == PalletCycleStatus.Completed)
        {
            State = PalletStationState.Full;
        }
        Touch(now);
    }

    public void RequestClear(
        string reason,
        string actorUserId,
        DateTimeOffset now,
        long expectedStateVersion)
    {
        EnsureVersion(expectedStateVersion);
        if (State is not (PalletStationState.Active or PalletStationState.Full) || CurrentCycle is null)
        {
            throw new DomainRuleException("PalletStationCannotClear", "请在工位码放中或满垛时申请出垛。 ");
        }
        CurrentCycle.RequestClear(reason, actorUserId, now);
        State = PalletStationState.Clearing;
        Touch(now);
    }

    public void ConfirmCleared(
        bool physicalPalletAbsentConfirmed,
        string plcResult,
        string actorUserId,
        DateTimeOffset now,
        long expectedStateVersion)
    {
        EnsureVersion(expectedStateVersion);
        if (State != PalletStationState.Clearing || CurrentCycle is null)
        {
            throw new DomainRuleException("PalletStationNotClearing", "工位尚未申请清线，请先确认出垛申请。 ");
        }
        if (!physicalPalletAbsentConfirmed)
        {
            throw new DomainRuleException(
                "PhysicalPalletConfirmationRequired",
                "请先确认原托盘已移走并核对在位信号。 ");
        }
        CurrentCycle.ConfirmCleared(plcResult, actorUserId, now);
        IsPalletPresent = false;
        State = PalletStationState.Empty;
        Touch(now);
    }

    public void EnterReconciling(string reason, DateTimeOffset now, long expectedStateVersion)
    {
        EnsureVersion(expectedStateVersion);
        if (State is not (PalletStationState.Active or PalletStationState.Full))
        {
            throw new DomainRuleException("PalletStationCannotReconcile", $"PalletStation in {State} cannot reconcile.");
        }
        BlockedReason = Required(reason, "PalletReconciliationReason", 512);
        State = PalletStationState.Reconciling;
        Touch(now);
    }

    public void ResolveReconciliation(
        bool factsMatch,
        string? blockedReason,
        DateTimeOffset now,
        long expectedStateVersion)
    {
        EnsureVersion(expectedStateVersion);
        if (State != PalletStationState.Reconciling || CurrentCycle is null)
        {
            throw new DomainRuleException("PalletStationNotReconciling", "PalletStation is not Reconciling.");
        }
        State = factsMatch
            ? CurrentCycle.Status == PalletCycleStatus.Completed
                ? PalletStationState.Full
                : PalletStationState.Active
            : PalletStationState.Blocked;
        BlockedReason = factsMatch ? null : Required(blockedReason ?? string.Empty, "PalletBlockedReason", 512);
        Touch(now);
    }

    public static PalletStation Rehydrate(
        string id,
        PalletStationState state,
        long stateVersion,
        PalletCycle? currentCycle,
        string? blockedReason,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        PalletStationConfiguration configuration,
        bool isPalletPresent,
        PalletStationPalletBinding? boundPallet = null) => new()
        {
            Id = id,
            State = state,
            Configuration = configuration,
            BoundPallet = boundPallet,
            IsPalletPresent = isPalletPresent,
            StateVersion = stateVersion,
            CurrentCycle = currentCycle,
            BlockedReason = blockedReason,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
        };

    public PalletStation WithBoundPallet(PalletStationPalletBinding? boundPallet)
    {
        BoundPallet = boundPallet;
        return this;
    }

    public bool AcceptsMaterial(string code) => Configuration.DispatchMode == PalletDispatchMode.Auto ||
        string.Equals(Configuration.LockedMaterialCode, code, StringComparison.OrdinalIgnoreCase);

    public void Configure(PalletStationConfiguration configuration, DateTimeOffset now, long expectedStateVersion)
    {
        EnsureVersion(expectedStateVersion);
        var next = configuration.Normalize();
        if (next.PlcIndex != Configuration.PlcIndex ||
            (Configuration.PlcIndex.HasValue && next.RouteDomain != Configuration.RouteDomain))
        {
            throw new DomainRuleException("StationPhysicalBindingImmutable", "此工位的物理绑定由设备配置管理，请联系设备工程师。");
        }
        Configuration = next;
        Touch(now);
    }

    public void SetPalletPresence(bool isPresent, DateTimeOffset now, long expectedStateVersion, Guid? palletId = null)
    {
        EnsureVersion(expectedStateVersion);
        if (State != PalletStationState.Empty)
        {
            throw new DomainRuleException("EmptyPalletStationRequired", "请先完成当前托盘清线，再更新空盘在位状态。");
        }
        IsPalletPresent = isPresent;
        if (palletId.HasValue && palletId.Value != Guid.Empty)
        {
            Configuration = Configuration with { PalletId = palletId.Value };
        }
        Touch(now);
    }

    private void EnsureVersion(long expectedStateVersion)
    {
        if (StateVersion != expectedStateVersion)
        {
            throw new DomainRuleException(
                "PalletStationVersionConflict",
                $"工位「{Id}」已更新，请刷新工位后重试。");
        }
    }

    private void Touch(DateTimeOffset now)
    {
        StateVersion++;
        UpdatedAt = now;
    }

    public static string NormalizeStationId(string value)
    {
        var normalized = Required(value, "PalletStationId", 32).ToUpperInvariant();
        if (normalized.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_'))
        {
            throw new DomainRuleException(
                "InvalidPalletStationId",
                "工位号只能使用英文字母、数字、短横线和下划线，请修改后重试。");
        }
        return normalized;
    }

    private static string Required(string value, string field, int maximumLength)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (normalized.Length is 0 || normalized.Length > maximumLength)
        {
            throw new DomainRuleException($"Invalid{field}", $"工位资料缺失或超过 {maximumLength} 个字符，请核对输入。 ");
        }
        return normalized;
    }
}
