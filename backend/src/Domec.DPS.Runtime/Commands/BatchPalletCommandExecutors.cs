using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Production;

namespace Domec.DPS.Runtime.Commands;

internal abstract class BatchPalletCommandExecutorBase(
    IProductionRepository productionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
{
    protected static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    protected IProductionRepository ProductionRepository { get; } = productionRepository;
    protected IRecipeRepository RecipeRepository { get; } = recipeRepository;
    protected TimeProvider TimeProvider { get; } = timeProvider;

    protected RuntimeEventCursor NextCursor()
    {
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        return new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
    }

    protected static CommandExecutionResult Failed(Exception exception) => exception switch
    {
        JsonException json => CommandExecutionResult.Failed("InvalidProductionPayload", json.Message),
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

internal sealed class BatchCreateCommandExecutor(
    IProductionRepository productionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : BatchPalletCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BatchCreate;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            if (command.ExpectedVersion is not null)
            {
                throw new DomainRuleException("BatchCreateVersionNotAllowed", "expectedVersion must be omitted for Batch.Create.");
            }
            var payload = JsonSerializer.Deserialize<BatchCreateIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "Batch payload is required.");
            var recipe = await RecipeRepository.FindAsync(payload.RecipeVersionId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("RecipeVersionNotFound", $"RecipeVersion '{payload.RecipeVersionId}' was not found.");
            var batch = Domain.Production.Batch.Create(
                Guid.NewGuid(),
                payload.Code,
                recipe,
                payload.PlannedQuantity,
                payload.Source,
                command.ActorUserId,
                TimeProvider.GetUtcNow());
            await ProductionRepository.CreateBatchAsync(batch, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }
}

internal sealed class BatchStartCommandExecutor(
    IProductionRepository productionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : BatchPalletCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BatchStart;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<BatchStartIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "Batch start payload is required.");
            var expected = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "expectedVersion is required for Batch.Start.");
            var batch = await ProductionRepository.FindBatchAsync(payload.BatchId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BatchNotFound", $"Batch '{payload.BatchId}' was not found.");
            batch.Start(command.ActorUserId, TimeProvider.GetUtcNow(), expected);
            await ProductionRepository.UpdateBatchAsync(batch, expected, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }
}

internal sealed class BatchCompleteCommandExecutor(
    IProductionRepository productionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : BatchPalletCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.BatchComplete;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<BatchCompleteIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "Batch completion payload is required.");
            var expected = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "expectedVersion is required for Batch.Complete.");
            var batch = await ProductionRepository.FindBatchAsync(payload.BatchId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("BatchNotFound", $"Batch '{payload.BatchId}' was not found.");
            batch.Complete(
                command.Reason ?? throw new DomainRuleException("CommandReasonRequired", "Batch completion reason is required."),
                command.ActorUserId,
                TimeProvider.GetUtcNow(),
                expected);
            await ProductionRepository.UpdateBatchAsync(batch, expected, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }
}

internal sealed class PalletStartCycleCommandExecutor(
    IProductionRepository productionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider,
    IPalletStationMatrixSynchronizer? stationMatrixSynchronizer = null) : BatchPalletCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.PalletStartCycle;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<PalletStartCycleIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "Pallet start payload is required.");
            var expected = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "PalletStation StateVersion is required.");
            var station = await ProductionRepository.FindPalletStationAsync(payload.PalletStationId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new DomainRuleException("PalletStationNotFound", $"PalletStation '{payload.PalletStationId}' was not found.");
            var recipe = await RecipeRepository.FindAsync(payload.RecipeVersionId, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("RecipeVersionNotFound", $"RecipeVersion '{payload.RecipeVersionId}' was not found.");
            var activeBatch = await ProductionRepository.FindActiveBatchAsync(cancellationToken).ConfigureAwait(false);
            if (activeBatch is not null && payload.BatchId is null)
            {
                throw new DomainRuleException("ActiveBatchBindingRequired", "A new PalletCycle must bind the Active Batch.");
            }
            if (activeBatch is not null && payload.BatchId != activeBatch.Id)
            {
                throw new DomainRuleException("ActiveBatchBindingMismatch", $"Active Batch is '{activeBatch.Id}'.");
            }
            var batch = payload.BatchId is null
                ? null
                : await ProductionRepository.FindBatchAsync(payload.BatchId.Value, cancellationToken).ConfigureAwait(false)
                    ?? throw new DomainRuleException("BatchNotFound", $"Batch '{payload.BatchId}' was not found.");
            station.StartCycle(Guid.NewGuid(), recipe, batch, command.ActorUserId, TimeProvider.GetUtcNow(), expected);
            await ProductionRepository.StartPalletCycleAsync(station, expected, NextCursor(), cancellationToken)
                .ConfigureAwait(false);

            if (stationMatrixSynchronizer is not null)
            {
                await stationMatrixSynchronizer.SyncStationDeltaAsync(station.Id, cancellationToken).ConfigureAwait(false);
            }

            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }
}

internal sealed class PalletRequestClearCommandExecutor(
    IProductionRepository productionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider,
    IPalletStationMatrixSynchronizer? stationMatrixSynchronizer = null,
    ForkliftOfflineSafetyService? forkliftSafetyService = null) : BatchPalletCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.PalletRequestClear;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<PalletRequestClearIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "Pallet clear payload is required.");
            var expected = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "PalletStation StateVersion is required.");
            var station = await ProductionRepository.FindPalletStationAsync(payload.PalletStationId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new DomainRuleException("PalletStationNotFound", $"PalletStation '{payload.PalletStationId}' was not found.");
            station.RequestClear(
                command.Reason ?? throw new DomainRuleException("CommandReasonRequired", "Pallet clear reason is required."),
                command.ActorUserId,
                TimeProvider.GetUtcNow(),
                expected);
            await ProductionRepository.UpdatePalletStationAsync(station, expected, NextCursor(), cancellationToken)
                .ConfigureAwait(false);

            if (PalletStationIndexMap.TryGetIndex(station.Id, out _))
            {
                forkliftSafetyService?.RequestOffline(station.Id, command.Reason);
                if (stationMatrixSynchronizer is not null)
                {
                    await stationMatrixSynchronizer.UpdateStationStatusAsync(station.Id, false, cancellationToken).ConfigureAwait(false);
                }
            }

            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }
}

internal sealed class PalletConfirmClearedCommandExecutor(
    IProductionRepository productionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider,
    IPalletStationMatrixSynchronizer? stationMatrixSynchronizer = null,
    ForkliftOfflineSafetyService? forkliftSafetyService = null) : BatchPalletCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.PalletConfirmCleared;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<PalletConfirmClearedIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "Pallet confirmation payload is required.");
            var expected = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "PalletStation StateVersion is required.");
            var station = await ProductionRepository.FindPalletStationAsync(payload.PalletStationId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new DomainRuleException("PalletStationNotFound", $"PalletStation '{payload.PalletStationId}' was not found.");
            station.ConfirmCleared(
                payload.PhysicalPalletAbsentConfirmed,
                payload.PlcResult,
                command.ActorUserId,
                TimeProvider.GetUtcNow(),
                expected);
            await ProductionRepository.UpdatePalletStationAsync(station, expected, NextCursor(), cancellationToken)
                .ConfigureAwait(false);

            if (PalletStationIndexMap.TryGetIndex(station.Id, out _))
            {
                if (stationMatrixSynchronizer is not null)
                {
                    await stationMatrixSynchronizer.ResetStationCountersAsync(station.Id, cancellationToken).ConfigureAwait(false);
                }
                forkliftSafetyService?.ResetStationLifecycle(station.Id, ForkliftStationLifecycleState.InService);
            }

            return CommandExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return Failed(exception);
        }
    }
}

