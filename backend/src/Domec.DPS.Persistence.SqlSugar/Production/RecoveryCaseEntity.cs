using System.Globalization;
using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

[SugarTable("recovery_cases")]
internal sealed class RecoveryCaseEntity
{
    [SugarColumn(ColumnName = "case_id", IsPrimaryKey = true)] public string CaseId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "target_kind")] public string TargetKind { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "target_id")] public string TargetId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "barcode", IsNullable = true)] public string? Barcode { get; set; }
    [SugarColumn(ColumnName = "reason")] public string Reason { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "reason_detail")] public string ReasonDetail { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "status")] public string Status { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "verdict", IsNullable = true)] public string? Verdict { get; set; }
    [SugarColumn(ColumnName = "resolved_by", IsNullable = true)] public string? ResolvedBy { get; set; }
    [SugarColumn(ColumnName = "resolution_reason", IsNullable = true)] public string? ResolutionReason { get; set; }
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "resolved_at", IsNullable = true)] public string? ResolvedAt { get; set; }

    public static RecoveryCaseEntity FromDomain(RecoveryCase recoveryCase) => new()
    {
        CaseId = recoveryCase.Id.ToString("D"),
        TargetKind = recoveryCase.TargetKind.ToString(),
        TargetId = recoveryCase.TargetId,
        Barcode = recoveryCase.Barcode,
        Reason = recoveryCase.Reason.ToString(),
        ReasonDetail = recoveryCase.ReasonDetail,
        Status = recoveryCase.Status.ToString(),
        Verdict = recoveryCase.Verdict?.ToString(),
        ResolvedBy = recoveryCase.ResolvedBy,
        ResolutionReason = recoveryCase.ResolutionReason,
        Version = recoveryCase.Version,
        CreatedAt = recoveryCase.CreatedAt.ToString("O"),
        UpdatedAt = recoveryCase.UpdatedAt.ToString("O"),
        ResolvedAt = recoveryCase.ResolvedAt?.ToString("O"),
    };

    public RecoveryCase ToDomain() => RecoveryCase.Rehydrate(
        Guid.Parse(CaseId),
        Enum.Parse<RecoveryTargetKind>(TargetKind, ignoreCase: false),
        TargetId,
        Barcode,
        Enum.Parse<RecoveryReason>(Reason, ignoreCase: false),
        ReasonDetail,
        Enum.Parse<RecoveryCaseStatus>(Status, ignoreCase: false),
        Verdict is null ? null : Enum.Parse<RecoveryVerdict>(Verdict, ignoreCase: false),
        ResolvedBy,
        ResolutionReason,
        Version,
        Parse(CreatedAt),
        Parse(UpdatedAt),
        ParseNullable(ResolvedAt));

    private static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static DateTimeOffset? ParseNullable(string? value) =>
        value is null ? null : Parse(value);
}
