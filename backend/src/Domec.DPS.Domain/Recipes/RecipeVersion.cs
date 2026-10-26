using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Recipes;

public sealed class RecipeVersion
{
    private RecipeVersion() { }

    public Guid Id { get; private set; }
    public Guid RecipeId { get; private set; }
    public long Revision { get; private set; }
    public RecipeDefinition Definition { get; private set; } = null!;
    public RecipeLifecycle Lifecycle { get; private set; }
    public bool IsDefault { get; private set; }
    public RecipeCompilationResult? Publication { get; private set; }
    public ProductionEligibility? ProductionEligibility => Publication?.Eligibility;
    public string? ContentHash => Publication?.ContentHash;
    public string CreatedBy { get; private set; } = string.Empty;
    public string? PublishedBy { get; private set; }
    public string? PublishReason { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    public void SetDefault(bool isDefault, DateTimeOffset now)
    {
        IsDefault = isDefault;
        UpdatedAt = now;
        Version++;
    }

    public static RecipeVersion CreateDraft(
        Guid id,
        Guid recipeId,
        long revision,
        RecipeDefinition definition,
        string createdBy,
        DateTimeOffset now)
    {
        if (id == Guid.Empty || recipeId == Guid.Empty)
        {
            throw new DomainRuleException("RecipeIdentityRequired", "RecipeVersion and Recipe identities are required.");
        }
        if (revision < 1)
        {
            throw new DomainRuleException("InvalidRecipeRevision", "Recipe revision must be positive.");
        }
        ArgumentNullException.ThrowIfNull(definition);
        return new RecipeVersion
        {
            Id = id,
            RecipeId = recipeId,
            Revision = revision,
            Definition = definition,
            Lifecycle = RecipeLifecycle.Draft,
            CreatedBy = Required(createdBy, "CreatedBy", 128),
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public void SaveDraft(RecipeDefinition definition, RecipeLifecycle desiredLifecycle, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (Lifecycle is RecipeLifecycle.Published or RecipeLifecycle.NeedsRevalidation or RecipeLifecycle.Disabled)
        {
            throw new DomainRuleException("PublishedRecipeImmutable", "Published Recipe versions cannot be edited in place.");
        }
        if (!IsAllowedDraftTransition(Lifecycle, desiredLifecycle))
        {
            throw new DomainRuleException("InvalidRecipeLifecycleTransition",
                $"Recipe lifecycle cannot transition from {Lifecycle} to {desiredLifecycle} through Recipe.SaveDraft.");
        }

        Definition = definition;
        Lifecycle = desiredLifecycle;
        Publication = null;
        UpdatedAt = now;
        Version++;
    }

    public void Publish(
        RecipeCompilationResult compilation,
        string actorUserId,
        string reason,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        if (Lifecycle != RecipeLifecycle.Approved)
        {
            throw new DomainRuleException("ApprovedRecipeRequired", "Only an Approved Recipe version can be published.");
        }
        if (compilation.HasBlockingIssues)
        {
            throw new DomainRuleException("RecipePublicationBlocked", "Recipe publication has blocking validation issues.");
        }
        if (compilation.Dependencies.FinishedMaterial.MaterialId != Definition.FinishedMaterialId ||
            compilation.Dependencies.PackagingMaterial.MaterialId != Definition.PackagingMaterialId)
        {
            throw new DomainRuleException("RecipeDependencyMismatch", "Publication dependencies do not match the Recipe definition.");
        }

        Publication = compilation;
        Lifecycle = RecipeLifecycle.Published;
        PublishedBy = Required(actorUserId, "PublishedBy", 128);
        PublishReason = Required(reason, "PublishReason", 512);
        PublishedAt = now;
        UpdatedAt = now;
        Version++;
    }

    public RecipeVersion CreateRevision(Guid newVersionId, string actorUserId, DateTimeOffset now)
    {
        if (Lifecycle is not (RecipeLifecycle.Published or RecipeLifecycle.NeedsRevalidation or RecipeLifecycle.Disabled))
        {
            throw new DomainRuleException("PublishedRecipeRequiredForRevision",
                "A new Recipe revision must be based on a published historical version.");
        }
        return CreateDraft(newVersionId, RecipeId, Revision + 1, Definition, actorUserId, now);
    }

    public void MarkNeedsRevalidation(DateTimeOffset now)
    {
        if (Lifecycle == RecipeLifecycle.NeedsRevalidation)
        {
            return;
        }
        if (Lifecycle != RecipeLifecycle.Published)
        {
            throw new DomainRuleException("PublishedRecipeRequiredForRevalidation",
                "Only a Published Recipe version can be marked NeedsRevalidation.");
        }

        Lifecycle = RecipeLifecycle.NeedsRevalidation;
        UpdatedAt = now;
        Version++;
    }

    public static RecipeVersion Rehydrate(
        Guid id,
        Guid recipeId,
        long revision,
        RecipeDefinition definition,
        RecipeLifecycle lifecycle,
        RecipeCompilationResult? publication,
        string createdBy,
        string? publishedBy,
        string? publishReason,
        long version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? publishedAt,
        bool isDefault = false) => new()
        {
            Id = id,
            RecipeId = recipeId,
            Revision = revision,
            Definition = definition,
            Lifecycle = lifecycle,
            IsDefault = isDefault,
            Publication = publication,
            CreatedBy = createdBy,
            PublishedBy = publishedBy,
            PublishReason = publishReason,
            Version = version,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
            PublishedAt = publishedAt,
        };

    private static bool IsAllowedDraftTransition(RecipeLifecycle current, RecipeLifecycle desired) =>
        (current, desired) switch
        {
            (RecipeLifecycle.Draft, RecipeLifecycle.Draft or RecipeLifecycle.ReviewReady) => true,
            (RecipeLifecycle.ReviewReady, RecipeLifecycle.Draft or RecipeLifecycle.ReviewReady or RecipeLifecycle.Approved) => true,
            (RecipeLifecycle.Approved, RecipeLifecycle.Draft or RecipeLifecycle.Approved) => true,
            _ => false,
        };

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
