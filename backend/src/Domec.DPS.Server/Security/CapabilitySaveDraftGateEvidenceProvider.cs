using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Capabilities;
using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Server.Security;

internal sealed class CapabilitySaveDraftGateEvidenceProvider(ICapabilityRepository repository)
    : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    public string CommandType => CommandTypes.CapabilitySaveDraft;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        CapabilitySaveDraftIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<CapabilitySaveDraftIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidCapabilityPayload", exception.Message);
        }
        if (payload is null) return Deny("InvalidCapabilityPayload", "Capability payload is required.");

        try
        {
            PackagingCapabilityProfile candidate;
            if (payload.ProfileId is null)
            {
                if (request.ExpectedVersion is not null)
                    return Deny("CapabilityCreateVersionNotAllowed", "expectedVersion must be omitted for create.");
                candidate = PackagingCapabilityProfile.CreateDraft(
                    Guid.NewGuid(), payload.Scope, 1, payload.DimensionPolicy,
                    payload.MinLengthMm, payload.MaxLengthMm, payload.MinWidthMm, payload.MaxWidthMm,
                    payload.MinHeightMm, payload.MaxHeightMm, null, null, "preflight", request.ActorUserId,
                    DateTimeOffset.UnixEpoch);
            }
            else
            {
                if (request.ExpectedVersion is null)
                    return Deny("ExpectedVersionRequired", "expectedVersion is required for Draft update.");
                candidate = await repository.FindAsync(payload.ProfileId.Value, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("CapabilityProfileNotFound",
                        $"Capability profile '{payload.ProfileId}' was not found.");
                if (candidate.Version != request.ExpectedVersion.Value)
                    throw new DomainRuleException("CapabilityVersionConflict",
                        $"Expected version {request.ExpectedVersion.Value}, but current version is {candidate.Version}.");
                if (candidate.Scope != payload.Scope)
                    throw new DomainRuleException("CapabilityScopeImmutable", "Capability Scope cannot be changed.");
                candidate.UpdateDraft(payload.DimensionPolicy, payload.MinLengthMm, payload.MaxLengthMm,
                    payload.MinWidthMm, payload.MaxWidthMm, payload.MinHeightMm, payload.MaxHeightMm,
                    "preflight", DateTimeOffset.UnixEpoch);
            }
            await ValidateCrossScopeAsync(candidate, cancellationToken).ConfigureAwait(false);
            return CommandTargetGateEvidence.NotRequired;
        }
        catch (DomainRuleException exception)
        {
            return Deny(exception.Code, exception.Message);
        }
    }

    private async ValueTask ValidateCrossScopeAsync(
        PackagingCapabilityProfile candidate,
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
        }
        else
        {
            var operational = await repository.FindActiveAsync(CapabilityScope.Operational, cancellationToken)
                .ConfigureAwait(false);
            if (operational is not null && !candidate.Contains(operational))
                throw new DomainRuleException("MechanicalCapabilityExcludesActiveOperational",
                    "Mechanical capability cannot exclude the current Active Operational profile.");
        }
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) =>
        new(true, false, code, reason, "Reload Capability profiles, correct the ranges, and submit a new CommandId.");

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
