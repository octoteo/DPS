using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Production;

public sealed class PalletStation
{
    private PalletStation() { }

    public string Id { get; private set; } = string.Empty;
    public PalletStationState State { get; private set; }
    public long StateVersion { get; private set; }
    public PalletCycle? CurrentCycle { get; private set; }
    public string? BlockedReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static PalletStation Create(string palletStationId, DateTimeOffset now) => new()
    {
        Id = NormalizeStationId(palletStationId),
        State = PalletStationState.Empty,
        StateVersion = 1,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public void StartCycle(
        Guid palletCycleId,
        RecipeVersion recipe,
        Batch? activeBatch,
        string actorUserId,
        DateTimeOffset now,
        long expectedStateVersion)
    {
        EnsureVersion(expectedStateVersion);
        if (State != PalletStationState.Empty)
        {
            throw new DomainRuleException("EmptyPalletStationRequired", "A new PalletCycle requires an Empty PalletStation.");
        }
        var snapshot = RecipeProductionSnapshot.Capture(recipe);
        if (activeBatch is not null)
        {
            if (activeBatch.Status != BatchStatus.Active)
            {
                throw new DomainRuleException("ActiveBatchRequired", "A bound Batch must be Active.");
            }
            if (activeBatch.Recipe.RecipeVersionId != snapshot.RecipeVersionId ||
                activeBatch.Recipe.FinishedMaterialId != snapshot.FinishedMaterialId)
            {
                throw new DomainRuleException(
                    "BatchRecipeMismatch",
                    "PalletCycle RecipeVersion and FinishedMaterial must match the Active Batch.");
            }
        }

        CurrentCycle = PalletCycle.Create(
            palletCycleId,
            Id,
            snapshot,
            activeBatch?.Id,
            actorUserId,
            now);
        State = PalletStationState.Active;
        BlockedReason = null;
        Touch(now);
    }

    public void RecordPlacement(int globalSequence, DateTimeOffset now, long expectedStateVersion)
    {
        EnsureVersion(expectedStateVersion);
        if (State != PalletStationState.Active || CurrentCycle is null)
        {
            throw new DomainRuleException("ActivePalletStationRequired", "Only an Active PalletStation accepts placements.");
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
            throw new DomainRuleException("PalletStationCannotClear", $"PalletStation in {State} cannot request clear.");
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
            throw new DomainRuleException("PalletStationNotClearing", "PalletStation is not waiting for clear confirmation.");
        }
        if (!physicalPalletAbsentConfirmed)
        {
            throw new DomainRuleException(
                "PhysicalPalletConfirmationRequired",
                "A Good/Fresh physical pallet absence confirmation is required.");
        }
        CurrentCycle.ConfirmCleared(plcResult, actorUserId, now);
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
        DateTimeOffset updatedAt) => new()
        {
            Id = id,
            State = state,
            StateVersion = stateVersion,
            CurrentCycle = currentCycle,
            BlockedReason = blockedReason,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
        };

    private void EnsureVersion(long expectedStateVersion)
    {
        if (StateVersion != expectedStateVersion)
        {
            throw new DomainRuleException(
                "PalletStationVersionConflict",
                $"PalletStation '{Id}' expected StateVersion {expectedStateVersion}, current is {StateVersion}.");
        }
    }

    private void Touch(DateTimeOffset now)
    {
        StateVersion++;
        UpdatedAt = now;
    }

    private static string NormalizeStationId(string value)
    {
        var normalized = Required(value, "PalletStationId", 32).ToUpperInvariant();
        if (normalized.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_'))
        {
            throw new DomainRuleException(
                "InvalidPalletStationId",
                "PalletStationId may contain only ASCII letters, digits, '-' and '_'.");
        }
        return normalized;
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
