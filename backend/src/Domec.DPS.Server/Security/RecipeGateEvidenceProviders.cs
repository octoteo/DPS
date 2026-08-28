using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Server.Security;

internal abstract class RecipeGateEvidenceProviderBase : ICommandTargetGateEvidenceProvider
{
    protected static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    public abstract string CommandType { get; }

    public abstract ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken);

    protected static CommandTargetGateEvidence Deny(string code, string reason) => new(
        true,
        false,
        code,
        reason,
        "Reload the authoritative Recipe projection, correct validation issues and submit a new CommandId.");

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

internal sealed class RecipeSaveDraftGateEvidenceProvider(
    IRecipeRepository repository,
    IRecipeCompilationService compilationService) : RecipeGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.RecipeSaveDraft;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        RecipeSaveDraftIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<RecipeSaveDraftIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidRecipePayload", exception.Message);
        }
        if (payload is null) return Deny("InvalidRecipePayload", "Recipe payload is required.");
        if (payload.Lifecycle is not (RecipeLifecycle.Draft or RecipeLifecycle.ReviewReady or RecipeLifecycle.Approved))
            return Deny("InvalidRecipeDraftLifecycle", "Recipe.SaveDraft only accepts Draft, ReviewReady or Approved.");
        if (payload.RecipeVersionId is null && request.ExpectedVersion is not null)
            return Deny("RecipeCreateVersionNotAllowed", "expectedVersion must be omitted when creating a Recipe.");
        if (payload.RecipeVersionId is null && payload.RecipeId is not null)
            return Deny("RecipeIdentityServerOwned", "RecipeId is assigned by the Server.");
        if (payload.RecipeVersionId is not null && request.ExpectedVersion is null)
            return Deny("ExpectedVersionRequired", "expectedVersion is required when updating a Recipe.");
        if (payload.RecipeVersionId is not null)
        {
            var current = await repository.FindAsync(payload.RecipeVersionId.Value, cancellationToken).ConfigureAwait(false);
            if (current is null) return Deny("RecipeVersionNotFound", $"RecipeVersion '{payload.RecipeVersionId}' was not found.");
            if (current.Version != request.ExpectedVersion)
                return Deny("RecipeVersionConflict", $"Expected version {request.ExpectedVersion}, current is {current.Version}.");
            if (current.Lifecycle is RecipeLifecycle.Published or RecipeLifecycle.NeedsRevalidation or RecipeLifecycle.Disabled)
                return Deny("PublishedRecipeImmutable", "Published Recipe versions cannot be edited in place.");
        }
        try
        {
            var compilation = await compilationService.CompileAsync(payload.ToDefinition(), cancellationToken)
                .ConfigureAwait(false);
            if (payload.Lifecycle != RecipeLifecycle.Draft && compilation.HasBlockingIssues)
                return Deny("RecipeValidationBlocked", "ReviewReady or Approved requires zero blocking validation issues.");
        }
        catch (DomainRuleException exception)
        {
            return Deny(exception.Code, exception.Message);
        }
        return CommandTargetGateEvidence.NotRequired;
    }
}

internal sealed class RecipeCreateRevisionGateEvidenceProvider(
    IRecipeRepository repository) : RecipeGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.RecipeCreateRevision;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        RecipeCreateRevisionIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<RecipeCreateRevisionIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidRecipePayload", exception.Message);
        }
        if (payload is null) return Deny("InvalidRecipePayload", "Recipe revision payload is required.");
        if (request.ExpectedVersion is null) return Deny("ExpectedVersionRequired", "expectedVersion is required.");
        var source = await repository.FindAsync(payload.SourceRecipeVersionId, cancellationToken).ConfigureAwait(false);
        if (source is null) return Deny("RecipeVersionNotFound", $"RecipeVersion '{payload.SourceRecipeVersionId}' was not found.");
        if (source.Version != request.ExpectedVersion)
            return Deny("RecipeVersionConflict", $"Expected version {request.ExpectedVersion}, current is {source.Version}.");
        if (source.Lifecycle is not (RecipeLifecycle.Published or RecipeLifecycle.NeedsRevalidation or RecipeLifecycle.Disabled))
            return Deny("PublishedRecipeRequiredForRevision", "A new revision requires a published historical version.");
        return CommandTargetGateEvidence.NotRequired;
    }
}

internal sealed class RecipePublishGateEvidenceProvider(
    IRecipeRepository repository,
    IRecipeCompilationService compilationService) : RecipeGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.RecipePublish;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        RecipePublishIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<RecipePublishIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidRecipePayload", exception.Message);
        }
        if (payload is null) return Deny("InvalidRecipePayload", "Recipe publication payload is required.");
        if (request.ExpectedVersion is null) return Deny("ExpectedVersionRequired", "expectedVersion is required.");
        var recipe = await repository.FindAsync(payload.RecipeVersionId, cancellationToken).ConfigureAwait(false);
        if (recipe is null) return Deny("RecipeVersionNotFound", $"RecipeVersion '{payload.RecipeVersionId}' was not found.");
        if (recipe.Version != request.ExpectedVersion)
            return Deny("RecipeVersionConflict", $"Expected version {request.ExpectedVersion}, current is {recipe.Version}.");
        if (recipe.Lifecycle != RecipeLifecycle.Approved)
            return Deny("ApprovedRecipeRequired", "Only an Approved Recipe version can be published.");
        try
        {
            var compilation = await compilationService.CompileAsync(recipe.Definition, cancellationToken).ConfigureAwait(false);
            if (compilation.HasBlockingIssues)
                return Deny("RecipePublicationBlocked", "Recipe publication has blocking validation issues.");
        }
        catch (DomainRuleException exception)
        {
            return Deny(exception.Code, exception.Message);
        }
        return CommandTargetGateEvidence.NotRequired;
    }
}
