using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Server.Security;

/// <summary>
/// DataRoot ACL 校验结果。
/// </summary>
public sealed class AclValidationResult
{
    public required bool IsCompliant { get; init; }

    public required IReadOnlyList<AclViolation> Violations { get; init; }

    public required IReadOnlyList<string> Recommendations { get; init; }

    public static AclValidationResult Compliant() => new()
    {
        IsCompliant = true,
        Violations = [],
        Recommendations = [],
    };
}

/// <summary>
/// 单条 ACL 违规。
/// </summary>
public sealed class AclViolation
{
    public required string Path { get; init; }

    public required string Category { get; init; }

    public required string Description { get; init; }
}

/// <summary>
/// 在 Operational Runtime 启动前校验 DataRoot 与 data-protection-keys 目录的 Windows ACL。
/// 校验失败时阻止 Production 启动；Maintenance 旁路仅在非 Production 环境可用
/// （Production 强制 DatabaseStartupMode=ValidateOnly，见 Program.cs 启动校验）。
/// </summary>
internal sealed partial class DataRootAclValidator
{
    private readonly string _dataRoot;
    private readonly string _dataProtectionKeysPath;
    private readonly ILogger<DataRootAclValidator> _logger;

    public DataRootAclValidator(
        string dataRoot,
        string dataProtectionKeysPath,
        ILogger<DataRootAclValidator> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataProtectionKeysPath);
        _dataRoot = dataRoot;
        _dataProtectionKeysPath = dataProtectionKeysPath;
        _logger = logger;
    }

    /// <summary>
    /// 校验 DataRoot 与 data-protection-keys 的 ACL。
    /// 在非 Windows 平台上直接返回合规结果（ACL 为 Windows 概念）。
    /// </summary>
    public Task<AclValidationResult> ValidateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!OperatingSystem.IsWindows())
        {
            LogSkippedNonWindows(_logger);
            return Task.FromResult(AclValidationResult.Compliant());
        }

        var result = WindowsAclEngine.Validate(_dataRoot, _dataProtectionKeysPath);

        if (result.IsCompliant)
        {
            LogPassed(_logger, _dataRoot);
        }
        else
        {
            LogFailed(_logger, _dataRoot, result.Violations.Count);
            foreach (var violation in result.Violations)
            {
                LogViolation(_logger, violation.Category, violation.Path, violation.Description);
            }
        }

        return Task.FromResult(result);
    }

    [LoggerMessage(2201, LogLevel.Warning, "DataRoot ACL validation skipped: not running on Windows.")]
    private static partial void LogSkippedNonWindows(ILogger logger);

    [LoggerMessage(2202, LogLevel.Information, "DataRoot ACL validation passed for '{DataRoot}'.")]
    private static partial void LogPassed(ILogger logger, string dataRoot);

    [LoggerMessage(2203, LogLevel.Error, "DataRoot ACL validation failed for '{DataRoot}': {ViolationCount} violation(s) detected.")]
    private static partial void LogFailed(ILogger logger, string dataRoot, int violationCount);

    [LoggerMessage(2204, LogLevel.Error, "ACL violation [{Category}] at '{Path}': {Description}")]
    private static partial void LogViolation(ILogger logger, string category, string path, string description);
}

/// <summary>
/// Windows 平台 ACL 校验引擎。所有 FileSystemRights/NTAccount/DirectorySecurity 类型
/// 均在此类内使用，整体标注 [SupportedOSPlatform("windows")] 以满足 CA1416。
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsAclEngine
{
    private const FileSystemRights FullControl = FileSystemRights.FullControl;

    private static readonly NTAccount Administrators = new("BUILTIN", "Administrators");
    private static readonly NTAccount System = new("NT AUTHORITY", "SYSTEM");

    public static AclValidationResult Validate(string dataRoot, string dataProtectionKeysPath)
    {
        var violations = new List<AclViolation>();
        var recommendations = new List<string>();
        var currentIdentity = TryGetCurrentIdentity();

        ValidateDataRoot(dataRoot, currentIdentity, violations, recommendations);
        ValidateDataProtectionKeys(dataProtectionKeysPath, currentIdentity, violations, recommendations);

        return new AclValidationResult
        {
            IsCompliant = violations.Count == 0,
            Violations = violations,
            Recommendations = recommendations,
        };
    }

    private static string? TryGetCurrentIdentity()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User?.Value;
        }
        catch
        {
            return null;
        }
    }

    private static void ValidateDataRoot(
        string dataRoot,
        string? currentIdentity,
        List<AclViolation> violations,
        List<string> recommendations)
    {
        if (!Directory.Exists(dataRoot))
        {
            violations.Add(new AclViolation
            {
                Path = dataRoot,
                Category = "DataRootMissing",
                Description = "DataRoot directory does not exist.",
            });
            recommendations.Add(
                "Ensure DpsPathBootstrapper has created the DataRoot directory; " +
                "run Install-DpsAcl.ps1 to create and configure it.");
            return;
        }

        if (!TryGetDirectoryAccessRules(dataRoot, out var accessRules, out var inheritanceProtected, out var aclError))
        {
            violations.Add(new AclViolation
            {
                Path = dataRoot,
                Category = "AclReadFailed",
                Description = $"Failed to read DataRoot ACL: {aclError}",
            });
            recommendations.Add(
                "Ensure the process runs with sufficient privileges to read the directory ACL.");
            return;
        }

        var allowedSids = AllowedSids(currentIdentity);
        if (!inheritanceProtected)
        {
            violations.Add(new AclViolation
            {
                Path = dataRoot,
                Category = "DataRootInheritanceEnabled",
                Description = "DataRoot inherits parent ACL entries; the deployment allow-list is not authoritative.",
            });
            recommendations.Add("Run Install-DpsAcl.ps1 to disable inheritance and rebuild the strict allow-list.");
        }

        // Service Account（当前进程身份）必须拥有 FullControl
        if (currentIdentity is not null &&
            !HasAllowRights(accessRules, currentIdentity, FullControl))
        {
            violations.Add(new AclViolation
            {
                Path = dataRoot,
                Category = "ServiceAccountMissingFullControl",
                Description = $"Current process SID '{currentIdentity}' lacks FullControl Allow on DataRoot.",
            });
            recommendations.Add(
                $"Run Install-DpsAcl.ps1 -ServiceAccount '{currentIdentity}' -DataRoot '{dataRoot}' " +
                "to grant FullControl to the Service Account.");
        }

        // Administrators 必须拥有 FullControl
        if (!HasAllowRights(accessRules, Sid(Administrators), FullControl))
        {
            violations.Add(new AclViolation
            {
                Path = dataRoot,
                Category = "AdministratorsMissingFullControl",
                Description = "BUILTIN\\Administrators lacks FullControl Allow on DataRoot.",
            });
            recommendations.Add("Run Install-DpsAcl.ps1 to restore Administrators FullControl on DataRoot.");
        }

        // SYSTEM 必须拥有 FullControl
        if (!HasAllowRights(accessRules, Sid(System), FullControl))
        {
            violations.Add(new AclViolation
            {
                Path = dataRoot,
                Category = "SystemMissingFullControl",
                Description = "NT AUTHORITY\\SYSTEM lacks FullControl Allow on DataRoot.",
            });
            recommendations.Add("Run Install-DpsAcl.ps1 to restore SYSTEM FullControl on DataRoot.");
        }

        if (!HasOnlyAllowedEntries(accessRules, allowedSids))
        {
            violations.Add(new AclViolation
            {
                Path = dataRoot,
                Category = "DataRootAllowListViolation",
                Description = "DataRoot contains an inherited, Deny, or non-allow-listed ACL entry.",
            });
            recommendations.Add(
                "Run Install-DpsAcl.ps1 to retain only Service Account, Administrators, and SYSTEM Allow entries.");
        }
    }

    private static void ValidateDataProtectionKeys(
        string dpkPath,
        string? currentIdentity,
        List<AclViolation> violations,
        List<string> recommendations)
    {
        if (!Directory.Exists(dpkPath))
        {
            violations.Add(new AclViolation
            {
                Path = dpkPath,
                Category = "DataProtectionKeysMissing",
                Description = "data-protection-keys directory does not exist.",
            });
            recommendations.Add(
                "Run Install-DpsAcl.ps1 to create and configure the data-protection-keys directory.");
            return;
        }

        if (!TryGetDirectoryAccessRules(dpkPath, out var accessRules, out var inheritanceProtected, out var aclError))
        {
            violations.Add(new AclViolation
            {
                Path = dpkPath,
                Category = "AclReadFailed",
                Description = $"Failed to read data-protection-keys ACL: {aclError}",
            });
            recommendations.Add(
                "Ensure the process runs with sufficient privileges to read the directory ACL.");
            return;
        }

        var allowedSids = AllowedSids(currentIdentity);
        if (!inheritanceProtected)
        {
            violations.Add(new AclViolation
            {
                Path = dpkPath,
                Category = "DpkInheritanceEnabled",
                Description = "data-protection-keys inherits parent ACL entries.",
            });
            recommendations.Add("Run Install-DpsAcl.ps1 to disable inheritance on data-protection-keys.");
        }

        // Service Account 必须拥有 FullControl
        if (currentIdentity is not null &&
            !HasAllowRights(accessRules, currentIdentity, FullControl))
        {
            violations.Add(new AclViolation
            {
                Path = dpkPath,
                Category = "DpkServiceAccountMissingFullControl",
                Description = $"Current process identity '{currentIdentity}' lacks FullControl on data-protection-keys.",
            });
            recommendations.Add(
                $"Run Install-DpsAcl.ps1 -ServiceAccount '{currentIdentity}' " +
                "to grant FullControl on data-protection-keys.");
        }

        // Administrators 必须拥有 FullControl
        if (!HasAllowRights(accessRules, Sid(Administrators), FullControl))
        {
            violations.Add(new AclViolation
            {
                Path = dpkPath,
                Category = "DpkAdministratorsMissingFullControl",
                Description = "Administrators lacks FullControl on data-protection-keys.",
            });
            recommendations.Add(
                "Run Install-DpsAcl.ps1 to restore Administrators FullControl on data-protection-keys.");
        }

        // SYSTEM 必须拥有 FullControl
        if (!HasAllowRights(accessRules, Sid(System), FullControl))
        {
            violations.Add(new AclViolation
            {
                Path = dpkPath,
                Category = "DpkSystemMissingFullControl",
                Description = "SYSTEM lacks FullControl on data-protection-keys.",
            });
            recommendations.Add(
                "Run Install-DpsAcl.ps1 to restore SYSTEM FullControl on data-protection-keys.");
        }

        if (!HasOnlyAllowedEntries(accessRules, allowedSids))
        {
            violations.Add(new AclViolation
            {
                Path = dpkPath,
                Category = "DpkAllowListViolation",
                Description = "data-protection-keys contains an inherited, Deny, or non-allow-listed ACL entry.",
            });
            recommendations.Add(
                "Run Install-DpsAcl.ps1 to retain only Service Account, Administrators, and SYSTEM Allow entries.");
        }
    }

    private static bool TryGetDirectoryAccessRules(
        string path,
        out AuthorizationRuleCollection accessRules,
        out bool inheritanceProtected,
        out string? error)
    {
        try
        {
            var security = new DirectorySecurity(
                path,
                AccessControlSections.Access | AccessControlSections.Owner);
            accessRules = security.GetAccessRules(true, true, typeof(SecurityIdentifier));
            inheritanceProtected = security.AreAccessRulesProtected;
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            accessRules = null!;
            inheritanceProtected = false;
            error = ex.Message;
            return false;
        }
    }

    private static bool HasAllowRights(
        AuthorizationRuleCollection rules,
        string identity,
        FileSystemRights required)
    {
        foreach (FileSystemAccessRule rule in rules)
        {
            if (rule.AccessControlType == AccessControlType.Allow &&
                string.Equals(rule.IdentityReference.Value, identity, StringComparison.OrdinalIgnoreCase) &&
                (rule.FileSystemRights & required) == required)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasOnlyAllowedEntries(
        AuthorizationRuleCollection rules,
        HashSet<string> allowedSids)
    {
        foreach (FileSystemAccessRule rule in rules)
        {
            if (rule.IsInherited ||
                rule.AccessControlType != AccessControlType.Allow ||
                !allowedSids.Contains(rule.IdentityReference.Value))
            {
                return false;
            }
        }

        return true;
    }

    private static HashSet<string> AllowedSids(string? currentIdentity) =>
        new(new[] { currentIdentity, Sid(Administrators), Sid(System) }
            .Where(value => value is not null)!, StringComparer.OrdinalIgnoreCase);

    private static string Sid(NTAccount account) =>
        account.Translate(typeof(SecurityIdentifier)).Value;
}
