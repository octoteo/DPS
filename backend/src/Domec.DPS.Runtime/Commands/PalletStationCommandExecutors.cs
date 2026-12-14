using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Production;

namespace Domec.DPS.Runtime.Commands;

internal abstract class PalletStationCommandExecutorBase(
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
        JsonException => CommandExecutionResult.Failed("InvalidProductionPayload", "工位命令参数格式有误，请刷新页面后重试。"),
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

internal sealed class PalletStartCycleCommandExecutor(
    IProductionRepository productionRepository,
    IRecipeRepository recipeRepository,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider,
    IMaterialRepository materialRepository,
    IMaterialBomRepository bomRepository,
    IInspectionRepository inspectionRepository,
    ForkliftOfflineSafetyService forkliftSafetyService,
    IPalletStationMatrixSynchronizer stationMatrixSynchronizer,
    IPalletRepository? palletRepository = null) : PalletStationCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.PalletStartCycle;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<PalletStartCycleIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "请选择工位和成品后开工。");
            var expected = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "工位状态已失效，请刷新后重试。");
            var station = await ProductionRepository.FindPalletStationAsync(payload.PalletStationId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new DomainRuleException("PalletStationNotFound", $"未找到工位「{payload.PalletStationId}」，请刷新工位列表。");
            var code = payload.FinishedMaterialCode?.Trim();
            if (string.IsNullOrWhiteSpace(code))
                throw new DomainRuleException("FinishedMaterialRequired", "请选择要生产的成品。");
            if (!forkliftSafetyService.IsStationInService(station.Id))
                throw new DomainRuleException("PalletStationOffline", "工位正在离线换托，请恢复在线后开工。");
            var bom = await bomRepository.FindActiveByFinishedMaterialCodeAsync(code, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("ActiveBomRequired", $"成品「{code}」缺少生效包装清单，请先在物料清单中配置。");
            var material = await materialRepository.FindByCodeAsync(code, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainRuleException("FinishedMaterialNotFound", $"未找到成品「{code}」，请选择有效物料。");
            var published = await RecipeRepository.ReadPublishedByPackagingMaterialAsync(bom.PackagingMaterialId, cancellationToken).ConfigureAwait(false);
            // 与可开单成品候选查询共用同一套准入判定，保证「列出的必然能开工」。
            var recipe = ProductionRecipeGate.TryResolve(
                published,
                bom.PackagingMaterialId,
                bom.PackagingLengthMm,
                bom.PackagingWidthMm,
                bom.PackagingHeightMm,
                out var recipeFailureCode,
                out var recipeFailureReason);
            if (recipe is null)
            {
                // 失败码原样透传：例如 RecipeRuleSetRevalidationRequired 会让操作员知道
                // 需要重新发布配方，而不是误以为成品没有配方。
                throw new DomainRuleException(
                    recipeFailureCode,
                    $"成品「{code}」无法开工：{recipeFailureReason}");
            }
            var inFlight = await inspectionRepository.ReadInFlightBarcodeLabelsAsync(cancellationToken).ConfigureAwait(false);
            if (inFlight.Any(label => label.ReservedPalletStationId == station.Id &&
                (!string.Equals(label.FinishedMaterialCode, code, StringComparison.OrdinalIgnoreCase) ||
                    label.Recipe?.ContentHash != recipe.ContentHash)))
                throw new DomainRuleException("PalletStationReserved", "工位已预占给其他来料，请等待在途纸箱完成码放。");
            // 路线 A（工位即托盘）：工位绑定的托盘是唯一权威来源，客户端提交的 palletId
            // 仅作为一致性校验输入，不得用于指定其他托盘。
            //
            // 为何必须拒绝而不是静默忽略：若操作员在界面上看到的托盘与实际采用的托盘不同，
            // 会直接造成「单据记在 A01、实物在 A02」的追溯断裂，且 MES 上报的托盘编码也是错的。
            var boundPalletId = station.Configuration.PalletId;
            if (boundPalletId is null || boundPalletId == Guid.Empty)
            {
                throw new DomainRuleException(
                    "PalletStationPalletBindingRequired",
                    $"工位「{station.Id}」尚未绑定托盘，无法开工。请在托盘管理中为工位绑定启用状态的托盘。");
            }

            if (payload.PalletId is { } explicitId && explicitId != Guid.Empty && explicitId != boundPalletId.Value)
            {
                throw new DomainRuleException(
                    "PalletStationPalletBindingMismatch",
                    $"工位「{station.Id}」已绑定托盘，不能改用其他托盘开工。请刷新工位后重试。");
            }

            var palletSnapshot = palletRepository is not null
                ? await PalletBindingHelper.RequireActivePalletSnapshotAsync(
                    palletRepository, boundPalletId, cancellationToken).ConfigureAwait(false)
                : null;
            var now = TimeProvider.GetUtcNow();
            var businessDate = now.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            station.StartCycle(
                Guid.NewGuid(),
                recipe,
                new PalletCycleMaterial(material.Id, material.Code, material.Name),
                command.ActorUserId,
                now,
                expected,
                null,
                businessDate,
                palletSnapshot);
            await ProductionRepository.StartPalletCycleAsync(station, expected, NextCursor(), cancellationToken)
                .ConfigureAwait(false);

            stationMatrixSynchronizer.EnqueueStation(station);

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
    ForkliftOfflineSafetyService? forkliftSafetyService = null,
    IInspectionRepository? inspectionRepository = null) : PalletStationCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.PalletRequestClear;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<PalletRequestClearIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "请选择要清线的工位。");
            var expected = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "工位状态已失效，请刷新后重试。");
            var station = await ProductionRepository.FindPalletStationAsync(payload.PalletStationId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new DomainRuleException("PalletStationNotFound", $"未找到工位「{payload.PalletStationId}」，请刷新工位列表。");
            if (inspectionRepository is not null)
            {
                var inFlight = await inspectionRepository.ReadInFlightBarcodeLabelsAsync(cancellationToken).ConfigureAwait(false);
                if (inFlight.Any(label => label.ReservedPalletStationId == station.Id &&
                    label.LineStage is LinePassStage.Placing or LinePassStage.Blocked))
                    throw new DomainRuleException("PalletStationPlacementPending", "工位还有未核对的放料任务，请先确认任务结果再出垛。");
            }
            station.RequestClear(
                command.Reason ?? throw new DomainRuleException("CommandReasonRequired", "请填写清线原因。"),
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
    ForkliftOfflineSafetyService? forkliftSafetyService = null) : PalletStationCommandExecutorBase(
        productionRepository, recipeRepository, versionClock, timeProvider), ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.PalletConfirmCleared;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(ProductionCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<PalletConfirmClearedIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "请先选择要确认清线的工位。");
            var expected = command.ExpectedVersion
                ?? throw new DomainRuleException("ExpectedVersionRequired", "工位状态已失效，请刷新后重试。");
            var station = await ProductionRepository.FindPalletStationAsync(payload.PalletStationId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new DomainRuleException("PalletStationNotFound", $"未找到工位「{payload.PalletStationId}」，请刷新工位列表。");
            station.ConfirmCleared(
                payload.PhysicalPalletAbsentConfirmed,
                station.Configuration.PlcIndex.HasValue ? "在位传感器确认已离位" : payload.PlcResult,
                command.ActorUserId,
                TimeProvider.GetUtcNow(),
                expected);
            await ProductionRepository.UpdatePalletStationAsync(station, expected, NextCursor(), cancellationToken)
                .ConfigureAwait(false);

            if (PalletStationIndexMap.TryGetIndex(station.Id, out _))
            {
                stationMatrixSynchronizer?.EnqueueStation(station);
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
