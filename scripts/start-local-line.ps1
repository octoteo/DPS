#requires -Version 5.1
<# R13 本地模拟产线一键启动：模拟器 → Server → 种子配方/批次/周期 → 自动跑箱。 #>
param(
    [int]$Boxes = 6,
    [int]$NgEvery = 4,
    [string]$AdminPassword = 'Local-Line-Admin!2026'
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$serverExe = Join-Path $root 'backend\src\Domec.DPS.Server\bin\Release\net10.0\Domec.DPS.Server.exe'
$simDll = Join-Path $root 'backend\src\Domec.DPS.Simulation\bin\Release\net10.0\Domec.DPS.Simulation.dll'
$dataRoot = Join-Path $root '.run\local-line'
$serverPki = Join-Path $dataRoot 'server-pki'

foreach ($f in @($serverExe, $simDll)) {
    if (-not (Test-Path $f)) { throw "构建产物缺失：$f — 请先 dotnet build DPS.slnx -c Release" }
}

# 1. 清理旧运行
Get-Process -Name 'Domec.DPS.Server','dotnet' -ErrorAction SilentlyContinue |
    Where-Object { $_.MainWindowTitle -match 'local-line' } | Stop-Process -Force -ErrorAction SilentlyContinue
if (Test-Path $dataRoot) { Remove-Item $dataRoot -Recurse -Force }

# 2. 写模拟产线配置
$plcPkiRoot = Join-Path $dataRoot 'sim-pki\plc'
$plcPkiJson = $plcPkiRoot -replace '\\', '/'
$lineConfig = '{"devices":[{"id":"PLC-01","type":"OpcUa","host":"127.0.0.1","port":48420,"preset":"PlcHandshake","executionDelayMs":300,"pkiRoot":"' + $plcPkiJson + '","values":{"simBoxCount":' + $Boxes + ',"simNgEvery":' + $NgEvery + '}},{"id":"CAM-01","type":"CustomTcp","host":"127.0.0.1","port":50101,"preset":"CodeReader"},{"id":"SCALE-01","type":"CustomTcp","host":"127.0.0.1","port":50102,"preset":"Scale","values":{"Data.Weight":10.0}},{"id":"CAM-02","type":"CustomTcp","host":"127.0.0.1","port":50103,"preset":"CodeReader"}]}'
$lineConfigPath = Join-Path $dataRoot 'simulation.line.json'
New-Item -ItemType Directory -Force -Path $dataRoot | Out-Null
[System.IO.File]::WriteAllText($lineConfigPath, $lineConfig)

# 3. 启动模拟器
$simProcess = Start-Process -FilePath 'dotnet' -ArgumentList $simDll, $lineConfigPath -PassThru -WindowStyle Hidden
Write-Host "模拟器 PID=$($simProcess.Id)"
Start-Sleep 5

# 4. 拷贝模拟器证书到 Server 客户端信任目录
$simCerts = Join-Path $plcPkiRoot 'own\certs'
for ($wait = 0; $wait -lt 20 -and -not (Test-Path $simCerts); $wait++) { Start-Sleep -Milliseconds 500 }
$clientTrusted = Join-Path $serverPki 'trusted\certs'
if (Test-Path $simCerts) {
    New-Item -ItemType Directory -Force -Path $clientTrusted | Out-Null
    Copy-Item "$simCerts\*.der" $clientTrusted -Force
    Write-Host "证书信任完成"
} else {
    Write-Host "警告：模拟器证书未找到（$simCerts）"
}

# 5. 启动 Server（编排启用 + 模拟账本启用 + OPC UA 证书路径）
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ASPNETCORE_URLS = 'http://localhost:5043'
$env:DeviceSimulation__Enabled = 'true'
$env:DeviceSimulation__SimulatorPkiRoot = Join-Path $dataRoot 'sim-pki\plc'
$env:DeviceSimulation__PlcPort = '48420'
$env:DeviceSimulation__CameraPort = '48421'
$env:DeviceSimulation__ScalePort = '48422'
$env:DeviceSimulation__RobotPort = '48423'
$env:Communication__OpcUaCertificateStorePath = $serverPki
$env:Inspection__OrchestrationEnabled = 'true'
$env:Inspection__WeightPolicy__PolicyVersion = 'WeightPolicy-V1'
$env:Inspection__WeightPolicy__TolerancePercent = '10'
$env:Inspection__RoutingPolicy__PolicyVersion = 'RoutingPolicy-V1'
$env:Inspection__RoutingPolicy__Priority = 'Upper'
$env:Paths__DataRoot = Join-Path $dataRoot 'data'
$serverProcess = Start-Process -FilePath $serverExe -WorkingDirectory (Split-Path $serverExe) -PassThru -WindowStyle Hidden
Write-Host "Server PID=$($serverProcess.Id)"

# 6. 等待就绪
$deadline = [DateTime]::UtcNow.AddSeconds(60)
while ([DateTime]::UtcNow -lt $deadline) {
    Start-Sleep -Milliseconds 500
    try {
        $r = Invoke-WebRequest -UseBasicParsing -Uri 'http://localhost:5043/health/live' -TimeoutSec 3
        if ($r.StatusCode -eq 200) { break }
    } catch { }
}
Write-Host "Server 就绪"

# 7. 种子管理员（seeder CLI）
$seederExe = Join-Path $root 'backend\src\Domec.DPS.Seeder\bin\Release\net10.0\Domec.DPS.Seeder.exe'
if (Test-Path $seederExe) {
    & $seederExe --db (Join-Path $dataRoot 'data\identity.db') --user line-admin --password $AdminPassword
}

Write-Host "`n=== 本地模拟产线已启动 ==="
Write-Host "HMI: http://localhost:5043"
Write-Host "账号: line-admin / $AdminPassword"
Write-Host "跑箱数: $Boxes (NG every $NgEvery)"
Write-Host "Server PID: $($serverProcess.Id)  模拟器 PID: $($simProcess.Id)"
Write-Host "数据根: $dataRoot"
