#requires -Version 5.1
<#
.SYNOPSIS
    Domec DPS 工业一体机统一运维命令行工具 (dps CLI)
.DESCRIPTION
    面向现场实施工程师与 AI Agent 的工业工控统一运维中枢。
    零外部依赖、双端无代理执行，深度融合 Windows 工控底层。
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$Verb = "",

    [Parameter(Position = 1)]
    [string]$SubVerb = "",

    [Alias("t", "TargetHost")]
    [string]$Target = "192.168.105.160",

    [Alias("p", "Password")]
    [string]$NewPassword = "Domec@DPS2026!", # placeholder: 推荐工控一体机默认密码

    [Alias("u", "UserName")]
    [string]$User = "admin",

    [Alias("o", "Out")]
    [string]$OutFile = "",

    [int]$WifiIndex = 0,
    [int]$EthernetIndex = 0,
    [int]$WifiMetric = 10,
    [int]$EthernetMetric = 80,

    [switch]$TakeScreenshot,

    [switch]$Json,
    [switch]$Help,

    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$RemainingArgs
)

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$moduleDir = Join-Path $scriptDir "modules"

# 动态加载所有子模块
Get-ChildItem -Path $moduleDir -Filter "*.psm1" | ForEach-Object {
    Import-Module $_.FullName -Force -DisableNameChecking
}

function Show-DpsHelp {
    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "      Domec DPS 工业工控统一运维命令行工具 (dps CLI)        " -ForegroundColor Green
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "用法: dps <指令> <子指令> [参数] [-Json]" -ForegroundColor Yellow
    Write-Host ""
    Write-Host "核心指令清单:" -ForegroundColor Cyan
    Write-Host "  remote   离线 WinRM 通道与网络配置"
    Write-Host "           enable           在当前工控机激活纯离线 WinRM (5985)"
    Write-Host "           disable          关闭 WinRM 远程服务并收拢端口"
    Write-Host "           test             探测目标一体机连通性与 DPAPI 免密握手"
    Write-Host "           sync             向目标机增量同步自包含程序集与脚本"
    Write-Host ""
    Write-Host "  host     服务端生命周期与自愈守护"
    Write-Host "           status           查看后台 Windows 服务状态与内存"
    Write-Host "           health           执行服务就绪与深度健康自检"
    Write-Host "           restart          安全重启服务并自检确认"
    Write-Host ""
    Write-Host "  db       双库物理隔离与增量快照管理"
    Write-Host "           status           读取生产库/认证库状态及迁移版本"
    Write-Host "           snapshot         带时间戳对生产库执行强制物理备份"
    Write-Host "           migrate          前置快照并打入增量 SQL 补丁"
    Write-Host ""
    Write-Host "  auth     身份认证与安全凭据管理"
    Write-Host "           status           查看管理员锁定状态与会话统计"
    Write-Host "           unlock           解除管理员登录失败安全锁定"
    Write-Host "           reset-admin      沙箱生成加盐哈希，无损重置 Web 密码"
    Write-Host ""
    Write-Host "  kiosk    前台触控守护与品牌 Logo 图标"
    Write-Host "           start            在一体机 Session 1 交互桌面启动前台全屏触控屏"
    Write-Host "           restart          平滑自愈并重启前台触控屏 (清理孤儿后重新拉起)"
    Write-Host "           clean-orphans    靶向查杀 Edge 孤儿进程树，解除 Cookies 锁"
    Write-Host "           inspect-icons    检查操作员桌面官方企业 Logo 快捷方式与双胞胎"
    Write-Host "           fix-icons        一键自愈桌面快捷方式，根除用户桌面重复幽灵"
    Write-Host "           capture-screen   截取一体机 Session 1 交互式桌面当前真实画面"
    Write-Host "           auto-login       前台全屏触控屏自动键入凭据并提交登录"
    Write-Host ""
    Write-Host "  verify   自动化真机验收驱动"
    Write-Host "           kiosk-remote     执行端到端真机全套闭环验收 (输出 Evidence)"
    Write-Host ""
    Write-Host "  net      工控双网卡网络诊断与优先级自愈"
    Write-Host "           status           深度诊断当前网卡跃点、默认网关与出口抢占隐患"
    Write-Host "           fix-metric       一键自愈跃点倒挂，锁定 WiFi/VPN 优先，防止产线网劫持"
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host ""
}

if ([string]::IsNullOrWhiteSpace($Verb) -or $Help -or $Verb -in @("-h", "--help", "help", "/?")) {
    Show-DpsHelp
    exit 0
}

$v = $Verb.ToLowerInvariant()
$sv = if ($SubVerb) { $SubVerb.ToLowerInvariant() } else { "" }

try {
    switch ($v) {
        "remote" {
            switch ($sv) {
                "enable" {
                    Assert-DpsAdministrator -ScriptPath $PSCommandPath -Arguments @($Verb, $SubVerb)
                    $res = Enable-DpsRemoteWinRM
                    Out-DpsResult $res -AsJson:$Json
                }
                "disable" {
                    Assert-DpsAdministrator -ScriptPath $PSCommandPath -Arguments @($Verb, $SubVerb)
                    $res = Disable-DpsRemoteWinRM
                    Out-DpsResult $res -AsJson:$Json
                }
                "test" {
                    $res = Test-DpsRemote -TargetHost $Target
                    Out-DpsResult $res -AsJson:$Json
                }
                "sync" {
                    $res = Sync-DpsRemoteAssets -TargetHost $Target
                    Out-DpsResult $res -AsJson:$Json
                }
                default {
                    Write-DpsFail "未知 remote 子指令: $SubVerb"
                    Show-DpsHelp
                }
            }
        }

        "host" {
            switch ($sv) {
                "status" {
                    $res = Get-DpsHostStatus
                    Out-DpsResult $res -AsJson:$Json
                }
                "health" {
                    $res = Test-DpsHostHealth
                    Out-DpsResult $res -AsJson:$Json
                }
                "restart" {
                    Assert-DpsAdministrator -ScriptPath $PSCommandPath -Arguments @($Verb, $SubVerb)
                    $res = Restart-DpsHost
                    Out-DpsResult $res -AsJson:$Json
                }
                default {
                    Write-DpsFail "未知 host 子指令: $SubVerb"
                    Show-DpsHelp
                }
            }
        }

        "db" {
            switch ($sv) {
                "status" {
                    $res = Get-DpsDatabaseStatus
                    Out-DpsResult $res -AsJson:$Json
                }
                "snapshot" {
                    Assert-DpsAdministrator -ScriptPath $PSCommandPath -Arguments @($Verb, $SubVerb)
                    $res = New-DpsDatabaseSnapshot
                    Out-DpsResult $res -AsJson:$Json
                }
                "migrate" {
                    Assert-DpsAdministrator -ScriptPath $PSCommandPath -Arguments @($Verb, $SubVerb)
                    $res = Invoke-DpsDatabaseMigration
                    Out-DpsResult $res -AsJson:$Json
                }
                default {
                    Write-DpsFail "未知 db 子指令: $SubVerb"
                    Show-DpsHelp
                }
            }
        }

        "auth" {
            switch ($sv) {
                "status" {
                    $res = Get-DpsAuthStatus
                    Out-DpsResult $res -AsJson:$Json
                }
                "unlock" {
                    Assert-DpsAdministrator -ScriptPath $PSCommandPath -Arguments @($Verb, $SubVerb)
                    $res = Unlock-DpsUser -UserName $User
                    Out-DpsResult $res -AsJson:$Json
                }
                "reset-admin" {
                    Assert-DpsAdministrator -ScriptPath $PSCommandPath -Arguments @($Verb, $SubVerb)
                    $res = Invoke-DpsPasswordReset -NewPassword $NewPassword
                    Out-DpsResult $res -AsJson:$Json
                }
                default {
                    Write-DpsFail "未知 auth 子指令: $SubVerb"
                    Show-DpsHelp
                }
            }
        }

        "kiosk" {
            switch ($sv) {
                "start" {
                    $res = Start-DpsKiosk -TargetHost $Target
                    Out-DpsResult $res -AsJson:$Json
                }
                "restart" {
                    $res = Restart-DpsKiosk -TargetHost $Target
                    Out-DpsResult $res -AsJson:$Json
                }
                "clean-orphans" {
                    Assert-DpsAdministrator -ScriptPath $PSCommandPath -Arguments @($Verb, $SubVerb)
                    $res = Stop-DpsEdgeOrphans
                    Out-DpsResult $res -AsJson:$Json
                }
                "inspect-icons" {
                    $res = Test-DpsShortcutIcons -TargetHost $Target
                    Out-DpsResult $res -AsJson:$Json
                }
                "fix-icons" {
                    Assert-DpsAdministrator -ScriptPath $PSCommandPath -Arguments @($Verb, $SubVerb)
                    $res = Repair-DpsShortcutIcons -TargetHost $Target
                    Out-DpsResult $res -AsJson:$Json
                }
                "capture-screen" {
                    $res = Capture-DpsScreen -TargetHost $Target -OutFile $OutFile
                    Out-DpsResult $res -AsJson:$Json
                }
                "auto-login" {
                    $res = Invoke-DpsKioskAutoLogin -TargetHost $Target -User $User -Password $NewPassword -TakeScreenshot:$TakeScreenshot
                    Out-DpsResult $res -AsJson:$Json
                }
                default {
                    Write-DpsFail "未知 kiosk 子指令: $SubVerb"
                    Show-DpsHelp
                }
            }
        }

        "verify" {
            switch ($sv) {
                "kiosk-remote" {
                    Invoke-DpsKioskRemoteVerification -TargetHost $Target
                }
                default {
                    Write-DpsFail "未知 verify 子指令: $SubVerb"
                    Show-DpsHelp
                }
            }
        }

        "net" {
            switch ($sv) {
                "status" {
                    $res = Get-DpsNetworkStatus
                    Out-DpsResult $res -AsJson:$Json
                }
                "fix-metric" {
                    Assert-DpsAdministrator -ScriptPath $PSCommandPath -Arguments @($Verb, $SubVerb)
                    $res = Repair-DpsNetworkPriority -WifiIndex $WifiIndex -EthernetIndex $EthernetIndex -WifiMetric $WifiMetric -EthernetMetric $EthernetMetric
                    Out-DpsResult $res -AsJson:$Json
                }
                default {
                    Write-DpsFail "未知 net 子指令: $SubVerb"
                    Show-DpsHelp
                }
            }
        }

        default {
            Write-DpsFail "未知指令: $Verb"
            Show-DpsHelp
        }
    }
} catch {
    Write-DpsFail "执行异常: $($_.Exception.Message)"
    if ($Json) {
        [PSCustomObject]@{ Error = $_.Exception.Message } | ConvertTo-Json
    }
    exit 1
}
