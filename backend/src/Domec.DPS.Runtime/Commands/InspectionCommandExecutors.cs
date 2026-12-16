using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Common;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Pallets;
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

    internal string RobotFor(PalletRoute area)
    {
        var first = string.IsNullOrWhiteSpace(RobotDeviceId) ? PlcDeviceId : RobotDeviceId;
        return area == PalletRoute.Lower && !string.IsNullOrWhiteSpace(Robot2DeviceId) ? Robot2DeviceId : first;
    }

    /// <summary>握手补偿重试间隔（默认 5 秒；测试可通过内部对象初始化缩短以验证多次预算）。</summary>
    internal TimeSpan HandshakeRetryInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>抓取位周期对账 tick 间隔（默认 1 秒；测试可缩短以验证同 Worker 多箱隔离）。</summary>
    internal TimeSpan PickRetryTickInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>输送线设备身份（默认 CONVEYOR-01，对应 ConveyorProfile 挂载点位）。</summary>
    public string ConveyorDeviceId { get; set; } = "CONVEYOR-01";

    /// <summary>称重示值缩放系数（默认 1.0m，现场根据传感器精度/标定配置，如 0.001 对应克转千克）。</summary>
    public decimal ScaleWeightFactor { get; set; } = 1.0m;

    public PalletizerWorkAreaOptions? UpperPalletizerWorkArea { get; set; }

    public PalletizerWorkAreaOptions? LowerPalletizerWorkArea { get; set; }

    internal PalletizerWorkAreaOptions WorkAreaFor(PalletRoute area) =>
        (area == PalletRoute.Upper ? UpperPalletizerWorkArea : LowerPalletizerWorkArea) ?? new();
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
    IPalletStationAllocator? stationAllocator = null,
    IPalletRepository? palletRepository = null,
    IRecoveryRepository? recoveryRepository = null) : ISingleWriterCommandExecutor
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

            return intent.Kind switch
            {
                InspectionSignalKinds.ConveyorReset => await HandleConveyorResetAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.QrRequest => await HandleQrRequestAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.QrResult => await HandleQrResultAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.ScaleRequest => await HandleScaleRequestAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.ScaleResult => await HandleScaleResultAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.CompletionEvidence => await HandleCompletionEvidenceAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.RoutingRequest => await HandleRoutingRequestAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.RoutingResult => await HandleRoutingResultAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.RoutingCompletionEvidence => await HandleRoutingCompletionEvidenceAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.PickRequest => await HandlePickRequestAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.PickArrivalData => await HandlePickArrivalDataAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.PickArrivalAck => await HandlePickArrivalAckAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.PickAccepted => await HandlePickAcceptedAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.PickDone => await HandlePickDoneAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.PickWritebackCompleted or InspectionSignalKinds.PickHandshakeFailed =>
                    await HandlePickWritebackCompletedAsync(intent, command, cancellationToken).ConfigureAwait(false),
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

    // QR 到位请求（INS-001/002）：由 CommandId 保证同周期幂等，触发 CAM-01。
    private ValueTask<CommandExecutionResult> HandleQrRequestAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var payload = JsonSerializer.Serialize(new { qrCycleId = intent.CycleId }, JsonOptions);
        return ValueTask.FromResult(CommandExecutionResult.RequiresDispatch(Plan(
            command,
            "Inspection.QrTrigger",
            CameraDeviceId,
            "CodeReader.V1:Operation.Trigger",
            payload)));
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
                    "InvalidBarcode",
                    $"Parsed barcode is empty or exceeds 128 characters (Length={barcode?.Length ?? 0}).",
                    cancellationToken).ConfigureAwait(false);
            }

            var existing = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                if (existing.Status != LabelStatus.Created && !existing.CanRescanReset)
                {
                    return await RejectQrAsync(
                        command,
                        InspectionEventKinds.QrIdentityDuplicate,
                        "IdentityDuplicate",
                        $"Barcode '{barcode}' already owns a BarcodeLabel in status '{existing.Status}' (Stage: '{existing.LineStage}').",
                        cancellationToken).ConfigureAwait(false);
                }

                // 预建档（Created）首次激活，或未完成码垛（InProgress/Blocked/Ng/Voided）重扫重置
                var expectedVersion = existing.Version;
                var effectiveMaterialCode = string.IsNullOrWhiteSpace(existing.FinishedMaterialCode)
                    ? payload.MaterialCode
                    : existing.FinishedMaterialCode;
                RecipeProductionSnapshot? resolvedRecipe = existing.Recipe;
                string? resolvedMaterialName = null;
                if ((resolvedRecipe is null || string.IsNullOrWhiteSpace(existing.FinishedMaterialName)) &&
                    !string.IsNullOrWhiteSpace(effectiveMaterialCode) &&
                    materialRepository is not null && recipeRepository is not null)
                {
                    var (materialName, materialRecipe) = await LabelMaterialResolver.ResolveAsync(
                        effectiveMaterialCode,
                        null,
                        materialRepository,
                        recipeRepository,
                        cancellationToken,
                        bomRepository).ConfigureAwait(false);
                    resolvedMaterialName = materialName;
                    if (resolvedRecipe is null)
                    {
                        resolvedRecipe = materialRecipe;
                    }
                }
                if (existing.Status == LabelStatus.Created)
                {
                    existing.ActivateFromScan(
                        resolvedRecipe,
                        payload.RawText,
                        UtcNow(),
                        workOrderCode: payload.WorkOrderCode,
                        finishedMaterialCode: effectiveMaterialCode,
                        finishedMaterialName: resolvedMaterialName,
                        grossWeightKg: payload.GrossWeightKg ?? intent.GrossWeightKg,
                        netWeightKg: payload.NetWeightKg ?? intent.NetWeightKg,
                        metadata: payload.Metadata);
                }
                else
                {
                    existing.ResetFromRescan(
                        resolvedRecipe,
                        payload.GrossWeightKg ?? intent.GrossWeightKg,
                        payload.NetWeightKg ?? intent.NetWeightKg,
                        payload.RawText,
                        payload.Metadata,
                        UtcNow(),
                        payload.WorkOrderCode,
                        effectiveMaterialCode,
                        resolvedMaterialName);
                }

                var committedResultSeq = await inspectionRepository.CommitBarcodeLabelIdentityAsync(
                    existing,
                    expectedVersion,
                    NextCursor(),
                    cancellationToken).ConfigureAwait(false);

                if (string.Equals(existing.MaterialBindingStatus, "Pending", StringComparison.OrdinalIgnoreCase) &&
                    mesIntegrationClient is not null && mesEnrichmentQueue is not null)
                {
                    mesEnrichmentQueue.TryEnqueue(new MesEnrichmentItem(
                        barcode,
                        existing.GrossWeightKg,
                        existing.NetWeightKg));
                }

                var resolvedGross = existing.GrossWeightKg ?? payload.GrossWeightKg ?? intent.GrossWeightKg ?? 0m;
                var resolvedNet = existing.NetWeightKg ?? payload.NetWeightKg ?? intent.NetWeightKg ?? 0m;
                interactionLogger?.Log(
                    PlcDeviceId,
                    DeviceInteractionType.TriggerRead,
                    InteractionDirection.Internal,
                    InteractionStatus.Success,
                    stationId: "3011",
                    correlationId: TraceRegistry.FormatTraceId("3011", intent.CycleId ?? Guid.Empty),
                    barcode: existing.Id,
                    payloadSummary: JsonSerializer.Serialize(new
                    {
                        barcode = existing.Id,
                        grossWeightKg = resolvedGross,
                        netWeightKg = resolvedNet,
                        workOrderCode = existing.WorkOrderCode,
                        finishedMaterialCode = existing.FinishedMaterialCode,
                        mode = "existing-activate-or-rescan",
                    }, JsonOptions),
                    detail: $"3011 扫码建档/激活成功: 条码 {existing.Id}，生产单号 {existing.WorkOrderCode ?? "—"}，标称毛重 {resolvedGross} kg，净重 {resolvedNet} kg");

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

            RecipeProductionSnapshot? scannedRecipe = null;
            string? scannedMaterialName = null;
            if (!string.IsNullOrWhiteSpace(payload.MaterialCode) &&
                materialRepository is not null && recipeRepository is not null)
            {
                (scannedMaterialName, scannedRecipe) = await LabelMaterialResolver.ResolveAsync(
                    payload.MaterialCode,
                    null,
                    materialRepository,
                    recipeRepository,
                    cancellationToken,
                    bomRepository).ConfigureAwait(false);
            }

            var label = BarcodeLabel.CreateFromScan(
                barcode,
                scannedRecipe,
                UtcNow(),
                workOrderCode: payload.WorkOrderCode,
                finishedMaterialCode: payload.MaterialCode,
                finishedMaterialName: scannedMaterialName,
                grossWeightKg: grossWeightKg,
                netWeightKg: netWeightKg,
                rawText: payload.RawText,
                producedAt: payload.ProducedAt,
                metadata: payload.Metadata);

            var resultSeq = await inspectionRepository.CommitBarcodeLabelIdentityAsync(
                label,
                expectedExistingVersion: null,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);

            // 仅当载荷未带本地物料编码、物料仍待绑定时才异步投递 MES 富化请求
            if (string.Equals(label.MaterialBindingStatus, "Pending", StringComparison.OrdinalIgnoreCase) &&
                mesIntegrationClient is not null && mesEnrichmentQueue is not null)
            {
                mesEnrichmentQueue.TryEnqueue(new MesEnrichmentItem(
                    barcode,
                    grossWeightKg,
                    netWeightKg));
            }

            interactionLogger?.Log(
                PlcDeviceId,
                DeviceInteractionType.TriggerRead,
                InteractionDirection.Internal,
                InteractionStatus.Success,
                stationId: "3011",
                correlationId: TraceRegistry.FormatTraceId("3011", intent.CycleId ?? Guid.Empty),
                barcode: label.Id,
                payloadSummary: JsonSerializer.Serialize(new
                {
                    barcode = label.Id,
                    grossWeightKg = grossWeightKg ?? 0m,
                    netWeightKg = netWeightKg ?? 0m,
                    workOrderCode = label.WorkOrderCode,
                    finishedMaterialCode = label.FinishedMaterialCode,
                    mode = "new-scan",
                }, JsonOptions),
                detail: $"3011 扫码建档成功: 条码 {label.Id}，生产单号 {label.WorkOrderCode ?? "—"}，标称毛重 {grossWeightKg ?? 0m} kg，净重 {netWeightKg ?? 0m} kg");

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
            string.Equals(flow.MaterialBindingStatus, "Bound", StringComparison.OrdinalIgnoreCase))
        {
            // 已完成物料绑定（含重扫本地绑定）的标签忽略迟到的 MES 富化结果，防止覆盖本地物料/配方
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
        var barcode = intent.Barcode?.Trim();
        var flow = !string.IsNullOrEmpty(barcode)
            ? await inspectionRepository.FindBarcodeLabelAsync(barcode!, cancellationToken).ConfigureAwait(false)
            : null;
        var allowReweigh = IsConveyorHandshake;
        if (flow is null || !flow.CanBeginWeighing(allowReweigh))
        {
            return await RejectScaleRequestAsync(
                command,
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
        var committed = await inspectionRepository.TryCommitScaleRequestAsync(flow, expectedVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        if (!committed)
        {
            return CommandExecutionResult.Completed();
        }
        var payload = JsonSerializer.Serialize(new { barcode = flow.Id, cycleId = intent.CycleId }, JsonOptions);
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
        if (IsConveyorHandshake && flow?.LineStage == LinePassStage.Identified)
        {
            // 重扫已重置箱流。结束尚在等待的旧称重握手，不能修改新一轮的箱码记录。
            return await RejectScaleRequestAsync(command, flow.Id,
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
                correlationId: TraceRegistry.FormatTraceId("3012", intent.CycleId ?? Guid.Empty),
                barcode: string.IsNullOrWhiteSpace(barcode) ? null : barcode,
                detail: "3012 称重结果孤儿丢弃: 未找到处于 Weighing 状态的条码");
            await inspectionRepository.TryCommitCompletionEvidenceAsync(
                null,
                null,
                BuildEvent(InspectionEventKinds.OrphanScaleResult, barcode,
                    "OrphanScaleResult",
                    "Scale result does not match a Weighing BarcodeLabel."),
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
                correlationId: TraceRegistry.FormatTraceId("3012", intent.CycleId ?? Guid.Empty),
                barcode: flow.Id,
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
            correlationId: TraceRegistry.FormatTraceId("3012", intent.CycleId ?? Guid.Empty),
            barcode: flow.Id,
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
        if (!TryParseDecision(intent.Decision, out var physicalVerdict))
        {
            await inspectionRepository.TryCommitCompletionEvidenceAsync(
                null,
                null,
                BuildEvent(InspectionEventKinds.OrphanCompletionEvidence, intent.Barcode,
                    "InvalidCompletionDecision",
                    $"PLC done evidence carries decision '{intent.Decision}'."),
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
                    BuildEvent(InspectionEventKinds.OrphanCompletionEvidence, barcode,
                        "OrphanCompletionEvidence",
                        $"PLC done evidence references non-existent barcode '{barcode}'."),
                    NextCursor(),
                    cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }
            if (candidate.LineStage != LinePassStage.Judged)
            {
                await inspectionRepository.TryCommitCompletionEvidenceAsync(
                    null,
                    null,
                    BuildEvent(InspectionEventKinds.OrphanCompletionEvidence, barcode,
                        "OrphanCompletionEvidence",
                        $"PLC done evidence expects BarcodeLabel '{barcode}' in Judged stage, but found {candidate.LineStage}."),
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
                BuildEvent(InspectionEventKinds.OrphanCompletionEvidence, null,
                    "OrphanCompletionEvidence",
                    "PLC done evidence has no Judged BarcodeLabel."),
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        var expectedVersion = flow.Version;
        flow.CompleteFromEvidence(physicalVerdict, 0, UtcNow());
        await inspectionRepository.TryCommitCompletionEvidenceAsync(
            flow,
            expectedVersion,
            null,
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    // 现场 S2 到位后直接复扫；也可携带条码。
    private async ValueTask<CommandExecutionResult> HandleRoutingRequestAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (IsConveyorHandshake)
        {
            return CommandExecutionResult.RequiresDispatch(Plan(
                command,
                "Inspection.RouteTrigger",
                RoutingCameraDeviceId,
                "CodeReader.V1:Operation.Trigger",
                JsonSerializer.Serialize(new { routingCycleId = intent.CycleId }, JsonOptions)));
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
                barcode,
                flow is null
                    ? "RouteIdentityMismatch: PLC barcode has no active BarcodeLabel."
                    : $"RouteIdentityMismatch: BarcodeLabel '{flow.Id}' is in stage {flow.LineStage} and cannot begin routing.",
                cancellationToken).ConfigureAwait(false);
        }
        if (flow.LineStage == LinePassStage.Routing)
        {
            var retryPayload = JsonSerializer.Serialize(new { routingCycleId = intent.CycleId, barcode = flow.Id }, JsonOptions);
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
        var committed = await inspectionRepository.TryCommitRoutingRequestAsync(flow, expectedVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        if (!committed)
        {
            return CommandExecutionResult.Completed();
        }
        var payload = JsonSerializer.Serialize(new { routingCycleId = intent.CycleId, barcode = flow.Id }, JsonOptions);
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
                        flow, version, NextCursor(), cancellationToken).ConfigureAwait(false))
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
                    barcode, failureCode, usableCode
                        ? "复扫条码未匹配正在流转的标签，请在人工码垛区核对纸箱标签。"
                        : "复扫未取得本轮的有效条码，请在人工码垛区核对标签和相机。"),
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.RequiresDispatch(
                WriteRoutingResultPlan(command, 1, PalletRoute.Manual,
                    IsConveyorHandshake && usableCode ? code : null, failureCode, bom));
        }

        if (!usableCode)
        {
            return await RejectRoutingAsync(
                command,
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
                flow,
                InspectionEventKinds.RouteIdentityMismatch,
                "RouteIdentityMismatch",
                $"RouteIdentityMismatch: CAM-02 Barcode '{code}' does not match BarcodeLabel '{flow.Id}'.",
                cancellationToken).ConfigureAwait(false);
        }

        var policy = await routingPolicyProvider.GetPolicyAsync(cancellationToken).ConfigureAwait(false);
        // 有界重选：工位状态持续变化时禁止无限重试，避免长期占用 Single Writer 并拖住后续命令。
        const int maxRouteReselectionAttempts = 5;
        var reselectionAttempts = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++reselectionAttempts > maxRouteReselectionAttempts)
            {
                // 持续冲突：保留可恢复依据（标签阻断 + 人工旁路放行），不猜测任何自动目标。
                var exhaustedVersion = flow.Version;
                flow.Block(
                    LabelBlockReason.RouteReselectionExhausted,
                    $"纸箱「{flow.Id}」分流时工位状态连续 {maxRouteReselectionAttempts} 次发生变化，已停止自动分流并按人工旁路放行。请核对工位台账、在位托盘与容量后人工处置。",
                    UtcNow());
                var exhaustedSeq = await inspectionRepository
                    .CommitRouteDecisionAsync(flow, exhaustedVersion, NextCursor(), cancellationToken)
                    .ConfigureAwait(false);
                return CommandExecutionResult.RequiresDispatch(
                    WriteRoutingResultPlan(
                        command, exhaustedSeq, PalletRoute.Manual, flow.Id, "RouteReselectionExhausted", bom));
            }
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

            // S2 定托：为空工位当场开单，使「工位号 + 托盘周期」在分流时即成对存在。
            // 否则空工位到持箱后才开周期，期间换托无法被识别，容量预占也无处挂靠。
            var target = candidates.GetValueOrDefault(decided.Route);
            PalletCycleStart? cycleStart = null;
            if (target is { State: PalletStationState.Empty } && flow.Recipe is { } recipe &&
                !string.IsNullOrWhiteSpace(flow.FinishedMaterialCode))
            {
                var materialCode = flow.FinishedMaterialCode!;
                var stationVersion = target.StateVersion;
                var material = materialRepository is null
                    ? null
                    : await materialRepository.FindByCodeAsync(materialCode, cancellationToken).ConfigureAwait(false);
                var now = UtcNow();
                var palletSnapshot = await PalletBindingHelper.ResolveOptionalActivePalletSnapshotAsync(
                    palletRepository, target.Configuration.PalletId, cancellationToken).ConfigureAwait(false);
                var businessDate = now.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                target.StartCycle(
                    Guid.NewGuid(),
                    recipe,
                    new PalletCycleMaterial(material?.Id, materialCode, flow.FinishedMaterialName ?? material?.Name),
                    command.ActorUserId,
                    now,
                    stationVersion,
                    null,
                    businessDate,
                    palletSnapshot);
                cycleStart = new PalletCycleStart(target, stationVersion, NextCursor());
            }

            var expectedVersion = flow.Version;
            flow.ApplyRouteDecision(
                decided.Route,
                policy!.PolicyVersion,
                UtcNow(),
                target?.Id,
                target?.CurrentCycle?.Id);
            long resultSeq;
            try
            {
                resultSeq = await inspectionRepository
                    .CommitRouteDecisionAsync(flow, expectedVersion, NextCursor(), cancellationToken, cycleStart)
                    .ConfigureAwait(false);
            }
            catch (DomainRuleException exception) when (exception.Code == "PalletStationVersionConflict")
            {
                // 原事务已回滚，从数据库刷新标签，再按最新工位和预占重新筛选。
                var current = await inspectionRepository.FindBarcodeLabelAsync(flow.Id, cancellationToken).ConfigureAwait(false);
                if (current?.LineStage != LinePassStage.Routing)
                {
                    return CommandExecutionResult.Completed();
                }
                flow = current;
                continue;
            }
            if (cycleStart is not null)
            {
                stationMatrixSynchronizer?.EnqueueStation(cycleStart.Station);
            }
            return CommandExecutionResult.RequiresDispatch(
                WriteRoutingResultPlan(command, resultSeq, decided.Route, flow.Id, null, bom));
        }
    }

    // 物理分流完成证据（RTE-005）：证据路由与判定路由一致才提交 Routed 终态。
    private async ValueTask<CommandExecutionResult> HandleRoutingCompletionEvidenceAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (!TryParseRoute(intent.Decision, out var physicalRoute))
        {
            await inspectionRepository.TryCommitRoutingCompletionAsync(
                null,
                null,
                BuildEvent(InspectionEventKinds.OrphanRoutingEvidence, intent.Barcode,
                    "InvalidRoutingDecision",
                    $"PLC routing done evidence carries route '{intent.Decision}'."),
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
                    BuildEvent(InspectionEventKinds.OrphanRoutingEvidence, barcode,
                        "OrphanRoutingEvidence",
                        $"PLC routing done evidence references non-existent barcode '{barcode}'."),
                    NextCursor(),
                    cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }
            if (candidate.LineStage != LinePassStage.RouteCommitted)
            {
                await inspectionRepository.TryCommitRoutingCompletionAsync(
                    null,
                    null,
                    BuildEvent(InspectionEventKinds.OrphanRoutingEvidence, barcode,
                        "OrphanRoutingEvidence",
                        $"PLC routing done evidence expects BarcodeLabel '{barcode}' in RouteCommitted stage, but found {candidate.LineStage}."),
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
                BuildEvent(InspectionEventKinds.OrphanRoutingEvidence, null,
                    "OrphanRoutingEvidence",
                    "PLC routing done evidence has no RouteCommitted BarcodeLabel."),
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        var expectedVersion = flow.Version;
        flow.CompleteRouting(physicalRoute, 0, UtcNow());
        await inspectionRepository.TryCommitRoutingCompletionAsync(
            flow,
            expectedVersion,
            null,
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    // 抓取位数据就绪（3028 / 3032）：先落库本轮数据，再由设备侧写 DataAck=true 确认接收。
    // 同工位同周期重放幂等，不覆盖首份数据事实。
    private async ValueTask<CommandExecutionResult> HandlePickArrivalDataAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (intent.CycleId is not Guid cycleId)
        {
            throw new DomainRuleException(
                "InvalidProductionPayload",
                "抓取位数据就绪信号缺少到位周期标识，无法与取料请求汇合，已拒绝本轮数据。");
        }
        if (!TryParseRoute(intent.Area, out var area) || area == PalletRoute.Manual)
        {
            throw new DomainRuleException(
                "InvalidProductionPayload",
                "抓取位数据的执行区无效，请核对输送线抓取位的设备台账。");
        }
        if (string.IsNullOrWhiteSpace(intent.Barcode) || intent.GrossWeightKg is not > 0 || intent.NetWeightKg is not >= 0 ||
            intent.BoxLengthMm is not > 0 || intent.BoxWidthMm is not > 0 || intent.BoxHeightMm is not > 0 ||
            (area == PalletRoute.Lower && intent.ArrivalQualityFlag is not (1 or 2)))
        {
            throw new DomainRuleException("InvalidPickArrivalData",
                "抓取位本轮条码、尺寸、重量或品质数据无效，请核对输送线读数后重新发送。");
        }
        var stationPoint = intent.ConveyorPoint ?? string.Empty;
        var stationId = PalletStationCalibration.PickStationAreas
            .FirstOrDefault(pair => pair.Value == area)
            .Key ?? (area == PalletRoute.Upper ? "3028" : "3032");
        var now = UtcNow();

        // 人工确认重采的收尾：若被替换的阻断周期已被其他重采命令关闭，
        // 或工位已被另一重采命令建立活动周期，则本条迟到/重复的数据回写必须幂等结束，
        // 不得再建立第二个活动周期。
        if (intent.SupersedesCycleId is Guid supersededCheckId)
        {
            var supersededCheck = await inspectionRepository
                .FindArrivalCycleAsync(ArrivalPointKeys.For(stationPoint), supersededCheckId, cancellationToken)
                .ConfigureAwait(false);
            if (supersededCheck is null || supersededCheck.Status != ArrivalCycleStatus.Blocked)
            {
                return CommandExecutionResult.Completed();
            }
            var openCycle = await inspectionRepository.FindOpenArrivalCycleAsync(stationPoint, cancellationToken)
                .ConfigureAwait(false);
            if (openCycle is not null && openCycle.CycleId != cycleId)
            {
                return CommandExecutionResult.Completed();
            }
        }

        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(),
            PlcDeviceId,
            stationPoint,
            stationId,
            area,
            cycleId,
            intent.Barcode,
            intent.GrossWeightKg,
            intent.NetWeightKg,
            intent.BoxLengthMm,
            intent.BoxWidthMm,
            intent.BoxHeightMm,
            intent.ArrivalQualityFlag,
            now);
        var stored = await inspectionRepository.UpsertArrivalDataAsync(cycle, cancellationToken).ConfigureAwait(false);
        if (stored.Status is ArrivalCycleStatus.Blocked or ArrivalCycleStatus.Closed)
        {
            return CommandExecutionResult.Completed();
        }

        // 人工确认重新采集当前到位数据：新周期保存成功后关闭被替换的旧阻断周期，
        // 避免旧周期继续停留在 Blocked 导致界面阻断提示挥之不去。
        if (intent.SupersedesCycleId is Guid supersededCycleId && supersededCycleId != stored.CycleId)
        {
            var superseded = await inspectionRepository
                .FindArrivalCycleAsync(stored.StationPoint, supersededCycleId, cancellationToken)
                .ConfigureAwait(false);
            if (superseded is not null && superseded.Status == ArrivalCycleStatus.Blocked)
            {
                var supersededVersion = superseded.Version;
                superseded.Close(now);
                await inspectionRepository.UpdateArrivalCycleAsync(superseded, supersededVersion, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        // 与 S2 分流分配关联：把本轮数据挂到该箱已锁定的托盘工位与周期上，供取料时复核。
        if (!string.IsNullOrWhiteSpace(stored.Barcode))
        {
            var flow = await inspectionRepository.FindBarcodeLabelAsync(stored.Barcode!, cancellationToken).ConfigureAwait(false);
            if (flow is not null && flow.Route is PalletRoute.Upper or PalletRoute.Lower && flow.Route != area)
            {
                stored.Block(
                    "PickRouteDomainViolation",
                    $"纸箱「{stored.Barcode}」S2 分流至 {flow.Route} 区，但到达了 {stationId} 抓取位，请核对分流与机械手执行域。",
                    now);
                await inspectionRepository.UpdateArrivalCycleAsync(stored, stored.Version - 1, cancellationToken).ConfigureAwait(false);
                return CommandExecutionResult.Completed();
            }
        }

        return PlanArrivalDataAck(command, stored);
    }

    /// <summary>
    /// 重启/重连后补写数据接收确认：数据事实已在库中，但 DataAck 因旧计划被隔离或写入丢失未落到设备。
    /// 只按已保存的到位周期重新生成确认写入，不重新提交本轮数据，也不接受无法核实的数据。
    /// </summary>
    private async ValueTask<CommandExecutionResult> HandlePickArrivalAckAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(intent.ConveyorPoint) || intent.CycleId is not Guid cycleId)
        {
            return CommandExecutionResult.Completed();
        }
        var point = intent.ConveyorPoint;
        if (!point.Contains("3028", StringComparison.Ordinal) && !point.Contains("3032", StringComparison.Ordinal))
        {
            return CommandExecutionResult.Completed();
        }
        var cycle = await inspectionRepository
            .FindArrivalCycleAsync(ArrivalPointKeys.For(point!), cycleId, cancellationToken)
            .ConfigureAwait(false);
        if (cycle is null || !cycle.HasData ||
            cycle.Status is ArrivalCycleStatus.Closed or ArrivalCycleStatus.Blocked)
        {
            return CommandExecutionResult.Completed();
        }
        return PlanArrivalDataAck(command, cycle);
    }

    private CommandExecutionResult PlanArrivalDataAck(ProductionCommand command, ConveyorArrivalCycle cycle) =>
        CommandExecutionResult.RequiresDispatch(Plan(
            command,
            "Conveyor.ArrivalAck",
            PlcDeviceId,
            "Conveyor.V1:Operation.StationArrivalDataAck",
            JsonSerializer.Serialize(new
            {
                barcode = cycle.Barcode,
                area = cycle.Area == PalletRoute.Upper ? "Upper" : "Lower",
                cycleId = cycle.CycleId,
                // 设备侧身份冲突时按该点位定位周期并阻断，避免只能返回拒绝而无处置痕迹。
                conveyorPoint = cycle.StationPoint,
            }, JsonOptions)));

    // 取料坐标一律按「定位面标定 + 本箱规格」现场计算，生产路径不得回退固定抓取点。
    private async ValueTask<CommandExecutionResult> HandlePickRequestAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var barcode = intent.Barcode?.Trim();
        if (string.IsNullOrEmpty(barcode) || !TryParseRoute(intent.Area, out var area) || area == PalletRoute.Manual)
        {
            return await RejectPickRequestAsync(command, barcode,
                "抓取位未读到有效纸箱条码或执行区无效，请核对输送线读数和设备台账。", cancellationToken).ConfigureAwait(false);
        }

        // 先核对本轮实物条码，即使它在标签库中不存在，也不能绕过与到位数据的核对。
        var arrival = await ResolveArrivalForPickAsync(area, intent, barcode, cancellationToken).ConfigureAwait(false);
        if (arrival.BlockDetail is not null)
        {
            return await RejectPickRequestAsync(command, barcode, arrival.BlockDetail, cancellationToken).ConfigureAwait(false);
        }
        if (arrival.AlreadyConsumed)
        {
            return CommandExecutionResult.Completed();
        }
        var flow = await inspectionRepository.FindBarcodeLabelAsync(barcode, cancellationToken).ConfigureAwait(false);
        if (flow is null || flow.LineStage != LinePassStage.Routed || flow.Route != area)
        {
            var detail = $"纸箱「{barcode}」没有与当前抓取位匹配的有效分流记录，请核对纸箱标签及 S2 分流结果。";
            await BlockArrivalCycleAsync(arrival.Cycle, "PickIdentityMismatch", detail, cancellationToken).ConfigureAwait(false);
            return await RejectPickRequestAsync(command, barcode, detail, cancellationToken).ConfigureAwait(false);
        }
        var robotId = area == PalletRoute.Upper ? "Robot1" : "Robot2";

        // 机械手占用不只看未完成任务：取料任务 Done 到放料任务提交之间，纸箱仍在机械手上。
        if (await inspectionRepository.IsRobotOccupiedAsync(robotId, area, cancellationToken).ConfigureAwait(false))
        {
            // 机械手忙碌：本轮请求保持待取，由订阅侧重试推进，避免纸箱停在抓取位。
            // 重试只留一次忙碌事实，避免每秒重试刷出大量重复事件。
            if (intent.RetryAttempt is null or 0)
            {
                var busyEvent = BuildEvent(
                    InspectionEventKinds.RobotBusy, flow.Id, "RobotBusy",
                    $"Robot '{robotId}' still has an unfinished task; new pick is deferred until the channel is free (PLZ-004).");
                await inspectionRepository.TryCommitRoutingRejectionAsync(busyEvent, NextCursor(), cancellationToken).ConfigureAwait(false);
            }
            return CommandExecutionResult.Completed();
        }

        // 整箱规划：缺定位面标定、箱高、目标箱位或目标工位标定时，必须在派发前阻断并指明缺项。
        // 命令 5 一旦下发机械手就会动作，此时才发现缺项会留下已持箱却无放料任务的机械手。
        var planning = await ResolveBoxPlanBeforePickAsync(area, flow, arrival.Cycle, cancellationToken).ConfigureAwait(false);
        if (planning.BlockDetail is not null)
        {
            await BlockArrivalCycleAsync(arrival.Cycle, "PickPlanningBlocked", planning.BlockDetail, cancellationToken).ConfigureAwait(false);
            return await RejectPickRequestAsync(command, barcode, planning.BlockDetail, cancellationToken).ConfigureAwait(false);
        }

        // 整箱规划包含多次读取；提交取料任务前在同一准入判断上再核对一次，
        // 确保本区持箱事实已落库时不会出现第二条命令 5。
        if (await inspectionRepository.IsRobotOccupiedAsync(robotId, area, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }

        var expectedFlowVersion = flow.Version;
        flow.BeginPicking(UtcNow());
        var plan = planning.PlacePlan!;
        var task = PickTask.Create(
            Guid.NewGuid(),
            flow.Id,
            area,
            robotId,
            0,
            planning.PickCoordinate!.Value,
            plan.SuctionCups,
            UtcNow(),
            planning.Box,
            plan.PalletStationId,
            arrival.Cycle?.StationPoint,
            arrival.Cycle?.CycleId,
            plan);
        var taskSeq = await inspectionRepository.TryCommitPickRequestAsync(task, flow, expectedFlowVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        if (taskSeq == 0)
        {
            return CommandExecutionResult.Completed();
        }
        await MarkArrivalPickConsumedAsync(arrival.Cycle, cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.RequiresDispatch(WritePickTaskPlan(command, task, taskSeq));
    }

    /// <summary>
    /// 命令 5 派发前的整箱规划校验结果。
    /// <see cref="BlockDetail"/> 非空表示必须停在派发前。
    /// </summary>
    private readonly record struct BoxPlanResolution(
        SpatialPoint4D? PickCoordinate,
        BoxDimensions? Box,
        string? BlockDetail,
        PlacePlan? PlacePlan = null);

    /// <summary>
    /// 命令 5 派发前完成整箱规划：
    /// 1. 取料坐标用本箱有效尺寸（优先本轮实测）计算；
    /// 2. 本轮读数与已绑定包装规格冲突时保留两份读数并提示核对；
    /// 3. 目标箱位、目标工位标定与预放/目标坐标必须可算出并通过作业范围校验。
    /// </summary>
    private async ValueTask<BoxPlanResolution> ResolveBoxPlanBeforePickAsync(
        PalletRoute area,
        BarcodeLabel flow,
        ConveyorArrivalCycle? arrival,
        CancellationToken cancellationToken)
    {
        var stationLabel = area == PalletRoute.Upper ? "A 区抓取位（3028）" : "B 区抓取位（3032）";

        // 本轮实测优先；缺实测退回已绑定包装规格。
        var measured = arrival?.Box;
        var bound = flow.BoxDimensions;
        if (measured is not null && bound is not null && !DimensionsMatch(measured, bound))
        {
            return new BoxPlanResolution(
                null,
                null,
                $"PickDimensionConflict: 纸箱「{flow.Id}」在{stationLabel}的本轮实测尺寸 {measured.LengthMm}×{measured.WidthMm}×{measured.HeightMm} mm 与已绑定包装规格 {bound.LengthMm}×{bound.WidthMm}×{bound.HeightMm} mm 不一致，已停止取料派发。请核对实物箱规与物料清单后人工处置。");
        }
        var box = measured ?? bound;
        if (box is null)
        {
            return new BoxPlanResolution(
                null,
                null,
                $"BoxDimensionRequired: 纸箱「{flow.Id}」在{stationLabel}缺少完整有效箱规，无法计算取料高度与目标位下探高度，已停止取料派发。请核对包装规格与物料清单箱规。");
        }

        var weight = arrival?.GrossWeightKg is > 0 ? arrival.GrossWeightKg : flow.WeightKg;
        if (weight is not > 0)
        {
            return new BoxPlanResolution(
                null, box,
                $"纸箱「{flow.Id}」在{stationLabel}缺少有效毛重，无法确定吸盘组合，已停止派发。请核对抓取位与称重记录。");
        }

        var pickCoord = await ResolvePickCoordinateAsync(area, flow, box, cancellationToken).ConfigureAwait(false);
        if (pickCoord.Coordinate is null)
        {
            return new BoxPlanResolution(null, box, pickCoord.BlockDetail);
        }

        // 目标箱位与目标工位标定必须此刻可算，否则不允许机械手先持箱。
        var stations = await productionRepository.ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
        var inFlight = await ReadInFlightAsync(cancellationToken).ConfigureAwait(false);
        var target = _stationAllocator.SelectTarget(
            area, flow, stations, inFlight, station => station.CurrentCycle is not null && CanEnter(station));
        if (target is null)
        {
            return new BoxPlanResolution(
                null,
                box,
                $"纸箱「{flow.Id}」在{stationLabel}对应的工区暂无已开工且可接箱的托盘，已停止取料派发。请核对托盘在位和容量，或在生产管理中为匹配的托盘开工。");
        }
        var targetCalibration = calibrationRepository is null
            ? null
            : await calibrationRepository.GetByStationAsync(target.Id, cancellationToken).ConfigureAwait(false);
        if (targetCalibration is null)
        {
            return new BoxPlanResolution(
                null,
                box,
                $"StationCalibrationMissing: 目标工位「{target.Id}」缺少托盘原点标定，已停止取料派发。请在标定管理中完成该工位标定。");
        }

        var cycle = target.CurrentCycle!;
        var position = NextPosition(cycle);
        if (position is null)
        {
            return new BoxPlanResolution(
                null,
                box,
                $"PlacementExhausted: 目标工位「{target.Id}」当前托盘周期已无可用箱位，已停止取料派发。请核对托盘容量与换托状态。");
        }

        var workArea = runtimeOptions.Value.WorkAreaFor(area);
        try
        {
            var placement = workArea.CalculatePlacement(area, targetCalibration.Origin, position, box.HeightMm, flow.Id, target.Id);
            if (!workArea.Contains(pickCoord.Coordinate.Value))
            {
                return new BoxPlanResolution(
                    null, box,
                    $"纸箱「{flow.Id}」在{stationLabel}的取料位超出本区作业范围，已停止派发。请核对抓取位标定与现场作业范围。");
            }

            var plan = new PlacePlan(
                target.Id, cycle.Id, position, placement.PrePlaceCoord, placement.TargetCoord,
                PalletKinematics.DecideSuctionCups(box.LengthMm, box.WidthMm, weight.Value),
                cycle.Recipe.LayerCount, cycle.Recipe.TotalBoxes);
            return new BoxPlanResolution(pickCoord.Coordinate, box, null, plan);
        }
        catch (DomainRuleException exception)
        {
            return new BoxPlanResolution(null, box, exception.Message);
        }
    }

    private static PalletPositionSnapshot? NextPosition(PalletCycle cycle) =>
        cycle.Recipe.Positions.OrderBy(item => item.GlobalSequence)
            .FirstOrDefault(candidate => cycle.Placements.All(placement => placement.GlobalSequence != candidate.GlobalSequence));

    private static bool DimensionsMatch(BoxDimensions left, BoxDimensions right) =>
        Math.Abs(left.LengthMm - right.LengthMm) <= 1m &&
        Math.Abs(left.WidthMm - right.WidthMm) <= 1m &&
        Math.Abs(left.HeightMm - right.HeightMm) <= 1m;

    /// <summary>
    /// 取料请求与本轮到料数据汇合结果。
    /// <see cref="BlockDetail"/> 非空表示必须阻断；<see cref="AlreadyConsumed"/> 表示本轮已被消费。
    /// </summary>
    private readonly record struct ArrivalJoinResult(
        ConveyorArrivalCycle? Cycle,
        string? BlockDetail,
        bool AlreadyConsumed);

    /// <summary>
    /// 按同工位、同到位周期汇合 DataReady 数据与 PickRequest。
    /// 数据未就绪、箱号不匹配或本轮已消费时给出明确处置，绝不用上一轮残留数据建单。
    /// </summary>
    private async ValueTask<ArrivalJoinResult> ResolveArrivalForPickAsync(
        PalletRoute area,
        InspectionSignalIntent intent,
        string barcode,
        CancellationToken cancellationToken)
    {
        if (intent.CycleId is not Guid cycleId || string.IsNullOrWhiteSpace(intent.ConveyorPoint))
        {
            // 历史协议不带到位周期：此时只能依赖流程自身事实，保留原行为。
            return new ArrivalJoinResult(null, null, false);
        }

        var cycle = await inspectionRepository
            .FindArrivalCycleAsync(ArrivalPointKeys.For(intent.ConveyorPoint), cycleId, cancellationToken)
            .ConfigureAwait(false);
        if (cycle is null)
        {
            // 取料请求先于数据到达：建立占位周期等待数据补齐，不丢弃本轮请求。
            var pending = ConveyorArrivalCycle.RecordPickRequestFirst(
                Guid.NewGuid(),
                PlcDeviceId,
                intent.ConveyorPoint!,
                area == PalletRoute.Upper ? "3028" : "3032",
                area,
                cycleId,
                barcode,
                UtcNow());
            await inspectionRepository.UpsertArrivalDataAsync(pending, cancellationToken).ConfigureAwait(false);
            return new ArrivalJoinResult(pending, null, true);
        }
        if (cycle.Status is ArrivalCycleStatus.Blocked)
        {
            return new ArrivalJoinResult(
                cycle,
                $"PickArrivalCycleBlocked: {cycle.BlockDetail ?? cycle.BlockedReason}",
                false);
        }
        if (cycle.Status is ArrivalCycleStatus.Planning
            or ArrivalCycleStatus.PickDispatched
            or ArrivalCycleStatus.PickDone
            or ArrivalCycleStatus.PickChannelReleased
            or ArrivalCycleStatus.Closed)
        {
            // 同轮重复高电平 / 重订阅：本轮已建单，保持幂等。
            return new ArrivalJoinResult(cycle, null, true);
        }

        // 仅校验，不消费：机械手忙碌被拒后，本箱重放仍可继续。
        if (!cycle.ValidatePickRequest(barcode, UtcNow()))
        {
            if (cycle.Status == ArrivalCycleStatus.Blocked)
            {
                await inspectionRepository.UpdateArrivalCycleAsync(cycle, cycle.Version - 1, cancellationToken).ConfigureAwait(false);
                return new ArrivalJoinResult(cycle, $"PickArrivalCycleBlocked: {cycle.BlockDetail ?? cycle.BlockedReason}", false);
            }
            return new ArrivalJoinResult(cycle, null, true);
        }

        return new ArrivalJoinResult(cycle, null, false);
    }

    /// <summary>
    /// 输送线撤销本轮请求时的握手收尾：解除 DataAck 与 PickDone 应答，并把本轮到料周期结案。
    /// 下一箱必须关联新的到位周期，所以复位必须真正落到设备点位，不能只改本地状态。
    /// </summary>
    private async ValueTask<CommandExecutionResult> HandleConveyorResetAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var point = intent.ConveyorPoint;
        if (string.IsNullOrWhiteSpace(point) || intent.CycleId is not Guid cycleId)
        {
            return CommandExecutionResult.Completed();
        }
        // 只处理抓取位复位；3011/3012/3022 的复位由其各自握手处理器负责。
        if (!point.Contains("3028", StringComparison.Ordinal) && !point.Contains("3032", StringComparison.Ordinal))
        {
            return CommandExecutionResult.Completed();
        }

        var cycle = await inspectionRepository
            .FindArrivalCycleAsync(ArrivalPointKeys.For(point!), cycleId, cancellationToken)
            .ConfigureAwait(false);
        // DataReady 与 PickRequest 是两套独立握手：分别收尾，不能任一路下降沿就结案整个周期。
        // 输送线确认接收后会撤销 DataReady，此时若关闭周期，取料请求将查到已关闭的周期。
        var scope = intent.Code;
        // 业务结案与物理复位必须分开：只有「已完成取料」的周期才具备结案证据。
        // 收到 PickRequest 撤销并不等于本轮取料真的发生过——PLC 可能先送数据、
        // 请求尚未到来，或请求被机械手忙拒后撤销；这些情况下关闭周期会让随后真正的
        // 取料请求查到一个已关闭的周期，纸箱永久卡在抓取位。
        var isPickScope = !string.Equals(scope, "DataReady", StringComparison.OrdinalIgnoreCase);
        if (cycle is not null && isPickScope)
        {
            var expected = cycle.Version;
            if (cycle.TryCloseAfterPickHandshake(UtcNow()))
            {
                await inspectionRepository.UpdateArrivalCycleAsync(cycle, expected, cancellationToken).ConfigureAwait(false);
            }
            // 阶段不足以结案：保留周期等待后续请求，物理复位仍照常下发（幂等）。
        }

        return CommandExecutionResult.RequiresDispatch(Plan(
            command,
            "Conveyor.ArrivalHandshakeReset",
            PlcDeviceId,
            "Conveyor.V1:Operation.StationArrivalHandshakeReset",
            JsonSerializer.Serialize(new
            {
                cycleId,
                area = cycle is null
                    ? (point.Contains("3032", StringComparison.Ordinal) ? "Lower" : "Upper")
                    : cycle.Area.ToString(),
                scope,
                conveyorPoint = point,
                pickDoneAt = cycle?.PickDoneAt?.ToString("O"),
            }, JsonOptions)));
    }

    /// <summary>
    /// 取料任务提交成功后才消费本轮到位请求。
    /// 只有任务确实落库才标记「已消费」，避免机械手忙碌被拒后本箱永久卡死。
    /// </summary>
    private async ValueTask MarkArrivalPickConsumedAsync(
        ConveyorArrivalCycle? cycle,
        CancellationToken cancellationToken)
    {
        if (cycle is null)
        {
            return;
        }
        var expected = cycle.Version;
        cycle.MarkPickRequestConsumed(UtcNow());
        await inspectionRepository.UpdateArrivalCycleAsync(cycle, expected, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask BlockArrivalCycleAsync(
        ConveyorArrivalCycle? cycle,
        string reason,
        string detail,
        CancellationToken cancellationToken)
    {
        if (cycle is null)
        {
            return;
        }
        var expected = cycle.Version;
        cycle.Block(reason, detail, UtcNow());
        await inspectionRepository.UpdateArrivalCycleAsync(cycle, expected, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 按抓取位「定位面」标定与本箱规格计算取料坐标。
    /// 返回空坐标时 <see cref="PickCoordinateResolution.BlockDetail"/> 必须给出本箱、本站与具体缺项。
    /// </summary>
    private async ValueTask<PickCoordinateResolution> ResolvePickCoordinateAsync(
        PalletRoute area,
        BarcodeLabel flow,
        BoxDimensions? box,
        CancellationToken cancellationToken)
    {
        var stationLabel = area == PalletRoute.Upper ? "A 区抓取位（3028）" : "B 区抓取位（3032）";
        var calibration = calibrationRepository is null
            ? null
            : await calibrationRepository.GetPickBaselineAsync(area, cancellationToken).ConfigureAwait(false);
        if (calibration is null)
        {
            return PickCoordinateResolution.Blocked(
                $"PickBaselineMissing: 纸箱「{flow.Id}」在{stationLabel}缺少抓取位标定，已停止取料派发。请先在标定管理中完成该区定位面标定。");
        }
        if (!calibration.PickBaseline.IsLocatingFrame)
        {
            return PickCoordinateResolution.Blocked(
                $"PickBaselineFrameUnconfirmed: 纸箱「{flow.Id}」在{stationLabel}的标定仍为历史示教点语义，未按「挡停端面 + 单侧靠边面 + 输送承载面」三面交点确认，已停止取料派发。请先在标定管理中完成定位面确认。");
        }

        if (box is null)
        {
            return PickCoordinateResolution.Blocked(
                $"BoxDimensionRequired: 纸箱「{flow.Id}」缺少完整有效箱规（长 {Format(flow.Recipe?.PackagingMaterialLengthMm)}、宽 {Format(flow.Recipe?.PackagingMaterialWidthMm)}、高 {Format(flow.Recipe?.PackagingMaterialHeightMm)} mm），无法在{stationLabel}规划取料坐标，已停止取料派发。请核对包装规格与 BOM 箱规。");
        }

        var coordinate = PalletKinematics.CalculatePickPoint(
            calibration.PickBaseline, box.LengthMm, box.WidthMm, box.HeightMm);
        return PickCoordinateResolution.Resolved(coordinate);
    }

    private static string Format(decimal? value) =>
        value is null ? "缺失" : value.Value.ToString("0.##", CultureInfo.InvariantCulture);

    // PLC 受理 Pick 任务（PLZ-003）：本地进入 Executing。
    private async ValueTask<CommandExecutionResult> HandlePickAcceptedAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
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
                BuildEvent(InspectionEventKinds.OrphanRobotAccepted, null,
                    "OrphanRobotAccepted", "Pick accepted has no matching Submitted PickTask."),
                NextCursor(), cancellationToken).ConfigureAwait(false);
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

    /// <summary>
    /// 取料完成已回写输送线：取料握手收尾后，续派本箱已提交的放料任务。
    /// 机械手状态 10 只带任务与区域，放料续派以此信号为可恢复衔接点，
    /// 避免「只回写 PickDone 而命令 15 无人派发」。
    /// </summary>
    private async ValueTask<CommandExecutionResult> HandlePickWritebackCompletedAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var area = TryParseRoute(intent.Area, out var parsedArea) ? parsedArea : (PalletRoute?)null;
        var robotId = area == PalletRoute.Upper ? "Robot1" : area == PalletRoute.Lower ? "Robot2" : string.Empty;
        if (string.IsNullOrEmpty(robotId))
        {
            return CommandExecutionResult.Completed();
        }

        // 衔接信号必须能证明「本条就是刚完成取料的那一箱」：
        // 取料任务须已完成（持箱事实与通道复位的前提），且放料任务属于同一纸箱。
        if (intent.RobotTaskId is not Guid pickTaskId)
        {
            return CommandExecutionResult.Completed();
        }
        var pickTask = await inspectionRepository
            .FindPickTaskAsync(pickTaskId, cancellationToken)
            .ConfigureAwait(false);
        if (pickTask is null || pickTask.Status != RobotTaskStatus.Done || pickTask.Area != area)
        {
            return CommandExecutionResult.Completed();
        }
        if (!string.IsNullOrWhiteSpace(intent.Barcode) &&
            !string.Equals(intent.Barcode, pickTask.Barcode, StringComparison.OrdinalIgnoreCase))
        {
            return CommandExecutionResult.Completed();
        }

        var flow = await inspectionRepository.FindBarcodeLabelAsync(pickTask.Barcode, cancellationToken).ConfigureAwait(false);
        if (flow is null)
        {
            return CommandExecutionResult.Completed();
        }

        var placeTask = await inspectionRepository
            .FindActivePlaceTaskForRobotAsync(robotId, cancellationToken)
            .ConfigureAwait(false);
        // 恢复续派绑定具体放料任务：旧回调不得命中同箱后来创建的新任务。
        if (intent.PlaceTaskId is Guid expectedPlaceTaskId &&
            placeTask?.Id != expectedPlaceTaskId)
        {
            return CommandExecutionResult.Completed();
        }
        if (intent.Kind == InspectionSignalKinds.PickHandshakeFailed)
        {
            return await RecordPlaceUnavailableAsync(flow,
                $"纸箱「{flow.Id}」取料回写或机械手复位未确认，请核对现场后重新处置持箱任务。", cancellationToken).ConfigureAwait(false);
        }
        if (placeTask is null && flow.LineStage == LinePassStage.HeldByRobot)
        {
            return await PlanHeldBoxPlacementAsync(area!.Value, flow, pickTask, command, cancellationToken).ConfigureAwait(false);
        }
        if (placeTask is null || flow.LineStage != LinePassStage.Placing ||
            placeTask.Status != RobotTaskStatus.Submitted ||
            !string.Equals(placeTask.Barcode, pickTask.Barcode, StringComparison.OrdinalIgnoreCase))
        {
            return CommandExecutionResult.Completed();
        }

        if (await inspectionRepository.HasPlaceDispatchAsync(placeTask.Id, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        // 升级前已提交但尚未续派的放料任务，仅在其原始快照仍完全有效时才能发出。
        var box = BoxDimensions.TryCreate(pickTask.BoxLengthMm, pickTask.BoxWidthMm, pickTask.BoxHeightMm) ?? flow.BoxDimensions;
        var station = await productionRepository.FindPalletStationAsync(placeTask.PalletStationId, cancellationToken).ConfigureAwait(false);
        var position = EligibleNextPosition(area!.Value, flow, station, placeTask.PalletCycleId);
        if (box is null || position is null || position.PlacementId != placeTask.PlacementId ||
            position.GlobalSequence != placeTask.GlobalSequence)
        {
            return await ReplanInvalidPlaceTaskAsync(
                area!.Value, flow, pickTask, placeTask,
                $"放料任务的原工位「{placeTask.PalletStationId}」或箱位 {placeTask.GlobalSequence} 已失效（可能已换托或容量变化）。",
                command, cancellationToken).ConfigureAwait(false);
        }
        try
        {
            var current = await CalculatePlacementAsync(area.Value, flow, station!, position, box, cancellationToken).ConfigureAwait(false);
            if (StoredPrecision(current.PrePlaceCoord) != placeTask.PrePlaceCoord ||
                StoredPrecision(current.TargetCoord) != placeTask.TargetCoord)
            {
                return await ReplanInvalidPlaceTaskAsync(
                    area!.Value, flow, pickTask, placeTask,
                    $"原放料坐标与当前工位「{placeTask.PalletStationId}」标定不一致（可能已重新标定）。",
                    command, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (DomainRuleException exception)
        {
            return await ReplanInvalidPlaceTaskAsync(
                area!.Value, flow, pickTask, placeTask, exception.Message, command, cancellationToken).ConfigureAwait(false);
        }
        // 通道准入已确认且放料任务即将下发：把到位周期推进到「通道已释放」，
        // 供重启后区分持箱已提交、回写已确认与放料已续派三个阶段。
        await MarkChannelReleasedAsync(pickTask, cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.RequiresDispatch(
            WritePlaceTaskPlan(command, placeTask, placeTask.TaskSeq));
    }

    /// <summary>
    /// 标记抓取位通道已释放（输送线回写与机械手请求复位均已确认）。
    /// 只用于阶段可恢复性，不阻断续派：标记失败时由恢复流程重新核对。
    /// </summary>
    private async ValueTask MarkChannelReleasedAsync(PickTask pickTask, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(pickTask.ArrivalStationPoint) || pickTask.ArrivalCycleId is not Guid cycleId)
        {
            return;
        }
        var cycle = await inspectionRepository
            .FindArrivalCycleAsync(pickTask.ArrivalStationPoint, cycleId, cancellationToken)
            .ConfigureAwait(false);
        if (cycle is null || cycle.Status is ArrivalCycleStatus.Closed or ArrivalCycleStatus.PickChannelReleased)
        {
            return;
        }
        var expectedVersion = cycle.Version;
        try
        {
            cycle.MarkPickChannelReleased(UtcNow());
        }
        catch (DomainRuleException)
        {
            // 历史路径可能没有先提交持箱事实：保持原状态，交由恢复流程核对。
            return;
        }
        await inspectionRepository
            .TryMarkPickChannelReleasedAsync(cycle, expectedVersion, cancellationToken)
            .ConfigureAwait(false);
    }

    // Pick 完成证据（PLZ-004）：Ok → 单事务提交任务终态/持箱/到位周期后回写输送线；Fail → 任务 Failed + 流程阻断。
    private async ValueTask<CommandExecutionResult> HandlePickDoneAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var area = TryParseRoute(intent.Area, out var parsedArea) ? parsedArea : (PalletRoute?)null;
        var robotId = area == PalletRoute.Upper ? "Robot1" : area == PalletRoute.Lower ? "Robot2" : string.Empty;
        // 状态 10 可能因重订阅或 PLC 保持高电平而重复到达：优先按信号携带的任务身份读取，
        // 已完成/已失败的任务直接幂等返回，禁止重复提交持箱事实或重复建单。
        var reported = intent.RobotTaskId is Guid reportedTaskId
            ? await inspectionRepository.FindPickTaskAsync(reportedTaskId, cancellationToken).ConfigureAwait(false)
            : null;
        if (reported is not null && reported.Status is RobotTaskStatus.Done or RobotTaskStatus.Failed)
        {
            return CommandExecutionResult.Completed();
        }
        var task = reported
            ?? (string.IsNullOrEmpty(robotId)
                ? null
                : await inspectionRepository.FindActivePickTaskForRobotAsync(robotId, cancellationToken).ConfigureAwait(false));
        if (intent.RobotTaskId is Guid reportedTask && reportedTask != task?.Id)
        {
            return CommandExecutionResult.Completed();
        }
        if (string.IsNullOrEmpty(robotId) || task is null || task.Area != area)
        {
            await inspectionRepository.TryCommitRoutingCompletionAsync(
                null, null,
                BuildEvent(InspectionEventKinds.OrphanRobotDone, null,
                    "OrphanRobotDone", "Pick done has no matching active PickTask."),
                NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        var flow = await inspectionRepository.FindBarcodeLabelAsync(task.Barcode, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("BoxFlowNotFound", $"PickTask '{task.Id}' references missing BarcodeLabel '{task.Barcode}'.");
        var expectedTaskVersion = task.Version;
        var expectedFlowVersion = flow.Version;
        var now = UtcNow();
        if (!string.Equals(intent.Decision, "Ok", StringComparison.OrdinalIgnoreCase))
        {
            task.MarkFailed($"PLC reported pick failure ({intent.Decision}).", now);
            flow.Block(LabelBlockReason.PickFailed, task.FailureDetail, now);
            await inspectionRepository.TryCommitPickFailureAsync(
                task, expectedTaskVersion, flow, expectedFlowVersion,
                task.FailureDetail ?? "pick failed", NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        // 关联本轮抓取位到位周期：任务上持久化的关联是重启后的权威依据。
        var stationPoint = intent.ConveyorPoint ?? task.ArrivalStationPoint;
        var cycleId = intent.CycleId ?? task.ArrivalCycleId;
        ConveyorArrivalCycle? cycle = null;
        if (!string.IsNullOrWhiteSpace(stationPoint) && cycleId is Guid resolvedCycleId)
        {
            cycle = await inspectionRepository
                .FindArrivalCycleAsync(ArrivalPointKeys.For(stationPoint), resolvedCycleId, cancellationToken)
                .ConfigureAwait(false);
        }

        task.MarkDone(now);
        flow.MarkHeldByRobot(now);
        long? expectedCycleVersion = null;
        if (cycle is not null)
        {
            expectedCycleVersion = cycle.Version;
            cycle.MarkPickCompleted(now);
        }
        // 取料任务、持箱事实与到位周期必须同一事务提交：任一步失败整体回滚，
        // 避免出现「任务已完成但标签仍在取料」或「已回写 PickDone 却未持有箱」的分段窗口。
        await inspectionRepository.TryCommitPickDoneAsync(
            task, expectedTaskVersion, flow, expectedFlowVersion,
            cycle, expectedCycleVersion, NextCursor(), cancellationToken).ConfigureAwait(false);

        // 输送线 PickDone 必须在持箱事实提交之后回写，否则输送线会在机械手夹稳之前放行。
        if (cycle?.Status == ArrivalCycleStatus.PickDone)
        {
            return CommandExecutionResult.RequiresDispatch(BuildConveyorPickDonePlan(command, cycle, task, flow));
        }
        if (task.ArrivalCycleId is not null || intent.CycleId is not null)
        {
            return await RecordPlaceUnavailableAsync(
                flow, $"纸箱「{flow.Id}」的抓取位周期无法核实，已停止派发放料。请核对输送线取料握手。", cancellationToken).ConfigureAwait(false);
        }

        return await PlanHeldBoxPlacementAsync(area!.Value, flow, task, command, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<CommandExecutionResult> PlanHeldBoxPlacementAsync(
        PalletRoute area,
        BarcodeLabel flow,
        PickTask pickTask,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var box = BoxDimensions.TryCreate(pickTask.BoxLengthMm, pickTask.BoxWidthMm, pickTask.BoxHeightMm) ?? flow.BoxDimensions;
        if (box is null)
        {
            return await RecordPlaceUnavailableAsync(
                flow, $"纸箱「{flow.Id}」缺少有效箱规，已停止放料派发。请核对包装规格和本箱取料记录。", cancellationToken).ConfigureAwait(false);
        }

        var stations = await productionRepository.ReadPalletStationsAsync(cancellationToken).ConfigureAwait(false);
        var inFlight = await ReadInFlightAsync(cancellationToken).ConfigureAwait(false);
        var locked = pickTask.PlacePlan;
        var candidates = stations.ToList();
        string? lastBlock = null;
        while (candidates.Count > 0)
        {
            var target = candidates.Find(station => locked is not null && station.Id == locked.PalletStationId &&
                EligibleNextPosition(area, flow, station, locked.PalletCycleId) == locked.Position)
                ?? _stationAllocator.SelectTarget(
                    area, flow, candidates, inFlight, station => station.CurrentCycle is not null && CanEnter(station));
            if (target?.CurrentCycle is not { } cycle)
            {
                break;
            }

            candidates.Remove(target);
            var position = EligibleNextPosition(area, flow, target, cycle.Id);
            if (position is null)
            {
                continue;
            }

            KinematicsResult coordinates;
            try
            {
                coordinates = await CalculatePlacementAsync(area, flow, target, position, box, cancellationToken).ConfigureAwait(false);
            }
            catch (DomainRuleException exception)
            {
                lastBlock = exception.Message;
                continue;
            }

            var placeTask = PlaceTask.Create(
                Guid.NewGuid(), flow.Id, area, pickTask.RobotId, target.Id, target.Configuration.RouteDomain, position,
                coordinates.PrePlaceCoord, coordinates.TargetCoord, pickTask.SuctionCups, UtcNow(), target.Id,
                cycle.Recipe.LayerCount, cycle.Recipe.TotalBoxes, cycle.Id);
            var expectedVersion = flow.Version;
            flow.BeginPlacing(UtcNow(), target.Id, cycle.Id);
            var taskSeq = await inspectionRepository.TryCommitPlaceTaskAsync(
                placeTask, flow, expectedVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
            if (taskSeq == 0)
            {
                return CommandExecutionResult.Completed();
            }
            // 通道准入已确认且放料任务已提交：标记到位周期为「通道已释放」，供重启恢复阶段判定。
            await MarkChannelReleasedAsync(pickTask, cancellationToken).ConfigureAwait(false);
            if (locked is not null && (locked.PalletCycleId != cycle.Id || locked.PalletStationId != target.Id ||
                locked.Position != position || locked.PrePlaceCoord != coordinates.PrePlaceCoord || locked.TargetCoord != coordinates.TargetCoord))
            {
                await inspectionRepository.TryCommitRoutingCompletionAsync(
                    null, null,
                    BuildEvent(InspectionEventKinds.PickStationReallocated, flow.Id, "PickStationReallocated",
                        $"纸箱「{flow.Id}」原工位「{locked.PalletStationId}」周期「{locked.PalletCycleId}」的箱位或放料条件已变化，已复核为工位「{target.Id}」周期「{cycle.Id}」箱位 {position.GlobalSequence}。"),
                    NextCursor(), cancellationToken).ConfigureAwait(false);
            }
            return CommandExecutionResult.RequiresDispatch(WritePlaceTaskPlan(command, placeTask, taskSeq));
        }

        return await RecordPlaceUnavailableAsync(flow,
            lastBlock ?? $"纸箱「{flow.Id}」仍由机械手持有，本区暂无已开工且可安全放料的匹配托盘。请核对工位在位、联锁与容量。",
            cancellationToken).ConfigureAwait(false);
    }

    private PalletPositionSnapshot? EligibleNextPosition(
        PalletRoute area,
        BarcodeLabel flow,
        PalletStation? station,
        Guid? palletCycleId)
    {
        var routeDomain = area == PalletRoute.Upper ? PalletRouteDomain.Upper : PalletRouteDomain.Lower;
        if (station is null || palletCycleId is null || station.CurrentCycle is not { } cycle ||
            cycle.Id != palletCycleId || station.State != PalletStationState.Active ||
            station.Configuration.RouteDomain != routeDomain || !station.Configuration.IsEnabled ||
            !station.IsPalletPresent || !CanEnter(station) ||
            !string.Equals(cycle.Material.Code, flow.FinishedMaterialCode, StringComparison.OrdinalIgnoreCase) ||
            !station.AcceptsMaterial(cycle.Material.Code) || cycle.Recipe.ContentHash != flow.Recipe?.ContentHash ||
            cycle.TotalPlacedCount >= cycle.Recipe.TotalBoxes)
        {
            return null;
        }

        return NextPosition(cycle);
    }

    private static SpatialPoint4D StoredPrecision(SpatialPoint4D point) =>
        new((decimal)(double)point.X, (decimal)(double)point.Y, (decimal)(double)point.Z, (decimal)(double)point.R);

    private async ValueTask<KinematicsResult> CalculatePlacementAsync(
        PalletRoute area,
        BarcodeLabel flow,
        PalletStation station,
        PalletPositionSnapshot position,
        BoxDimensions box,
        CancellationToken cancellationToken)
    {
        var calibration = calibrationRepository is null ? null
            : await calibrationRepository.GetByStationAsync(station.Id, cancellationToken).ConfigureAwait(false);
        if (calibration is null)
        {
            throw new DomainRuleException("StationCalibrationMissing",
                $"纸箱「{flow.Id}」的放料工位「{station.Id}」缺少托盘原点标定，已停止派发。请先完成该工位标定。");
        }

        return runtimeOptions.Value.WorkAreaFor(area).CalculatePlacement(area, calibration.Origin, position, box.HeightMm, flow.Id, station.Id);
    }

    private async ValueTask<CommandExecutionResult> RecordPlaceUnavailableAsync(
        BarcodeLabel flow,
        string detail,
        CancellationToken cancellationToken)
    {
        if (recoveryRepository is not null && flow.LineStage is (LinePassStage.HeldByRobot or LinePassStage.Placing) &&
            await recoveryRepository.FindOpenCaseForTargetAsync(
                RecoveryTargetKind.BarcodeLabel, flow.Id, cancellationToken).ConfigureAwait(false) is null)
        {
            var followUp = RecoveryCase.Open(Guid.NewGuid(), RecoveryTargetKind.BarcodeLabel, flow.Id, flow.Id,
                RecoveryReason.HeldByRobotStalled, detail, UtcNow());
            await recoveryRepository.CreateCaseAsync(followUp, NextCursor(), cancellationToken).ConfigureAwait(false);
        }
        await inspectionRepository.TryCommitRoutingCompletionAsync(
            null, null, BuildEvent(InspectionEventKinds.PlaceTargetUnavailable, flow.Id, "PlaceTargetUnavailable", detail),
            NextCursor(), cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.Completed();
    }

    /// <summary>
    /// 已提交但可证明尚未下发的放料任务在原目标失效时终止，并把标签退回持箱阶段后同区重新规划。
    /// 不终止旧任务会让恢复流程反复复用失效目标（恢复 → 准入 → 目标复核失败 → 再恢复），形成死循环；
    /// 已派发或结果未知的放料任务仍必须人工对账，绝不进入本路径。
    /// </summary>
    private async ValueTask<CommandExecutionResult> ReplanInvalidPlaceTaskAsync(
        PalletRoute area,
        BarcodeLabel flow,
        PickTask pickTask,
        PlaceTask placeTask,
        string detail,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var now = UtcNow();
        var expectedTaskVersion = placeTask.Version;
        var expectedFlowVersion = flow.Version;
        placeTask.MarkAbandonedBeforeDispatch($"原放料目标已失效，任务终止并同区重新规划：{detail}", now);
        flow.ConfirmStillHeld(now);
        try
        {
            await inspectionRepository.TryCommitPlaceTaskAbandonmentAsync(
                placeTask, expectedTaskVersion, flow, expectedFlowVersion,
                NextCursor(), cancellationToken).ConfigureAwait(false);
        }
        catch (DomainRuleException conflict)
        {
            return await RecordPlaceUnavailableAsync(
                flow,
                $"纸箱「{flow.Id}」原放料任务「{placeTask.Id}」终止时状态已被并发推进（{conflict.Code}），请刷新后重新核对持箱与工位状态。",
                cancellationToken).ConfigureAwait(false);
        }

        await inspectionRepository.TryCommitRoutingCompletionAsync(
            null, null,
            BuildEvent(InspectionEventKinds.PickStationReallocated, flow.Id, "PickStationReallocated",
                $"纸箱「{flow.Id}」原放料任务「{placeTask.Id}」的目标已失效，已终止该任务并同区重新规划。原因：{detail}"),
            NextCursor(), cancellationToken).ConfigureAwait(false);
        return await PlanHeldBoxPlacementAsync(area, flow, pickTask, command, cancellationToken).ConfigureAwait(false);
    }

    // PLC 受理 Place 任务（PLZ-003）。
    private async ValueTask<CommandExecutionResult> HandlePlaceAcceptedAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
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
                BuildEvent(InspectionEventKinds.OrphanRobotAccepted, null,
                    "OrphanRobotAccepted", "Place accepted has no matching Submitted PlaceTask."),
                NextCursor(), cancellationToken).ConfigureAwait(false);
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
                BuildEvent(InspectionEventKinds.OrphanRobotDone, null,
                    "OrphanRobotDone", "Place done has no matching active PlaceTask."),
                NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        var flow = await inspectionRepository.FindBarcodeLabelAsync(task.Barcode, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("BoxFlowNotFound", $"PlaceTask '{task.Id}' references missing BarcodeLabel '{task.Barcode}'.");
        var expectedTaskVersion = task.Version;
        var expectedFlowVersion = flow.Version;
        if (!string.Equals(intent.Decision, "Ok", StringComparison.OrdinalIgnoreCase))
        {
            task.MarkFailed($"PLC reported place failure ({intent.Decision}).", UtcNow());
            flow.Block(LabelBlockReason.PlaceFailed, task.FailureDetail, UtcNow());
            await inspectionRepository.TryCommitPlaceFailureAsync(
                task, expectedTaskVersion, flow, expectedFlowVersion,
                task.FailureDetail ?? "place failed", NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        // 原子码放提交（PLZ-007）：基于最新工位状态执行 RecordPlacement（含满托迁移与位置唯一性）。
        var station = await productionRepository.FindPalletStationAsync(task.PalletStationId, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainRuleException("PalletStationNotFound", $"PalletStation '{task.PalletStationId}' was not found.");
        var expectedStationVersion = station.StateVersion;

        // 任务绑定周期必须与工位当前周期一致：换托后仍按旧箱位提交会把箱子记到新托盘上。
        if (task.PalletCycleId is Guid boundCycle &&
            (station.CurrentCycle is null || station.CurrentCycle.Id != boundCycle))
        {
            var mismatch = BuildEvent(
                InspectionEventKinds.PlaceTargetUnavailable,
                flow.Id,
                "PlaceTargetUnavailable",
                $"纸箱「{flow.Id}」的放料任务绑定托盘周期「{boundCycle}」，但工位「{station.Id}」当前周期为「{station.CurrentCycle?.Id}」，判断为换托后仍在按旧箱位提交，已停止码放提交。请核对现场托盘与机械手状态后人工处置。");
            await inspectionRepository.TryCommitRoutingCompletionAsync(
                null, null, mismatch, NextCursor(), cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }

        // Place Done 成功证据：任务进入 Done 终态（PLZ-004），否则机器人永久占用（PLZ-003/004）。
        task.MarkDone(UtcNow());
        station.RecordPlacement(task.GlobalSequence, UtcNow(), expectedStationVersion);
        // PLZ-007：码放事实与流程终点同事务落库，BarcodeLabel 进入 Placed 终态。
        flow.MarkPlaced(UtcNow());
        var placed = await inspectionRepository.TryCommitPlaceDoneAsync(
            task, expectedTaskVersion,
            station, expectedStationVersion,
            flow, expectedFlowVersion,
            NextCursor(), NextCursor(), cancellationToken).ConfigureAwait(false);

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
        runtimeOptions.Value.RobotFor(task.Area),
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
        runtimeOptions.Value.RobotFor(task.Area),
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
        string? barcode,
        string detail,
        CancellationToken cancellationToken)
    {
        var rejection = await inspectionRepository.TryCommitRoutingRejectionAsync(
            BuildEvent(InspectionEventKinds.PickIdentityMismatch, barcode, "PickIdentityMismatch", detail),
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        if (!rejection.Committed)
        {
            return CommandExecutionResult.Completed();
        }
        return CommandExecutionResult.RequiresDispatch(WritePickRejectPlan(command, rejection.ResultSeq, detail));
    }

    /// <summary>
    /// 持箱事实与到位周期已同事务提交后，构造输送线 PickDone 回写计划并收尾取料握手。
    /// 回写成功由编排侧续派放料；失败则保留持箱事实交由恢复流程核对。
    /// </summary>
    private ProductionSideEffectPlan BuildConveyorPickDonePlan(
        ProductionCommand command,
        ConveyorArrivalCycle cycle,
        PickTask task,
        BarcodeLabel flow) => Plan(
        command,
        "Conveyor.PickDoneWriteback",
        PlcDeviceId,
        "Conveyor.V1:Operation.StationPickDoneWriteback",
        JsonSerializer.Serialize(new
        {
            cycleId = cycle.CycleId,
            taskId = task.Id,
            barcode = flow.Id,
            area = cycle.Area.ToString(),
            decision = "Ok",
        }, JsonOptions));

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
        string? barcode,
        string detail,
        CancellationToken cancellationToken)
    {
        var rejection = await inspectionRepository.TryCommitRoutingRejectionAsync(
            BuildEvent(InspectionEventKinds.RouteIdentityMismatch, barcode, "RouteIdentityMismatch", detail),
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
        BarcodeLabel flow,
        string eventKind,
        string code,
        string detail,
        CancellationToken cancellationToken)
    {
        var rejection = await inspectionRepository.TryCommitRoutingRejectionAsync(
            BuildEvent(eventKind, flow.Id, code, detail),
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

    private static Guid? ReadCycleId(ProductionCommand command) =>
        JsonSerializer.Deserialize<InspectionSignalIntent>(command.PayloadJson, JsonOptions)?.CycleId;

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
            cycleId = ReadCycleId(command),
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
            correlationId: TraceRegistry.FormatTraceId("3011", ReadCycleId(command) ?? Guid.Empty),
            payloadSummary: JsonSerializer.Serialize(new { eventKind, code }, JsonOptions),
            detail: $"3011 扫码业务拒绝 [{code}]: {detail}");
        var rejection = await inspectionRepository.TryCommitQrRejectionAsync(
            BuildEvent(eventKind, null, code, detail),
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        if (!rejection.Committed)
        {
            return CommandExecutionResult.Completed();
        }
        return CommandExecutionResult.RequiresDispatch(
            WriteQrResultPlan(command, rejection.ResultSeq, "NoRead", code, isSuccess: false, grossWeight: 0.0, netWeight: 0.0));
    }

    private async ValueTask<CommandExecutionResult> RejectScaleRequestAsync(
        ProductionCommand command,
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
            correlationId: TraceRegistry.FormatTraceId("3012", ReadCycleId(command) ?? Guid.Empty),
            barcode: string.IsNullOrWhiteSpace(barcode) ? null : barcode,
            detail: $"3012 称重请求被拒绝: {detail}");
        var rejection = await inspectionRepository.TryCommitScaleRejectionAsync(
            BuildEvent(InspectionEventKinds.ScaleIdentityMismatch, barcode, "IdentityMismatch", detail),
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
            cycleId = ReadCycleId(command),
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
            cycleId = ReadCycleId(command),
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

    private InspectionEvent BuildEvent(string kind, string? barcode, string code, string detail) =>
        new(Guid.NewGuid(), kind, 0, barcode, code, detail, UtcNow());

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

/// <summary>
/// 人工确认重新采集抓取位当前到位数据的 Single Writer executor。
/// <para>
/// 用于身份冲突阻断且 DataReady 持续高电平（无新上升沿）的现场恢复：
/// 核对目标标签存在身份冲突阻断周期、执行区一致且当前无其他活动周期后，
/// 只生成读取设备原始数据与新周期标识的副作用计划；真正的数据落库、旧阻断周期关闭与 DataAck 写入
/// 由设备处理器与后续 <see cref="InspectionSignalKinds.PickArrivalData"/> 信号完成。
/// </para>
/// </summary>
internal sealed class RecollectPickArrivalCommandExecutor(
    IInspectionRepository inspectionRepository,
    TimeProvider timeProvider,
    IOptions<InspectionRuntimeOptions>? runtimeOptions = null) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    public string CommandType => CommandTypes.InspectionRecollectPickArrival;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var intent = JsonSerializer.Deserialize<RecollectPickArrivalIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidProductionPayload", "请填写抓取位重新采集参数后重试。");
            if (!intent.PhysicalBoxConfirmed)
            {
                throw new DomainRuleException(
                    "PickArrivalPhysicalConfirmationRequired",
                    "请先核对抓取位当前实物纸箱与标签，并确认已人工核实后再提交重新采集。");
            }
            var barcode = intent.Barcode?.Trim();
            if (string.IsNullOrWhiteSpace(barcode))
            {
                throw new DomainRuleException("InvalidProductionPayload", "请选择需要重新采集的纸箱标签。");
            }
            if (intent.Area is not (PalletRoute.Upper or PalletRoute.Lower))
            {
                throw new DomainRuleException("InvalidProductionPayload", "重新采集仅支持上层或下层抓取位，请刷新页面后重试。");
            }
            var cycle = await inspectionRepository
                .FindCurrentArrivalCycleByBarcodeAsync(barcode, cancellationToken)
                .ConfigureAwait(false);
            if (cycle is null)
            {
                throw new DomainRuleException(
                    "PickArrivalCycleNotFound",
                    $"纸箱「{barcode}」当前没有可重新采集的抓取位到位周期，请刷新过站记录后确认现场状态。");
            }
            if (cycle.Status != ArrivalCycleStatus.Blocked ||
                !string.Equals(cycle.BlockedReason, "PickArrivalIdentityConflict", StringComparison.Ordinal))
            {
                throw new DomainRuleException(
                    "PickArrivalNotIdentityConflict",
                    $"纸箱「{barcode}」当前抓取位阻断不是身份冲突，无需重新采集；请核对现场状态后按页面提示处置。");
            }
            if (cycle.Area != intent.Area)
            {
                static string AreaLabel(PalletRoute route) => route == PalletRoute.Upper ? "上层" : "下层";
                throw new DomainRuleException(
                    "PickArrivalAreaMismatch",
                    $"纸箱「{barcode}」的抓取位身份冲突发生在{AreaLabel(cycle.Area)}区，与提交的{AreaLabel(intent.Area)}区不一致，请刷新页面后重试。");
            }
            var open = await inspectionRepository
                .FindOpenArrivalCycleAsync(cycle.StationPoint, cancellationToken)
                .ConfigureAwait(false);
            if (open is not null)
            {
                throw new DomainRuleException(
                    "PickArrivalCycleAlreadyActive",
                    $"抓取位「{cycle.StationId}」当前已有活动到位周期，请刷新页面后按最新状态处置，无需重复重新采集。");
            }

            var newCycleId = Guid.NewGuid();
            var payload = JsonSerializer.Serialize(new
            {
                barcode,
                area = cycle.Area == PalletRoute.Upper ? "Upper" : "Lower",
                newCycleId,
                supersedesCycleId = cycle.CycleId,
                stationPoint = cycle.StationPoint,
            }, JsonOptions);
            var now = timeProvider.GetUtcNow();
            var plan = new ProductionSideEffectPlan(
                new ProductionIntent(Guid.NewGuid(), command.Id, "Conveyor.RecollectPickArrival", payload, now),
                new DeviceSideEffectIntent(
                    Guid.NewGuid(),
                    command.Id,
                    runtimeOptions?.Value.PlcDeviceId ?? "CONVEYOR-01",
                    "Conveyor.V1:Operation.RecollectPickArrival",
                    payload,
                    $"inspection:{command.Id:N}",
                    now));
            return CommandExecutionResult.RequiresDispatch(plan);
        }
        catch (Exception exception) when (exception is JsonException or DomainRuleException)
        {
            return CommandExecutionResult.Failed(
                exception is DomainRuleException domain ? domain.Code : "InvalidProductionPayload",
                exception.Message);
        }
    }
}
