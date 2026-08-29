using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Production;

public sealed class Batch
{
    private Batch() { }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public RecipeProductionSnapshot Recipe { get; private set; } = null!;
    public int PlannedQuantity { get; private set; }
    public int ActualQuantity { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public BatchStatus Status { get; private set; }
    public string CreatedBy { get; private set; } = string.Empty;
    public string? StartedBy { get; private set; }
    public string? CompletedBy { get; private set; }
    public string? CompletionReason { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    public static Batch Create(
        Guid id,
        string code,
        RecipeVersion recipe,
        int plannedQuantity,
        string source,
        string actorUserId,
        DateTimeOffset now)
    {
        if (id == Guid.Empty)
        {
            throw new DomainRuleException("BatchIdentityRequired", "BatchId is required.");
        }
        if (plannedQuantity < 1)
        {
            throw new DomainRuleException("InvalidBatchPlannedQuantity", "Batch planned quantity must be positive.");
        }

        return new Batch
        {
            Id = id,
            Code = Required(code, "BatchCode", 64),
            Recipe = RecipeProductionSnapshot.Capture(recipe),
            PlannedQuantity = plannedQuantity,
            ActualQuantity = 0,
            Source = Required(source, "BatchSource", 128),
            Status = BatchStatus.Planned,
            CreatedBy = Required(actorUserId, "CreatedBy", 128),
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public void Start(string actorUserId, DateTimeOffset now, long expectedVersion)
    {
        EnsureVersion(expectedVersion);
        if (Status != BatchStatus.Planned)
        {
            throw new DomainRuleException("PlannedBatchRequired", "Only a Planned Batch can become Active.");
        }
        Status = BatchStatus.Active;
        StartedBy = Required(actorUserId, "StartedBy", 128);
        StartedAt = now;
        Touch(now);
    }

    public void RecordCompletedUnit(DateTimeOffset now, long expectedVersion)
    {
        EnsureVersion(expectedVersion);
        if (Status != BatchStatus.Active)
        {
            throw new DomainRuleException("ActiveBatchRequired", "Only an Active Batch can record completed units.");
        }
        if (ActualQuantity >= PlannedQuantity)
        {
            throw new DomainRuleException("BatchPlanReached", "The Batch has reached its planned quantity.");
        }
        ActualQuantity++;
        Touch(now);
    }

    public void Complete(string reason, string actorUserId, DateTimeOffset now, long expectedVersion)
    {
        EnsureVersion(expectedVersion);
        if (Status != BatchStatus.Active)
        {
            throw new DomainRuleException("ActiveBatchRequired", "Only an Active Batch can be completed.");
        }
        Status = BatchStatus.Completed;
        CompletionReason = Required(reason, "BatchCompletionReason", 512);
        CompletedBy = Required(actorUserId, "CompletedBy", 128);
        CompletedAt = now;
        Touch(now);
    }

    public static Batch Rehydrate(
        Guid id,
        string code,
        RecipeProductionSnapshot recipe,
        int plannedQuantity,
        int actualQuantity,
        string source,
        BatchStatus status,
        string createdBy,
        string? startedBy,
        string? completedBy,
        string? completionReason,
        long version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? startedAt,
        DateTimeOffset? completedAt) => new()
        {
            Id = id,
            Code = code,
            Recipe = recipe,
            PlannedQuantity = plannedQuantity,
            ActualQuantity = actualQuantity,
            Source = source,
            Status = status,
            CreatedBy = createdBy,
            StartedBy = startedBy,
            CompletedBy = completedBy,
            CompletionReason = completionReason,
            Version = version,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
            StartedAt = startedAt,
            CompletedAt = completedAt,
        };

    private void EnsureVersion(long expectedVersion)
    {
        if (Version != expectedVersion)
        {
            throw new DomainRuleException(
                "BatchVersionConflict",
                $"Batch '{Id}' expected version {expectedVersion}, current is {Version}.");
        }
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAt = now;
        Version++;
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

