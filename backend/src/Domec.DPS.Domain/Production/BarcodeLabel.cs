using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Domain.Production;

/// <summary>
/// 条码标签聚合根（坚持一物一码）。
/// 统一承载标签业务主数据（MES 同步 / Excel 导入 / 人工新建 / 产线扫码）与产线过站执行状态。
/// </summary>
public sealed class BarcodeLabel
{
    private BarcodeLabel() { }

    /// <summary>条码号（全局唯一主键，一物一码）。</summary>
    public string Id { get; private set; } = string.Empty;

    /// <summary>条码号别名。</summary>
    public string Barcode => Id;

    public string? WorkOrderCode { get; private set; }
    public string? FinishedMaterialCode { get; private set; }
    public string? FinishedMaterialName { get; private set; }
    public DateTimeOffset? ProducedAt { get; private set; }
    public decimal? GrossWeightKg { get; private set; }
    public decimal? NetWeightKg { get; private set; }

    /// <summary>实际重量 (kg)，支持产线称重回填或导入/人工录入。</summary>
    public decimal? WeightKg { get; private set; }
    public string? Remark { get; private set; }

    public LabelSource Source { get; private set; }
    public string MaterialBindingStatus { get; private set; } = "Pending";
    public LabelStatus Status { get; private set; }
    public LinePassStage LineStage { get; private set; }
    public DateTimeOffset? MesSyncedAt { get; private set; }
    public string? RawText { get; private set; }
    public IReadOnlyDictionary<string, string> Metadata { get; private set; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public string? ReservedPalletStationId { get; private set; }

    /// <summary>
    /// S2 分流时绑定的托盘周期。
    /// 同一工位换托后周期会变化，放料前必须用它识别「绑定托已换掉」而不是静默沿用新托。
    /// </summary>
    public Guid? ReservedPalletCycleId { get; private set; }
    public RecipeProductionSnapshot? Recipe { get; private set; }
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
    public PalletRoute? Route { get; private set; }
    public string? RoutingPolicyVersion { get; private set; }
    public DateTimeOffset? RoutedAt { get; private set; }
    public LabelBlockReason? BlockedReason { get; private set; }
    public string? BlockDetail { get; private set; }

    public string? CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? IdentifiedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public long Version { get; private set; }

    public bool IsUnfinished => LineStage is
        LinePassStage.Identified or
        LinePassStage.Weighing or
        LinePassStage.Judged or
        LinePassStage.Routing or
        LinePassStage.RouteCommitted or
        LinePassStage.Picking or
        LinePassStage.HeldByRobot or
        LinePassStage.Placing;

    public bool IsActiveRoboticManipulation => LineStage is
        LinePassStage.Picking or
        LinePassStage.HeldByRobot or
        LinePassStage.Placing;

    public bool CanOverwriteByImport =>
        Status == LabelStatus.Created ||
        (Status == LabelStatus.InProgress && string.Equals(MaterialBindingStatus, "Pending", StringComparison.OrdinalIgnoreCase) && !IsActiveRoboticManipulation);

    /// <summary>
    /// 方案 A：仅当标签尚未完成码垛（非 Completed/Placed）且未处于机械手抓取中时，
    /// 允许 3011 重复扫码就地重置流转状态并更新毛/净重。
    /// </summary>
    public bool CanRescanReset =>
        Status != LabelStatus.Created &&
        Status != LabelStatus.Completed &&
        LineStage != LinePassStage.Placed &&
        !IsActiveRoboticManipulation;

    /// <summary>创建预建档标签（MES 同步 / Excel 导入 / 人工新建）。</summary>
    public static BarcodeLabel CreatePreRegistered(
        string barcode,
        LabelSource source,
        DateTimeOffset now,
        string? workOrderCode = null,
        string? finishedMaterialCode = null,
        string? finishedMaterialName = null,
        RecipeProductionSnapshot? recipe = null,
        decimal? grossWeightKg = null,
        decimal? netWeightKg = null,
        decimal? measuredWeightKg = null,
        DateTimeOffset? producedAt = null,
        string? remark = null,
        string? createdBy = null,
        DateTimeOffset? mesSyncedAt = null,
        IReadOnlyDictionary<string, string>? metadata = null)
    {
        var identity = NormalizeBarcode(barcode);
        ValidateNonNegativeWeights(grossWeightKg, netWeightKg, measuredWeightKg);
        ValidateRecipe(recipe);

        var matCode = NormalizeOptional(finishedMaterialCode) ?? recipe?.FinishedMaterialCode;
        var bindingStatus = !string.IsNullOrWhiteSpace(matCode) || recipe is not null ? "Bound" : "Pending";

        return new BarcodeLabel
        {
            Id = identity,
            WorkOrderCode = NormalizeOptional(workOrderCode),
            FinishedMaterialCode = matCode,
            FinishedMaterialName = NormalizeOptional(finishedMaterialName),
            ProducedAt = producedAt,
            GrossWeightKg = grossWeightKg,
            NetWeightKg = netWeightKg,
            WeightKg = measuredWeightKg,
            WeightUnit = measuredWeightKg.HasValue ? "kg" : null,
            WeightQuality = measuredWeightKg.HasValue ? DeviceQuality.Good : DeviceQuality.Unknown,
            WeightFreshness = measuredWeightKg.HasValue ? DeviceFreshness.Fresh : DeviceFreshness.Unknown,
            WeightStable = measuredWeightKg.HasValue,
            WeightObservedAt = measuredWeightKg.HasValue ? now : null,
            Remark = NormalizeOptional(remark),
            Source = source,
            MaterialBindingStatus = bindingStatus,
            Status = LabelStatus.Created,
            LineStage = LinePassStage.Idle,
            MesSyncedAt = mesSyncedAt,
            Metadata = metadata ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            Recipe = recipe,
            CreatedBy = NormalizeOptional(createdBy),
            CreatedAt = now,
            UpdatedAt = now,
            Version = 1,
        };
    }

    /// <summary>产线 CAM-01 首次扫码自动建档。</summary>
    public static BarcodeLabel CreateFromScan(
        string barcode,
        RecipeProductionSnapshot? recipe,
        DateTimeOffset now,
        string? workOrderCode = null,
        string? finishedMaterialCode = null,
        string? finishedMaterialName = null,
        decimal? grossWeightKg = null,
        decimal? netWeightKg = null,
        string? rawText = null,
        DateTimeOffset? producedAt = null,
        IReadOnlyDictionary<string, string>? metadata = null)
    {
        var identity = NormalizeBarcode(barcode);
        ValidateNonNegativeWeights(grossWeightKg, netWeightKg, null);
        ValidateRecipe(recipe);

        var matCode = NormalizeOptional(finishedMaterialCode) ?? recipe?.FinishedMaterialCode;
        var bindingStatus = !string.IsNullOrWhiteSpace(matCode) || recipe is not null ? "Bound" : "Pending";

        return new BarcodeLabel
        {
            Id = identity,
            WorkOrderCode = NormalizeOptional(workOrderCode),
            FinishedMaterialCode = matCode,
            FinishedMaterialName = NormalizeOptional(finishedMaterialName),
            ProducedAt = producedAt,
            GrossWeightKg = grossWeightKg,
            NetWeightKg = netWeightKg,
            Source = LabelSource.LineScan,
            MaterialBindingStatus = bindingStatus,
            Status = LabelStatus.InProgress,
            LineStage = LinePassStage.Identified,
            RawText = rawText,
            Metadata = metadata ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),

            Recipe = recipe,
            CreatedAt = now,
            IdentifiedAt = now,
            UpdatedAt = now,
            Version = 1,
        };
    }

    /// <summary>产线 CAM-01 扫码命中预建档（Created）标签时激活上机。</summary>
    public void ActivateFromScan(
        RecipeProductionSnapshot? resolvedRecipe,
        string? rawText,
        DateTimeOffset now,
        string? workOrderCode = null,
        string? finishedMaterialCode = null,
        string? finishedMaterialName = null,
        decimal? grossWeightKg = null,
        decimal? netWeightKg = null,
        IReadOnlyDictionary<string, string>? metadata = null)
    {
        if (Status != LabelStatus.Created || LineStage != LinePassStage.Idle)
        {
            throw new DomainRuleException(
                "IdentityDuplicate",
                $"Barcode '{Id}' is already in status '{Status}' (Stage: '{LineStage}') and cannot be scanned again.");
        }

        ValidateNonNegativeWeights(grossWeightKg, netWeightKg, null);
        ValidateRecipe(resolvedRecipe);
        BackfillScannedMasterData(workOrderCode, finishedMaterialCode, finishedMaterialName);

        if (grossWeightKg is > 0 && GrossWeightKg is not > 0)
        {
            GrossWeightKg = grossWeightKg;
        }
        if (netWeightKg is > 0 && NetWeightKg is not > 0)
        {
            NetWeightKg = netWeightKg;
        }
        if (metadata is { Count: > 0 })
        {
            Metadata = metadata;
        }

        if (Recipe is null && resolvedRecipe is not null)
        {
            Recipe = resolvedRecipe;
            FinishedMaterialCode ??= resolvedRecipe.FinishedMaterialCode;
            MaterialBindingStatus = "Bound";
        }

        RawText = rawText ?? RawText;
        Status = LabelStatus.InProgress;
        LineStage = LinePassStage.Identified;
        IdentifiedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 产线 CAM-01 重复扫到未码垛完成（InProgress/Blocked/Ng/Voided）的同一箱体时，
    /// 重置称重/分流/阻断状态并刷新毛净重与入站时间，保留主数据及已绑定的物料关联。
    /// </summary>
    public void ResetFromRescan(
        RecipeProductionSnapshot? resolvedRecipe,
        decimal? grossWeightKg,
        decimal? netWeightKg,
        string? rawText,
        IReadOnlyDictionary<string, string>? metadata,
        DateTimeOffset now,
        string? workOrderCode = null,
        string? finishedMaterialCode = null,
        string? finishedMaterialName = null)
    {
        if (!CanRescanReset)
        {
            throw new DomainRuleException(
                "IdentityDuplicate",
                $"Barcode '{Id}' is in status '{Status}' (Stage: '{LineStage}') and cannot be rescanned.");
        }

        ValidateNonNegativeWeights(grossWeightKg, netWeightKg, null);
        ValidateRecipe(resolvedRecipe);
        BackfillScannedMasterData(workOrderCode, finishedMaterialCode, finishedMaterialName);

        if (resolvedRecipe is not null)
        {
            Recipe = resolvedRecipe;
            FinishedMaterialCode ??= resolvedRecipe.FinishedMaterialCode;
            MaterialBindingStatus = "Bound";
        }

        if (grossWeightKg.HasValue)
        {
            GrossWeightKg = grossWeightKg;
        }
        if (netWeightKg.HasValue)
        {
            NetWeightKg = netWeightKg;
        }

        RawText = rawText ?? RawText;
        if (metadata is { Count: > 0 })
        {
            Metadata = metadata;
        }

        Status = LabelStatus.InProgress;
        LineStage = LinePassStage.Identified;
        WeightKg = null;
        WeightUnit = null;
        WeightQuality = default;
        WeightFreshness = default;
        WeightStable = false;
        WeightObservedAt = null;
        PolicyVersion = null;
        DeviationKg = null;
        DeviationPercent = null;
        Verdict = null;
        JudgmentReason = null;
        Route = null;
        ReservedPalletStationId = null;
        RoutingPolicyVersion = null;
        RoutedAt = null;
        BlockedReason = null;
        BlockDetail = null;
        EndedAt = null;
        IdentifiedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>扫码仅补写缺失的生产单号与成品物料，不覆盖已有主数据。</summary>
    private void BackfillScannedMasterData(
        string? workOrderCode,
        string? finishedMaterialCode,
        string? finishedMaterialName)
    {
        if (string.IsNullOrWhiteSpace(WorkOrderCode) && !string.IsNullOrWhiteSpace(workOrderCode))
        {
            WorkOrderCode = workOrderCode.Trim();
        }

        if (string.IsNullOrWhiteSpace(FinishedMaterialCode) && !string.IsNullOrWhiteSpace(finishedMaterialCode))
        {
            FinishedMaterialCode = finishedMaterialCode.Trim();
            MaterialBindingStatus = "Bound";
        }

        if (!string.IsNullOrWhiteSpace(FinishedMaterialCode) &&
            string.IsNullOrWhiteSpace(FinishedMaterialName) &&
            !string.IsNullOrWhiteSpace(finishedMaterialName))
        {
            FinishedMaterialName = finishedMaterialName.Trim();
        }
    }

    /// <summary>Excel 导入或 MES 同步遇到已存在的待上机标签时覆盖更新主数据。</summary>
    public void UpdateByImportOrSync(
        LabelSource source,
        string? workOrderCode,
        string? finishedMaterialCode,
        string? finishedMaterialName,
        RecipeProductionSnapshot? recipe,
        decimal? grossWeightKg,
        decimal? netWeightKg,
        decimal? measuredWeightKg,
        DateTimeOffset? producedAt,
        string? remark,
        DateTimeOffset now,
        DateTimeOffset? mesSyncedAt = null)
    {
        if (!CanOverwriteByImport)
        {
            throw new DomainRuleException(
                "LabelOverwriteConflict",
                $"Barcode '{Id}' is in status '{Status}' (Stage: '{LineStage}') and cannot be overwritten.");
        }

        ValidateNonNegativeWeights(grossWeightKg, netWeightKg, measuredWeightKg);
        ValidateRecipe(recipe);

        if (workOrderCode is not null) WorkOrderCode = NormalizeOptional(workOrderCode);
        var matCode = NormalizeOptional(finishedMaterialCode) ?? recipe?.FinishedMaterialCode;
        if (matCode is not null)
        {
            FinishedMaterialCode = matCode;
            MaterialBindingStatus = "Bound";
        }
        if (finishedMaterialName is not null) FinishedMaterialName = NormalizeOptional(finishedMaterialName);
        if (recipe is not null)
        {
            Recipe = recipe;
            MaterialBindingStatus = "Bound";
        }
        if (grossWeightKg.HasValue) GrossWeightKg = grossWeightKg;
        if (netWeightKg.HasValue) NetWeightKg = netWeightKg;
        if (measuredWeightKg.HasValue) ApplyManualMeasuredWeight(measuredWeightKg.Value, now);
        if (producedAt.HasValue) ProducedAt = producedAt;
        if (remark is not null) Remark = NormalizeOptional(remark);
        if (mesSyncedAt.HasValue) MesSyncedAt = mesSyncedAt;
        if (Status == LabelStatus.Created) Source = source;

        UpdatedAt = now;
        Version++;
    }

    /// <summary>人工绑定或换绑成品物料（及后台自动推导的配方快照）。</summary>
    public void BindMaterial(
        string finishedMaterialCode,
        string? finishedMaterialName,
        RecipeProductionSnapshot? recipe,
        DateTimeOffset now)
    {
        EnsureMutable();
        var normalizedCode = NormalizeOptional(finishedMaterialCode)
            ?? throw new DomainRuleException("MaterialCodeRequired", "Finished material code is required.");
        ValidateRecipe(recipe);

        FinishedMaterialCode = normalizedCode;
        FinishedMaterialName = NormalizeOptional(finishedMaterialName) ?? FinishedMaterialName;
        if (recipe is not null)
        {
            Recipe = recipe;
        }
        MaterialBindingStatus = "Bound";
        UpdatedAt = now;
        Version++;
    }

    /// <summary>后台或执行器补绑配方快照（兼容称重/码垛运行）。</summary>
    public void BindRecipe(RecipeProductionSnapshot recipe, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        EnsureMutable();
        ValidateRecipe(recipe);

        Recipe = recipe;
        FinishedMaterialCode ??= recipe.FinishedMaterialCode;
        MaterialBindingStatus = "Bound";
        UpdatedAt = now;
        Version++;
    }

    /// <summary>编辑标签主数据与重量。</summary>
    public void UpdateDetails(
        string? workOrderCode,
        string? finishedMaterialCode,
        string? finishedMaterialName,
        RecipeProductionSnapshot? recipe,
        decimal? grossWeightKg,
        decimal? netWeightKg,
        decimal? measuredWeightKg,
        string? remark,
        DateTimeOffset now)
    {
        EnsureMutable();
        ValidateNonNegativeWeights(grossWeightKg, netWeightKg, measuredWeightKg);
        ValidateRecipe(recipe);

        WorkOrderCode = NormalizeOptional(workOrderCode);
        if (!string.IsNullOrWhiteSpace(finishedMaterialCode))
        {
            FinishedMaterialCode = finishedMaterialCode.Trim();
            FinishedMaterialName = NormalizeOptional(finishedMaterialName);
            MaterialBindingStatus = "Bound";
        }
        if (recipe is not null)
        {
            Recipe = recipe;
            FinishedMaterialCode ??= recipe.FinishedMaterialCode;
            MaterialBindingStatus = "Bound";
        }

        GrossWeightKg = grossWeightKg;
        NetWeightKg = netWeightKg;
        if (measuredWeightKg.HasValue)
        {
            ApplyManualMeasuredWeight(measuredWeightKg.Value, now);
        }
        else
        {
            WeightKg = null;
        }

        Remark = NormalizeOptional(remark);
        UpdatedAt = now;
        Version++;
    }

    /// <summary>人工或管理指令作废标签。</summary>
    public void Void(string? reason, DateTimeOffset now)
    {
        if (IsActiveRoboticManipulation)
        {
            throw new DomainRuleException(
                "IllegalStageForRemoval",
                $"Barcode '{Id}' is in active robotic manipulation stage '{LineStage}'; removal is strictly prohibited.");
        }
        if (Status is LabelStatus.Completed or LabelStatus.Ng or LabelStatus.Voided)
        {
            throw new DomainRuleException(
                "LabelAlreadyTerminal",
                $"Barcode '{Id}' already ended with status '{Status}'; cannot void again.");
        }

        Status = LabelStatus.Voided;
        LineStage = LinePassStage.RejectedNg;
        Verdict = WeightVerdict.Ng;
        var cleanReason = NormalizeOptional(reason);
        JudgmentReason = cleanReason is null ? "Operator voided" : $"Operator voided: {cleanReason}";
        Remark = cleanReason ?? Remark;
        EndedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>MES 异步富化补齐物料与标称重量。</summary>
    public void Enrich(
        string? workOrderCode,
        string? finishedMaterialCode,
        string? finishedMaterialName,
        RecipeProductionSnapshot? recipe,
        decimal? grossWeightKg,
        decimal? netWeightKg,
        DateTimeOffset now)
    {
        if (IsActiveRoboticManipulation || Status is LabelStatus.Completed or LabelStatus.Ng or LabelStatus.Voided || LineStage == LinePassStage.Blocked)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(workOrderCode) && string.IsNullOrWhiteSpace(WorkOrderCode))
        {
            WorkOrderCode = workOrderCode.Trim();
        }
        if (!string.IsNullOrWhiteSpace(finishedMaterialCode) && string.IsNullOrWhiteSpace(FinishedMaterialCode))
        {
            FinishedMaterialCode = finishedMaterialCode.Trim();
            FinishedMaterialName ??= NormalizeOptional(finishedMaterialName);
            MaterialBindingStatus = "Bound";
        }
        if (recipe is not null)
        {
            ValidateRecipe(recipe);
            Recipe = recipe;
            FinishedMaterialCode ??= recipe.FinishedMaterialCode;
            MaterialBindingStatus = "Bound";
        }
        if (grossWeightKg is > 0 && GrossWeightKg is not > 0)
        {
            GrossWeightKg = grossWeightKg;
        }
        if (netWeightKg is > 0 && NetWeightKg is not > 0)
        {
            NetWeightKg = netWeightKg;
        }

        MesSyncedAt = now;
        UpdatedAt = now;
        Version++;
    }

    public bool CanBeginWeighing(bool allowReweigh = false) =>
        LineStage == LinePassStage.Identified ||
        (allowReweigh && (LineStage switch
        {
            LinePassStage.Judged or LinePassStage.Weighed => Status == LabelStatus.InProgress,
            LinePassStage.RejectedNg => Status == LabelStatus.Ng && Verdict == WeightVerdict.Ng && WeightObservedAt.HasValue,
            LinePassStage.Blocked => Status == LabelStatus.InProgress &&
                BlockedReason is LabelBlockReason.WeightEvidenceInvalid or LabelBlockReason.WeightPolicyUnconfigured
                    or LabelBlockReason.WeightBaselineMissing,
            _ => false,
        }));

    public bool BeginWeighing(DateTimeOffset now, bool allowReweigh = false)
    {
        if (LineStage == LinePassStage.Weighing)
        {
            return false;
        }
        if (!CanBeginWeighing(allowReweigh))
        {
            throw new DomainRuleException(
                "IdentityMismatch",
                $"标签「{Id}」当前无法开始称重。请核对 3012 工位条码和纸箱流转状态。");
        }
        if (LineStage != LinePassStage.Identified)
        {
            Status = LabelStatus.InProgress;
            EndedAt = null;
            BlockedReason = null;
            BlockDetail = null;
            WeightKg = null;
            WeightUnit = null;
            WeightQuality = DeviceQuality.Unknown;
            WeightFreshness = DeviceFreshness.Unknown;
            WeightStable = false;
            WeightObservedAt = null;
            PolicyVersion = null;
            Verdict = null;
            DeviationKg = null;
            DeviationPercent = null;
            JudgmentReason = null;
        }
        LineStage = LinePassStage.Weighing;
        UpdatedAt = now;
        Version++;
        return true;
    }

    public void ApplyWeightResult(
        WeightJudgmentOutcome judgment,
        decimal? weightKg,
        string? unit,
        DeviceQuality quality,
        DeviceFreshness freshness,
        bool stable,
        DateTimeOffset observedAt,
        string policyVersion,
        DateTimeOffset now,
        bool finalizeNgAtS1 = false)
    {
        if (LineStage != LinePassStage.Weighing)
        {
            throw new DomainRuleException(
                "WeighingStageRequired",
                $"Barcode '{Id}' is in stage {LineStage} and cannot accept a weight result.");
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
                LineStage = LinePassStage.Judged;
                if (finalizeNgAtS1 && judged.Verdict == WeightVerdict.Ng)
                {
                    LineStage = LinePassStage.RejectedNg;
                    Status = LabelStatus.Ng;
                    EndedAt = now;
                }
                break;
            case WeightJudgmentOutcome.NotJudgable notJudgable:
                LineStage = LinePassStage.Blocked;
                BlockedReason = notJudgable.Code switch
                {
                    "WeightPolicyUnconfigured" => LabelBlockReason.WeightPolicyUnconfigured,
                    "WeightBaselineMissing" => LabelBlockReason.WeightBaselineMissing,
                    _ => LabelBlockReason.WeightEvidenceInvalid,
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

    public bool CompleteFromEvidence(WeightVerdict physicalVerdict, long doneSeq, DateTimeOffset now)
    {
        if (LineStage != LinePassStage.Judged)
        {
            throw new DomainRuleException(
                "JudgedStageRequired",
                $"Barcode '{Id}' is in stage {LineStage} and cannot consume completion evidence.");
        }
        if (Verdict is null || physicalVerdict != Verdict)
        {
            LineStage = LinePassStage.Blocked;
            BlockedReason = LabelBlockReason.CompletionConflict;
            BlockDetail = $"PLC done evidence (seq {doneSeq}) reports {physicalVerdict} while the committed judgment is {Verdict}.";
            EndedAt = now;
            UpdatedAt = now;
            Version++;
            return true;
        }

        if (Verdict == WeightVerdict.Continue)
        {
            LineStage = LinePassStage.Weighed;
        }
        else
        {
            LineStage = LinePassStage.RejectedNg;
            Status = LabelStatus.Ng;
        }

        EndedAt = now;
        UpdatedAt = now;
        Version++;
        return true;
    }

    public void Block(LabelBlockReason reason, string? detail, DateTimeOffset now)
    {
        if (LineStage is LinePassStage.Weighed or LinePassStage.RejectedNg or LinePassStage.Routed or LinePassStage.Placed)
        {
            throw new DomainRuleException(
                "LabelAlreadyTerminal",
                $"Barcode '{Id}' already ended at stage {LineStage}.");
        }
        LineStage = LinePassStage.Blocked;
        BlockedReason = reason;
        BlockDetail = detail;
        EndedAt = now;
        UpdatedAt = now;
        Version++;
    }

    public bool BeginRouting(DateTimeOffset now)
    {
        if (LineStage == LinePassStage.Routing)
        {
            return false;
        }
        if (LineStage is not (LinePassStage.Weighed or LinePassStage.Judged))
        {
            throw new DomainRuleException(
                "RouteIdentityMismatch",
                $"Barcode '{Id}' is in stage {LineStage} and cannot begin routing.");
        }
        LineStage = LinePassStage.Routing;
        UpdatedAt = now;
        Version++;
        return true;
    }

    public void ApplyRouteDecision(
        PalletRoute route,
        string routingPolicyVersion,
        DateTimeOffset now,
        string? reservedPalletStationId = null,
        Guid? reservedPalletCycleId = null)
    {
        if (LineStage != LinePassStage.Routing)
        {
            throw new DomainRuleException(
                "RoutingStageRequired",
                $"Barcode '{Id}' is in stage {LineStage} and cannot accept a routing decision.");
        }
        Route = route;
        ReservedPalletStationId = reservedPalletStationId;
        ReservedPalletCycleId = reservedPalletCycleId;
        RoutingPolicyVersion = routingPolicyVersion;
        LineStage = LinePassStage.RouteCommitted;
        UpdatedAt = now;
        Version++;
    }

    public bool CompleteRouting(PalletRoute physicalRoute, long doneSeq, DateTimeOffset now)
    {
        if (LineStage != LinePassStage.RouteCommitted)
        {
            throw new DomainRuleException(
                "RouteCommittedStageRequired",
                $"Barcode '{Id}' is in stage {LineStage} and cannot consume routing completion evidence.");
        }
        if (Route is null || physicalRoute != Route)
        {
            LineStage = LinePassStage.Blocked;
            BlockedReason = LabelBlockReason.RouteCompletionConflict;
            BlockDetail = $"PLC routing done evidence (seq {doneSeq}) reports {physicalRoute} while the committed route is {Route}.";
            EndedAt = now;
            UpdatedAt = now;
            Version++;
            return true;
        }
        if (Route == PalletRoute.Manual)
        {
            LineStage = LinePassStage.Placed;
            ReservedPalletStationId = null;
            Status = LabelStatus.Completed;
            RoutedAt = now;
            EndedAt = now;
            UpdatedAt = now;
            Version++;
            return true;
        }
        LineStage = LinePassStage.Routed;
        RoutedAt = now;
        EndedAt = null;
        UpdatedAt = now;
        Version++;
        return true;
    }

    public void BeginPicking(DateTimeOffset now)
    {
        if (LineStage != LinePassStage.Routed)
        {
            throw new DomainRuleException(
                "PickIdentityMismatch",
                $"Barcode '{Id}' is in stage {LineStage} and cannot begin picking.");
        }
        LineStage = LinePassStage.Picking;
        UpdatedAt = now;
        Version++;
    }

    public void ReturnToRouted(DateTimeOffset now)
    {
        if (LineStage != LinePassStage.Picking)
        {
            throw new DomainRuleException(
                "PickStageRequired",
                $"Barcode '{Id}' is in stage {LineStage} and cannot return to Routed.");
        }
        LineStage = LinePassStage.Routed;
        UpdatedAt = now;
        Version++;
    }

    public void MarkHeldByRobot(DateTimeOffset now)
    {
        if (LineStage != LinePassStage.Picking)
        {
            throw new DomainRuleException(
                "PickStageRequired",
                $"Barcode '{Id}' is in stage {LineStage} and cannot be held by a robot.");
        }
        LineStage = LinePassStage.HeldByRobot;
        UpdatedAt = now;
        Version++;
    }

    public void ConfirmStillHeld(DateTimeOffset now)
    {
        if (LineStage != LinePassStage.Placing)
        {
            throw new DomainRuleException("PlacingStageRequired", "当前纸箱未处于放料阶段，请刷新后核对实际持箱状态。");
        }
        LineStage = LinePassStage.HeldByRobot;
        UpdatedAt = now;
        Version++;
    }

    public void BeginPlacing(DateTimeOffset now, string? stationId = null, Guid? palletCycleId = null)
    {
        if (LineStage != LinePassStage.HeldByRobot)
        {
            throw new DomainRuleException(
                "HeldByRobotRequired",
                $"Barcode '{Id}' is in stage {LineStage} and cannot begin placing.");
        }
        if (stationId is not null)
        {
            ReservedPalletStationId = stationId;
            ReservedPalletCycleId = palletCycleId;
        }
        LineStage = LinePassStage.Placing;
        UpdatedAt = now;
        Version++;
    }

    public void MarkPlaced(DateTimeOffset now)
    {
        if (LineStage != LinePassStage.Placing)
        {
            throw new DomainRuleException(
                "PlacingStageRequired",
                $"Barcode '{Id}' is in stage {LineStage} and cannot be placed.");
        }
        LineStage = LinePassStage.Placed;
        ReservedPalletStationId = null;
        ReservedPalletCycleId = null;
        Status = LabelStatus.Completed;
        EndedAt = now;
        UpdatedAt = now;
        Version++;
    }

    public int DecideSuctionCups() =>
        PalletKinematics.DecideSuctionCups(
            Recipe?.PackagingMaterialLengthMm ?? 0m,
            Recipe?.PackagingMaterialWidthMm ?? 0m,
            WeightKg ?? Recipe?.NominalPackedUnitWeightKg ?? 0m);

    /// <summary>
    /// 本箱用于整箱坐标规划的长宽高。取自配方固化快照中的包装物料规格；
    /// 三项未同时有效时返回 null，由调用方在派发前阻断，禁止猜测尺寸。
    /// </summary>
    public BoxDimensions? BoxDimensions => BoxDimensions.TryCreate(
        Recipe?.PackagingMaterialLengthMm,
        Recipe?.PackagingMaterialWidthMm,
        Recipe?.PackagingMaterialHeightMm);

    public static BarcodeLabel Rehydrate(
        string barcode,
        string? workOrderCode,
        string? finishedMaterialCode,
        string? finishedMaterialName,
        DateTimeOffset? producedAt,
        decimal? grossWeightKg,
        decimal? netWeightKg,
        decimal? weightKg,
        string? remark,
        LabelSource source,
        string materialBindingStatus,
        LabelStatus status,
        LinePassStage lineStage,
        DateTimeOffset? mesSyncedAt,
        string? rawText,
        IReadOnlyDictionary<string, string>? metadata,
        RecipeProductionSnapshot? recipe,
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
        PalletRoute? route,
        string? routingPolicyVersion,
        DateTimeOffset? routedAt,
        LabelBlockReason? blockedReason,
        string? blockDetail,
        string? createdBy,
        DateTimeOffset createdAt,
        DateTimeOffset? identifiedAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? endedAt,
        long version,
        string? reservedPalletStationId = null,
        Guid? reservedPalletCycleId = null)
    {
        return new BarcodeLabel
        {
            Id = barcode,
            WorkOrderCode = workOrderCode,
            FinishedMaterialCode = finishedMaterialCode,
            FinishedMaterialName = finishedMaterialName,
            ProducedAt = producedAt,
            GrossWeightKg = grossWeightKg,
            NetWeightKg = netWeightKg,
            WeightKg = weightKg,
            Remark = remark,
            Source = source,
            MaterialBindingStatus = materialBindingStatus,
            Status = status,
            LineStage = lineStage,
            MesSyncedAt = mesSyncedAt,
            RawText = rawText,
            Metadata = metadata ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),

            ReservedPalletStationId = reservedPalletStationId,
            ReservedPalletCycleId = reservedPalletCycleId,
            Recipe = recipe,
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
            Route = route,
            RoutingPolicyVersion = routingPolicyVersion,
            RoutedAt = routedAt,
            BlockedReason = blockedReason,
            BlockDetail = blockDetail,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            IdentifiedAt = identifiedAt,
            UpdatedAt = updatedAt,
            EndedAt = endedAt,
            Version = version,
        };
    }

    public static string NormalizeBarcode(string barcode)
    {
        var identity = barcode.Trim();
        if (identity.Length is 0 or > 128)
        {
            throw new DomainRuleException(
                "InvalidBarcode",
                "A barcode label must contain 1..128 characters.");
        }
        return identity;
    }

    private void EnsureMutable()
    {
        if (IsActiveRoboticManipulation)
        {
            throw new DomainRuleException(
                "IllegalStageForLabelMutation",
                $"Barcode '{Id}' is in active robotic manipulation stage '{LineStage}'; modification is strictly prohibited.");
        }
        if (Status is LabelStatus.Completed or LabelStatus.Ng or LabelStatus.Voided || LineStage == LinePassStage.Blocked)
        {
            throw new DomainRuleException(
                "LabelAlreadyTerminal",
                $"Barcode '{Id}' already ended with status '{Status}'; it cannot be modified.");
        }
    }

    private void ApplyManualMeasuredWeight(decimal measuredWeightKg, DateTimeOffset now)
    {
        WeightKg = measuredWeightKg;
        WeightUnit ??= "kg";
        WeightQuality = DeviceQuality.Good;
        WeightFreshness = DeviceFreshness.Fresh;
        WeightStable = true;
        WeightObservedAt = now;
    }

    private static void ValidateNonNegativeWeights(decimal? gross, decimal? net, decimal? measured)
    {
        if (gross is < 0 || net is < 0 || measured is < 0)
        {
            throw new DomainRuleException("InvalidWeightValue", "Weight values must be non-negative.");
        }
    }

    private static void ValidateRecipe(RecipeProductionSnapshot? recipe)
    {
        if (recipe is not null && recipe.NominalPackedUnitWeightKg is < 0)
        {
            throw new DomainRuleException(
                "InvalidRecipeProductionSnapshot",
                "The frozen production snapshot carries an invalid nominal packed unit weight.");
        }
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
