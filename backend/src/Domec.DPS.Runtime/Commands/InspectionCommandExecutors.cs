using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Commands;

/// <summary>S1 检测运行时的设备身份与编排开关（Inspection 配置节）。</summary>
public sealed class InspectionRuntimeOptions
{
    public const string SectionName = "Inspection";

    public string PlcDeviceId { get; set; } = "PLC-01";

    public string CameraDeviceId { get; set; } = "CAM-01";

    public string ScaleDeviceId { get; set; } = "SCALE-01";

    /// <summary>Inspection 编排 Worker 总开关；设备台账未登记 PLC 前可关闭以避免恢复轮询噪音。</summary>
    public bool OrchestrationEnabled { get; set; } = true;
}

/// <summary>版本化重量判定策略配置（SITE-001）。任一字段缺失时判定 fail-closed。</summary>
public sealed class InspectionWeightPolicyOptions
{
    public string? PolicyVersion { get; set; }

    public decimal? TolerancePercent { get; set; }
}

internal sealed class ConfiguredWeightJudgmentPolicyProvider(
    IOptions<InspectionWeightPolicyOptions> options) : IWeightJudgmentPolicyProvider
{
    public ValueTask<WeightPolicyV1?> GetPolicyAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.PolicyVersion) ||
            settings.TolerancePercent is not (> 0 and <= 100))
        {
            return ValueTask.FromResult<WeightPolicyV1?>(null);
        }
        return ValueTask.FromResult<WeightPolicyV1?>(
            WeightPolicyV1.Create(settings.PolicyVersion!, settings.TolerancePercent!.Value));
    }
}

/// <summary>
/// Inspection.ProcessSignal 的 Single Writer executor。
/// 五类 PLC/设备信号共用一个内部 CommandType：每条信号提交一次业务事实，
/// 设备副作用只通过 SideEffectPlan 交给 Device Dispatch Worker，绝不在 Single Writer 内等待 I/O。
/// </summary>
internal sealed class InspectionProcessSignalCommandExecutor(
    IInspectionRepository inspectionRepository,
    IProductionRepository productionRepository,
    IWeightJudgmentPolicyProvider weightPolicyProvider,
    IOptions<InspectionRuntimeOptions> runtimeOptions,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.InspectionProcessSignal;

    private string PlcDeviceId => runtimeOptions.Value.PlcDeviceId;

    private string CameraDeviceId => runtimeOptions.Value.CameraDeviceId;

    private string ScaleDeviceId => runtimeOptions.Value.ScaleDeviceId;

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
                InspectionSignalKinds.QrRequest => await HandleQrRequestAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.QrResult => await HandleQrResultAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.ScaleRequest => await HandleScaleRequestAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.ScaleResult => await HandleScaleResultAsync(intent, command, cancellationToken).ConfigureAwait(false),
                InspectionSignalKinds.CompletionEvidence => await HandleCompletionEvidenceAsync(intent, command, cancellationToken).ConfigureAwait(false),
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

    // QR 到位请求（INS-001/002）：Seq 幂等；有活动批次才触发 CAM-01。
    private async ValueTask<CommandExecutionResult> HandleQrRequestAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        if (await inspectionRepository.IsSeqProcessedAsync(InspectionSeqCursors.QrRequest, intent.Seq, cancellationToken).ConfigureAwait(false))
        {
            return CommandExecutionResult.Completed();
        }
        var activeBatch = await productionRepository.FindActiveBatchAsync(cancellationToken).ConfigureAwait(false);
        if (activeBatch is null)
        {
            var rejection = await inspectionRepository.TryCommitQrRejectionAsync(
                BuildEvent(InspectionEventKinds.QrRequestRejected, intent.Seq, null, "NoActiveBatch",
                    "QR arrival request rejected: no Active Batch."),
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            if (!rejection.Committed)
            {
                return CommandExecutionResult.Completed();
            }
            return CommandExecutionResult.RequiresDispatch(
                WriteQrResultPlan(command, rejection.ResultSeq, null, "NoActiveBatch"));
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

    // 读码结果（INS-003/008/013）：Good/Fresh 才建立身份；重复身份阻断。
    private async ValueTask<CommandExecutionResult> HandleQrResultAsync(
        InspectionSignalIntent intent,
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        var quality = ParseQuality(intent.Quality);
        var freshness = ParseFreshness(intent.Freshness);
        var code = intent.Code?.Trim();
        var readValid = !string.IsNullOrWhiteSpace(code) &&
            code.Length <= 128 &&
            quality == DeviceQuality.Good &&
            freshness == DeviceFreshness.Fresh;
        if (!readValid)
        {
            return await RejectQrAsync(
                command,
                InspectionEventKinds.QrReadFailed,
                intent.Seq,
                "ReadFailed",
                $"CAM-01 result is not a usable identity (Quality={intent.Quality}, Freshness={intent.Freshness}).",
                cancellationToken).ConfigureAwait(false);
        }
        var existing = await inspectionRepository.FindBoxFlowAsync(code!, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return await RejectQrAsync(
                command,
                InspectionEventKinds.QrIdentityDuplicate,
                intent.Seq,
                "IdentityDuplicate",
                $"Barcode '{code}' already owns a BoxFlow in the active production window.",
                cancellationToken).ConfigureAwait(false);
        }
        var activeBatch = await productionRepository.FindActiveBatchAsync(cancellationToken).ConfigureAwait(false);
        if (activeBatch is null)
        {
            return await RejectQrAsync(
                command,
                InspectionEventKinds.QrRequestRejected,
                intent.Seq,
                "NoActiveBatch",
                "QR identity cannot be established without an Active Batch.",
                cancellationToken).ConfigureAwait(false);
        }
        var flow = BoxFlow.Create(code!, activeBatch.Id, activeBatch.Recipe, intent.Seq, UtcNow());
        var resultSeq = await inspectionRepository.CommitBoxFlowIdentityAsync(flow, NextCursor(), cancellationToken).ConfigureAwait(false);
        return CommandExecutionResult.RequiresDispatch(
            WriteQrResultPlan(command, resultSeq, flow.Id, null));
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
        var flow = string.IsNullOrEmpty(barcode)
            ? null
            : await inspectionRepository.FindBoxFlowAsync(barcode!, cancellationToken).ConfigureAwait(false);
        if (flow is null || (flow.Stage != BoxFlowStage.Identified && !(flow.Stage == BoxFlowStage.Weighing && flow.ScaleReqSeq == intent.Seq)))
        {
            return await RejectScaleRequestAsync(
                command,
                intent.Seq,
                barcode,
                flow is null
                    ? "IdentityMismatch: PLC barcode has no BoxFlow in the active production window."
                    : $"IdentityMismatch: BoxFlow '{flow.Id}' is in stage {flow.Stage} and cannot begin weighing.",
                cancellationToken).ConfigureAwait(false);
        }
        if (flow.Stage == BoxFlowStage.Weighing)
        {
            return CommandExecutionResult.Completed();
        }
        var expectedVersion = flow.Version;
        if (!flow.BeginWeighing(intent.Seq, UtcNow()))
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
        var flow = string.IsNullOrEmpty(barcode)
            ? null
            : await inspectionRepository.FindBoxFlowAsync(barcode!, cancellationToken).ConfigureAwait(false);
        if (flow is null || flow.Stage != BoxFlowStage.Weighing || flow.ScaleReqSeq != intent.Seq)
        {
            await inspectionRepository.TryCommitCompletionEvidenceAsync(
                null,
                null,
                BuildEvent(InspectionEventKinds.OrphanScaleResult, intent.Seq, barcode,
                    "OrphanScaleResult",
                    $"Scale result does not match a Weighing BoxFlow (seq {intent.Seq})."),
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
        if (intent.WeightKg is decimal weightKg && weightKg > 0)
        {
            var unit = string.IsNullOrWhiteSpace(intent.WeightUnit) ? "kg" : intent.WeightUnit!.Trim();
            judgment = WeightJudgment.Evaluate(
                flow.Recipe.NominalPackedUnitWeightKg,
                policy,
                new WeightEvidence(weightKg, unit, quality, freshness, stable, observedAt));
        }
        else
        {
            judgment = new WeightJudgmentOutcome.NotJudgable(
                "WeightEvidenceInvalid",
                "No positive weight reading accompanied the scale dispatch result.");
        }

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
            UtcNow());
        var resultSeq = await inspectionRepository.CommitWeightResultAsync(flow, expectedVersion, NextCursor(), cancellationToken).ConfigureAwait(false);
        if (judgment is WeightJudgmentOutcome.Judged judged)
        {
            return CommandExecutionResult.RequiresDispatch(
                WriteWeightResultPlan(command, resultSeq, judged.Verdict, judged.Reason));
        }
        // NotJudgable：fail-closed，不向 PLC 输出业务判定；流程已 Blocked，等待恢复处置。
        return CommandExecutionResult.Completed();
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
                BuildEvent(InspectionEventKinds.OrphanCompletionEvidence, intent.Seq, null,
                    "InvalidCompletionDecision",
                    $"PLC done evidence seq {intent.Seq} carries decision '{intent.Decision}'."),
                intent.Seq,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        var flow = await inspectionRepository.FindFirstBoxFlowInStageAsync(BoxFlowStage.Judged, cancellationToken).ConfigureAwait(false);
        if (flow is null)
        {
            await inspectionRepository.TryCommitCompletionEvidenceAsync(
                null,
                null,
                BuildEvent(InspectionEventKinds.OrphanCompletionEvidence, intent.Seq, null,
                    "OrphanCompletionEvidence",
                    $"PLC done evidence seq {intent.Seq} has no Judged BoxFlow."),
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

    private async ValueTask<CommandExecutionResult> RejectQrAsync(
        ProductionCommand command,
        string eventKind,
        long seq,
        string code,
        string detail,
        CancellationToken cancellationToken)
    {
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
            WriteQrResultPlan(command, rejection.ResultSeq, null, code));
    }

    private async ValueTask<CommandExecutionResult> RejectScaleRequestAsync(
        ProductionCommand command,
        long seq,
        string? barcode,
        string detail,
        CancellationToken cancellationToken)
    {
        var rejection = await inspectionRepository.TryCommitScaleRejectionAsync(
            BuildEvent(InspectionEventKinds.ScaleIdentityMismatch, seq, barcode, "IdentityMismatch", detail),
            NextCursor(),
            cancellationToken).ConfigureAwait(false);
        if (!rejection.Committed)
        {
            return CommandExecutionResult.Completed();
        }
        return CommandExecutionResult.RequiresDispatch(
            WriteWeightResultPlan(command, rejection.ResultSeq, WeightVerdict.Ng, detail));
    }

    private ProductionSideEffectPlan WriteQrResultPlan(
        ProductionCommand command,
        long resultSeq,
        string? barcode,
        string? rejectReason) => Plan(
        command,
        "Inspection.QrWriteback",
        PlcDeviceId,
        "PlcHandshake.V1:Operation.WriteQrResult",
        JsonSerializer.Serialize(new
        {
            resultSeq,
            barcode = barcode ?? string.Empty,
            rejectReason = rejectReason ?? string.Empty,
        }, JsonOptions));

    private ProductionSideEffectPlan WriteWeightResultPlan(
        ProductionCommand command,
        long resultSeq,
        WeightVerdict decision,
        string reason) => Plan(
        command,
        "Inspection.WeightWriteback",
        PlcDeviceId,
        "PlcHandshake.V1:Operation.WriteWeightResult",
        JsonSerializer.Serialize(new
        {
            resultSeq,
            decision = decision.ToString(),
            reason,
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
