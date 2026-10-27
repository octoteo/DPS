using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Domain.Production;

/// <summary>
/// 单箱流程聚合（INS-001..013）。身份即 <see cref="Id"/>（BoxFlowId = Barcode），
/// 同一活动生产窗口内唯一；S1 只覆盖读码与称重两个物理工位。
/// </summary>
public sealed class BoxFlow
{
    private BoxFlow() { }

    public string Id { get; private set; } = string.Empty;
    public Guid? BatchId { get; private set; }
    public RecipeProductionSnapshot? Recipe { get; private set; }
    public decimal? GrossWeightKg { get; private set; }
    public decimal? NetWeightKg { get; private set; }
    public string MaterialBindingStatus { get; private set; } = "Bound";
    public BoxFlowStage Stage { get; private set; }
    public long Version { get; private set; }
    public long QrReqSeq { get; private set; }
    public long? QrResultSeq { get; private set; }
    public long? ScaleReqSeq { get; private set; }
    public long? WeightResultSeq { get; private set; }
    public long? RoutingReqSeq { get; private set; }
    public PalletRoute? Route { get; private set; }
    public string? RoutingPolicyVersion { get; private set; }
    public long? RouteResultSeq { get; private set; }
    public DateTimeOffset? RoutedAt { get; private set; }
    public decimal? WeightKg { get; private set; }
    public string? WeightUnit { get; private set; }
    public DeviceQuality WeightQuality { get; private set; }
    public DeviceFreshness WeightFreshness { get; private set; }
    public bool WeightStable { get; private set; }
    public DateTimeOffset? WeightObservedAt { get; private set; }
    public string? PolicyVersion { get; private set; }
    public decimal? DeviationKg { get; private set; }
    public decimal? DeviationPercent { get; private set; }
    public WeightVerdict? Verdict { get; private set; }
    public string? JudgmentReason { get; private set; }
    public BoxFlowBlockReason? BlockedReason { get; private set; }
    public string? BlockDetail { get; private set; }
    public DateTimeOffset IdentifiedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public string? RawText { get; private set; }
    public string? LotNumber { get; private set; }
    public string? LineCode { get; private set; }
    public DateTimeOffset? ProducedAt { get; private set; }
    public IReadOnlyDictionary<string, string> Metadata { get; private set; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>身份建立提交点（INS-003）：Barcode 已持久化后才允许回写 PLC。</summary>
    public static BoxFlow Create(
        string barcode,
        Guid? batchId,
        RecipeProductionSnapshot? recipe,
        long qrReqSeq,
        DateTimeOffset now,
        decimal? grossWeightKg = null,
        decimal? netWeightKg = null,
        string materialBindingStatus = "Bound",
        string? rawText = null,
        string? lotNumber = null,
        string? lineCode = null,
        DateTimeOffset? producedAt = null,
        IReadOnlyDictionary<string, string>? metadata = null,
        decimal? measuredWeightKg = null)
    {
        var identity = NormalizeBarcode(barcode);
        if (recipe is not null && recipe.NominalPackedUnitWeightKg is < 0)
        {
            throw new DomainRuleException(
                "InvalidRecipeProductionSnapshot",
                "The frozen production snapshot carries an invalid nominal packed unit weight.");
        }
        var status = recipe is null ? "Pending" : materialBindingStatus;
        return new BoxFlow
        {
            Id = identity,
            BatchId = batchId,
            Recipe = recipe,
            GrossWeightKg = grossWeightKg,
            NetWeightKg = netWeightKg,
            MaterialBindingStatus = status,
            Stage = BoxFlowStage.Identified,
            Version = 1,
            QrReqSeq = qrReqSeq,
            WeightKg = measuredWeightKg,
            WeightUnit = measuredWeightKg.HasValue ? "kg" : null,
            WeightQuality = measuredWeightKg.HasValue ? DeviceQuality.Good : DeviceQuality.Unknown,
            WeightFreshness = measuredWeightKg.HasValue ? DeviceFreshness.Fresh : DeviceFreshness.Unknown,
            WeightStable = measuredWeightKg.HasValue,
            WeightObservedAt = measuredWeightKg.HasValue ? now : null,
            IdentifiedAt = now,
            UpdatedAt = now,
            RawText = rawText,
            LotNumber = lotNumber,
            LineCode = lineCode,
            ProducedAt = producedAt,
            Metadata = metadata ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        };
    }

    /// <summary>由结构化 QrCodePayload 便捷创建 BoxFlow 聚合根。</summary>
    public static BoxFlow Create(
        QrCodePayload payload,
        Guid? batchId,
        RecipeProductionSnapshot? recipe,
        long qrReqSeq,
        DateTimeOffset now,
        string materialBindingStatus = "Bound")
    {
        ArgumentNullException.ThrowIfNull(payload);
        return Create(
            payload.Barcode,
            batchId,
            recipe,
            qrReqSeq,
            now,
            payload.GrossWeightKg,
            payload.NetWeightKg,
            materialBindingStatus,
            payload.RawText,
            payload.LotNumber,
            payload.LineCode,
            payload.ProducedAt,
            payload.Metadata);
    }

    /// <summary>异步为待关联物料的在途箱体绑定配方与物料事实。</summary>
    public void BindRecipe(RecipeProductionSnapshot recipe, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(recipe);

        // 阶段守卫 1: 机械手作业活跃阶段严禁篡改（防撞机、防坠箱、防混料）
        if (Stage is BoxFlowStage.Picking or BoxFlowStage.HeldByRobot or BoxFlowStage.Placing)
        {
            throw new DomainRuleException(
                "IllegalStageForRecipeBinding",
                $"BoxFlow '{Id}' is in active robotic manipulation stage '{Stage}'; recipe tampering is strictly prohibited to prevent collision and material mixing.");
        }

        // 阶段守卫 2: 终态阶段严禁篡改
        if (Stage is BoxFlowStage.Placed or BoxFlowStage.RejectedNg or BoxFlowStage.Blocked)
        {
            throw new DomainRuleException(
                "BoxFlowAlreadyTerminal",
                $"BoxFlow '{Id}' already ended as '{Stage}'; recipe cannot be modified.");
        }

        if (recipe.NominalPackedUnitWeightKg is < 0)
        {
            throw new DomainRuleException(
                "InvalidRecipeProductionSnapshot",
                "The frozen production snapshot carries an invalid nominal packed unit weight.");
        }
        Recipe = recipe;
        MaterialBindingStatus = "Bound";
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 修正或更新纸箱标称重量（毛重与净重）。
    /// </summary>
    public void UpdateNominalWeights(decimal? grossWeightKg, decimal? netWeightKg, DateTimeOffset now)
    {
        UpdateWeights(grossWeightKg, netWeightKg, WeightKg, now);
    }

    /// <summary>
    /// 修正或更新纸箱重量（标称毛重、净重与实测重量）。
    /// </summary>
    public void UpdateWeights(decimal? grossWeightKg, decimal? netWeightKg, decimal? measuredWeightKg, DateTimeOffset now)
    {
        if (Stage is BoxFlowStage.Picking or BoxFlowStage.HeldByRobot or BoxFlowStage.Placing)
        {
            throw new DomainRuleException(
                "IllegalStageForWeightUpdate",
                $"BoxFlow '{Id}' is in active robotic manipulation stage '{Stage}'; weight modification is strictly prohibited.");
        }
        if (Stage is BoxFlowStage.Placed or BoxFlowStage.RejectedNg or BoxFlowStage.Blocked)
        {
            throw new DomainRuleException(
                "BoxFlowAlreadyTerminal",
                $"BoxFlow '{Id}' already ended as '{Stage}'; weight cannot be modified.");
        }
        if (grossWeightKg is < 0 || netWeightKg is < 0 || measuredWeightKg is < 0)
        {
            throw new DomainRuleException(
                "InvalidWeightValue",
                "Weight values must be non-negative.");
        }
        GrossWeightKg = grossWeightKg;
        NetWeightKg = netWeightKg;
        if (measuredWeightKg.HasValue)
        {
            WeightKg = measuredWeightKg.Value;
            WeightUnit ??= "kg";
            WeightQuality = DeviceQuality.Good;
            WeightFreshness = DeviceFreshness.Fresh;
            WeightStable = true;
            WeightObservedAt = now;
        }
        else
        {
            WeightKg = null;
        }
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 人工或管理指令作废/移出在途纸箱。
    /// </summary>
    public void Remove(string? reason, DateTimeOffset now)
    {
        if (Stage is BoxFlowStage.Picking or BoxFlowStage.HeldByRobot or BoxFlowStage.Placing)
        {
            throw new DomainRuleException(
                "IllegalStageForRemoval",
                $"BoxFlow '{Id}' is in active robotic manipulation stage '{Stage}'; removal is strictly prohibited to prevent robotic collision.");
        }
        if (Stage is BoxFlowStage.Placed or BoxFlowStage.RejectedNg)
        {
            throw new DomainRuleException(
                "BoxFlowAlreadyTerminal",
                $"BoxFlow '{Id}' already ended as '{Stage}'; cannot remove again.");
        }

        Stage = BoxFlowStage.RejectedNg;
        Verdict = WeightVerdict.Ng;
        JudgmentReason = string.IsNullOrWhiteSpace(reason) ? "Operator removed" : $"Operator removed: {reason.Trim()}";
        EndedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 富化 MES 提供的物料配方与标称重量数据（异步解耦补齐）。
    /// 当处于抓取或已完成阶段时，严格禁止修改配方与重量，杜绝混料与撞机事故。
    /// </summary>
    public void Enrich(
        RecipeProductionSnapshot? recipe,
        decimal? grossWeightKg,
        decimal? netWeightKg,
        DateTimeOffset now)
    {
        // 阶段防护：已进入码垛执行或终态的箱体禁止篡改
        if (Stage is BoxFlowStage.Picking or BoxFlowStage.HeldByRobot or BoxFlowStage.Placing or BoxFlowStage.Placed or BoxFlowStage.RejectedNg or BoxFlowStage.Blocked)
        {
            return;
        }

        if (recipe is not null)
        {
            if (recipe.NominalPackedUnitWeightKg is < 0)
            {
                throw new DomainRuleException(
                    "InvalidRecipeProductionSnapshot",
                    "The frozen production snapshot carries an invalid nominal packed unit weight.");
            }
            Recipe = recipe;
            MaterialBindingStatus = "Bound";
        }

        // 仅在当前未具备有效毛重时接受 MES 富化（条码物理自带毛重优先级高于 MES）
        if (grossWeightKg is > 0 && GrossWeightKg is not > 0)
        {
            GrossWeightKg = grossWeightKg;
        }

        if (netWeightKg is > 0 && NetWeightKg is not > 0)
        {
            NetWeightKg = netWeightKg;
        }

        UpdatedAt = now;
        Version++;
    }

    /// <summary>称重到位且身份一致（INS-004）：只接受 Identified 阶段，同 Seq 幂等。</summary>
    public bool BeginWeighing(long scaleReqSeq, DateTimeOffset now)
    {
        if (Stage == BoxFlowStage.Weighing && ScaleReqSeq == scaleReqSeq)
        {
            return false;
        }
        if (Stage != BoxFlowStage.Identified)
        {
            throw new DomainRuleException(
                "IdentityMismatch",
                $"BoxFlow '{Id}' is in stage {Stage} and cannot begin weighing.");
        }
        ScaleReqSeq = scaleReqSeq;
        Stage = BoxFlowStage.Weighing;
        UpdatedAt = now;
        Version++;
        return true;
    }

    /// <summary>
    /// 提交判定与重量证据（Tx A）。CONTINUE/NG 仍需 PLC 完成证据才转为终态（INS-006/007）；
    /// 系统性不可判定时阻断且不产生业务判定（INS-008/010）。
    /// </summary>
    public void ApplyWeightResult(
        WeightJudgmentOutcome judgment,
        decimal? weightKg,
        string? unit,
        DeviceQuality quality,
        DeviceFreshness freshness,
        bool stable,
        DateTimeOffset observedAt,
        string policyVersion,
        DateTimeOffset now)
    {
        if (Stage != BoxFlowStage.Weighing)
        {
            throw new DomainRuleException(
                "WeighingStageRequired",
                $"BoxFlow '{Id}' is in stage {Stage} and cannot accept a weight result.");
        }
        WeightKg = weightKg;
        WeightUnit = unit;
        WeightQuality = quality;
        WeightFreshness = freshness;
        WeightStable = stable;
        WeightObservedAt = observedAt;
        PolicyVersion = policyVersion;
        switch (judgment)
        {
            case WeightJudgmentOutcome.Judged judged:
                Verdict = judged.Verdict;
                DeviationKg = judged.DeviationKg;
                DeviationPercent = judged.DeviationPercent;
                JudgmentReason = judged.Reason;
                Stage = BoxFlowStage.Judged;
                break;
            case WeightJudgmentOutcome.NotJudgable notJudgable:
                Stage = BoxFlowStage.Blocked;
                BlockedReason = notJudgable.Code switch
                {
                    "WeightPolicyUnconfigured" => BoxFlowBlockReason.WeightPolicyUnconfigured,
                    "WeightBaselineMissing" => BoxFlowBlockReason.WeightBaselineMissing,
                    _ => BoxFlowBlockReason.WeightEvidenceInvalid,
                };
                BlockDetail = notJudgable.Reason;
                EndedAt = now;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(judgment), judgment, null);
        }
        UpdatedAt = now;
        Version++;
    }

    /// <summary>消费 PLC 物理完成证据（INS-007）：只有判定结果与物理证据一致才提交终态事实。</summary>
    public bool CompleteFromEvidence(WeightVerdict physicalVerdict, long doneSeq, DateTimeOffset now)
    {
        if (Stage != BoxFlowStage.Judged)
        {
            throw new DomainRuleException(
                "JudgedStageRequired",
                $"BoxFlow '{Id}' is in stage {Stage} and cannot consume completion evidence.");
        }
        if (Verdict is null || physicalVerdict != Verdict)
        {
            Stage = BoxFlowStage.Blocked;
            BlockedReason = BoxFlowBlockReason.CompletionConflict;
            BlockDetail = $"PLC done evidence (seq {doneSeq}) reports {physicalVerdict} while the committed judgment is {Verdict}.";
            EndedAt = now;
            UpdatedAt = now;
            Version++;
            return true;
        }
        Stage = Verdict == WeightVerdict.Continue ? BoxFlowStage.Weighed : BoxFlowStage.RejectedNg;
        EndedAt = now;
        UpdatedAt = now;
        Version++;
        return true;
    }

    /// <summary>称重派发结果未知或完成证据冲突时的 fail-closed 阻断（INS-010）。</summary>
    public void Block(BoxFlowBlockReason reason, string? detail, DateTimeOffset now)
    {
        if (Stage is BoxFlowStage.Weighed or BoxFlowStage.RejectedNg or BoxFlowStage.Routed)
        {
            throw new DomainRuleException(
                "BoxFlowAlreadyTerminal",
                $"BoxFlow '{Id}' already ended as {Stage}.");
        }
        Stage = BoxFlowStage.Blocked;
        BlockedReason = reason;
        BlockDetail = detail;
        EndedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// S2 到位且身份一致（RTE-001/002）：只接受 Weighed 阶段；同 Seq 幂等。
    /// NG（RejectedNg）与阻断流程不进入 S2 路由。
    /// </summary>
    public bool BeginRouting(long routingReqSeq, DateTimeOffset now)
    {
        if (Stage == BoxFlowStage.Routing && RoutingReqSeq == routingReqSeq)
        {
            return false;
        }
        if (Stage != BoxFlowStage.Weighed)
        {
            throw new DomainRuleException(
                "RouteIdentityMismatch",
                $"BoxFlow '{Id}' is in stage {Stage} and cannot begin routing.");
        }
        RoutingReqSeq = routingReqSeq;
        Stage = BoxFlowStage.Routing;
        UpdatedAt = now;
        Version++;
        return true;
    }

    /// <summary>
    /// 提交路由决策（RTE-003/004，Tx A）：身份一致与策略判定完成后落库；
    /// 回写 Route + Barcode + RouteResultSeq 派发完成后仍需物理完成证据才转 Routed（RTE-005）。
    /// </summary>
    public void ApplyRouteDecision(PalletRoute route, string routingPolicyVersion, DateTimeOffset now)
    {
        if (Stage != BoxFlowStage.Routing)
        {
            throw new DomainRuleException(
                "RoutingStageRequired",
                $"BoxFlow '{Id}' is in stage {Stage} and cannot accept a routing decision.");
        }
        Route = route;
        RoutingPolicyVersion = routingPolicyVersion;
        Stage = BoxFlowStage.RouteCommitted;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>消费 PLC 分流物理完成证据（RTE-005）：证据路由与判定一致才提交 Routed 终态。</summary>
    public bool CompleteRouting(PalletRoute physicalRoute, long doneSeq, DateTimeOffset now)
    {
        if (Stage != BoxFlowStage.RouteCommitted)
        {
            throw new DomainRuleException(
                "RouteCommittedStageRequired",
                $"BoxFlow '{Id}' is in stage {Stage} and cannot consume routing completion evidence.");
        }
        if (Route is null || physicalRoute != Route)
        {
            Stage = BoxFlowStage.Blocked;
            BlockedReason = BoxFlowBlockReason.RouteCompletionConflict;
            BlockDetail = $"PLC routing done evidence (seq {doneSeq}) reports {physicalRoute} while the committed route is {Route}.";
            EndedAt = now;
            UpdatedAt = now;
            Version++;
            return true;
        }
        if (Route == PalletRoute.Manual)
        {
            Stage = BoxFlowStage.Placed;
            RoutedAt = now;
            EndedAt = now;
            UpdatedAt = now;
            Version++;
            return true;
        }
        Stage = BoxFlowStage.Routed;
        RoutedAt = now;
        EndedAt = null;
        UpdatedAt = now;
        Version++;
        return true;
    }

    public bool IsUnfinished => Stage is BoxFlowStage.Identified or BoxFlowStage.Weighing or BoxFlowStage.Judged or BoxFlowStage.Routing or BoxFlowStage.RouteCommitted or BoxFlowStage.Picking or BoxFlowStage.HeldByRobot or BoxFlowStage.Placing;

    /// <summary>Pick 任务提交后进入 Picking（Routed 只等待抓取到位）。</summary>
    public void BeginPicking(DateTimeOffset now)
    {
        if (Stage != BoxFlowStage.Routed)
        {
            throw new DomainRuleException(
                "PickIdentityMismatch",
                $"BoxFlow '{Id}' is in stage {Stage} and cannot begin picking.");
        }
        Stage = BoxFlowStage.Picking;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 对账确认仍在抓取点（ConfirmedStillAtPickStation）：流程从 Picking 回退至 Routed 等待重新抓取。
    /// </summary>
    public void ReturnToRouted(DateTimeOffset now)
    {
        if (Stage != BoxFlowStage.Picking)
        {
            throw new DomainRuleException(
                "PickStageRequired",
                $"BoxFlow '{Id}' is in stage {Stage} and cannot return to Routed.");
        }
        Stage = BoxFlowStage.Routed;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Pick Done（Ok）后进入 HeldByRobot（PLZ-004）。</summary>
    public void MarkHeldByRobot(DateTimeOffset now)
    {
        if (Stage != BoxFlowStage.Picking)
        {
            throw new DomainRuleException(
                "PickStageRequired",
                $"BoxFlow '{Id}' is in stage {Stage} and cannot be held by a robot.");
        }
        Stage = BoxFlowStage.HeldByRobot;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Place 任务提交后进入 Placing。</summary>
    public void BeginPlacing(DateTimeOffset now)
    {
        if (Stage != BoxFlowStage.HeldByRobot)
        {
            throw new DomainRuleException(
                "HeldByRobotRequired",
                $"BoxFlow '{Id}' is in stage {Stage} and cannot begin placing.");
        }
        Stage = BoxFlowStage.Placing;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Place Done 原子提交成功后进入 Placed（流程终点）。</summary>
    public void MarkPlaced(DateTimeOffset now)
    {
        if (Stage != BoxFlowStage.Placing)
        {
            throw new DomainRuleException(
                "PlacingStageRequired",
                $"BoxFlow '{Id}' is in stage {Stage} and cannot be placed.");
        }
        Stage = BoxFlowStage.Placed;
        EndedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>根据纸箱几何尺寸与实测/名义重量，决策吸盘开启数量 (1~3)。</summary>
    public int DecideSuctionCups() =>
        PalletKinematics.DecideSuctionCups(
            Recipe?.PackagingMaterialLengthMm ?? 0m,
            Recipe?.PackagingMaterialWidthMm ?? 0m,
            WeightKg ?? Recipe?.NominalPackedUnitWeightKg ?? 0m);

    public static BoxFlow Rehydrate(
        string id,
        Guid? batchId,
        RecipeProductionSnapshot? recipe,
        BoxFlowStage stage,
        long version,
        long qrReqSeq,
        long? qrResultSeq,
        long? scaleReqSeq,
        long? weightResultSeq,
        long? routingReqSeq,
        PalletRoute? route,
        string? routingPolicyVersion,
        long? routeResultSeq,
        DateTimeOffset? routedAt,
        decimal? weightKg,
        string? weightUnit,
        DeviceQuality weightQuality,
        DeviceFreshness weightFreshness,
        bool weightStable,
        DateTimeOffset? weightObservedAt,
        string? policyVersion,
        decimal? deviationKg,
        decimal? deviationPercent,
        WeightVerdict? verdict,
        string? judgmentReason,
        BoxFlowBlockReason? blockedReason,
        string? blockDetail,
        DateTimeOffset identifiedAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? endedAt,
        decimal? grossWeightKg = null,
        decimal? netWeightKg = null,
        string materialBindingStatus = "Bound",
        string? rawText = null,
        string? lotNumber = null,
        string? lineCode = null,
        DateTimeOffset? producedAt = null,
        IReadOnlyDictionary<string, string>? metadata = null)
    {
        return new BoxFlow
        {
            Id = id,
            BatchId = batchId,
            Recipe = recipe,
            GrossWeightKg = grossWeightKg,
            NetWeightKg = netWeightKg,
            MaterialBindingStatus = materialBindingStatus,
            Stage = stage,
            Version = version,
            QrReqSeq = qrReqSeq,
            QrResultSeq = qrResultSeq,
            ScaleReqSeq = scaleReqSeq,
            WeightResultSeq = weightResultSeq,
            RoutingReqSeq = routingReqSeq,
            Route = route,
            RoutingPolicyVersion = routingPolicyVersion,
            RouteResultSeq = routeResultSeq,
            RoutedAt = routedAt,
            WeightKg = weightKg,
            WeightUnit = weightUnit,
            WeightQuality = weightQuality,
            WeightFreshness = weightFreshness,
            WeightStable = weightStable,
            WeightObservedAt = weightObservedAt,
            PolicyVersion = policyVersion,
            DeviationKg = deviationKg,
            DeviationPercent = deviationPercent,
            Verdict = verdict,
            JudgmentReason = judgmentReason,
            BlockedReason = blockedReason,
            BlockDetail = blockDetail,
            IdentifiedAt = identifiedAt,
            UpdatedAt = updatedAt,
            EndedAt = endedAt,
            RawText = rawText,
            LotNumber = lotNumber,
            LineCode = lineCode,
            ProducedAt = producedAt,
            Metadata = metadata ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        };
    }

    public static string NormalizeBarcode(string barcode)
    {
        var identity = barcode.Trim();
        if (identity.Length is 0 or > 128)
        {
            throw new DomainRuleException(
                "InvalidBoxIdentity",
                "A BoxFlow identity must contain 1..128 characters.");
        }
        return identity;
    }

    /// <summary>仓库在同一事务内分配 PLC 回写结果序号后回填（分配即承诺回写）。</summary>
    public void MarkQrResultSeqAllocated(long resultSeq) => QrResultSeq = resultSeq;

    public void MarkWeightResultSeqAllocated(long resultSeq) => WeightResultSeq = resultSeq;

    public void MarkRouteResultSeqAllocated(long resultSeq) => RouteResultSeq = resultSeq;
}
