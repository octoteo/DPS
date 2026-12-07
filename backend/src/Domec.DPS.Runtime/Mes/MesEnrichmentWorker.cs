using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Communication.Abstractions.Mes;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Inspection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Mes;

/// <summary>
/// 后台 MES 异步物料富化服务。
/// 消费 S1 扫码投递的富化任务，在独立后台线程执行 HTTP 调用，消除 Single Writer 临界区阻塞；
/// 解析完成后通过 IProductionCoordinator.SubmitAsync 派发 MesEnriched 命令更新在途状态。
/// </summary>
internal sealed partial class MesEnrichmentWorker(
    IMesEnrichmentQueue enrichmentQueue,
    IMesIntegrationClient mesIntegrationClient,
    IMaterialRepository materialRepository,
    IRecipeRepository recipeRepository,
    IProductionCoordinator coordinator,
    ILogger<MesEnrichmentWorker> logger,
    IMaterialBomRepository? bomRepository = null) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var item = await enrichmentQueue.DequeueAsync(stoppingToken).ConfigureAwait(false);
                await ProcessItemAsync(item, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogWorkerLoopError(logger, ex.Message, ex);
            }
        }
    }

    private async Task ProcessItemAsync(MesEnrichmentItem item, CancellationToken cancellationToken)
    {
        try
        {
            var resolution = await mesIntegrationClient.ResolveBarcodeAsync(
                item.Barcode,
                item.GrossWeightKg,
                item.NetWeightKg,
                cancellationToken).ConfigureAwait(false);

            if (resolution is null)
            {
                return;
            }

            Guid? matchedRecipeId = null;
            decimal? bomGrossWeightKg = null;
            decimal? bomNetWeightKg = null;
            if (!string.IsNullOrWhiteSpace(resolution.MaterialCode))
            {
                var material = await materialRepository.FindByCodeAsync(resolution.MaterialCode, cancellationToken).ConfigureAwait(false);
                if (material is not null)
                {
                    IReadOnlyList<RecipeVersion> publishedRecipes = [];
                    var targetL = resolution.LengthMm is > 0 ? resolution.LengthMm : material.LengthMm;
                    var targetW = resolution.WidthMm is > 0 ? resolution.WidthMm : material.WidthMm;
                    var targetH = resolution.HeightMm is > 0 ? resolution.HeightMm : material.HeightMm;

                    if (bomRepository is not null)
                    {
                        var bom = await bomRepository.FindActiveByFinishedMaterialCodeAsync(resolution.MaterialCode, cancellationToken).ConfigureAwait(false);
                        if (bom is not null)
                        {
                            bomGrossWeightKg = bom.NominalGrossWeightKg;
                            bomNetWeightKg = bom.NominalNetWeightKg;
                            publishedRecipes = await recipeRepository.ReadPublishedByPackagingMaterialAsync(bom.PackagingMaterialId, cancellationToken).ConfigureAwait(false);
                            targetL = resolution.LengthMm is > 0 ? resolution.LengthMm : bom.PackagingLengthMm;
                            targetW = resolution.WidthMm is > 0 ? resolution.WidthMm : bom.PackagingWidthMm;
                            targetH = resolution.HeightMm is > 0 ? resolution.HeightMm : bom.PackagingHeightMm;
                        }
                    }

                    if (publishedRecipes.Count == 0)
                    {
                        publishedRecipes = await recipeRepository.ReadPublishedByDependencyAsync(material.Id, cancellationToken).ConfigureAwait(false);
                    }

                    if (publishedRecipes.Count > 0)
                    {
                        var selected = AdaptiveRecipeResolver.SelectBestRecipe(publishedRecipes, targetL, targetW, targetH);
                        matchedRecipeId = selected?.Id;
                    }
                }
            }

            var intent = new InspectionSignalIntent(
                Kind: InspectionSignalKinds.MesEnriched,
                Barcode: item.Barcode,
                RecipeVersionId: matchedRecipeId,
                GrossWeightKg: resolution.GrossWeightKg ?? bomGrossWeightKg,
                NetWeightKg: resolution.NetWeightKg ?? bomNetWeightKg,
                MaterialCode: resolution.MaterialCode,
                CycleId: Guid.NewGuid());

            var command = new CommandSubmission(
                CommandId: InspectionSignalIdentity.CommandId("system:mes-enrichment", intent),
                CommandType: CommandTypes.InspectionProcessSignal,
                ExpectedVersion: null,
                Reason: $"MES enrichment resolved for barcode '{item.Barcode}'",
                ClientTimestamp: DateTimeOffset.UtcNow,
                PayloadJson: JsonSerializer.Serialize(intent, JsonOptions),
                ActorUserId: "system:mes-enrichment",
                CorrelationId: Guid.NewGuid().ToString("N"));

            await coordinator.SubmitAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogEnrichmentWarning(logger, item.Barcode, ex.Message, ex);
        }
    }

    [LoggerMessage(1201, LogLevel.Error, "Unexpected exception in MES enrichment worker loop: {ErrorMessage}")]
    private static partial void LogWorkerLoopError(ILogger logger, string errorMessage, Exception ex);

    [LoggerMessage(1202, LogLevel.Warning, "Failed to asynchronously enrich barcode '{Barcode}' from MES: {ErrorMessage}")]
    private static partial void LogEnrichmentWarning(ILogger logger, string barcode, string errorMessage, Exception ex);
}
