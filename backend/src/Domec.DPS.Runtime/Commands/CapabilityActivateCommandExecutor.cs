using System.Text.Json;
using Domec.DPS.Application.Capabilities;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Runtime.Projection;
using Domec.DPS.Runtime.Recipes;

namespace Domec.DPS.Runtime.Commands;

internal sealed class CapabilityActivateCommandExecutor(
    ICapabilityRepository repository,
    ICommandStore commandStore,
    IRuntimeProjectionSnapshot projectionSnapshot,
    RecipeDependencyInvalidationPlanner recipeInvalidationPlanner,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public string CommandType => CommandTypes.CapabilityActivate;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<CapabilityActivateIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidCapabilityPayload", "Capability activation payload is required.");
            if (command.ExpectedVersion is null)
                throw new DomainRuleException("ExpectedVersionRequired", "expectedVersion is required for activation.");
            var draft = await repository.FindAsync(payload.ProfileId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("CapabilityProfileNotFound",
                    $"Capability profile '{payload.ProfileId}' was not found.");
            if (draft.Version != command.ExpectedVersion.Value)
                throw new DomainRuleException("CapabilityVersionConflict",
                    $"Expected version {command.ExpectedVersion.Value}, but current version is {draft.Version}.");
            await ValidateExecutionWindowAsync(command.Id, cancellationToken).ConfigureAwait(false);
            await CapabilitySaveDraftCommandExecutor.ValidateCrossScopeAsync(draft, repository, cancellationToken)
                .ConfigureAwait(false);
            var previous = await repository.FindActiveAsync(draft.Scope, cancellationToken).ConfigureAwait(false);
            var now = timeProvider.GetUtcNow();
            previous?.Supersede(now);
            draft.Activate(command.ActorUserId, now);
            IReadOnlyList<Domec.DPS.Application.Recipes.RecipeRevalidationWrite> recipeInvalidations =
                draft.Scope == CapabilityScope.Operational
                    ? await recipeInvalidationPlanner.PrepareAsync(null, now, cancellationToken).ConfigureAwait(false)
                    : [];
            await repository.ActivateAndInvalidateRecipesAsync(
                draft,
                previous,
                command.ExpectedVersion.Value,
                recipeInvalidations,
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidCapabilityPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }

    private async ValueTask ValidateExecutionWindowAsync(
        Guid commandId,
        CancellationToken cancellationToken)
    {
        var projection = await projectionSnapshot.GetSnapshotUnsynchronizedAsync(cancellationToken).ConfigureAwait(false);
        if (!string.Equals(projection.OperatingMode, "Manual", StringComparison.Ordinal))
            throw new DomainRuleException("OperatingModeNotAllowed",
                $"Capability activation requires Manual mode, but current mode is '{projection.OperatingMode}'.");
        if (projection.RuntimeState is not ("Ready" or "Paused" or "Maintenance"))
            throw new DomainRuleException("RuntimeStateNotAllowed",
                $"Capability activation is not allowed while RuntimeState is '{projection.RuntimeState}'.");
        var active = await commandStore.GetActiveAsync(2, cancellationToken).ConfigureAwait(false);
        if (active.TotalCount != 1 || active.Commands.Count != 1 || active.Commands[0].Id != commandId)
            throw new DomainRuleException("ActiveCommandInProgress",
                "Capability activation requires no other active Commands at execution time.");
    }
}
