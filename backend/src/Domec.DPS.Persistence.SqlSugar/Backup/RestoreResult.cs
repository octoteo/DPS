using System.Collections.Generic;
using System.Linq;

namespace Domec.DPS.Persistence.SqlSugar.Backup;

/// <summary>
/// 单项 Restore 校验结果。
/// </summary>
public sealed record RestoreCheckResult
{
    public required string CheckName { get; init; }

    public required RestoreCheckStatus Status { get; init; }

    /// <summary>详细信息（错误信息、Warning 原因、TODO_SITE_CONFIRMATION 备注）。</summary>
    public string? Detail { get; init; }

    public static RestoreCheckResult Pass(string checkName, string? detail = null) =>
        new() { CheckName = checkName, Status = RestoreCheckStatus.Pass, Detail = detail };

    public static RestoreCheckResult Warning(string checkName, string detail) =>
        new() { CheckName = checkName, Status = RestoreCheckStatus.Warning, Detail = detail };

    public static RestoreCheckResult Fail(string checkName, string detail) =>
        new() { CheckName = checkName, Status = RestoreCheckStatus.Fail, Detail = detail };
}

public enum RestoreCheckStatus
{
    Pass,
    Warning,
    Fail,
}

/// <summary>
/// 完整 Restore 校验结果，对应 Phase 0 Backup/Restore Gate 第 2.3 节 6 项校验。
/// </summary>
public sealed record RestoreResult
{
    public required IReadOnlyList<RestoreCheckResult> Checks { get; init; }

    /// <summary>整体是否可以进入 Operational Runtime：所有项必须 Pass 或 Warning，且无 Fail。</summary>
    public bool OperationalReady => Checks.All(c => c.Status != RestoreCheckStatus.Fail);

    /// <summary>ServiceReady 表示基础服务可用：必须 integrity/schema 通过、ReleaseId/Schema 兼容。</summary>
    public bool ServiceReady =>
        Checks
            .Where(c => c.CheckName is RestoreCheckNames.DpsIntegrity
                or RestoreCheckNames.IdentityIntegrity
                or RestoreCheckNames.ReleaseIdCompatibility
                or RestoreCheckNames.SchemaCompatibility)
            .All(c => c.Status == RestoreCheckStatus.Pass);

    public IEnumerable<RestoreCheckResult> FailedChecks =>
        Checks.Where(c => c.Status == RestoreCheckStatus.Fail);

    public IEnumerable<RestoreCheckResult> WarningChecks =>
        Checks.Where(c => c.Status == RestoreCheckStatus.Warning);
}

/// <summary>
/// 6 项 Restore 校验的标准 CheckName，便于日志、报告、测试断言统一引用。
/// </summary>
public static class RestoreCheckNames
{
    public const string DpsIntegrity = "DpsIntegrity";
    public const string IdentityIntegrity = "IdentityIntegrity";
    public const string IdentityDataProtectionConsistency = "IdentityDataProtectionConsistency";
    public const string UnfinishedBusinessAndOutbox = "UnfinishedBusinessAndOutbox";
    public const string PlcDeviceAuthoritativeState = "PlcDeviceAuthoritativeState";
    public const string ReleaseIdCompatibility = "ReleaseIdCompatibility";
    public const string SchemaCompatibility = "SchemaCompatibility";
    public const string ServiceReadyRecompute = "ServiceReadyRecompute";
    public const string OperationalReadyRecompute = "OperationalReadyRecompute";
}
