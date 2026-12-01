using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Production;

public enum RecoveryCaseStatus
{
    Open,
    Resolved,
    Cancelled,
}

public enum RecoveryTargetKind
{
    PickTask,
    PlaceTask,
    BarcodeLabel,
}

public enum RecoveryReason
{
    RobotTaskUnknown,
    HeldByRobotStalled,
    BarcodeLabelBlocked,
}

public enum RecoveryVerdict
{
    ConfirmedStillAtPickStation,
    ConfirmedHeldByRobot,
    ConfirmedPlaced,
}

/// <summary>
/// 恢复案例（R8）：对账事实不足或冲突的生产目标。只新增不删除；
/// 结案保留原任务、审计与 Evidence。禁止自动结论——结论必须来自操作员的现场确认。
/// </summary>
public sealed class RecoveryCase
{
    private RecoveryCase() { }

    public Guid Id { get; private set; }
    public RecoveryTargetKind TargetKind { get; private set; }
    public string TargetId { get; private set; } = string.Empty;
    public string? Barcode { get; private set; }
    public RecoveryReason Reason { get; private set; }
    public string ReasonDetail { get; private set; } = string.Empty;
    public RecoveryCaseStatus Status { get; private set; }
    public RecoveryVerdict? Verdict { get; private set; }
    public string? ResolvedBy { get; private set; }
    public string? ResolutionReason { get; private set; }
    public long Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }

    public static RecoveryCase Open(
        Guid id,
        RecoveryTargetKind targetKind,
        string targetId,
        string? barcode,
        RecoveryReason reason,
        string reasonDetail,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(targetId))
        {
            throw new DomainRuleException("InvalidRecoveryTarget", "A RecoveryCase requires a target id.");
        }
        if (string.IsNullOrWhiteSpace(reasonDetail))
        {
            throw new DomainRuleException("InvalidRecoveryReason", "A RecoveryCase requires a reason detail.");
        }
        return new RecoveryCase
        {
            Id = id,
            TargetKind = targetKind,
            TargetId = targetId.Trim(),
            Barcode = string.IsNullOrWhiteSpace(barcode) ? null : barcode.Trim(),
            Reason = reason,
            ReasonDetail = reasonDetail.Trim(),
            Status = RecoveryCaseStatus.Open,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>对账处置成功：结案并记录结论与审计。已结案案例不可改写。</summary>
    public void Resolve(RecoveryVerdict verdict, string resolvedBy, string resolutionReason, DateTimeOffset now)
    {
        if (Status != RecoveryCaseStatus.Open)
        {
            throw new DomainRuleException(
                "RecoveryCaseNotOpen",
                $"RecoveryCase '{Id}' is {Status} and cannot be resolved again.");
        }
        if (string.IsNullOrWhiteSpace(resolvedBy) || string.IsNullOrWhiteSpace(resolutionReason))
        {
            throw new DomainRuleException(
                "InvalidRecoveryResolution",
                "A recovery resolution requires the operator and a reason.");
        }
        Verdict = verdict;
        ResolvedBy = resolvedBy.Trim();
        ResolutionReason = resolutionReason.Trim();
        Status = RecoveryCaseStatus.Resolved;
        ResolvedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>目标已自然终结：关闭案例，不产生结论。</summary>
    public void Cancel(DateTimeOffset now)
    {
        if (Status != RecoveryCaseStatus.Open)
        {
            throw new DomainRuleException(
                "RecoveryCaseNotOpen",
                $"RecoveryCase '{Id}' is {Status} and cannot be cancelled.");
        }
        Status = RecoveryCaseStatus.Cancelled;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>测试辅助：按当前值克隆一个案例快照（绕过结案后的变更校验）。</summary>
    public RecoveryCase CloneSnapshot() => Rehydrate(
        Id, TargetKind, TargetId, Barcode, Reason, ReasonDetail, Status, Verdict,
        ResolvedBy, ResolutionReason, Version, CreatedAt, UpdatedAt, ResolvedAt);

    public static RecoveryCase Rehydrate(
        Guid id,
        RecoveryTargetKind targetKind,
        string targetId,
        string? barcode,
        RecoveryReason reason,
        string reasonDetail,
        RecoveryCaseStatus status,
        RecoveryVerdict? verdict,
        string? resolvedBy,
        string? resolutionReason,
        long version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? resolvedAt) => new()
    {
        Id = id,
        TargetKind = targetKind,
        TargetId = targetId,
        Barcode = barcode,
        Reason = reason,
        ReasonDetail = reasonDetail,
        Status = status,
        Verdict = verdict,
        ResolvedBy = resolvedBy,
        ResolutionReason = resolutionReason,
        Version = version,
        CreatedAt = createdAt,
        UpdatedAt = updatedAt,
        ResolvedAt = resolvedAt,
    };
}
