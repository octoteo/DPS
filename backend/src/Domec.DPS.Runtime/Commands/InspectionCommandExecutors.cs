using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Mes;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Devices.InteractionLogs;
using Domec.DPS.Runtime.Mes;
using Domec.DPS.Runtime.Production;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Commands;

/// <summary>S1/S2 检测与分流运行时的设备身份与编排开关（Inspection 配置节）。</summary>
public sealed class InspectionRuntimeOptions
{
    public const string SectionName = "Inspection";

    public string PlcDeviceId { get; set; } = "CONVEYOR-01";

    public string CameraDeviceId { get; set; } = "CAM-01";

    public string ScaleDeviceId { get; set; } = "SCALE-01";

    /// <summary>S2 分流工位二次读码相机（RTE-002）。</summary>
    public string RoutingCameraDeviceId { get; set; } = "CAM-02";

    /// <summary>Inspection 编排 Worker 总开关；设备台账未登记 PLC 前可关闭以避免恢复轮询噪音。</summary>
    public bool OrchestrationEnabled { get; set; } = true;

    /// <summary>码垛机器人设备身份（默认 ROBOT-01，对应 PalletizerRobotProfile 挂载点位）。</summary>
    public string RobotDeviceId { get; set; } = "ROBOT-01";

    /// <summary>码垛机器人2号设备身份（默认 ROBOT-02，对应 B 区挂载点位）。</summary>
    public string Robot2DeviceId { get; set; } = "ROBOT-02";

    /// <summary>输送线设备身份（默认 CONVEYOR-01，对应 ConveyorProfile 挂载点位）。</summary>
    public string ConveyorDeviceId { get; set; } = "CONVEYOR-01";

    /// <summary>称重示值缩放系数（默认 1.0m，现场根据传感器精度/标定配置，如 0.001 对应克转千克）。</summary>
    public decimal ScaleWeightFactor { get; set; } = 1.0m;
}

/// <summary>版本化重量判定策略配置（SITE-001）。任一字段缺失时判定 fail-closed。</summary>
public sealed class InspectionWeightPolicyOptions
{
    public string? PolicyVersion { get; set; }

    public decimal? TolerancePercent { get; set; }
}

/// <summary>版本化 S2 路由策略配置（SITE-005）。任一字段缺失时路由 fail-closed。</summary>
public sealed class InspectionRoutingPolicyOptions
{
    public string? PolicyVersion { get; set; }

    public string? Priority { get; set; }
}

internal sealed class ConfiguredWeightJudgmentPolicyProvider(
    IOptions<InspectionWeightPolicyOptions> options,
    ISystemConfigReader? configReader = null) : IWeightJudgmentPolicyProvider
{
    public async ValueTask<WeightPolicyV1?> GetPolicyAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (configReader is not null)
        {
            var configuredTolerance = await configReader.GetValueAsync<decimal>(
                "process.weight.tolerancePercent",
                cancellationToken).ConfigureAwait(false);
            if (configuredTolerance is > 0 and <= 100)
            {
                return WeightPolicyV1.Create("system-config", configuredTolerance.Value);
            }
        }

        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.PolicyVersion) ||
            settings.TolerancePercent is not (> 0 and <= 100))
        {
            return null;
        }
        return WeightPolicyV1.Create(settings.PolicyVersion!, settings.TolerancePercent!.Value);
    }
}

internal sealed class ConfiguredRoutingPolicyProvider(
    IOptions<InspectionRoutingPolicyOptions> options) : IRoutingPolicyProvider
{
    public ValueTask<RoutingPolicyV1?> GetPolicyAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.PolicyVersion) ||
            !Enum.TryParse<PalletRoute>(settings.Priority, ignoreCase: true, out var priority))
        {
            return ValueTask.FromResult<RoutingPolicyV1?>(null);
        }
        return ValueTask.FromResult<RoutingPolicyV1?>(
            RoutingPolicyV1.Create(settings.PolicyVersion!, priority));
    }
}

/// <summary>
/// Inspection.ProcessSignal 的 Single Writer executor。
/// S1/S2 全部 PLC/设备信号共用一个内部 CommandType：每条信号提交一次业务事实，
/// 设备副作用只通过 SideEffectPlan 交给 Device Dispatch Worker，绝不在 Single Writer 内等待 I/O。
/// </summary>
internal sealed class InspectionProcessSignalCommandExecutor(
    IInspectionRepository inspectionRepository,
    IProductionRepository productionRepository,
    IWeightJudgmentPolicyProvider weightPolicyProvider,
    IRoutingPolicyProvider routingPolicyProvider,
    IOptions<InspectionRuntimeOptions> runtimeOptions,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider,
    IPalletStationCalibrationRepository? calibrationRepository = null,
    IPalletStationMatrixSynchronizer? stationMatrixSynchronizer = null,
    ForkliftOfflineSafetyService? forkliftSafetyService = null,
    IMesIntegrationClient? mesIntegrationClient = null,
    IRecipeRepository? recipeRepository = null,
    IMaterialRepository? materialRepository = null,
    IMesEnrichmentQueue? mesEnrichmentQueue = null,
    IMaterialBomRepository? bomRepository = null,
    IDeviceInteractionLogger? interactionLogger = null,
    ISystemConfigReader? configReader = null,
    IPalletStationAllocator? stationAllocator = null) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IPalletStationAllocator _stationAllocator = stationAllocator ?? new PalletStationAllocator();

    public string CommandType => CommandTypes.InspectionProcessSignal;

    private string PlcDeviceId => runtimeOptions.Value.PlcDeviceId;

    private string CameraDeviceId => runtimeOptions.Value.CameraDeviceId;

    private string ScaleDeviceId => runtimeOptions.Value.ScaleDeviceId;

    private string RoutingCameraDeviceId => runtimeOptions.Value.RoutingCameraDeviceId;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "Inspection signal payload is required.");
            if (!InspectionSignalKinds.IsValid(intent.Kind))
            {
                throw new DomainRuleException("InvalidProductionPayload", $"Unknown inspection signal kind '{intent.Kind}'.");
            }
            if (intent.Seq < 0)
            {
                throw new DomainRuleException("InvalidProductionPayload", "Inspection signal seq must be non-negative.");
            }

            return intent.Kind switch
            {
                InspectionSignalKinds.ConveyorReset => CommandExecutionResult.Completed(),
                InspectionSignalKinds.QrRequest => await HandleQrRequestAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.QrResult => await HandleQrResultAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.ScaleRequest => await HandleScaleRequestAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.ScaleResult => await HandleScaleResultAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.CompletionEvidence => await HandleCompletionEvidenceAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.RoutingRequest => await HandleRoutingRequestAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.RoutingResult => await HandleRoutingResultAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.RoutingCompletionEvidence => await HandleRoutingCompletionEvidenceAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.PickRequest => await HandlePickRequestAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.PickAccepted => await HandlePickAcceptedAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.PickDone => await HandlePickDoneAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.PlaceAccepted => await HandlePlaceAcceptedAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.PlaceDone => await HandlePlaceDoneAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.MesEnriched => await HandleMesEnrichedAsync(intent, command, cancellationToken).ConfigureAwait(false),
                _ => throw new DomainRuleException("InvalidProductionPayload", $"Unknown inspection signal kind '{intent.Kind}'."),
            };
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return CommandExecutionResult.Failed(
                exception is DomainRuleException domain ? domain.Code : "InvalidProductionPayload",
                exception.Message);
        }
    }

    // QR 到位请求（INS-001/002）：Seq 幂等；触发 CAM-01。
    private async ValueTask<CommandExecutionResult> HandleQrRequestAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.QrRequest, intent.Seq, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        var triggered = await inspectionRepository.TryCommitQrTriggerAsync(intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false);
        if (!triggered)
        {
            return CommandExecutionResult.Completed();
        }
        var payload = JsonSerializer.Serialize(new { qrReqSeq = intent.Seq }, JsonOptions);
        return CommandExecutionResult.RequiresDispatch(Plan(
            command,
            "Inspection.QrTrigger",
            CameraDeviceId,
            "CodeReader.V1:Operation.Trigger",
            payload));
    }

    // 读码结果（INS-003/008/013）：Good/Fresh 才建立身份；多字段载荷解析、MES 动态富化与本地非阻塞流转。
    private async ValueTask<CommandExecutionResult> HandleQrResultAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var quality = ParseQuality(intent.Quality);
            var freshness = ParseFreshness(intent.Freshness);
            var rawCode = intent.Code?.Trim();
            var readValid = !string.IsNullOrWhiteSpace(rawCode) &&
                rawCode.Length <= 4096 &&
                !string.Equals(rawCode, "NoRead", StringComparison.OrdinalIgnoreCase) &&
                quality == DeviceQuality.Good &&
                freshness == DeviceFreshness.Fresh;
            if (!readValid)
            {
                var reason = rawCode?.Length > 4096 ? "CodeTooLong" : "ReadFailed";
                return await RejectQrAsync(
                    command,
                    InspectionEventKinds.QrReadFailed,
                    intent.Seq,
                    reason,
                    $"CAM-01 result is not a usable identity (Length={rawCode?.Length ?? 0}, Quality={intent.Quality}, Freshness={intent.Freshness}).",
                    cancellationToken).ConfigureAwait(false);
            }

            var payload = QrCodePayloadParser.Parse(rawCode!);
            var barcode = payload.Barcode?.Trim();

            // 校验解析后条码身份合法性（非空且 1..128 字符，防止 DomainRuleException 导致未回写死锁）
            if (string.IsNullOrWhiteSpace(barcode) || barcode.Length > 128)
            {
                return await RejectQrAsync(
                    command,
                    InspectionEventKinds.QrReadFailed,
                    intent.Seq,
                    "InvalidBarcode",
                    $"Parsed barcode is empty or exceeds 128 characters (Length={barcode?.Length ?? 0}).",
                    cancellationToken).ConfigureAwait(false);
            }

            if (await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.QrScanFor(barcode), intent.Seq, cancellationToken).ConfigureAwait(false))
            {
                return CommandExecutionResult.Completed();
            }
            var existing = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                if (existing.Status != LabelStatus.Created && !existing.CanRescanReset)
                {
                    return await RejectQrAsync(
                        command,
                        InspectionEventKinds.QrIdentityDuplicate,
                        intent.Seq,
                        "IdentityDuplicate",
                        $"Barcode '{barcode}' already owns a BarcodeLabel in status '{existing.Status}' (Stage: '{existing.LineStage}').",
                        cancellationToken).ConfigureAwait(false);
                }

                // 预建档（Created）首次激活，或未完成码垛（InProgress/Blocked/Ng/Voided）重扫重置
                var expectedVersion = existing.Version;
                RecipeProductionSnapshot? resolvedRecipe = existing.Recipe;
                if (resolvedRecipe is null && !string.IsNullOrWhiteSpace(existing.FinishedMaterialCode) &&
                    materialRepository is not null && recipeRepository is not null)
                {
                    (_, resolvedRecipe) = await LabelMaterialResolver.ResolveAsync(
                        existing.FinishedMaterialCode,
                        null,
                        materialRepository,
                        recipeRepository,
                        cancellationToken,
                        bomRepository).ConfigureAwait(false);
                }
                if (existing.Status == LabelStatus.Created)
                {
                    existing.ActivateFromScan(resolvedRecipe, payload.RawText, UtcNow());
                }
                else
                {
                    existing.ResetFromRescan(
                        resolvedRecipe,
                        payload.GrossWeightKg ?? intent.GrossWeightKg,
                        payload.NetWeightKg ?? intent.NetWeightKg,
                        payload.RawText,
                        payload.Metadata,
                        UtcNow());
                }

                var committedResultSeq = await inspectionRepository.CommitScanIdentityAsync(
                    existing,
                    expectedVersion,
                    intent.Seq,
                    NextCursor(),
                    cancellationToken).ConfigureAwait(false);

                if (string.Equals(existing.MaterialBindingStatus, "Pending", StringComparison.OrdinalIgnoreCase) &&
                    mesIntegrationClient is not null && mesEnrichmentQueue is not null)
                {
                    mesEnrichmentQueue.TryEnqueue(new MesEnrichmentItem(
                        barcode,
                        existing.GrossWeightKg,
                        existing.NetWeightKg,
                        intent.Seq));
                }

                var resolvedGross = existing.GrossWeightKg ?? payload.GrossWeightKg ?? intent.GrossWeightKg ?? 0m;
                var resolvedNet = existing.NetWeightKg ?? payload.NetWeightKg ?? intent.NetWeightKg ?? 0m;
                interactionLogger?.Log(
                    PlcDeviceId,
                    DeviceInteractionType.TriggerRead,
                    InteractionDirection.Internal,
                    InteractionStatus.Success,
                    stationId: "3011",
                    correlationId: existing.Id,
                    payloadSummary: JsonSerializer.Serialize(new
                    {
                        barcode = existing.Id,
                        grossWeightKg = resolvedGross,
                        netWeightKg = resolvedNet,
                        mode = "existing-activate-or-rescan",
                    }, JsonOptions),
                    detail: $"3011 扫码建档/激活成功: 条码 {existing.Id}，标称毛重 {resolvedGross} kg，净重 {resolvedNet} kg");

                return CommandExecutionResult.RequiresDispatch(
                    WriteQrResultPlan(
                        command,
                        committedResultSeq,
                        existing.Id,
                        null,
                        isSuccess: true,
                        grossWeight: (double?)resolvedGross,
                        netWeight: (double?)resolvedNet));
            }

            var grossWeightKg = payload.GrossWeightKg ?? intent.GrossWeightKg;
            var netWeightKg = payload.NetWeightKg ?? intent.NetWeightKg;

            var label = BarcodeLabel.CreateFromScan(
                barcode,
                null,
                UtcNow(),
                grossWeightKg: grossWeightKg,
                netWeightKg: netWeightKg,
                rawText: payload.RawText,
                producedAt: payload.ProducedAt,
                metadata: payload.Metadata);

            var resultSeq = await inspectionRepository.CommitScanIdentityAsync(
                label,
                expectedExistingVersion: null,
                intent.Seq,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);

            // 异步投递富化请求至后台队列，完全不阻塞临界区
            if (mesIntegrationClient is not null && mesEnrichmentQueue is not null)
            {
                mesEnrichmentQueue.TryEnqueue(new MesEnrichmentItem(
                    barcode,
                    grossWeightKg,
                    netWeightKg,
                    intent.Seq));
            }

            interactionLogger?.Log(
                PlcDeviceId,
                DeviceInteractionType.TriggerRead,
                InteractionDirection.Internal,
                InteractionStatus.Success,
                stationId: "3011",
                correlationId: label.Id,
                payloadSummary: JsonSerializer.Serialize(new
                {
                    barcode = label.Id,
                    grossWeightKg = grossWeightKg ?? 0m,
                    netWeightKg = netWeightKg ?? 0m,
                    mode = "new-scan",
                }, JsonOptions),
                detail: $"3011 扫码建档成功: 条码 {label.Id}，标称毛重 {grossWeightKg ?? 0m} kg，净重 {netWeightKg ?? 0m} kg");

            return CommandExecutionResult.RequiresDispatch(
                WriteQrResultPlan(
                    command,
                    resultSeq,
                    label.Id,
                    null,
                    isSuccess: true,
                    grossWeight: (double?)(grossWeightKg ?? 0m),
                    netWeight: (double?)(netWeightKg ?? 0m)));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Universal Fail-Safe 网关：捕获所有解析与执行异常，无条件派发 WriteQrResult Reject 信号回写 PLC，抬起气缸
            return await RejectQrAsync(
                command,
                InspectionEventKinds.QrReadFailed,
                intent.Seq,
                "ExecutionException",
                $"Unhandled exception during QR processing: {exception.Message}",
                cancellationToken).ConfigureAwait(false);
        }
    }

    // 处理后台 MES 异步富化完成信号
    private async ValueTask<CommandExecutionResult> HandleMesEnrichedAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var barcode = intent.Barcode?.Trim();
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return CommandExecutionResult.Completed();
        }

        var flow = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false);
        if (flow is null || !flow.IsUnfinished ||
            (intent.Seq < long.MaxValue && await inspectionRepository.IsSeqProcessedAsync(
                InspectionSeqCursors.QrScanFor(barcode), intent.Seq + 1, cancellationToken).ConfigureAwait(false)))
        {
            return CommandExecutionResult.Completed();
        }

        RecipeProductionSnapshot? snapshot = null;
        if (intent.RecipeVersionId is Guid recipeId && recipeRepository is not null)
        {
            var recipe = await recipeRepository.FindAsync(recipeId, cancellationToken).ConfigureAwait(false);
            if (recipe is not null && recipe.Lifecycle == RecipeLifecycle.Published)
            {
                snapshot = RecipeProductionSnapshot.Capture(recipe);
            }
        }

        var expectedVersion = flow.Version;
        var now = UtcNow();
        flow.Enrich(null, intent.MaterialCode, null, snapshot, intent.GrossWeightKg, intent.NetWeightKg, now);

        var (snapshotVersion, streamSequence) = versionClock.Advance();
        var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);

        await inspectionRepository.UpdateBarcodeLabelSimpleAsync(flow, expectedVersion, cursor, cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    private async ValueTask<RecipeProductionSnapshot?> ResolveAdaptiveRecipeAsync(
        string materialCode,
        decimal? lengthMm,
        decimal? widthMm,
        decimal? heightMm,
        CancellationToken cancellationToken)
    {
        if (materialRepository is null || recipeRepository is null)
        {
            return null;
        }

        var material = await materialRepository.FindByCodeAsync(materialCode, cancellationToken).ConfigureAwait(false);
        if (material is null)
        {
            return null;
        }

        var publishedRecipes = await recipeRepository.ReadPublishedByDependencyAsync(material.Id, cancellationToken).ConfigureAwait(false);
        if (publishedRecipes.Count == 0)
        {
            return null;
        }

        var targetL = lengthMm is > 0 ? lengthMm : material.LengthMm;
        var targetW = widthMm is > 0 ? widthMm : material.WidthMm;
        var targetH = heightMm is > 0 ? heightMm : material.HeightMm;

        var selected = AdaptiveRecipeResolver.SelectBestRecipe(publishedRecipes, targetL, targetW, targetH);
        return selected is not null ? RecipeProductionSnapshot.Capture(selected) : null;
    }

    // 称重到位（INS-004）：先验证身份一致才触发 SCALE-01。
    private async ValueTask<CommandExecutionResult> HandleScaleRequestAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.ScaleRequest, intent.Seq, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        var barcode = intent.Barcode?.Trim();
        var flow = !string.IsNullOrEmpty(barcode)
            ? await inspectionRepository.FindBarcodeLabelAsync(barcode!, cancellationToken).ConfigureAwait(false)
            : null;
        var allowReweigh = IsConveyorHandshake;
        if (allowReweigh && flow?.LineStage == LinePassStage.Weighing)
        {
            // 正在采集的周期负责完成应答，重入不能产生第二份拒绝回写。
            return CommandExecutionResult.Completed();
        }
        if (flow is null || !flow.CanBeginWeighing(allowReweigh))
        {
            return await RejectScaleRequestAsync(
                command,
                intent.Seq,
                barcode,
                flow is null
                    ? "未找到称重工位条码对应的标签。请核对 3012 工位条码和上游扫码记录。"
                    : $"标签「{flow.Id}」当前无法开始称重。请核对 3012 工位条码和纸箱流转状态。",
                cancellationToken).ConfigureAwait(false);
        }
        var expectedVersion = flow.Version;
        if (!flow.BeginWeighing(UtcNow(), allowReweigh))
        {
            return CommandExecutionResult.Completed();
        }
        var committed = await inspectionRepository.TryCommitScaleRequestAsync(flow, expectedVersion, intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false);
        if (!committed)
        {
            return CommandExecutionResult.Completed();
        }
        var payload = JsonSerializer.Serialize(new { barcode = flow.Id, scaleReqSeq = intent.Seq }, JsonOptions);
        return CommandExecutionResult.RequiresDispatch(Plan(
            command,
            "Inspection.ScaleRead",
            ScaleDeviceId,
            "Scale.V1:Operation.ReadStable",
            payload));
    }

    // 重量证据与判定（INS-005/006/008/010）：不可判定时不产生任何业务回写。
    private async ValueTask<CommandExecutionResult> HandleScaleResultAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var barcode = intent.Barcode?.Trim();
        var flow = !string.IsNullOrEmpty(barcode)
            ? await inspectionRepository.FindBarcodeLabelAsync(barcode!, cancellationToken).ConfigureAwait(false)
            : await inspectionRepository.FindFirstBarcodeLabelInStageAsync(LinePassStage.Weighing, cancellationToken).ConfigureAwait(false);
        if (flow is not null && intent.Seq < long.MaxValue &&
            await inspectionRepository.IsSeqProcessedAsync(
                InspectionSeqCursors.ScaleRequestFor(flow.Id), intent.Seq + 1, cancellationToken).ConfigureAwait(false))
        {
            // 同一纸箱已经开始后续复称，迟到的旧读数不能用于本轮判定。
            return CommandExecutionResult.Completed();
        }
        if (IsConveyorHandshake && flow?.LineStage == LinePassStage.Identified && intent.Seq < long.MaxValue &&
            await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.QrScanFor(flow.Id), intent.Seq + 1, cancellationToken).ConfigureAwait(false) &&
            await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.ScaleRequestFor(flow.Id), intent.Seq, cancellationToken).ConfigureAwait(false) &&
            !await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.ScaleRequest, intent.Seq + 1, cancellationToken).ConfigureAwait(false))
        {
            // 重扫已重置箱流。结束尚在等待的旧称重握手，不能修改新一轮的箱码记录。
            return await RejectScaleRequestAsync(command, intent.Seq, flow.Id,
                $"标签「{flow.Id}」已重新扫码，本轮重量已弃用。请按新到位请求重新称重。", cancellationToken).ConfigureAwait(false);
        }
        if (flow is null || flow.LineStage != LinePassStage.Weighing)
        {
            interactionLogger?.Log(
                ScaleDeviceId,
                DeviceInteractionType.ScaleAcquire,
                InteractionDirection.Internal,
                InteractionStatus.Failed,
                stationId: "3012",
                correlationId: string.IsNullOrWhiteSpace(barcode) ? null : barcode,
                payloadSummary: $"{{\"seq\":{intent.Seq}}}",
                detail: $"3012 称重结果孤儿丢弃 (seq={intent.Seq}): 未找到处于 Weighing 状态的条码");
            await inspectionRepository.TryCommitCompletionEvidenceAsync(
                null,
                null,
                BuildEvent(InspectionEventKinds.OrphanScaleResult, intent.Seq, barcode,
                    "OrphanScaleResult",
                    $"Scale result does not match a Weighing BarcodeLabel (seq {intent.Seq})."),
                intent.Seq,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        var quality = ParseQuality(intent.Quality);
        var freshness = ParseFreshness(intent.Freshness);
        var stable = intent.Stable == true;
        var observedAt = intent.ObservedAt ?? UtcNow();
        var policy = await weightPolicyProvider.GetPolicyAsync(cancellationToken).ConfigureAwait(false);
        WeightJudgmentOutcome judgment;
        decimal? nominalKg = null;
        if (intent.WeightKg is decimal weightKg && weightKg > 0)
        {
            var unit = string.IsNullOrWhiteSpace(intent.WeightUnit) ? "kg" : intent.WeightUnit!.Trim();
            nominalKg = flow.GrossWeightKg;
            if (nominalKg is not > 0 && !string.IsNullOrWhiteSpace(flow.FinishedMaterialCode) && bomRepository is not null)
            {
                var resolvedBom = await bomRepository.FindActiveByFinishedMaterialCodeAsync(flow.FinishedMaterialCode, cancellationToken).ConfigureAwait(false);
                nominalKg = resolvedBom?.NominalGrossWeightKg;
            }
            nominalKg ??= flow.Recipe?.NominalPackedUnitWeightKg;

            if (nominalKg is > 0)
            {
                judgment = WeightJudgment.Evaluate(
                    nominalKg,
                    policy,
                    new WeightEvidence(weightKg, unit, quality, freshness, stable, observedAt));
            }
            else if (string.Equals(flow.MaterialBindingStatus, "Pending", StringComparison.OrdinalIgnoreCase) || flow.Recipe is null)
            {
                // Feature 2: Pending 物料无标称重量基准时的受控放行保底
                if (quality != DeviceQuality.Good || freshness != DeviceFreshness.Fresh || !stable)
                {
                    judgment = new WeightJudgmentOutcome.NotJudgable(
                        "WeightEvidenceInvalid",
                        $"Weight evidence requires Good quality, Fresh freshness and a stable indication; got Quality={quality}, Freshness={freshness}, Stable={stable}.");
                }
                else
                {
                    judgment = new WeightJudgmentOutcome.Judged(
                        WeightVerdict.Continue,
                        DeviationKg: 0m,
                        DeviationPercent: 0m,
                        $"Material is in Pending binding status without nominal baseline; weight evidence recorded ({weightKg} {unit}) and safely continued to manual bypass.");
                }
            }
            else
            {
                // 处于已绑定状态但缺少配方标称重量：保持 fail-closed 阻断
                judgment = WeightJudgment.Evaluate(
                    nominalKg,
                    policy,
                    new WeightEvidence(weightKg, unit, quality, freshness, stable, observedAt));
            }
        }
        else
        {
            judgment = new WeightJudgmentOutcome.NotJudgable(
                "WeightEvidenceInvalid",
                "No positive weight reading accompanied the scale dispatch result.");
        }

        var commissioningPass = judgment is not WeightJudgmentOutcome.Judged { Verdict: WeightVerdict.Continue } &&
            await IsScaleCommissioningPassEnabledAsync(cancellationToken).ConfigureAwait(false);
        var expectedVersion = flow.Version;
        flow.ApplyWeightResult(
            judgment,
            intent.WeightKg,
            string.IsNullOrWhiteSpace(intent.WeightUnit) ? null : intent.WeightUnit!.Trim(),
            quality,
            freshness,
            stable,
            observedAt,
            policy?.PolicyVersion ?? "Unconfigured",
            UtcNow(),
            finalizeNgAtS1: IsConveyorHandshake && !commissioningPass);
        var resultSeq = await inspectionRepository.CommitWeightResultAsync(flow, expectedVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        if (judgment is WeightJudgmentOutcome.Judged judged)
        {
            var isNg = judged.Verdict == WeightVerdict.Ng;
            interactionLogger?.Log(
                ScaleDeviceId,
                DeviceInteractionType.ScaleAcquire,
                InteractionDirection.Internal,
                isNg ? InteractionStatus.Warning : InteractionStatus.Success,
                stationId: "3012",
                correlationId: flow.Id,
                payloadSummary: JsonSerializer.Serialize(new
                {
                    barcode = flow.Id,
                    weightKg = intent.WeightKg,
                    nominalKg,
                    deviationKg = judged.DeviationKg,
                    deviationPercent = judged.DeviationPercent,
                    verdict = judged.Verdict.ToString(),
                    policy = policy?.PolicyVersion ?? "Unconfigured",
                }, JsonOptions),
                detail: isNg
                    ? $"3012 称重判定 NG: 实测 {intent.WeightKg} kg，标称 {nominalKg} kg，偏差 {judged.DeviationKg} kg ({judged.DeviationPercent}%) — {judged.Reason}"
                    : $"3012 称重判定合格 (Continue): 实测 {intent.WeightKg} kg，标称 {nominalKg} kg，偏差 {judged.DeviationPercent}%");

            var grossVal = intent.WeightKg.HasValue ? (double)intent.WeightKg.Value : (double?)null;
            var netVal = flow.NetWeightKg.HasValue ? (double)flow.NetWeightKg.Value : grossVal;
            return CommandExecutionResult.RequiresDispatch(
                WriteWeightResultPlan(command, resultSeq, commissioningPass ? WeightVerdict.Continue : judged.Verdict,
                    commissioningPass ? "调试放行：实测重量超出允许误差。" : judged.Reason, grossVal, netVal, flow.Id));
        }
        // 无法判定时保留标签的阻断原因，调试放行仅改变 3012 的物理回写。
        var notJudgableReason = judgment is WeightJudgmentOutcome.NotJudgable nj
            ? nj.Reason
            : "Weight judgment could not be completed.";
        var notJudgableCode = judgment is WeightJudgmentOutcome.NotJudgable njCode
            ? njCode.Code
            : "WeightJudgmentError";
        interactionLogger?.Log(
            ScaleDeviceId,
            DeviceInteractionType.ScaleAcquire,
            InteractionDirection.Internal,
            InteractionStatus.Failed,
            stationId: "3012",
            correlationId: flow.Id,
            payloadSummary: JsonSerializer.Serialize(new
            {
                barcode = flow.Id,
                code = notJudgableCode,
                weightKg = intent.WeightKg,
                nominalKg,
            }, JsonOptions),
            detail: $"3012 称重不可判定 [{notJudgableCode}]：{notJudgableReason}");
        return CommandExecutionResult.RequiresDispatch(
            WriteWeightResultPlan(command, resultSeq, commissioningPass ? WeightVerdict.Continue : WeightVerdict.Ng,
                commissioningPass ? "调试放行：称重无法判定，请在人工码垛区核对纸箱。" : notJudgableReason, barcode: flow.Id));
    }

    // 物理完成证据（INS-007）：只有判定与物理证据一致才提交终态事实。
    private async ValueTask<CommandExecutionResult> HandleCompletionEvidenceAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.DoneEvidence, intent.Seq, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        if (!TryParseDecision(intent.Decision, out var physicalVerdict))
        {
            await inspectionRepository.TryCommitCompletionEvidenceAsync(
                null,
                null,
                BuildEvent(InspectionEventKinds.OrphanCompletionEvidence, intent.Seq, intent.Barcode,
                    "InvalidCompletionDecision",
                    $"PLC done evidence seq {intent.Seq} carries decision '{intent.Decision}'."),
                intent.Seq,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        BarcodeLabel? flow = null;
        if (!string.IsNullOrWhiteSpace(intent.Barcode))
        {
            var barcode = intent.Barcode.Trim();
            var candidate = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false);
            if (candidate is null)
            {
                await inspectionRepository.TryCommitCompletionEvidenceAsync(
                    null,
                    null,
                    BuildEvent(InspectionEventKinds.OrphanCompletionEvidence, intent.Seq, barcode,
                        "OrphanCompletionEvidence",
                        $"PLC done evidence seq {intent.Seq} references non-existent barcode '{barcode}'."),
                    intent.Seq,
                    NextCursor(),
                    cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }
            if (candidate.LineStage != LinePassStage.Judged)
            {
                await inspectionRepository.TryCommitCompletionEvidenceAsync(
                    null,
                    null,
                    BuildEvent(InspectionEventKinds.OrphanCompletionEvidence, intent.Seq, barcode,
                        "OrphanCompletionEvidence",
                        $"PLC done evidence seq {intent.Seq} expects BarcodeLabel '{barcode}' in Judged stage, but found {candidate.LineStage}."),
                    intent.Seq,
                    NextCursor(),
                    cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }
            flow = candidate;
        }
        else
        {
            flow = await inspectionRepository.FindMatchingBarcodeLabelForCompletionAsync(null, physicalVerdict, cancellationToken).ConfigureAwait(false);
        }

        if (flow is null)
        {
            await inspectionRepository.TryCommitCompletionEvidenceAsync(
                null,
                null,
                BuildEvent(InspectionEventKinds.OrphanCompletionEvidence, intent.Seq, null,
                    "OrphanCompletionEvidence",
                    $"PLC done evidence seq {intent.Seq} has no Judged BarcodeLabel."),
                intent.Seq,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        var expectedVersion = flow.Version;
        flow.CompleteFromEvidence(physicalVerdict, intent.Seq, UtcNow());
        await inspectionRepository.TryCommitCompletionEvidenceAsync(
            flow,
            expectedVersion,
            null,
            intent.Seq,
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    // 现场 S2 到位后直接复扫；序号协议仍可携带条码。
    private async ValueTask<CommandExecutionResult> HandleRoutingRequestAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.RoutingRequest, intent.Seq, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        if (IsConveyorHandshake)
        {
            return CommandExecutionResult.RequiresDispatch(Plan(
                command,
                "Inspection.RouteTrigger",
                RoutingCameraDeviceId,
                "CodeReader.V1:Operation.Trigger",
                JsonSerializer.Serialize(new { routingReqSeq = intent.Seq }, JsonOptions)));
        }

        var barcode = intent.Barcode?.Trim();
        var flow = !string.IsNullOrEmpty(barcode)
            ? await inspectionRepository.FindBarcodeLabelAsync(barcode!, cancellationToken).ConfigureAwait(false)
            : (await inspectionRepository.FindFirstBarcodeLabelInStageAsync(LinePassStage.Judged, cancellationToken).ConfigureAwait(false)
                ?? await inspectionRepository.FindFirstBarcodeLabelInStageAsync(LinePassStage.Weighed, cancellationToken).ConfigureAwait(false));
        if (flow is null || flow.LineStage is not (LinePassStage.Judged or LinePassStage.Weighed or LinePassStage.Routing))
        {
            return await RejectRoutingRequestAsync(
                command,
                intent.Seq,
                barcode,
                flow is null
                    ? "RouteIdentityMismatch: PLC barcode has no active BarcodeLabel."
                    : $"RouteIdentityMismatch: BarcodeLabel '{flow.Id}' is in stage {flow.LineStage} and cannot begin routing.",
                cancellationToken).ConfigureAwait(false);
        }
        if (flow.LineStage == LinePassStage.Routing)
        {
            var retryPayload = JsonSerializer.Serialize(new { routingReqSeq = intent.Seq, barcode = flow.Id }, JsonOptions);
            return CommandExecutionResult.RequiresDispatch(Plan(
                command,
                "Inspection.RouteTrigger",
                RoutingCameraDeviceId,
                "CodeReader.V1:Operation.Trigger",
                retryPayload));
        }
        var expectedVersion = flow.Version;
        if (!flow.BeginRouting(UtcNow()))
        {
            return CommandExecutionResult.Completed();
        }
        var committed = await inspectionRepository.TryCommitRoutingRequestAsync(flow, expectedVersion, intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false);
        if (!committed)
        {
            return CommandExecutionResult.Completed();
        }
        var payload = JsonSerializer.Serialize(new { routingReqSeq = intent.Seq, barcode = flow.Id }, JsonOptions);
        return CommandExecutionResult.RequiresDispatch(Plan(
            command,
            "Inspection.RouteTrigger",
            RoutingCameraDeviceId,
            "CodeReader.V1:Operation.Trigger",
            payload));
    }

    // 现场 S2 用相机实扫条码确认标签并解析箱规；序号协议保留 PLC 条码校验。
    private async ValueTask<CommandExecutionResult> HandleRoutingResultAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var barcode = IsConveyorHandshake ? null : intent.Barcode?.Trim();
        var quality = ParseQuality(intent.Quality);
        var freshness = ParseFreshness(intent.Freshness);
        var parsedCam2 = !string.IsNullOrWhiteSpace(intent.Code) ? QrCodePayloadParser.Parse(intent.Code) : null;
        var code = parsedCam2 is not null && !string.IsNullOrWhiteSpace(parsedCam2.Barcode)
            ? parsedCam2.Barcode.Trim()
            : intent.Code?.Trim();
        var flow = !string.IsNullOrEmpty(barcode)
            ? await inspectionRepository.FindBarcodeLabelAsync(barcode!, cancellationToken).ConfigureAwait(false)
            : IsConveyorHandshake
                ? null
                : await inspectionRepository.FindFirstBarcodeLabelInStageAsync(LinePassStage.Routing, cancellationToken).ConfigureAwait(false);
        var usableCode = !string.IsNullOrWhiteSpace(code) && code.Length <= (IsConveyorHandshake ? 40 : 128)
            && quality == DeviceQuality.Good && freshness == DeviceFreshness.Fresh;
        if (IsConveyorHandshake && usableCode && code is not null)
        {
            flow = await inspectionRepository.FindBarcodeLabelAsync(code, cancellationToken).ConfigureAwait(false);
            if (flow?.LineStage is LinePassStage.Judged or LinePassStage.Weighed)
            {
                var version = flow.Version;
                if (!flow.BeginRouting(UtcNow()) ||
                    !await inspectionRepository.TryCommitRoutingRequestAsync(
                        flow, version, intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false))
                {
                    return CommandExecutionResult.Completed();
                }
            }
        }

        var bom = IsConveyorHandshake && usableCode && bomRepository is not null
            && flow?.FinishedMaterialCode is { Length: > 0 } finishedMaterialCode
                ? await bomRepository.FindActiveByFinishedMaterialCodeAsync(finishedMaterialCode, cancellationToken).ConfigureAwait(false)
                : null;

        if (flow is null || flow.LineStage != LinePassStage.Routing)
        {
            var failureCode = usableCode ? "OrphanRoutingResult" : "RouteReadFailed";
            await inspectionRepository.TryCommitRoutingCompletionAsync(
                null,
                null,
                BuildEvent(usableCode ? InspectionEventKinds.OrphanRoutingEvidence : InspectionEventKinds.RouteReadFailed,
                    intent.Seq, barcode, failureCode, usableCode
                        ? "复扫条码未匹配正在流转的标签，请在人工码垛区核对纸箱标签。"
                        : "复扫未取得本轮的有效条码，请在人工码垛区核对标签和相机。"),
                intent.Seq,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            var fallbackSeq = intent.Seq > 0 ? intent.Seq : UtcNow().ToUnixTimeMilliseconds();
            return CommandExecutionResult.RequiresDispatch(
                WriteRoutingResultPlan(command, fallbackSeq, PalletRoute.Manual,
                    IsConveyorHandshake && usableCode ? code : null, failureCode, bom));
        }

        if (!usableCode)
        {
            return await RejectRoutingAsync(
                command,
                intent.Seq > 0 ? intent.Seq : UtcNow().ToUnixTimeMilliseconds(),
                flow,
                InspectionEventKinds.RouteReadFailed,
                "RouteReadFailed",
                $"CAM-02 result is not a usable identity (Quality={intent.Quality}, Freshness={intent.Freshness}).",
                cancellationToken).ConfigureAwait(false);
        }
        if (!string.Equals(code, flow.Id, StringComparison.Ordinal))
        {
            return await RejectRoutingAsync(
                command,
                intent.Seq > 0 ? intent.Seq : UtcNow().ToUnixTimeMilliseconds(),
                flow,
                InspectionEventKinds.RouteIdentityMismatch,
                "RouteIdentityMismatch",
                $"RouteIdentityMismatch: CAM-02 Barcode '{code}' does not match BarcodeLabel '{flow.Id}'.",
                cancellationToken).ConfigureAwait(false);
        }

        var policy = await routingPolicyProvider.GetPolicyAsync(cancellationToken).ConfigureAwait(false);
        var candidates = await EvaluateRouteTargetsAsync(flow, bom, cancellationToken).ConfigureAwait(false);
        var availability = new Dictionary<PalletRoute, bool>
        {
            [PalletRoute.Upper] = candidates.ContainsKey(PalletRoute.Upper),
            [PalletRoute.Lower] = candidates.ContainsKey(PalletRoute.Lower),
            [PalletRoute.Manual] = true,
        };
        var decision = Routing.Evaluate(policy, availability);
        if (decision is not RoutingDecisionOutcome.Decided decided)
        {
            // 策略未配置或无可用层 → 记录阻断原因，同时按旁路防死锁准则写回 1 (下层人工区) 放行，杜绝输送线卡死。
            var notRoutable = (RoutingDecisionOutcome.NotRoutable)decision;
            var expectedBlockedVersion = flow.Version;
            flow.Block(
                notRoutable.Code == "RouteDomainUnavailable" ? LabelBlockReason.RouteDomainUnavailable : LabelBlockReason.RoutePolicyUnconfigured,
                notRoutable.Reason,
                UtcNow());
            var blockedResultSeq = await inspectionRepository.CommitRouteDecisionAsync(flow, expectedBlockedVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.RequiresDispatch(
                WriteRoutingResultPlan(command, blockedResultSeq, PalletRoute.Manual, flow.Id, notRoutable.Code, bom));
        }

        var expectedVersion = flow.Version;
        flow.ApplyRouteDecision(decided.Route, policy!.PolicyVersion, UtcNow(), candidates.GetValueOrDefault(decided.Route)?.Id);
        var resultSeq = await inspectionRepository.CommitRouteDecisionAsync(flow, expectedVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.RequiresDispatch(
            WriteRoutingResultPlan(command, resultSeq, decided.Route, flow.Id, null, bom));
    }

    // 物理分流完成证据（RTE-005）：证据路由与判定路由一致才提交 Routed 终态。
    private async ValueTask<CommandExecutionResult> HandleRoutingCompletionEvidenceAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.RoutingDone, intent.Seq, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        if (!TryParseRoute(intent.Decision, out var physicalRoute))
        {
            await inspectionRepository.TryCommitRoutingCompletionAsync(
                null,
                null,
                BuildEvent(InspectionEventKinds.OrphanRoutingEvidence, intent.Seq, intent.Barcode,
                    "InvalidRoutingDecision",
                    $"PLC routing done evidence seq {intent.Seq} carries route '{intent.Decision}'."),
                intent.Seq,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        BarcodeLabel? flow = null;
        if (!string.IsNullOrWhiteSpace(intent.Barcode))
        {
            var barcode = intent.Barcode.Trim();
            var candidate = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false);
            if (candidate is null)
            {
                await inspectionRepository.TryCommitRoutingCompletionAsync(
                    null,
                    null,
                    BuildEvent(InspectionEventKinds.OrphanRoutingEvidence, intent.Seq, barcode,
                        "OrphanRoutingEvidence",
                        $"PLC routing done evidence seq {intent.Seq} references non-existent barcode '{barcode}'."),
                    intent.Seq,
                    NextCursor(),
                    cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }
            if (candidate.LineStage != LinePassStage.RouteCommitted)
            {
                await inspectionRepository.TryCommitRoutingCompletionAsync(
                    null,
                    null,
                    BuildEvent(InspectionEventKinds.OrphanRoutingEvidence, intent.Seq, barcode,
                        "OrphanRoutingEvidence",
                        $"PLC routing done evidence seq {intent.Seq} expects BarcodeLabel '{barcode}' in RouteCommitted stage, but found {candidate.LineStage}."),
                    intent.Seq,
                    NextCursor(),
                    cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }
            flow = candidate;
        }
        else
        {
            flow = await inspectionRepository.FindMatchingBarcodeLabelForRoutingCompletionAsync(null, physicalRoute, cancellationToken).ConfigureAwait(false);
        }

        if (flow is null)
        {
            await inspectionRepository.TryCommitRoutingCompletionAsync(
                null,
                null,
                BuildEvent(InspectionEventKinds.OrphanRoutingEvidence, intent.Seq, null,
                    "OrphanRoutingEvidence",
                    $"PLC routing done evidence seq {intent.Seq} has no RouteCommitted BarcodeLabel."),
                intent.Seq,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        var expectedVersion = flow.Version;
        flow.CompleteRouting(physicalRoute, intent.Seq, UtcNow());
        await inspectionRepository.TryCommitRoutingCompletionAsync(
            flow,
            expectedVersion,
            null,
            intent.Seq,
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    // 抓取点到位（PLZ-001/002/004 + ROB-001/002）：身份命中 Routed 流程、区域映射一致、Robot 空闲才创建 Pick 任务。
    private async ValueTask<CommandExecutionResult> HandlePickRequestAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.PickRequest, intent.Seq, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        var barcode = intent.Barcode?.Trim();
        var area = TryParseRoute(intent.Area, out var parsedArea) ? parsedArea : (PalletRoute?)null;
        var flow = string.IsNullOrEmpty(barcode)
            ? null
            : await inspectionRepository.FindBarcodeLabelAsync(barcode!, cancellationToken).ConfigureAwait(false);
        if (flow is null || flow.LineStage != LinePassStage.Routed || area is null || flow.Route != area)
        {
            return await RejectPickRequestAsync(
                command,
                intent.Seq,
                barcode,
                flow is null
                    ? "PickIdentityMismatch: pick station barcode has no Routed BarcodeLabel."
                    : area is null || flow!.Route != area
                        ? $"RouteDomainViolation: pick area {intent.Area} does not match the committed route {flow!.Route}."
                        : $"PickIdentityMismatch: BarcodeLabel '{flow.Id}' is in stage {flow.LineStage}.",
                cancellationToken).ConfigureAwait(false);
        }
        var robotId = area == PalletRoute.Upper ? "Robot1" : "Robot2";
        if (await inspectionRepository.HasUnfinishedTaskForRobotAsync(robotId, cancellationToken).ConfigureAwait(false))
        {
            var busyEvent = BuildEvent(
                InspectionEventKinds.RobotBusy, intent.Seq, flow.Id, "RobotBusy",
                $"Robot '{robotId}' still has an unfinished task; new pick is rejected (PLZ-004).");
            await inspectionRepository.TryCommitRoutingRejectionAsync(busyEvent, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        var expectedFlowVersion = flow.Version;
        flow.BeginPicking(UtcNow());

        var baseline = calibrationRepository != null
            ? await calibrationRepository.GetPickBaselineAsync(area.Value, cancellationToken).ConfigureAwait(false)
            : null;

        var pickCoord = baseline != null
            ? baseline.Coordinates
            : (area.Value == PalletRoute.Upper
                ? new SpatialPoint4D(1200m, 300m, 850m, 0m)
                : new SpatialPoint4D(1200m, -300m, 850m, 0m));

        var suctionCups = flow.DecideSuctionCups();
        var task = PickTask.Create(
            Guid.NewGuid(),
            flow.Id,
            area.Value,
            robotId,
            intent.Seq,
            pickCoord,
            suctionCups,
            UtcNow());
        var taskSeq = await inspectionRepository.TryCommitPickRequestAsync(task, flow, expectedFlowVersion, intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false);
        if (taskSeq == 0)
        {
            return CommandExecutionResult.Completed();
        }
        return CommandExecutionResult.RequiresDispatch(WritePickTaskPlan(command, task, taskSeq));
    }

    // PLC 受理 Pick 任务（PLZ-003）：本地进入 Executing。
    private async ValueTask<CommandExecutionResult> HandlePickAcceptedAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (intent.RobotTaskId is null && await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.PickAccepted, intent.Seq, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        var area = TryParseRoute(intent.Area, out var parsedArea) ? parsedArea : (PalletRoute?)null;
        var robotId = area == PalletRoute.Upper ? "Robot1" : area == PalletRoute.Lower ? "Robot2" : string.Empty;
        var task = string.IsNullOrEmpty(robotId)
            ? null
            : await inspectionRepository.FindActivePickTaskForRobotAsync(robotId, cancellationToken).ConfigureAwait(false);
        if (intent.RobotTaskId is Guid reportedTask && reportedTask != task?.Id)
        {
            return CommandExecutionResult.Completed();
        }
        if (string.IsNullOrEmpty(robotId) || task is null)
        {
            await inspectionRepository.TryCommitRoutingCompletionAsync(
                null, null,
                BuildEvent(InspectionEventKinds.OrphanRobotAccepted, intent.Seq, null,
                    "OrphanRobotAccepted", $"Pick accepted seq {intent.Seq} has no matching Submitted PickTask."),
                intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        var expectedVersion = task.Version;
        if (task.Status == RobotTaskStatus.Submitted)
        {
            task.MarkExecuting(UtcNow());
            await inspectionRepository.UpdatePickTaskAsync(task, expectedVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        }
        return CommandExecutionResult.Completed();
    }

    // Pick 完成证据（PLZ-004）：Ok → HeldByRobot + 立即重规划放箱；Fail → 任务 Failed + 流程阻断。
    private async ValueTask<CommandExecutionResult> HandlePickDoneAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (intent.RobotTaskId is null && await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.PickDone, intent.Seq, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        var area = TryParseRoute(intent.Area, out var parsedArea) ? parsedArea : (PalletRoute?)null;
        var robotId = area == PalletRoute.Upper ? "Robot1" : area == PalletRoute.Lower ? "Robot2" : string.Empty;
        var task = string.IsNullOrEmpty(robotId)
            ? null
            : await inspectionRepository.FindActivePickTaskForRobotAsync(robotId, cancellationToken).ConfigureAwait(false);
        if (intent.RobotTaskId is Guid reportedTask && reportedTask != task?.Id)
        {
            return CommandExecutionResult.Completed();
        }
        if (string.IsNullOrEmpty(robotId) || task is null)
        {
            await inspectionRepository.TryCommitRoutingCompletionAsync(
                null, null,
                BuildEvent(InspectionEventKinds.OrphanRobotDone, intent.Seq, null,
                    "OrphanRobotDone", $"Pick done seq {intent.Seq} has no matching active PickTask."),
                intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        var flow = await inspectionRepository.FindBarcodeLabelAsync(task.Barcode, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("BoxFlowNotFound", $"PickTask '{task.Id}' references missing BarcodeLabel '{task.Barcode}'.");
        var expectedTaskVersion = task.Version;
        var expectedFlowVersion = flow.Version;
        if (!string.Equals(intent.Decision, "Ok", StringComparison.OrdinalIgnoreCase))
        {
            task.MarkFailed($"PLC reported pick failure (seq {intent.Seq}: {intent.Decision}).", UtcNow());
            flow.Block(LabelBlockReason.PickFailed, task.FailureDetail, UtcNow());
            await inspectionRepository.TryCommitPickFailureAsync(
                task, expectedTaskVersion, flow, expectedFlowVersion,
                task.FailureDetail ?? "pick failed", intent.RobotTaskId.HasValue ? 0 : intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        task.MarkDone(UtcNow());
        flow.MarkHeldByRobot(UtcNow());
        await inspectionRepository.UpdatePickTaskAsync(task, expectedTaskVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        await inspectionRepository.UpdateBarcodeLabelSimpleAsync(flow, expectedFlowVersion, NextCursor(), cancellationToken).ConfigureAwait(false);

        // Place 前重规划（PLZ-005）：基于最新工位占用与固定区域层映射选择目标。
        var stations = await productionRepository.ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
        var inFlight = await ReadInFlightAsync(cancellationToken).ConfigureAwait(false);
        var target = _stationAllocator.SelectTarget(area!.Value, flow, stations, inFlight, CanEnter);
        if (target is null)
        {
            await inspectionRepository.TryCommitRoutingCompletionAsync(
                null, null,
                BuildEvent(InspectionEventKinds.PlaceTargetUnavailable, intent.Seq, flow.Id,
                    "PlaceTargetUnavailable",
                    $"No available placement for {area} after pick; BarcodeLabel stays HeldByRobot for recovery replanning."),
                intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        var openingCycle = target.State == PalletStationState.Empty;
        var stationVersion = target.StateVersion;
        var recipe = flow.Recipe!;
        if (openingCycle)
        {
            var materialCode = flow.FinishedMaterialCode!;
            var material = materialRepository is null ? null :
                await materialRepository.FindByCodeAsync(materialCode, cancellationToken).ConfigureAwait(false);
            target.StartCycle(Guid.NewGuid(), recipe, new PalletCycleMaterial(material?.Id, materialCode, flow.FinishedMaterialName ?? material?.Name),
                command.ActorUserId, UtcNow(), stationVersion);
        }
        var cycle = target.CurrentCycle!;
        var position = cycle.Recipe.Positions.OrderBy(item => item.GlobalSequence)
            .First(candidate => cycle.Placements.All(placement => placement.GlobalSequence != candidate.GlobalSequence));
        var stationCalib = calibrationRepository != null
            ? await calibrationRepository.GetByStationAsync(target.Id, cancellationToken).ConfigureAwait(false)
            : null;
        var origin = stationCalib?.Origin ?? new StationOrigin(0m, 0m, 0m, 0m);
        var kinematics = PalletKinematics.CalculatePlacement(origin, position, PalletKinematics.DefaultSafeDeltaZ);
        var suctionCups = task.SuctionCups;
        var totalLayers = flow.Recipe?.LayerCount ?? 0;
        var totalBoxes = flow.Recipe?.TotalBoxes ?? 0;

        var placeTask = PlaceTask.Create(
            Guid.NewGuid(),
            flow.Id,
            area.Value,
            robotId,
            target.Id,
            target.Configuration.RouteDomain,
            position,
            kinematics.PrePlaceCoord,
            kinematics.TargetCoord,
            suctionCups,
            UtcNow(),
            target.Id,
            totalLayers,
            totalBoxes);
        var heldFlow = (await inspectionRepository.FindBarcodeLabelAsync(flow.Id, cancellationToken).ConfigureAwait(false))!;
        var placeExpectedFlowVersion = heldFlow.Version;
        heldFlow.BeginPlacing(UtcNow(), target.Id);
        var placeTaskSeq = await inspectionRepository.TryCommitPlaceTaskAsync(
            placeTask, heldFlow, placeExpectedFlowVersion, intent.RobotTaskId.HasValue ? 0 : intent.Seq, NextCursor(), cancellationToken,
            openingCycle ? new PlaceTaskCycleStart(target, stationVersion, NextCursor()) : null).ConfigureAwait(false);
        if (placeTaskSeq == 0)
        {
            return CommandExecutionResult.Completed();
        }
        if (openingCycle && stationMatrixSynchronizer is not null)
        {
            stationMatrixSynchronizer.EnqueueStation(target);
        }
        return CommandExecutionResult.RequiresDispatch(WritePlaceTaskPlan(command, placeTask, placeTaskSeq));
    }

    // PLC 受理 Place 任务（PLZ-003）。
    private async ValueTask<CommandExecutionResult> HandlePlaceAcceptedAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (intent.RobotTaskId is null && await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.PlaceAccepted, intent.Seq, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        var area = TryParseRoute(intent.Area, out var parsedArea) ? parsedArea : (PalletRoute?)null;
        var robotId = area == PalletRoute.Upper ? "Robot1" : area == PalletRoute.Lower ? "Robot2" : string.Empty;
        var task = string.IsNullOrEmpty(robotId)
            ? null
            : await inspectionRepository.FindActivePlaceTaskForRobotAsync(robotId, cancellationToken).ConfigureAwait(false);
        if (intent.RobotTaskId is Guid reportedTask && reportedTask != task?.Id)
        {
            return CommandExecutionResult.Completed();
        }
        if (string.IsNullOrEmpty(robotId) || task is null)
        {
            await inspectionRepository.TryCommitRoutingCompletionAsync(
                null, null,
                BuildEvent(InspectionEventKinds.OrphanRobotAccepted, intent.Seq, null,
                    "OrphanRobotAccepted", $"Place accepted seq {intent.Seq} has no matching Submitted PlaceTask."),
                intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        var expectedVersion = task.Version;
        if (task.Status == RobotTaskStatus.Submitted)
        {
            task.MarkExecuting(UtcNow());
            await inspectionRepository.UpdatePlaceTaskAsync(task, expectedVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        }
        return CommandExecutionResult.Completed();
    }

    // Place 完成证据（PLZ-007/008）：Ok → 原子码放提交；Fail → 任务 Failed + 流程阻断。
    private async ValueTask<CommandExecutionResult> HandlePlaceDoneAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (intent.RobotTaskId is null && await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.PlaceDone, intent.Seq, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        var area = TryParseRoute(intent.Area, out var parsedArea) ? parsedArea : (PalletRoute?)null;
        var robotId = area == PalletRoute.Upper ? "Robot1" : area == PalletRoute.Lower ? "Robot2" : string.Empty;
        var task = string.IsNullOrEmpty(robotId)
            ? null
            : await inspectionRepository.FindActivePlaceTaskForRobotAsync(robotId, cancellationToken).ConfigureAwait(false);
        if (intent.RobotTaskId is Guid reportedTask && reportedTask != task?.Id)
        {
            return CommandExecutionResult.Completed();
        }
        if (string.IsNullOrEmpty(robotId) || task is null)
        {
            await inspectionRepository.TryCommitRoutingCompletionAsync(
                null, null,
                BuildEvent(InspectionEventKinds.OrphanRobotDone, intent.Seq, null,
                    "OrphanRobotDone", $"Place done seq {intent.Seq} has no matching active PlaceTask."),
                intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        var flow = await inspectionRepository.FindBarcodeLabelAsync(task.Barcode, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("BoxFlowNotFound", $"PlaceTask '{task.Id}' references missing BarcodeLabel '{task.Barcode}'.");
        var expectedTaskVersion = task.Version;
        var expectedFlowVersion = flow.Version;
        if (!string.Equals(intent.Decision, "Ok", StringComparison.OrdinalIgnoreCase))
        {
            task.MarkFailed($"PLC reported place failure (seq {intent.Seq}: {intent.Decision}).", UtcNow());
            flow.Block(LabelBlockReason.PlaceFailed, task.FailureDetail, UtcNow());
            await inspectionRepository.TryCommitPlaceFailureAsync(
                task, expectedTaskVersion, flow, expectedFlowVersion,
                task.FailureDetail ?? "place failed", intent.RobotTaskId.HasValue ? 0 : intent.Seq, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        // 原子码放提交（PLZ-007）：基于最新工位状态执行 RecordPlacement（含满托迁移与位置唯一性）。
        var station = await productionRepository.FindPalletStationAsync(task.PalletStationId, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("PalletStationNotFound", $"PalletStation '{task.PalletStationId}' was not found.");
        var expectedStationVersion = station.StateVersion;
        // Place Done 成功证据：任务进入 Done 终态（PLZ-004），否则机器人永久占用（PLZ-003/004）。
        task.MarkDone(UtcNow());
        station.RecordPlacement(task.GlobalSequence, UtcNow(), expectedStationVersion);
        // PLZ-007：码放事实与流程终点同事务落库，BarcodeLabel 进入 Placed 终态。
        flow.MarkPlaced(UtcNow());
        var placed = await inspectionRepository.TryCommitPlaceDoneAsync(
            task, expectedTaskVersion,
            station, expectedStationVersion,
            flow, expectedFlowVersion,
            intent.RobotTaskId.HasValue ? 0 : intent.Seq, NextCursor(), NextCursor(), cancellationToken).ConfigureAwait(false);

        if (placed && stationMatrixSynchronizer is not null)
        {
            stationMatrixSynchronizer.EnqueueStation(station);
        }

        return placed ? CommandExecutionResult.Completed() : CommandExecutionResult.Completed();
    }

    private bool CanEnter(PalletStation station) =>
        PalletStationIndexMap.TryGetIndex(station.Id, out var index) && station.Configuration.PlcIndex == index &&
        (forkliftSafetyService?.CanRobotEnterStation(station.Id) ?? true);

    private async ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightAsync(CancellationToken cancellationToken) =>
        await inspectionRepository.ReadInFlightBarcodeLabelsAsync(cancellationToken).ConfigureAwait(false);
    private ProductionSideEffectPlan WritePickTaskPlan(
        ProductionCommand command,
        PickTask task,
        long taskSeq) => Plan(
        command,
        "Inspection.PickTaskWriteback",
        PlcDeviceId,
        "PalletizerRobot.V1:Operation.WritePickTask",
        JsonSerializer.Serialize(new
        {
            taskId = task.Id,
            taskSeq,
            barcode = task.Barcode,
            area = task.Area.ToString(),
            pickCoordX = task.PickCoordX,
            pickCoordY = task.PickCoordY,
            pickCoordZ = task.PickCoordZ,
            pickCoordR = task.PickCoordR,
            suctionCups = task.SuctionCups,
        }, JsonOptions));

    private ProductionSideEffectPlan WritePlaceTaskPlan(
        ProductionCommand command,
        PlaceTask task,
        long taskSeq) => Plan(
        command,
        "Inspection.PlaceTaskWriteback",
        PlcDeviceId,
        "PalletizerRobot.V1:Operation.WritePlaceTask",
        JsonSerializer.Serialize(new
        {
            taskId = task.Id,
            taskSeq,
            barcode = task.Barcode,
            stationId = task.PalletStationId,
            palletCode = task.PalletCode ?? task.PalletStationId,
            placementId = task.PlacementId,
            route = task.Area.ToString(),
            prePlaceCoordX = task.PrePlaceCoordX,
            prePlaceCoordY = task.PrePlaceCoordY,
            prePlaceCoordZ = task.PrePlaceCoordZ,
            prePlaceCoordR = task.PrePlaceCoordR,
            targetCoordX = task.TargetCoordX,
            targetCoordY = task.TargetCoordY,
            targetCoordZ = task.TargetCoordZ,
            targetCoordR = task.TargetCoordR,
            targetLayer = task.TargetLayer,
            targetBox = task.TargetBox,
            totalLayers = task.TotalLayers,
            totalBoxes = task.TotalBoxes,
            suctionCups = task.SuctionCups,
        }, JsonOptions));

    private async ValueTask<CommandExecutionResult> RejectPickRequestAsync(
        ProductionCommand command,
        long seq,
        string? barcode,
        string detail,
        CancellationToken cancellationToken)
    {
        var rejection = await inspectionRepository.TryCommitRoutingRejectionAsync(
            BuildEvent(InspectionEventKinds.PickIdentityMismatch, seq, barcode, "PickIdentityMismatch", detail),
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        if (!rejection.Committed)
        {
            return CommandExecutionResult.Completed();
        }
        return CommandExecutionResult.RequiresDispatch(WritePickRejectPlan(command, rejection.ResultSeq, detail));
    }

    private ProductionSideEffectPlan WritePickRejectPlan(
        ProductionCommand command,
        long resultSeq,
        string detail) => Plan(
        command,
        "Inspection.PickTaskWriteback",
        PlcDeviceId,
        "PlcHandshake.V1:Operation.WritePickTask",
        JsonSerializer.Serialize(new
        {
            resultSeq,
            rejectReason = detail,
        }, JsonOptions));

    private async ValueTask<CommandExecutionResult> RejectRoutingRequestAsync(
        ProductionCommand command,
        long seq,
        string? barcode,
        string detail,
        CancellationToken cancellationToken)
    {
        var rejection = await inspectionRepository.TryCommitRoutingRejectionAsync(
            BuildEvent(InspectionEventKinds.RouteIdentityMismatch, seq, barcode, "RouteIdentityMismatch", detail),
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        if (!rejection.Committed)
        {
            return CommandExecutionResult.Completed();
        }
        return CommandExecutionResult.RequiresDispatch(
            WriteRoutingResultPlan(command, rejection.ResultSeq, PalletRoute.Manual, null, "RouteIdentityMismatch"));
    }

    private async ValueTask<CommandExecutionResult> RejectRoutingAsync(
        ProductionCommand command,
        long seq,
        BarcodeLabel flow,
        string eventKind,
        string code,
        string detail,
        CancellationToken cancellationToken)
    {
        var rejection = await inspectionRepository.TryCommitRoutingRejectionAsync(
            BuildEvent(eventKind, seq, flow.Id, code, detail),
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        if (!rejection.Committed)
        {
            return CommandExecutionResult.Completed();
        }
        return CommandExecutionResult.RequiresDispatch(
            WriteRoutingResultPlan(command, rejection.ResultSeq, PalletRoute.Manual,
                IsConveyorHandshake ? null : flow.Id, code));
    }

    /// <summary>
    /// 执行域可用性由工位配置、物理联锁和预占容量共同确定。
    /// 精准感知工位实际空位、叉车安全离线状态并扣除在途已分流箱数（inFlightRoutedCount），杜绝高频超卖与空中夹箱死锁；
    /// 若纸箱处于 Pending（未绑定物料）或无配方，或者 20 个托盘工位均无匹配可用容量，自动回退 Manual 旁路溢流防死锁。
    /// </summary>
    private async ValueTask<Dictionary<PalletRoute, PalletStation>> EvaluateRouteTargetsAsync(
        BarcodeLabel flow, ResolvedMaterialBom? bom, CancellationToken cancellationToken)
    {
        var targets = new Dictionary<PalletRoute, PalletStation>();
        var recipe = flow.Recipe;
        if (string.Equals(flow.MaterialBindingStatus, "Pending", StringComparison.OrdinalIgnoreCase) || recipe is null)
        {
            return targets;
        }

        // 现场只使用生效 BOM 箱规回写。箱规与机器人使用的固化几何不一致时走人工。
        if (IsConveyorHandshake &&
            (bom is not { PackagingLengthMm: > 0, PackagingWidthMm: > 0, PackagingHeightMm: > 0 }
                || bom.PackagingMaterialId != recipe.PackagingMaterialId
                || bom.PackagingLengthMm != recipe.PackagingMaterialLengthMm
                || bom.PackagingWidthMm != recipe.PackagingMaterialWidthMm
                || bom.PackagingHeightMm != recipe.PackagingMaterialHeightMm))
        {
            return targets;
        }
        var stations = await productionRepository.ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
        var inFlight = await ReadInFlightAsync(cancellationToken).ConfigureAwait(false);
        foreach (var route in new[] { PalletRoute.Upper, PalletRoute.Lower })
        {
            if (_stationAllocator.EvaluateAndReserve(route, flow, stations, inFlight, CanEnter) is { } target)
            {
                targets.Add(route, target);
            }
        }
        return targets;
    }

    private bool IsConveyorHandshake =>
        string.Equals(PlcDeviceId, runtimeOptions.Value.ConveyorDeviceId, StringComparison.OrdinalIgnoreCase);

    private ProductionSideEffectPlan WriteRoutingResultPlan(
        ProductionCommand command,
        long resultSeq,
        PalletRoute? route,
        string? barcode,
        string? rejectReason,
        ResolvedMaterialBom? bom = null) => Plan(
        command,
        "Inspection.RouteWriteback",
        PlcDeviceId,
        "PlcHandshake.V1:Operation.WriteRoutingResult",
        JsonSerializer.Serialize(new
        {
            resultSeq,
            route = route?.ToString() ?? string.Empty,
            destinationCode = route == PalletRoute.Upper ? (short)2 : (short)1,
            barcode = barcode ?? string.Empty,
            rejectReason = rejectReason ?? string.Empty,
            boxLengthMm = bom?.PackagingLengthMm,
            boxWidthMm = bom?.PackagingWidthMm,
            boxHeightMm = bom?.PackagingHeightMm,
        }, JsonOptions));

    private static bool TryParseRoute(string? decision, out PalletRoute route)
    {
        if (string.Equals(decision, PalletRoute.Upper.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            route = PalletRoute.Upper;
            return true;
        }
        if (string.Equals(decision, PalletRoute.Lower.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            route = PalletRoute.Lower;
            return true;
        }
        if (string.Equals(decision, PalletRoute.Manual.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            route = PalletRoute.Manual;
            return true;
        }
        route = default;
        return false;
    }

    private async ValueTask<CommandExecutionResult> RejectQrAsync(
        ProductionCommand command,
        string eventKind,
        long seq,
        string code,
        string detail,
        CancellationToken cancellationToken)
    {
        interactionLogger?.Log(
            CameraDeviceId,
            DeviceInteractionType.TriggerRead,
            InteractionDirection.Internal,
            InteractionStatus.Failed,
            stationId: "3011",
            payloadSummary: JsonSerializer.Serialize(new { eventKind, code, seq }, JsonOptions),
            detail: $"3011 扫码业务拒绝 [{code}]: {detail}");
        var rejection = await inspectionRepository.TryCommitQrRejectionAsync(
            BuildEvent(eventKind, seq, null, code, detail),
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        if (!rejection.Committed)
        {
            // 同一 Seq 的拒绝已存在：不重复产生业务效果；重启后的重放由恢复路径处置。
            return CommandExecutionResult.Completed();
        }
        return CommandExecutionResult.RequiresDispatch(
            WriteQrResultPlan(command, rejection.ResultSeq, "NoRead", code, isSuccess: false, grossWeight: 0.0, netWeight: 0.0));
    }

    private async ValueTask<CommandExecutionResult> RejectScaleRequestAsync(
        ProductionCommand command,
        long seq,
        string? barcode,
        string detail,
        CancellationToken cancellationToken)
    {
        var commissioningPass = await IsScaleCommissioningPassEnabledAsync(cancellationToken).ConfigureAwait(false);
        interactionLogger?.Log(
            ScaleDeviceId,
            DeviceInteractionType.ScaleAcquire,
            InteractionDirection.Internal,
            InteractionStatus.Failed,
            stationId: "3012",
            correlationId: string.IsNullOrWhiteSpace(barcode) ? null : barcode,
            payloadSummary: $"{{\"seq\":{seq}}}",
            detail: $"3012 称重请求被拒绝: {detail}");
        var rejection = await inspectionRepository.TryCommitScaleRejectionAsync(
            BuildEvent(InspectionEventKinds.ScaleIdentityMismatch, seq, barcode, "IdentityMismatch", detail),
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        if (!rejection.Committed)
        {
            return CommandExecutionResult.Completed();
        }
        return CommandExecutionResult.RequiresDispatch(
            WriteWeightResultPlan(command, rejection.ResultSeq, commissioningPass ? WeightVerdict.Continue : WeightVerdict.Ng,
                commissioningPass ? $"调试放行：{detail}" : detail, 0.0, 0.0, barcode));
    }

    private async ValueTask<bool> IsScaleCommissioningPassEnabledAsync(CancellationToken cancellationToken) =>
        IsConveyorHandshake && configReader is not null &&
        await configReader.GetValueAsync<bool>("process.weight.commissioningPass", cancellationToken).ConfigureAwait(false) == true;

    private ProductionSideEffectPlan WriteQrResultPlan(
        ProductionCommand command,
        long resultSeq,
        string? barcode,
        string? rejectReason,
        bool isSuccess = true,
        double? grossWeight = null,
        double? netWeight = null) => Plan(
        command,
        "Inspection.QrWriteback",
        PlcDeviceId,
        "PlcHandshake.V1:Operation.WriteQrResult",
        JsonSerializer.Serialize(new
        {
            resultSeq,
            barcode = barcode ?? string.Empty,
            rejectReason = rejectReason ?? string.Empty,
            success = isSuccess,
            grossWeight = grossWeight ?? 0.0,
            netWeight = netWeight ?? 0.0,
        }, JsonOptions));

    private ProductionSideEffectPlan WriteWeightResultPlan(
        ProductionCommand command,
        long resultSeq,
        WeightVerdict decision,
        string reason,
        double? grossWeight = null,
        double? netWeight = null,
        string? barcode = null) => Plan(
        command,
        "Inspection.WeightWriteback",
        PlcDeviceId,
        "PlcHandshake.V1:Operation.WriteWeightResult",
        JsonSerializer.Serialize(new
        {
            resultSeq,
            decision = decision.ToString(),
            reason,
            grossWeight,
            netWeight,
            barcode = barcode ?? string.Empty,
        }, JsonOptions));

    private ProductionSideEffectPlan Plan(
        ProductionCommand command,
        string intentType,
        string deviceId,
        string operationKey,
        string payloadJson) => new(
        new ProductionIntent(Guid.NewGuid(), command.Id, intentType, payloadJson, UtcNow()),
        new DeviceSideEffectIntent(
            Guid.NewGuid(),
            command.Id,
            deviceId,
            operationKey,
            payloadJson,
            $"inspection:{command.Id:N}",
            UtcNow()));

    private InspectionEvent BuildEvent(string kind, long seq, string? barcode, string code, string detail) =>
        new(Guid.NewGuid(), kind, seq, barcode, code, detail, UtcNow());

    private RuntimeEventCursor NextCursor()
    {
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        return new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
    }

    private DateTimeOffset UtcNow() => timeProvider.GetUtcNow();

    private static DeviceQuality ParseQuality(string? quality) =>
        Enum.TryParse<DeviceQuality>(quality, ignoreCase: true, out var parsed)
            ? parsed
            : DeviceQuality.Unknown;

    private static DeviceFreshness ParseFreshness(string? freshness) =>
        Enum.TryParse<DeviceFreshness>(freshness, ignoreCase: true, out var parsed)
            ? parsed
            : DeviceFreshness.Unknown;

    private static bool TryParseDecision(string? decision, out WeightVerdict verdict)
    {
        if (string.Equals(decision, WeightVerdict.Continue.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            verdict = WeightVerdict.Continue;
            return true;
        }
        if (string.Equals(decision, WeightVerdict.Ng.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            verdict = WeightVerdict.Ng;
            return true;
        }
        verdict = default;
        return false;
    }
}
