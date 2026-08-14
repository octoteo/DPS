using System.Text.Json;
using Domec.DPS.Application.Capabilities;
using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Capabilities;

namespace Domec.DPS.Server.Security;

internal sealed class CapabilityActivateGateEvidenceProvider(
    ICapabilityRepository repository,
    ICommandStore commandStore) : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public string CommandType => CommandTypes.CapabilityActivate;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        CapabilityActivateIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<CapabilityActivateIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidCapabilityPayload", exception.Message);
        }
        if (payload is null) return Deny("InvalidCapabilityPayload", "Capability activation payload is required.");
        if (request.ExpectedVersion is null)
            return Deny("ExpectedVersionRequired", "expectedVersion is required for activation.");
        var draft = await repository.FindAsync(payload.ProfileId, cancellationToken).ConfigureAwait(false);
        if (draft is null) return Deny("CapabilityProfileNotFound", $"Capability profile '{payload.ProfileId}' was not found.");
        if (draft.Lifecycle != CapabilityLifecycle.Draft)
            return Deny("CapabilityDraftRequired", "Only a Draft capability profile can be activated.");
        if (draft.Version != request.ExpectedVersion.Value)
            return Deny("CapabilityVersionConflict",
                $"Expected version {request.ExpectedVersion.Value}, but current version is {draft.Version}.");
        if (!await CrossScopeSatisfiedAsync(draft, cancellationToken).ConfigureAwait(false))
            return Deny("CapabilityCrossScopeValidationFailed",
                "Operational must remain inside Active Mechanical, and Mechanical cannot exclude Active Operational.");
        var activeCommands = await commandStore.GetActiveAsync(1, cancellationToken).ConfigureAwait(false);
        if (activeCommands.TotalCount > 0)
            return Deny("ActiveCommandInProgress",
                "Capability activation requires a controlled window with no active Commands.");
        return CommandTargetGateEvidence.NotRequired;
    }

    private async ValueTask<bool> CrossScopeSatisfiedAsync(
        PackagingCapabilityProfile draft,
        CancellationToken cancellationToken)
    {
        if (draft.Scope == CapabilityScope.Operational)
        {
            var mechanical = await repository.FindActiveAsync(CapabilityScope.Mechanical, cancellationToken)
                .ConfigureAwait(false);
            return mechanical is not null && mechanical.Contains(draft);
        }
        var operational = await repository.FindActiveAsync(CapabilityScope.Operational, cancellationToken)
            .ConfigureAwait(false);
        return operational is null || draft.Contains(operational);
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) =>
        new(true, false, code, reason,
            "Enter Manual mode, wait for active Commands to finish, reload Capability profiles, then submit a new CommandId.");
}
