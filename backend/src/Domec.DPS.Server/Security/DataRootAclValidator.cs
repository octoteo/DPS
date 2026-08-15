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
/// 校验失败时阻止 Production 启动，但允许 Maintenance 模式（DatabaseStartupMode=Migrate）启动以便修复。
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
    private const FileSystemRights WriteRightsMask =
        FileSystemRights.Write |
        FileSystemRights.Modify |
        FileSystemRights.CreateFiles |
        FileSystemRights.CreateDirectories |
        FileSystemRights.AppendData |
        FileSystemRights.Delete |
        FileSystemRights.DeleteSubdirectoriesAndFiles;

    private const FileSystemRights FullControl = FileSystemRights.FullControl;

    private static readonly NTAccount Administrators = new("BUILTIN", "Administrators");
    private static readonly NTAccount System = new("NT AUTHORITY", "SYSTEM");
    private static readonly NTAccount Users = new("BUILTIN", "Users");
    private static readonly NTAccount Everyone = new("Everyone");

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
            return identity.Name;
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

        if (!TryGetDirectoryAccessRules(dataRoot, out var accessRules, out var aclError))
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

        // Service Account（当前进程身份）必须拥有 FullControl
        if (currentIdentity is not null &&
            !HasAllowRights(accessRules, currentIdentity, FullControl))
        {
            violations.Add(new AclViolation
            {
                Path = dataRoot,
                Category = "ServiceAccountMissingFullControl",
                Description = $"Current process identity '{currentIdentity}' lacks FullControl Allow on DataRoot.",
            });
            recommendations.Add(
                $"Run Install-DpsAcl.ps1 -ServiceAccount '{currentIdentity}' -DataRoot '{dataRoot}' " +
                "to grant FullControl to the Service Account.");
        }

        // Administrators 必须拥有 FullControl
        if (!HasAllowRights(accessRules, Administrators.Value, FullControl))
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
        if (!HasAllowRights(accessRules, System.Value, FullControl))
        {
            violations.Add(new AclViolation
            {
                Path = dataRoot,
                Category = "SystemMissingFullControl",
                Description = "NT AUTHORITY\\SYSTEM lacks FullControl Allow on DataRoot.",
            });
            recommendations.Add("Run Install-DpsAcl.ps1 to restore SYSTEM FullControl on DataRoot.");
        }

        // BUILTIN\Users 不得拥有写权限
        if (HasAnyAllowWrite(accessRules, Users.Value))
        {
            violations.Add(new AclViolation
            {
                Path = dataRoot,
                Category = "UsersHaveWriteAccess",
                Description = "BUILTIN\\Users retains write access on DataRoot; HMI users could corrupt data.",
            });
            recommendations.Add("Run Install-DpsAcl.ps1 to remove BUILTIN\\Users write access from DataRoot.");
        }

        // Everyone 必须有写权限 Deny 规则
        if (!HasDenyWrite(accessRules, Everyone.Value))
        {
            violations.Add(new AclViolation
            {
                Path = dataRoot,
                Category = "EveryoneWriteDenyMissing",
                Description = "Missing Everyone write Deny rule on DataRoot.",
            });
            recommendations.Add("Run Install-DpsAcl.ps1 to add Everyone write Deny rule on DataRoot.");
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

        if (!TryGetDirectoryAccessRules(dpkPath, out var accessRules, out var aclError))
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
        if (!HasAllowRights(accessRules, Administrators.Value, FullControl))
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
        if (!HasAllowRights(accessRules, System.Value, FullControl))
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

        // Users 与 Everyone 不得有任何 Allow 权限
        foreach (var unauthorized in new[] { Users.Value, Everyone.Value })
        {
            if (HasAnyAllow(accessRules, unauthorized))
            {
                violations.Add(new AclViolation
                {
                    Path = dpkPath,
                    Category = "DpkUnauthorizedAllow",
                    Description =
                        $"'{unauthorized}' has Allow access on data-protection-keys; " +
                        "only Service Account, Administrators, and SYSTEM should have access.",
                });
                recommendations.Add(
                    $"Run Install-DpsAcl.ps1 to remove '{unauthorized}' access from data-protection-keys.");
            }
        }
    }

    private static bool TryGetDirectoryAccessRules(
        string path,
        out AuthorizationRuleCollection accessRules,
        out string? error)
    {
        try
        {
            var security = new DirectorySecurity(
                path,
                AccessControlSections.Access | AccessControlSections.Owner);
            accessRules = security.GetAccessRules(true, true, typeof(NTAccount));
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            accessRules = null!;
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

    private static bool HasDenyWrite(
        AuthorizationRuleCollection rules,
        string identity)
    {
        foreach (FileSystemAccessRule rule in rules)
        {
            if (rule.AccessControlType == AccessControlType.Deny &&
                string.Equals(rule.IdentityReference.Value, identity, StringComparison.OrdinalIgnoreCase) &&
                (rule.FileSystemRights & WriteRightsMask) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAnyAllowWrite(
        AuthorizationRuleCollection rules,
        string identity)
    {
        foreach (FileSystemAccessRule rule in rules)
        {
            if (rule.AccessControlType == AccessControlType.Allow &&
                string.Equals(rule.IdentityReference.Value, identity, StringComparison.OrdinalIgnoreCase) &&
                (rule.FileSystemRights & WriteRightsMask) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAnyAllow(
        AuthorizationRuleCollection rules,
        string identity)
    {
        foreach (FileSystemAccessRule rule in rules)
        {
            if (rule.AccessControlType == AccessControlType.Allow &&
                string.Equals(rule.IdentityReference.Value, identity, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
