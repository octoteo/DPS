using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Capabilities;
using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Runtime.Commands;

internal sealed class CapabilitySaveDraftCommandExecutor(
    ICapabilityRepository repository,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    public string CommandType => CommandTypes.CapabilitySaveDraft;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<CapabilitySaveDraftIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidCapabilityPayload", "Capability payload is required.");
            var reason = command.Reason
                ?? throw new DomainRuleException("CommandReasonRequired", "A reason is required for Capability Draft changes.");
            var now = timeProvider.GetUtcNow();
            PackagingCapabilityProfile profile;
            if (payload.ProfileId is null)
            {
                if (command.ExpectedVersion is not null)
                    throw new DomainRuleException("CapabilityCreateVersionNotAllowed",
                        "expectedVersion must be omitted when creating a Capability Draft.");
                var previous = await repository.FindActiveAsync(payload.Scope, cancellationToken).ConfigureAwait(false);
                profile = PackagingCapabilityProfile.CreateDraft(
                    Guid.NewGuid(), payload.Scope,
                    await repository.NextRevisionAsync(payload.Scope, cancellationToken).ConfigureAwait(false),
                    payload.DimensionPolicy, payload.MinLengthMm, payload.MaxLengthMm,
                    payload.MinWidthMm, payload.MaxWidthMm, payload.MinHeightMm, payload.MaxHeightMm,
                    previous?.Id, previous?.Version, reason, command.ActorUserId, now);
            }
            else
            {
                if (command.ExpectedVersion is null)
                    throw new DomainRuleException("ExpectedVersionRequired",
                        "expectedVersion is required when updating a Capability Draft.");
                profile = await repository.FindAsync(payload.ProfileId.Value, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("CapabilityProfileNotFound",
                        $"Capability profile '{payload.ProfileId}' was not found.");
                if (profile.Scope != payload.Scope)
                    throw new DomainRuleException("CapabilityScopeImmutable", "Capability Scope cannot be changed.");
                profile.UpdateDraft(payload.DimensionPolicy, payload.MinLengthMm, payload.MaxLengthMm,
                    payload.MinWidthMm, payload.MaxWidthMm, payload.MinHeightMm, payload.MaxHeightMm,
                    reason, now);
            }

            await ValidateCrossScopeAsync(profile, repository, cancellationToken).ConfigureAwait(false);
            await repository.SaveDraftAsync(profile, command.ExpectedVersion, cancellationToken).ConfigureAwait(false);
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

    internal static async ValueTask ValidateCrossScopeAsync(
        PackagingCapabilityProfile candidate,
        ICapabilityRepository repository,
        CancellationToken cancellationToken)
    {
        if (candidate.Scope == CapabilityScope.Operational)
        {
            var mechanical = await repository.FindActiveAsync(CapabilityScope.Mechanical, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new DomainRuleException("ActiveMechanicalCapabilityRequired",
                    "An Active Mechanical capability is required before saving an Operational profile.");
            if (!mechanical.Contains(candidate))
                throw new DomainRuleException("OperationalCapabilityOutsideMechanicalEnvelope",
                    "Operational capability must use the same DimensionPolicy and remain inside the Active Mechanical envelope.");
            return;
        }

        var operational = await repository.FindActiveAsync(CapabilityScope.Operational, cancellationToken)
            .ConfigureAwait(false);
        if (operational is not null && !candidate.Contains(operational))
            throw new DomainRuleException("MechanicalCapabilityExcludesActiveOperational",
                "Mechanical capability cannot exclude the current Active Operational profile.");
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
