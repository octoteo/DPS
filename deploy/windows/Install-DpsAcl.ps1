<#
.SYNOPSIS
    为 DPS DataRoot 目录配置 Windows ACL 权限。

.DESCRIPTION
    本脚本幂等地为 DPS Windows Service 部署配置 DataRoot 目录 ACL：
      1. 创建 DataRoot 目录（如不存在）
      2. 创建 data-protection-keys 子目录
      3. 授予 Service Account、Administrators、SYSTEM 完全控制
      4. 禁用继承并使用 Service Account、Administrators、SYSTEM allow-list
      5. 输出 ACL 配置报告

    脚本兼容 Windows PowerShell 5.1 与 PowerShell 7。重复运行不会报错。

.PARAMETER DataRoot
    DPS DataRoot 目录路径。默认为 "$env:ProgramData\Domec\DPS"。

.PARAMETER ServiceAccount
    DPS Windows Service 运行账户。必填。可为 "DOMAIN\user"、"LOCAL SERVICE"、
    "NETWORK SERVICE" 或 "NT AUTHORITY\SYSTEM" 等。

.PARAMETER DataProtectionKeysRelativePath
    Data Protection Keys 子目录相对路径。默认为 "data-protection-keys"。

.PARAMETER Report
    是否输出 ACL 配置报告。默认为 $true。

.EXAMPLE
    .\Install-DpsAcl.ps1 -ServiceAccount "CONTOSO\DpsService"
    使用默认 DataRoot 安装 ACL。

.EXAMPLE
    .\Install-DpsAcl.ps1 -DataRoot "D:\Domec\DPS" -ServiceAccount "CONTOSO\DpsService"
    指定自定义 DataRoot 安装 ACL。

.NOTES
    需以 Administrator 身份运行。本脚本不修改 DataRootExclusiveLock 逻辑，
    仅配置文件系统 ACL。
#>

[CmdletBinding()]
param(
    [string]$DataRoot = (Join-Path $env:ProgramData "Domec\DPS"),

    [Parameter(Mandatory = $true)]
    [string]$ServiceAccount,

    [string]$DataProtectionKeysRelativePath = "data-protection-keys",

    [switch]$Report
)

#Requires -RunAsAdministrator

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------
# 工具函数
# ---------------------------------------------------------------------------

function Write-Step {
    param([string]$Message)
    Write-Host "[Install-DpsAcl] $Message" -ForegroundColor Cyan
}

function Write-Ok {
    param([string]$Message)
    Write-Host "[Install-DpsAcl] OK  $Message" -ForegroundColor Green
}

function Write-Warn {
    param([string]$Message)
    Write-Host "[Install-DpsAcl] WARN $Message" -ForegroundColor Yellow
}

function Test-PlatformWindows {
    if ($PSVersionTable.ContainsKey('Platform')) {
        return ($PSVersionTable['Platform'] -eq 'Win32NT')
    }
    return [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT
}

if (-not (Test-PlatformWindows)) {
    throw "Install-DpsAcl 仅支持 Windows 平台。"
}

function Resolve-AccountIdentity {
    <#
        将账户字符串规范化为 NTAccount 对象。
        支持域账户、本地账户与内置账户（如 "NT AUTHORITY\SYSTEM"）。
    #>
    param([string]$Account)

    if ([string]::IsNullOrWhiteSpace($Account)) {
        throw "账户名不能为空。"
    }

    # 已包含反斜杠视为完整 NTAccount 形式
    if ($Account -match '\\') {
        $ntAccount = [System.Security.Principal.NTAccount]$Account
        try {
            $null = $ntAccount.Translate([System.Security.Principal.SecurityIdentifier])
            return $ntAccount
        }
        catch {
            throw "无法解析账户 '$Account'。请确认账户存在且有误。原始错误: $($_.Exception.Message)"
        }
    }

    # 尝试以 BUILTIN\<Account> 或 NT AUTHORITY\<Account> 形式解析
    $candidates = @(
        "NT AUTHORITY\$Account",
        "BUILTIN\$Account",
        $Account
    )
    foreach ($candidate in $candidates) {
        try {
            $ntAccount = [System.Security.Principal.NTAccount]$candidate
            $null = $ntAccount.Translate([System.Security.Principal.SecurityIdentifier])
            return $ntAccount
        }
        catch {
            continue
        }
    }

    throw "无法解析账户 '$Account'。请使用 'DOMAIN\user' 或内置账户名（如 SYSTEM）。"
}

function Get-FileSystemAccessRule {
    param(
        [System.Security.Principal.IdentityReference]$Identity,
        [System.Security.AccessControl.FileSystemRights]$Rights,
        [System.Security.AccessControl.AccessControlType]$Type,
        [System.Security.AccessControl.InheritanceFlags]$Inheritance = [System.Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [System.Security.AccessControl.InheritanceFlags]::ObjectInherit,
        [System.Security.AccessControl.PropagationFlags]$Propagation = [System.Security.AccessControl.PropagationFlags]::None
    )
    return New-Object System.Security.AccessControl.FileSystemAccessRule(
        $Identity, $Rights, $Inheritance, $Propagation, $Type)
}

function Set-DirectoryAcl {
    <#
        幂等地向目录应用 ACL 规则集合。先移除同 Identity 的旧规则，再添加新规则，
        避免重复运行产生重复 ACE。
    #>
    param(
        [string]$Path,
        [System.Security.AccessControl.FileSystemAccessRule[]]$Rules
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        throw "目录不存在: $Path"
    }

    $acl = Get-Acl -LiteralPath $Path

    foreach ($rule in $Rules) {
        # 移除该 Identity 上相同类型的所有旧规则（包括 Allow 与 Deny）
        $acl.SetAccessRuleProtection($false, $false) | Out-Null
        $toRemove = @()
        foreach ($existing in $acl.Access) {
            if ($existing.IdentityReference.Value -eq $rule.IdentityReference.Value) {
                $toRemove += $existing
            }
        }
        foreach ($existing in $toRemove) {
            try { $acl.RemoveAccessRule($existing) | Out-Null } catch { }
        }
        $acl.AddAccessRule($rule)
    }

    Set-Acl -LiteralPath $Path -AclObject $acl
}

function Set-StrictDirectoryAcl {
    <#
        关闭继承、清除旧 ACE，并仅安装给定 Allow 规则。
        不使用 Everyone Deny：Windows Deny 优先级会覆盖 Service Account/SYSTEM
        通过 Everyone 组成员关系获得的 Allow，导致 SQLite/WAL 无法写入。
    #>
    param(
        [string]$Path,
        [System.Security.AccessControl.FileSystemAccessRule[]]$Rules
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        throw "目录不存在: $Path"
    }

    $acl = Get-Acl -LiteralPath $Path
    $acl.SetAccessRuleProtection($true, $false) | Out-Null
    foreach ($existing in @($acl.Access)) {
        try { $acl.RemoveAccessRuleSpecific($existing) | Out-Null } catch { }
    }
    foreach ($rule in $Rules) {
        if ($rule.AccessControlType -ne [System.Security.AccessControl.AccessControlType]::Allow) {
            throw "Strict ACL 仅接受 Allow 规则。"
        }
        $acl.AddAccessRule($rule)
    }
    Set-Acl -LiteralPath $Path -AclObject $acl
}

function Remove-WriteAccessForIdentity {
    <#
        移除指定 Identity 的所有写权限相关 ACE（仅 Allow 类型），保留读权限。
    #>
    param(
        [string]$Path,
        [System.Security.Principal.IdentityReference]$Identity
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        return
    }

    $acl = Get-Acl -LiteralPath $Path
    $writeRights = [System.Security.AccessControl.FileSystemRights]::Write -bor `
                   [System.Security.AccessControl.FileSystemRights]::Modify -bor `
                   [System.Security.AccessControl.FileSystemRights]::Delete -bor `
                   [System.Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles -bor `
                   [System.Security.AccessControl.FileSystemRights]::ChangePermissions -bor `
                   [System.Security.AccessControl.FileSystemRights]::TakeOwnership -bor `
                   [System.Security.AccessControl.FileSystemRights]::AppendData -bor `
                   [System.Security.AccessControl.FileSystemRights]::CreateFiles -bor `
                   [System.Security.AccessControl.FileSystemRights]::CreateDirectories

    $modified = $false
    $toReapply = @()
    foreach ($existing in $acl.Access) {
        if ($existing.IdentityReference.Value -eq $Identity.Value -and `
            $existing.AccessControlType -eq [System.Security.AccessControl.AccessControlType]::Allow) {

            $remaining = $existing.FileSystemRights -band (-bnot $writeRights)
            if ($remaining -ne 0) {
                $toReapply += New-Object System.Security.AccessControl.FileSystemAccessRule(
                    $existing.IdentityReference,
                    $remaining,
                    $existing.InheritanceFlags,
                    $existing.PropagationFlags,
                    [System.Security.AccessControl.AccessControlType]::Allow)
            }
            try { $acl.RemoveAccessRule($existing) | Out-Null; $modified = $true } catch { }
        }
    }

    foreach ($rule in $toReapply) {
        $acl.AddAccessRule($rule)
    }

    if ($modified) {
        Set-Acl -LiteralPath $Path -AclObject $acl
    }
}

# ---------------------------------------------------------------------------
# 主流程
# ---------------------------------------------------------------------------

Write-Step "DataRoot: $DataRoot"
Write-Step "ServiceAccount: $ServiceAccount"
Write-Step "DataProtectionKeysRelativePath: $DataProtectionKeysRelativePath"

# 1. 解析账户
$serviceAccountIdentity = Resolve-AccountIdentity -Account $ServiceAccount
$administratorsIdentity = [System.Security.Principal.NTAccount]'BUILTIN\Administrators'
$systemIdentity = [System.Security.Principal.NTAccount]'NT AUTHORITY\SYSTEM'

# 验证 Administrators/SYSTEM 也可解析（防止系统语言差异）
foreach ($identity in @($administratorsIdentity, $systemIdentity)) {
    try {
        $null = $identity.Translate([System.Security.Principal.SecurityIdentifier])
    }
    catch {
        throw "无法解析内置账户 '$($identity.Value)'。请检查系统语言或手动调整脚本。"
    }
}

Write-Ok "全部账户解析成功。"

# 2. 创建 DataRoot 目录
if (-not (Test-Path -LiteralPath $DataRoot -PathType Container)) {
    Write-Step "创建 DataRoot 目录: $DataRoot"
    $null = New-Item -Path $DataRoot -ItemType Directory -Force
    if (-not (Test-Path -LiteralPath $DataRoot -PathType Container)) {
        throw "创建 DataRoot 目录失败: $DataRoot"
    }
    Write-Ok "已创建 DataRoot 目录。"
}
else {
    Write-Ok "DataRoot 目录已存在。"
}

# 3. 创建 data-protection-keys 子目录
$dpkPath = Join-Path $DataRoot $DataProtectionKeysRelativePath
if (-not (Test-Path -LiteralPath $dpkPath -PathType Container)) {
    Write-Step "创建 data-protection-keys 目录: $dpkPath"
    $null = New-Item -Path $dpkPath -ItemType Directory -Force
    if (-not (Test-Path -LiteralPath $dpkPath -PathType Container)) {
        throw "创建 data-protection-keys 目录失败: $dpkPath"
    }
    Write-Ok "已创建 data-protection-keys 目录。"
}
else {
    Write-Ok "data-protection-keys 目录已存在。"
}

# 4. 在 DataRoot 上设置基础 ACL
Write-Step "配置 DataRoot ACL: $DataRoot"

$fullControlInherit = [System.Security.AccessControl.InheritanceFlags]::ContainerInherit -bor `
                       [System.Security.AccessControl.InheritanceFlags]::ObjectInherit
$noPropagation = [System.Security.AccessControl.PropagationFlags]::None

$dataRootRules = @(
    (Get-FileSystemAccessRule -Identity $serviceAccountIdentity `
        -Rights ([System.Security.AccessControl.FileSystemRights]::FullControl) `
        -Type ([System.Security.AccessControl.AccessControlType]::Allow) `
        -Inheritance $fullControlInherit -Propagation $noPropagation),
    (Get-FileSystemAccessRule -Identity $administratorsIdentity `
        -Rights ([System.Security.AccessControl.FileSystemRights]::FullControl) `
        -Type ([System.Security.AccessControl.AccessControlType]::Allow) `
        -Inheritance $fullControlInherit -Propagation $noPropagation),
    (Get-FileSystemAccessRule -Identity $systemIdentity `
        -Rights ([System.Security.AccessControl.FileSystemRights]::FullControl) `
        -Type ([System.Security.AccessControl.AccessControlType]::Allow) `
        -Inheritance $fullControlInherit -Propagation $noPropagation)
)

Set-StrictDirectoryAcl -Path $DataRoot -Rules $dataRootRules
Write-Ok "DataRoot strict allow-list ACL 设置完成。"

# 5. 在 data-protection-keys 子目录上设置更严格的 ACL（不允许 Users 读取）
Write-Step "配置 data-protection-keys ACL: $dpkPath"

# 该目录仅允许 Service Account、Administrators、SYSTEM；其他账户完全无权限
$dpkRules = @(
    (Get-FileSystemAccessRule -Identity $serviceAccountIdentity `
        -Rights ([System.Security.AccessControl.FileSystemRights]::FullControl) `
        -Type ([System.Security.AccessControl.AccessControlType]::Allow) `
        -Inheritance $fullControlInherit -Propagation $noPropagation),
    (Get-FileSystemAccessRule -Identity $administratorsIdentity `
        -Rights ([System.Security.AccessControl.FileSystemRights]::FullControl) `
        -Type ([System.Security.AccessControl.AccessControlType]::Allow) `
        -Inheritance $fullControlInherit -Propagation $noPropagation),
    (Get-FileSystemAccessRule -Identity $systemIdentity `
        -Rights ([System.Security.AccessControl.FileSystemRights]::FullControl) `
        -Type ([System.Security.AccessControl.AccessControlType]::Allow) `
        -Inheritance $fullControlInherit -Propagation $noPropagation)
)

Set-StrictDirectoryAcl -Path $dpkPath -Rules $dpkRules
Write-Ok "data-protection-keys ACL 设置完成（仅 Service Account / Administrators / SYSTEM 可访问）。"

# 5.1 配置 Kiosk 触控 Profile 目录权限 (支持操作员交互身份正常读写浏览器 Profile)
$kioskDir = Join-Path $DataRoot "Kiosk"
if (-not (Test-Path -LiteralPath $kioskDir -PathType Container)) {
    $null = New-Item -Path $kioskDir -ItemType Directory -Force
}
$usersIdentity = [System.Security.Principal.NTAccount]'BUILTIN\Users'
try {
    $null = $usersIdentity.Translate([System.Security.Principal.SecurityIdentifier])
    $kioskUsersRule = Get-FileSystemAccessRule -Identity $usersIdentity `
        -Rights ([System.Security.AccessControl.FileSystemRights]::Modify) `
        -Type ([System.Security.AccessControl.AccessControlType]::Allow) `
        -Inheritance $fullControlInherit -Propagation $noPropagation
    Set-DirectoryAcl -Path $kioskDir -Rules @($kioskUsersRule)
    Write-Ok "Kiosk 触控目录已适配交互操作员读写权限。"
} catch { }

# 6. 输出报告
if ($Report) {
    Write-Host ""
    Write-Host "===== ACL 配置报告 =====" -ForegroundColor White
    Write-Host "DataRoot: $DataRoot" -ForegroundColor White
    $dataRootAcl = Get-Acl -LiteralPath $DataRoot
    $dataRootAcl.Access | Format-Table -AutoSize IdentityReference, FileSystemRights, AccessControlType, InheritanceFlags, PropagationFlags

    Write-Host ""
    Write-Host "data-protection-keys: $dpkPath" -ForegroundColor White
    $dpkAclReport = Get-Acl -LiteralPath $dpkPath
    $dpkAclReport.Access | Format-Table -AutoSize IdentityReference, FileSystemRights, AccessControlType, InheritanceFlags, PropagationFlags

    Write-Host ""
    Write-Host "===== 检查 HMI wwwroot 是否需要特殊处理 =====" -ForegroundColor White
    $wwwrootPath = Join-Path $DataRoot "wwwroot"
    if (Test-Path -LiteralPath $wwwrootPath -PathType Container) {
        Write-Warn "检测到 DataRoot 下存在 wwwroot 目录: $wwwrootPath"
        Write-Warn "如 HMI 静态文件由 ASP.NET Core Service 进程读取，则当前 ACL 已满足需求（Service Account 拥有完全控制）。"
        Write-Warn "如需 HMI 进程以非 Service Account 身份直接读取 wwwroot，请单独为该目录授予读权限。"
    }
    else {
        Write-Ok "未检测到 wwwroot 目录，无需特殊处理。"
    }
}

Write-Host ""
Write-Ok "ACL 安装完成。请运行 Test-DpsAcl.ps1 验证配置。"
