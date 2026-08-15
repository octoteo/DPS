<#
.SYNOPSIS
    校验 DPS DataRoot 目录的 Windows ACL 配置是否符合预期。

.DESCRIPTION
    本脚本读取 DataRoot、data-protection-keys 子目录以及数据库文件的 ACL，
    与 Install-DpsAcl.ps1 设置的预期配置对比，输出 JSON 格式校验结果。

    校验项：
      1. DataRoot 目录权限：Service Account、Administrators、SYSTEM 拥有完全控制
      2. DataRoot 目录权限：BUILTIN\Users 不拥有写权限
      3. DataRoot 目录权限：Everyone 拥有写权限 Deny 规则
      4. data-protection-keys 子目录权限：仅 Service Account、Administrators、SYSTEM
      5. 数据库文件权限：dps.db 与 identity.db 由 Service Account 可读写

    脚本兼容 Windows PowerShell 5.1 与 PowerShell 7。

.PARAMETER DataRoot
    DPS DataRoot 目录路径。默认为 "$env:ProgramData\Domec\DPS"。

.PARAMETER ServiceAccount
    DPS Windows Service 运行账户。必填。

.PARAMETER DataProtectionKeysRelativePath
    Data Protection Keys 子目录相对路径。默认为 "data-protection-keys"。

.PARAMETER OutputJson
    若指定，则将结果以 JSON 输出到标准输出（便于自动化集成）。

.EXAMPLE
    .\Test-DpsAcl.ps1 -ServiceAccount "CONTOSO\DpsService"
    校验默认 DataRoot ACL 配置。

.EXAMPLE
    .\Test-DpsAcl.ps1 -DataRoot "D:\Domec\DPS" -ServiceAccount "CONTOSO\DpsService" -OutputJson
    校验并输出 JSON 结果。
#>

[CmdletBinding()]
param(
    [string]$DataRoot = (Join-Path $env:ProgramData "Domec\DPS"),

    [Parameter(Mandatory = $true)]
    [string]$ServiceAccount,

    [string]$DataProtectionKeysRelativePath = "data-protection-keys",

    [switch]$OutputJson
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------
# 工具函数
# ---------------------------------------------------------------------------

function Test-PlatformWindows {
    return ($PSVersionTable.Platform -eq 'Win32NT') -or ($PSVersionTable.ContainsKey('Platform') -eq $false)
}

if (-not (Test-PlatformWindows)) {
    throw "Test-DpsAcl 仅支持 Windows 平台。"
}

function Resolve-AccountIdentity {
    param([string]$Account)

    if ([string]::IsNullOrWhiteSpace($Account)) {
        throw "账户名不能为空。"
    }

    if ($Account -match '\\') {
        $ntAccount = [System.Security.Principal.NTAccount]$Account
        try {
            $null = $ntAccount.Translate([System.Security.Principal.SecurityIdentifier])
            return $ntAccount
        }
        catch {
            throw "无法解析账户 '$Account'。原始错误: $($_.Exception.Message)"
        }
    }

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

    throw "无法解析账户 '$Account'。"
}

function Get-DirectoryAccessRules {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        return $null
    }
    $acl = Get-Acl -LiteralPath $Path
    return $acl.Access
}

function Get-FileAccessRules {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return $null
    }
    $acl = Get-Acl -LiteralPath $Path
    return $acl.Access
}

function Test-IdentityHasAllowRights {
    param(
        [System.Security.AccessControl.AuthorizationRuleCollection]$Access,
        [string]$IdentityValue,
        [System.Security.AccessControl.FileSystemRights]$RequiredRights
    )

    foreach ($rule in $Access) {
        if ($rule.IdentityReference.Value -eq $IdentityValue -and `
            $rule.AccessControlType -eq [System.Security.AccessControl.AccessControlType]::Allow) {

            if (($rule.FileSystemRights -band $RequiredRights) -eq $RequiredRights) {
                return $true
            }
        }
    }
    return $false
}

function Test-IdentityHasDenyRights {
    param(
        [System.Security.AccessControl.AuthorizationRuleCollection]$Access,
        [string]$IdentityValue,
        [System.Security.AccessControl.FileSystemRights]$RequiredRights
    )

    foreach ($rule in $Access) {
        if ($rule.IdentityReference.Value -eq $IdentityValue -and `
            $rule.AccessControlType -eq [System.Security.AccessControl.AccessControlType]::Deny) {

            if (($rule.FileSystemRights -band $RequiredRights) -ne 0) {
                return $true
            }
        }
    }
    return $false
}

function Test-IdentityHasAnyWrite {
    param(
        [System.Security.AccessControl.AuthorizationRuleCollection]$Access,
        [string]$IdentityValue
    )

    $writeRights = [System.Security.AccessControl.FileSystemRights]::Write -bor `
                   [System.Security.AccessControl.FileSystemRights]::Modify -bor `
                   [System.Security.AccessControl.FileSystemRights]::CreateFiles -bor `
                   [System.Security.AccessControl.FileSystemRights]::CreateDirectories -bor `
                   [System.Security.AccessControl.FileSystemRights]::AppendData -bor `
                   [System.Security.AccessControl.FileSystemRights]::Delete -bor `
                   [System.Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles

    foreach ($rule in $Access) {
        if ($rule.IdentityReference.Value -eq $IdentityValue -and `
            $rule.AccessControlType -eq [System.Security.AccessControl.AccessControlType]::Allow) {

            if (($rule.FileSystemRights -band $writeRights) -ne 0) {
                return $true
            }
        }
    }
    return $false
}

# ---------------------------------------------------------------------------
# 校验主流程
# ---------------------------------------------------------------------------

$violations = New-Object System.Collections.Generic.List[object]
$recommendations = New-Object System.Collections.Generic.List[string]

$serviceAccountIdentity = Resolve-AccountIdentity -Account $ServiceAccount
$serviceAccountValue = $serviceAccountIdentity.Value
$administratorsValue = 'BUILTIN\Administrators'
$systemValue = 'NT AUTHORITY\SYSTEM'
$usersValue = 'BUILTIN\Users'
$everyoneValue = 'Everyone'

$fullControl = [System.Security.AccessControl.FileSystemRights]::FullControl
$writeRights = [System.Security.AccessControl.FileSystemRights]::Write -bor `
               [System.Security.AccessControl.FileSystemRights]::Modify -bor `
               [System.Security.AccessControl.FileSystemRights]::CreateFiles -bor `
               [System.Security.AccessControl.FileSystemRights]::CreateDirectories -bor `
               [System.Security.AccessControl.FileSystemRights]::AppendData -bor `
               [System.Security.AccessControl.FileSystemRights]::Delete

# 1. 校验 DataRoot 目录
if (-not (Test-Path -LiteralPath $DataRoot -PathType Container)) {
    $violations.Add([pscustomobject]@{
        path        = $DataRoot
        category    = 'DataRootMissing'
        description = "DataRoot 目录不存在。"
    })
    $recommendations.Add("运行 Install-DpsAcl.ps1 创建并配置 DataRoot 目录。")
}
else {
    $dataRootAccess = Get-DirectoryAccessRules -Path $DataRoot

    if (-not (Test-IdentityHasAllowRights -Access $dataRootAccess -IdentityValue $serviceAccountValue -RequiredRights $fullControl)) {
        $violations.Add([pscustomobject]@{
            path        = $DataRoot
            category    = 'ServiceAccountMissingFullControl'
            description = "Service Account '$serviceAccountValue' 缺少 FullControl Allow 权限。"
        })
        $recommendations.Add("运行 Install-DpsAcl.ps1 -ServiceAccount '$ServiceAccount' -DataRoot '$DataRoot' 修复。")
    }

    if (-not (Test-IdentityHasAllowRights -Access $dataRootAccess -IdentityValue $administratorsValue -RequiredRights $fullControl)) {
        $violations.Add([pscustomobject]@{
            path        = $DataRoot
            category    = 'AdministratorsMissingFullControl'
            description = "BUILTIN\Administrators 缺少 FullControl Allow 权限。"
        })
        $recommendations.Add("运行 Install-DpsAcl.ps1 修复 Administrators 权限。")
    }

    if (-not (Test-IdentityHasAllowRights -Access $dataRootAccess -IdentityValue $systemValue -RequiredRights $fullControl)) {
        $violations.Add([pscustomobject]@{
            path        = $DataRoot
            category    = 'SystemMissingFullControl'
            description = "NT AUTHORITY\SYSTEM 缺少 FullControl Allow 权限。"
        })
        $recommendations.Add("运行 Install-DpsAcl.ps1 修复 SYSTEM 权限。")
    }

    if (Test-IdentityHasAnyWrite -Access $dataRootAccess -IdentityValue $usersValue) {
        $violations.Add([pscustomobject]@{
            path        = $DataRoot
            category    = 'UsersHaveWriteAccess'
            description = "BUILTIN\Users 仍拥有写权限，应移除以防止普通 HMI 用户写入数据。"
        })
        $recommendations.Add("运行 Install-DpsAcl.ps1 移除 BUILTIN\Users 写权限。")
    }

    if (-not (Test-IdentityHasDenyRights -Access $dataRootAccess -IdentityValue $everyoneValue -RequiredRights $writeRights)) {
        $violations.Add([pscustomobject]@{
            path        = $DataRoot
            category    = 'EveryoneWriteDenyMissing'
            description = "缺少 Everyone 写权限 Deny 规则，未防止任何写操作。"
        })
        $recommendations.Add("运行 Install-DpsAcl.ps1 添加 Everyone 写 Deny 规则。")
    }
}

# 2. 校验 data-protection-keys 子目录
$dpkPath = Join-Path $DataRoot $DataProtectionKeysRelativePath
if (-not (Test-Path -LiteralPath $dpkPath -PathType Container)) {
    $violations.Add([pscustomobject]@{
        path        = $dpkPath
        category    = 'DataProtectionKeysMissing'
        description = "data-protection-keys 子目录不存在。"
    })
    $recommendations.Add("运行 Install-DpsAcl.ps1 创建 data-protection-keys 目录。")
}
else {
    $dpkAccess = Get-DirectoryAccessRules -Path $dpkPath

    if (-not (Test-IdentityHasAllowRights -Access $dpkAccess -IdentityValue $serviceAccountValue -RequiredRights $fullControl)) {
        $violations.Add([pscustomobject]@{
            path        = $dpkPath
            category    = 'DpkServiceAccountMissingFullControl'
            description = "data-protection-keys: Service Account 缺少 FullControl 权限。"
        })
        $recommendations.Add("运行 Install-DpsAcl.ps1 修复 data-protection-keys ACL。")
    }

    if (-not (Test-IdentityHasAllowRights -Access $dpkAccess -IdentityValue $administratorsValue -RequiredRights $fullControl)) {
        $violations.Add([pscustomobject]@{
            path        = $dpkPath
            category    = 'DpkAdministratorsMissingFullControl'
            description = "data-protection-keys: Administrators 缺少 FullControl 权限。"
        })
        $recommendations.Add("运行 Install-DpsAcl.ps1 修复 data-protection-keys ACL。")
    }

    if (-not (Test-IdentityHasAllowRights -Access $dpkAccess -IdentityValue $systemValue -RequiredRights $fullControl)) {
        $violations.Add([pscustomobject]@{
            path        = $dpkPath
            category    = 'DpkSystemMissingFullControl'
            description = "data-protection-keys: SYSTEM 缺少 FullControl 权限。"
        })
        $recommendations.Add("运行 Install-DpsAcl.ps1 修复 data-protection-keys ACL。")
    }

    # data-protection-keys 不应允许 Users 与 Everyone 访问
    foreach ($unauthorized in @($usersValue, $everyoneValue)) {
        foreach ($rule in $dpkAccess) {
            if ($rule.IdentityReference.Value -eq $unauthorized -and `
                $rule.AccessControlType -eq [System.Security.AccessControl.AccessControlType]::Allow) {
                $violations.Add([pscustomobject]@{
                    path        = $dpkPath
                    category    = 'DpkUnauthorizedAllow'
                    description = "data-protection-keys: '$unauthorized' 拥有 Allow 权限，应仅限 Service Account / Administrators / SYSTEM。"
                })
                $recommendations.Add("运行 Install-DpsAcl.ps1 修复 data-protection-keys ACL，移除 '$unauthorized' 权限。")
                break
            }
        }
    }
}

# 3. 校验数据库文件权限
$dpsDbPath = Join-Path $DataRoot "dps.db"
$identityDbPath = Join-Path $DataRoot "identity.db"

foreach ($dbFile in @(@{Path=$dpsDbPath; Name='dps.db'}, @{Path=$identityDbPath; Name='identity.db'})) {
    $dbFilePath = $dbFile.Path
    $dbName = $dbFile.Name

    if (Test-Path -LiteralPath $dbFilePath -PathType Leaf) {
        $dbAccess = Get-FileAccessRules -Path $dbFilePath
        $readWrite = [System.Security.AccessControl.FileSystemRights]::Read -bor `
                     [System.Security.AccessControl.FileSystemRights]::Write

        if (-not (Test-IdentityHasAllowRights -Access $dbAccess -IdentityValue $serviceAccountValue -RequiredRights $readWrite)) {
            $violations.Add([pscustomobject]@{
                path        = $dbFilePath
                category    = 'DbServiceAccountMissingReadWrite'
                description = "${dbName}: Service Account 缺少 Read/Write 权限。"
            })
            $recommendations.Add("运行 Install-DpsAcl.ps1 修复数据库文件 ACL，或确认文件继承自 DataRoot。")
        }
    }
    # 数据库文件不存在不视为违规——首次启动可能尚未创建。
}

# 4. 输出结果
$isCompliant = $violations.Count -eq 0

$result = [pscustomobject]@{
    isCompliant     = $isCompliant
    dataRoot        = $DataRoot
    serviceAccount  = $serviceAccountValue
    checkedAtUtc    = ([DateTime]::UtcNow).ToString('o')
    violations      = $violations
    recommendations = $recommendations
}

if ($OutputJson) {
    $result | ConvertTo-Json -Depth 6
}
else {
    Write-Host "===== DPS ACL 校验报告 =====" -ForegroundColor White
    Write-Host "DataRoot:       $DataRoot" -ForegroundColor White
    Write-Host "ServiceAccount: $serviceAccountValue" -ForegroundColor White
    Write-Host "CheckedAtUtc:   $($result.checkedAtUtc)" -ForegroundColor White
    Write-Host ""

    if ($isCompliant) {
        Write-Host "结果: PASS - ACL 配置符合预期。" -ForegroundColor Green
    }
    else {
        Write-Host "结果: FAIL - 发现 $($violations.Count) 项违规。" -ForegroundColor Red
        Write-Host ""
        Write-Host "违规列表:" -ForegroundColor Yellow
        $violations | ForEach-Object {
            Write-Host ("  - [{0}] {1}: {2}" -f $_.category, $_.path, $_.description) -ForegroundColor Yellow
        }
        Write-Host ""
        Write-Host "建议:" -ForegroundColor Cyan
        $recommendations | ForEach-Object {
            Write-Host "  - $_" -ForegroundColor Cyan
        }
    }
}

# 退出码: 0 = 通过, 1 = 不通过
if ($isCompliant) {
    exit 0
}
else {
    exit 1
}
