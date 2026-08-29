using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Server.Security;

internal abstract class ProductionGateEvidenceProviderBase : ICommandTargetGateEvidenceProvider
{
    protected static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public abstract string CommandType { get; }

    public abstract ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken);

    protected static CommandTargetGateEvidence Deny(string code, string reason) => new(
        true,
        false,
        code,
        reason,
        "Reload the authoritative Batch/Pallet projection and retry with a new CommandId.");

    protected static T? Parse<T>(string payloadJson, out CommandTargetGateEvidence? failure)
    {
        try
        {
            failure = null;
            return JsonSerializer.Deserialize<T>(payloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            failure = Deny("InvalidProductionPayload", exception.Message);
            return default;
        }
    }
}

internal sealed class BatchCreateGateEvidenceProvider(IRecipeRepository recipes)
    : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.BatchCreate;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<BatchCreateIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null) return Deny("InvalidProductionPayload", "Batch payload is required.");
        if (request.ExpectedVersion is not null)
            return Deny("BatchCreateVersionNotAllowed", "expectedVersion must be omitted for Batch.Create.");
        var recipe = await recipes.FindAsync(payload.RecipeVersionId, cancellationToken).ConfigureAwait(false);
        if (recipe is null) return Deny("RecipeVersionNotFound", $"RecipeVersion '{payload.RecipeVersionId}' was not found.");
        try
        {
            _ = RecipeProductionSnapshot.Capture(recipe);
            if (payload.PlannedQuantity < 1) return Deny("InvalidBatchPlannedQuantity", "Planned quantity must be positive.");
            if (string.IsNullOrWhiteSpace(payload.Code) || string.IsNullOrWhiteSpace(payload.Source))
                return Deny("InvalidBatchPayload", "Batch code and source are required.");
        }
        catch (DomainRuleException exception)
        {
            return Deny(exception.Code, exception.Message);
        }
        return CommandTargetGateEvidence.NotRequired;
    }
}

internal sealed class BatchStartGateEvidenceProvider(IProductionRepository production)
    : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.BatchStart;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<BatchStartIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null) return Deny("InvalidProductionPayload", "Batch start payload is required.");
        if (request.ExpectedVersion is null) return Deny("ExpectedVersionRequired", "Batch version is required.");
        var batch = await production.FindBatchAsync(payload.BatchId, cancellationToken).ConfigureAwait(false);
        if (batch is null) return Deny("BatchNotFound", $"Batch '{payload.BatchId}' was not found.");
        if (batch.Version != request.ExpectedVersion)
            return Deny("BatchVersionConflict", $"Expected {request.ExpectedVersion}, current is {batch.Version}.");
        if (batch.Status != BatchStatus.Planned) return Deny("PlannedBatchRequired", "Only a Planned Batch can start.");
        var active = await production.FindActiveBatchAsync(cancellationToken).ConfigureAwait(false);
        return active is null
            ? CommandTargetGateEvidence.NotRequired
            : Deny("ActiveBatchConflict", $"Batch '{active.Id}' is already Active.");
    }
}

internal sealed class BatchCompleteGateEvidenceProvider(IProductionRepository production)
    : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.BatchComplete;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<BatchCompleteIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null) return Deny("InvalidProductionPayload", "Batch completion payload is required.");
        if (request.ExpectedVersion is null) return Deny("ExpectedVersionRequired", "Batch version is required.");
        var batch = await production.FindBatchAsync(payload.BatchId, cancellationToken).ConfigureAwait(false);
        if (batch is null) return Deny("BatchNotFound", $"Batch '{payload.BatchId}' was not found.");
        if (batch.Version != request.ExpectedVersion)
            return Deny("BatchVersionConflict", $"Expected {request.ExpectedVersion}, current is {batch.Version}.");
        return batch.Status == BatchStatus.Active
            ? CommandTargetGateEvidence.NotRequired
            : Deny("ActiveBatchRequired", "Only an Active Batch can complete.");
    }
}

internal sealed class PalletStartCycleGateEvidenceProvider(
    IProductionRepository production,
    IRecipeRepository recipes) : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.PalletStartCycle;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<PalletStartCycleIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null) return Deny("InvalidProductionPayload", "Pallet start payload is required.");
        if (request.ExpectedVersion is null) return Deny("ExpectedVersionRequired", "PalletStation StateVersion is required.");
        var station = await production.FindPalletStationAsync(payload.PalletStationId, cancellationToken).ConfigureAwait(false);
        if (station is null) return Deny("PalletStationNotFound", $"PalletStation '{payload.PalletStationId}' was not found.");
        if (station.StateVersion != request.ExpectedVersion)
            return Deny("PalletStationVersionConflict", $"Expected {request.ExpectedVersion}, current is {station.StateVersion}.");
        if (station.State != PalletStationState.Empty) return Deny("EmptyPalletStationRequired", "PalletStation is not Empty.");
        var recipe = await recipes.FindAsync(payload.RecipeVersionId, cancellationToken).ConfigureAwait(false);
        if (recipe is null) return Deny("RecipeVersionNotFound", $"RecipeVersion '{payload.RecipeVersionId}' was not found.");
        try
        {
            _ = RecipeProductionSnapshot.Capture(recipe);
        }
        catch (DomainRuleException exception)
        {
            return Deny(exception.Code, exception.Message);
        }
        var active = await production.FindActiveBatchAsync(cancellationToken).ConfigureAwait(false);
        if (active is not null && payload.BatchId != active.Id)
            return Deny("ActiveBatchBindingRequired", $"PalletCycle must bind Active Batch '{active.Id}'.");
        if (payload.BatchId is not null)
        {
            var batch = await production.FindBatchAsync(payload.BatchId.Value, cancellationToken).ConfigureAwait(false);
            if (batch is null) return Deny("BatchNotFound", $"Batch '{payload.BatchId}' was not found.");
            if (batch.Status != BatchStatus.Active) return Deny("ActiveBatchRequired", "Bound Batch is not Active.");
            if (batch.Recipe.RecipeVersionId != recipe.Id)
                return Deny("BatchRecipeMismatch", "RecipeVersion does not match the Active Batch.");
        }
        return CommandTargetGateEvidence.NotRequired;
    }
}

internal sealed class PalletRequestClearGateEvidenceProvider(IProductionRepository production)
    : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.PalletRequestClear;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<PalletRequestClearIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null) return Deny("InvalidProductionPayload", "Pallet clear payload is required.");
        return await ValidateStationAsync(production, payload.PalletStationId, request.ExpectedVersion,
            new HashSet<PalletStationState>([PalletStationState.Active, PalletStationState.Full]),
            cancellationToken).ConfigureAwait(false);
    }

    internal static async ValueTask<CommandTargetGateEvidence> ValidateStationAsync(
        IProductionRepository production,
        string stationId,
        long? expectedVersion,
        IReadOnlySet<PalletStationState> states,
        CancellationToken cancellationToken)
    {
        if (expectedVersion is null) return Deny("ExpectedVersionRequired", "PalletStation StateVersion is required.");
        var station = await production.FindPalletStationAsync(stationId, cancellationToken).ConfigureAwait(false);
        if (station is null) return Deny("PalletStationNotFound", $"PalletStation '{stationId}' was not found.");
        if (station.StateVersion != expectedVersion)
            return Deny("PalletStationVersionConflict", $"Expected {expectedVersion}, current is {station.StateVersion}.");
        return states.Contains(station.State)
            ? CommandTargetGateEvidence.NotRequired
            : Deny("PalletStationStateNotAllowed", $"PalletStation state is {station.State}.");
    }
}

internal sealed class PalletConfirmClearedGateEvidenceProvider(IProductionRepository production)
    : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.PalletConfirmCleared;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<PalletConfirmClearedIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null) return Deny("InvalidProductionPayload", "Pallet confirmation payload is required.");
        if (!payload.PhysicalPalletAbsentConfirmed)
            return Deny("PhysicalPalletConfirmationRequired", "Physical pallet absence confirmation is required.");
        if (string.IsNullOrWhiteSpace(payload.PlcResult))
            return Deny("InvalidPalletClearDeviceResult", "PLC result is required.");
        var stationEvidence = await PalletRequestClearGateEvidenceProvider.ValidateStationAsync(
            production,
            payload.PalletStationId,
            request.ExpectedVersion,
            new HashSet<PalletStationState>([PalletStationState.Clearing]),
            cancellationToken).ConfigureAwait(false);
        if (!stationEvidence.TargetStateEvidence) return stationEvidence;
        return new CommandTargetGateEvidence(
            false,
            true,
            "PalletClearDeviceEvidenceUnavailable",
            "A client-provided confirmation cannot establish Good/Fresh physical pallet absence.",
            "Wait for the trusted PLC pallet-absence projection introduced by the inspection/device runtime slice.");
    }
}
