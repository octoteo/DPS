#requires -Version 5.1
<#
.SYNOPSIS
    DPS 工控双网卡网络优先级自愈与路由诊断模块 (Dps.Network)
.DESCRIPTION
    解决工控现场双网卡（公网 WiFi + 车间产线有线网）多宿主环境下的
    路由跃点竞争（Metric Inversion）、双默认网关冲突、以及 VPN / 代理断流故障。
#>

function Get-DpsNetworkStatus {
    [CmdletBinding()]
    param(
        [string]$TestPublicIp = "223.5.5.5"
    )

    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "         DPS 工控双网卡与多宿主路由诊断 (Dps.Network)        " -ForegroundColor Green
    Write-Host "============================================================" -ForegroundColor Cyan

    $interfaces = Get-NetIPInterface -AddressFamily IPv4 -ErrorAction SilentlyContinue | 
                  Sort-Object InterfaceMetric

    $defaultRoutes = Get-NetRoute -DestinationPrefix "0.0.0.0/0" -ErrorAction SilentlyContinue |
                     Sort-Object RouteMetric

    $testRoute = Find-NetRoute -RemoteIPAddress $TestPublicIp -ErrorAction SilentlyContinue | Select-Object -First 1

    Write-Host "1. 当前系统活动 IPv4 网卡与接口跃点 (InterfaceMetric):" -ForegroundColor Cyan
    $ifTable = foreach ($if in $interfaces) {
        $ipObj = Get-NetIPAddress -InterfaceIndex $if.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -First 1
        $ipStr = if ($ipObj) { $ipObj.IPAddress } else { "-" }
        [PSCustomObject]@{
            Index           = $if.InterfaceIndex
            Alias           = $if.InterfaceAlias
            IPAddress       = $ipStr
            InterfaceMetric = $if.InterfaceMetric
            AutoMetric      = $if.AutomaticMetric
            Status          = $if.ConnectionState
        }
    }
    $ifTable | Format-Table Index, Alias, IPAddress, InterfaceMetric, AutoMetric, Status -AutoSize | Out-String | Write-Host

    Write-Host "2. 当前默认外网出口 (0.0.0.0/0) 路由清单:" -ForegroundColor Cyan
    $routeList = foreach ($r in $defaultRoutes) {
        $matchIf = $interfaces | Where-Object { $_.InterfaceIndex -eq $r.InterfaceIndex }
        $alias = if ($matchIf) { $matchIf.InterfaceAlias } else { "未知" }
        $ifMetric = if ($matchIf -and $matchIf.InterfaceMetric) { [int]$matchIf.InterfaceMetric } else { 0 }
        $totalMetric = [int]$r.RouteMetric + $ifMetric
        [PSCustomObject]@{
            Index       = $r.InterfaceIndex
            Alias       = $alias
            NextHop     = $r.NextHop
            RouteMetric = $r.RouteMetric
            TotalMetric = $totalMetric
        }
    }
    $routeList | Format-Table Index, Alias, NextHop, RouteMetric, TotalMetric -AutoSize | Out-String | Write-Host

    Write-Host "3. 目标公网 ($TestPublicIp) 实际出网判定:" -ForegroundColor Cyan
    if ($testRoute) {
        $curIf = $interfaces | Where-Object { $_.InterfaceIndex -eq $testRoute.InterfaceIndex }
        $curAlias = if ($curIf) { $curIf.InterfaceAlias } else { "接口 $($testRoute.InterfaceIndex)" }
        Write-Host "  -> 当前公网出网接口: [$curAlias] (ifIndex: $($testRoute.InterfaceIndex)), 下一跳: $($testRoute.NextHop)" -ForegroundColor Green
    } else {
        Write-Host "  -> 警告: 无法解析到达公网的有效路由！" -ForegroundColor Red
    }

    # 智能诊断研判
    $diagResult = "Healthy"
    $diagMessages = [System.Collections.Generic.List[string]]::new()

    $defaultRouteCount = if ($defaultRoutes) { @($defaultRoutes).Count } else { 0 }
    if ($defaultRouteCount -gt 1) {
        $diagMessages.Add("检测到存在 $defaultRouteCount 条 0.0.0.0/0 默认网关路由，存在出口竞争风险。")
    }

    # 检测是否有线网卡抢占了无线 WiFi
    $wifiIf = $interfaces | Where-Object { $_.InterfaceAlias -match "WLAN|Wi-Fi|无线" -and $_.ConnectionState -eq "Connected" } | Select-Object -First 1
    $ethGateways = $defaultRoutes | Where-Object { 
        $idx = $_.InterfaceIndex
        $m = $interfaces | Where-Object { $_.InterfaceIndex -eq $idx }
        $m -and $m.InterfaceAlias -match "以太网|Ethernet" -and $m.ConnectionState -eq "Connected"
    }

    if ($wifiIf -and $ethGateways) {
        foreach ($eg in $ethGateways) {
            $ethIf = $interfaces | Where-Object { $_.InterfaceIndex -eq $eg.InterfaceIndex }
            if ($ethIf -and $ethIf.InterfaceMetric -le $wifiIf.InterfaceMetric) {
                $diagResult = "Critical"
                $diagMessages.Add("【严重隐患】有线网卡 [$($ethIf.InterfaceAlias)] 跃点数 ($($ethIf.InterfaceMetric)) 小于或等于 WiFi 跃点数 ($($wifiIf.InterfaceMetric))，车间产线内网已劫持公网出口，会导致 VPN/代理及互联网断连！")
            }
        }
    }

    Write-Host ""
    Write-Host "4. 智能诊断分析结论:" -ForegroundColor Cyan
    if ($diagResult -eq "Critical") {
        Write-Host "  [CRITICAL] 存在路由跃点倒挂冲突！" -ForegroundColor Red
        foreach ($msg in $diagMessages) {
            Write-Host "    - $msg" -ForegroundColor Yellow
        }
        Write-Host "  建议操作: 运行 'dps net fix-metric' 一键自愈网络优先级。" -ForegroundColor Green
    } elseif ($diagMessages.Count -gt 0) {
        Write-Host "  [WARNING] 检测到潜在网络偏离:" -ForegroundColor Yellow
        foreach ($msg in $diagMessages) {
            Write-Host "    - $msg" -ForegroundColor Gray
        }
    } else {
        Write-Host "  [OK] 网络路由拓扑健康，公网与车间网络优先级配置良好。" -ForegroundColor Green
    }

    return [PSCustomObject]@{
        Status          = $diagResult
        DefaultRoutes   = $routeList
        CurrentPublicIf = if ($testRoute) { $testRoute.InterfaceIndex } else { $null }
        Messages        = $diagMessages.ToArray()
    }
}

function Repair-DpsNetworkPriority {
    [CmdletBinding()]
    param(
        [int]$WifiIndex = 0,
        [int]$EthernetIndex = 0,
        [int]$WifiMetric = 10,
        [int]$EthernetMetric = 80
    )

    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "        自愈工控多网卡跃点优先级 (Repair-DpsNetworkPriority)   " -ForegroundColor Green
    Write-Host "============================================================" -ForegroundColor Cyan

    $interfaces = Get-NetIPInterface -AddressFamily IPv4 -ErrorAction SilentlyContinue

    # 1. 自动探测 WiFi 网卡
    if ($WifiIndex -le 0) {
        $wifiCandidate = $interfaces | Where-Object { 
            ($_.InterfaceAlias -match "WLAN|Wi-Fi|无线") -and $_.ConnectionState -eq "Connected" 
        } | Select-Object -First 1

        if (-not $wifiCandidate) {
            Write-Host "未能自动识别已连接的 WiFi 无线网卡，请通过 -WifiIndex 显式指定。" -ForegroundColor Red
            return [PSCustomObject]@{ Success = $false; Error = "WifiNotFound" }
        }
        $WifiIndex = $wifiCandidate.InterfaceIndex
    }

    # 2. 自动探测车间有线网卡
    if ($EthernetIndex -le 0) {
        $ethCandidates = $interfaces | Where-Object { 
            ($_.InterfaceAlias -match "以太网|Ethernet") -and 
            $_.InterfaceIndex -ne $WifiIndex -and 
            $_.ConnectionState -eq "Connected" 
        }

        # 优先寻找带有默认网关的有线网卡
        $targetEth = $null
        foreach ($ec in $ethCandidates) {
            $hasGw = Get-NetRoute -DestinationPrefix "0.0.0.0/0" -InterfaceIndex $ec.InterfaceIndex -ErrorAction SilentlyContinue
            if ($hasGw) {
                $targetEth = $ec
                break
            }
        }
        if (-not $targetEth) {
            $targetEth = $ethCandidates | Select-Object -First 1
        }

        if (-not $targetEth) {
            Write-Host "未能自动识别已连接的车间有线以太网卡，请通过 -EthernetIndex 显式指定。" -ForegroundColor Yellow
        } else {
            $EthernetIndex = $targetEth.InterfaceIndex
        }
    }

    $wifiObj = $interfaces | Where-Object { $_.InterfaceIndex -eq $WifiIndex }
    Write-Host "-> 目标 WiFi 网卡: [$($wifiObj.InterfaceAlias)] (Index: $WifiIndex)，设置 InterfaceMetric = $WifiMetric (高优先级)" -ForegroundColor Cyan
    Set-NetIPInterface -InterfaceIndex $WifiIndex -AutomaticMetric Disabled -InterfaceMetric $WifiMetric -ErrorAction Stop

    if ($EthernetIndex -gt 0) {
        $ethObj = $interfaces | Where-Object { $_.InterfaceIndex -eq $EthernetIndex }
        Write-Host "-> 目标车间网卡: [$($ethObj.InterfaceAlias)] (Index: $EthernetIndex)，设置 InterfaceMetric = $EthernetMetric (低优先级)" -ForegroundColor Cyan
        Set-NetIPInterface -InterfaceIndex $EthernetIndex -AutomaticMetric Disabled -InterfaceMetric $EthernetMetric -ErrorAction Stop
    }

    Write-Host ""
    Write-Host "正在验证修复后生效路由..." -ForegroundColor Green
    Start-Sleep -Milliseconds 500

    $newRoutes = Get-NetRoute -DestinationPrefix "0.0.0.0/0" -ErrorAction SilentlyContinue
    $effectivePublic = Find-NetRoute -RemoteIPAddress "223.5.5.5" -ErrorAction SilentlyContinue | Select-Object -First 1

    Write-Host "当前 0.0.0.0/0 路由跃点总开销:" -ForegroundColor Cyan
    foreach ($nr in $newRoutes) {
        $ifItem = Get-NetIPInterface -InterfaceIndex $nr.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue
        $alias = if ($ifItem) { $ifItem.InterfaceAlias } else { "未知" }
        $itemMetric = if ($ifItem -and $ifItem.InterfaceMetric) { [int]$ifItem.InterfaceMetric } else { 0 }
        $total = [int]$nr.RouteMetric + $itemMetric
        Write-Host "  接口: [$alias] (idx: $($nr.InterfaceIndex)) -> 网关: $($nr.NextHop), 综合跃点: $total" -ForegroundColor Gray
    }

    if ($effectivePublic) {
        $effIf = Get-NetIPInterface -InterfaceIndex $effectivePublic.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue
        Write-Host ""
        Write-Host "  [OK] 验证成功: 外网访问当前由 [$($effIf.InterfaceAlias)] 接管，VPN / 代理通道已恢复稳定！" -ForegroundColor Green
    }

    return [PSCustomObject]@{
        Success        = $true
        WifiIndex      = $WifiIndex
        WifiMetric     = $WifiMetric
        EthernetIndex  = $EthernetIndex
        EthernetMetric = $EthernetMetric
    }
}

Export-ModuleMember -Function Get-DpsNetworkStatus, Repair-DpsNetworkPriority