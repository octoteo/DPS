using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Runtime.Commands;

internal abstract class RecipeCommandExecutorBase(
    IRecipeRepository repository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
{
    protected static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    protected IRecipeRepository Repository { get; } = repository;
    protected TimeProvider TimeProvider { get; } = timeProvider;

    protected RuntimeEventCursor NextCursor()
    {
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        return new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
    }

    protected static CommandExecutionResult Failed(Exception exception) => exception switch
    {
        JsonException json => CommandExecutionResult.Failed("InvalidRecipePayload", json.Message),
        DomainRuleException domain => CommandExecutionResult.Failed(domain.Code, domain.Message),
        _ => throw exception,
    };

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

internal sealed class RecipeSaveDraftCommandExecutor(
    IRecipeRepository repository,
    IRecipeCompilationService compilationService,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : RecipeCommandExecutorBase(repository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.RecipeSaveDraft;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<RecipeSaveDraftIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidRecipePayload", "Recipe payload is required.");
            if (payload.Lifecycle is not (RecipeLifecycle.Draft or RecipeLifecycle.ReviewReady or RecipeLifecycle.Approved))
            {
                throw new DomainRuleException("InvalidRecipeDraftLifecycle",
                    "Recipe.SaveDraft only accepts Draft, ReviewReady or Approved lifecycle.");
            }
            var definition = payload.ToDefinition();
            var compilation = await compilationService.CompileAsync(definition, cancellationToken).ConfigureAwait(false);
            if (payload.Lifecycle != RecipeLifecycle.Draft && compilation.HasBlockingIssues)
            {
                throw new DomainRuleException("RecipeValidationBlocked",
                    string.Join("; ", compilation.Issues
                        .Where(issue => issue.Severity == RecipeValidationSeverity.Blocking)
                        .Select(issue => $"{issue.Code}:{issue.Path}")));
            }

            RecipeVersion recipe;
            if (payload.RecipeVersionId is null)
            {
                if (command.ExpectedVersion is not null)
                {
                    throw new DomainRuleException("RecipeCreateVersionNotAllowed",
                        "expectedVersion must be omitted when creating a Recipe.");
                }
                if (payload.RecipeId is not null)
                {
                    throw new DomainRuleException("RecipeIdentityServerOwned",
                        "RecipeId is assigned by the Server when creating a Recipe.");
                }
                recipe = RecipeVersion.CreateDraft(
                    Guid.NewGuid(), Guid.NewGuid(), 1, definition, command.ActorUserId, TimeProvider.GetUtcNow());
                if (payload.Lifecycle != RecipeLifecycle.Draft)
                {
                    recipe.SaveDraft(definition, payload.Lifecycle, TimeProvider.GetUtcNow());
                }
            }
            else
            {
                if (command.ExpectedVersion is null)
                {
                    throw new DomainRuleException("ExpectedVersionRequired",
                        "expectedVersion is required when updating a Recipe.");
                }
                recipe = await Repository.FindAsync(payload.RecipeVersionId.Value, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("RecipeVersionNotFound",
                        $"RecipeVersion '{payload.RecipeVersionId}' was not found.");
                if (payload.RecipeId is not null && payload.RecipeId != recipe.RecipeId)
                {
                    throw new DomainRuleException("RecipeIdentityMismatch", "RecipeId does not match the Server aggregate.");
                }
                recipe.SaveDraft(definition, payload.Lifecycle, TimeProvider.GetUtcNow());
            }

            await Repository.SaveDraftAsync(recipe, command.ExpectedVersion, NextCursor(), cancellationToken)
                .ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }
}

internal sealed class RecipeCreateRevisionCommandExecutor(
    IRecipeRepository repository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : RecipeCommandExecutorBase(repository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.RecipeCreateRevision;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<RecipeCreateRevisionIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidRecipePayload", "Recipe revision payload is required.");
            var expectedVersion = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired",
                    "expectedVersion is required when creating a Recipe revision.");
            var source = await Repository.FindAsync(payload.SourceRecipeVersionId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("RecipeVersionNotFound",
                    $"RecipeVersion '{payload.SourceRecipeVersionId}' was not found.");
            if (source.Version != expectedVersion)
            {
                throw new DomainRuleException("RecipeVersionConflict",
                    $"RecipeVersion '{source.Id}' no longer has expected version {expectedVersion}.");
            }
            var revision = source.CreateRevision(Guid.NewGuid(), command.ActorUserId, TimeProvider.GetUtcNow());
            await Repository.CreateRevisionAsync(
                source.Id, expectedVersion, revision, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }
}

internal sealed class RecipePublishCommandExecutor(
    IRecipeRepository repository,
    IRecipeCompilationService compilationService,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : RecipeCommandExecutorBase(repository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.RecipePublish;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<RecipePublishIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidRecipePayload", "Recipe publication payload is required.");
            var expectedVersion = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired",
                    "expectedVersion is required when publishing a Recipe.");
            var recipe = await Repository.FindAsync(payload.RecipeVersionId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("RecipeVersionNotFound",
                    $"RecipeVersion '{payload.RecipeVersionId}' was not found.");
            if (recipe.Version != expectedVersion)
            {
                throw new DomainRuleException("RecipeVersionConflict",
                    $"RecipeVersion '{recipe.Id}' no longer has expected version {expectedVersion}.");
            }
            var compilation = await compilationService.CompileAsync(recipe.Definition, cancellationToken)
                .ConfigureAwait(false);
            recipe.Publish(
                compilation,
                command.ActorUserId,
                command.Reason ?? throw new DomainRuleException("CommandReasonRequired", "Publish reason is required."),
                TimeProvider.GetUtcNow());
            await Repository.PublishAsync(recipe, expectedVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }
}
