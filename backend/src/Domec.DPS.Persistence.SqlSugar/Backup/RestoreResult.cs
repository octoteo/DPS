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
/// 完整 Restore 校验结果，对应 Backup/Restore Gate 的六项校验。
/// </summary>
public sealed record RestoreResult
{
    public required IReadOnlyList<RestoreCheckResult> Checks { get; init; }

    /// <summary>
    /// 整体是否可以进入 Operational Runtime。软件完整性通过只代表 ServiceReady；
    /// PLC/设备或未完成事务仍待对账时，OperationalReady 必须保持 false。
    /// </summary>
    public bool OperationalReady => Checks
        .SingleOrDefault(c => c.CheckName == RestoreCheckNames.OperationalReadyRecompute)
        ?.Status == RestoreCheckStatus.Pass;

    /// <summary>ServiceReady 表示基础服务可用：必须 integrity/schema 通过、ReleaseId/Schema 兼容。</summary>
    public bool ServiceReady
    {
        get
        {
            string[] requiredNames =
            [
                RestoreCheckNames.DpsIntegrity,
                RestoreCheckNames.IdentityIntegrity,
                RestoreCheckNames.ReleaseIdCompatibility,
                RestoreCheckNames.SchemaCompatibility,
            ];
            return requiredNames.All(name => Checks.Any(
                check => check.CheckName == name && check.Status == RestoreCheckStatus.Pass));
        }
    }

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
