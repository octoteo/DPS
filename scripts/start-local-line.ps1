#requires -Version 5.1
<# R13 本地模拟产线一键启动：模拟器 → Server → 种子配方/批次/周期 → 自动跑箱。 #>
param(
    [int]$Boxes = 6,
    [int]$NgEvery = 4,
    [string]$AdminPassword
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($AdminPassword)) {
    $randomBytes = [byte[]]::new(24)
    $random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($randomBytes) } finally { $random.Dispose() }
    $token = [Convert]::ToBase64String($randomBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
    $AdminPassword = ('Local-{0}!9a' -f $token)
}
$serverExe = Join-Path $root 'backend\src\Domec.DPS.Server\bin\Release\net10.0\Domec.DPS.Server.exe'
$simDll = Join-Path $root 'backend\src\Domec.DPS.Simulation\bin\Release\net10.0\Domec.DPS.Simulation.dll'
$dataRoot = Join-Path $root '.run\local-line'
$serverPki = Join-Path $dataRoot 'server-pki'

foreach ($f in @($serverExe, $simDll)) {
    if (-not (Test-Path $f)) { throw "构建产物缺失：$f — 请先 dotnet build DPS.slnx -c Release -p:IncludeSimulator=true" }
}

# 1. 清理旧运行（Server 按进程名；模拟器按 PID 文件）
Get-Process -Name 'Domec.DPS.Server' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
$simPidFile = Join-Path $dataRoot 'sim.pid'
if (Test-Path $simPidFile) {
    $oldSimPid = (Get-Content $simPidFile -ErrorAction SilentlyContinue) -as [int]
    if ($oldSimPid) { Stop-Process -Id $oldSimPid -Force -ErrorAction SilentlyContinue }
    Remove-Item $simPidFile -Force -ErrorAction SilentlyContinue
}
if (Test-Path $dataRoot) { Remove-Item $dataRoot -Recurse -Force }

# 2. 写模拟产线配置（模拟器最后启动：剧本等客户会话 + 批次就绪后起跑）
$plcPkiRoot = Join-Path $dataRoot 'sim-pki\plc'
$plcPkiJson = $plcPkiRoot -replace '\\', '/'
$lineConfig = '{"devices":[{"id":"PLC-01","type":"OpcUa","host":"127.0.0.1","port":48420,"preset":"PlcHandshake","executionDelayMs":900,"pkiRoot":"' + $plcPkiJson + '","values":{"simBoxCount":' + $Boxes + ',"simNgEvery":' + $NgEvery + '}},{"id":"CAM-01","type":"CustomTcp","host":"127.0.0.1","port":50101,"preset":"CodeReader","pushIntervalMs":500},{"id":"SCALE-01","type":"CustomTcp","host":"127.0.0.1","port":50102,"preset":"Scale","pushIntervalMs":500,"values":{"Data.Weight":25.0,"Status.Stable":true,"simNgEvery":' + $NgEvery + '}},{"id":"CAM-02","type":"CustomTcp","host":"127.0.0.1","port":50103,"preset":"CodeReader","pushIntervalMs":500}]}'
$lineConfigPath = Join-Path $dataRoot 'simulation.line.json'
New-Item -ItemType Directory -Force -Path $dataRoot | Out-Null
[System.IO.File]::WriteAllText($lineConfigPath, $lineConfig)

# 3. 配置并启动 Server（编排启用 + 模拟账本启用 + OPC UA 证书路径）
$serverOut = Join-Path $dataRoot 'server-console.log'
$serverErr = Join-Path $dataRoot 'server-console.err.log'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ASPNETCORE_URLS = 'http://localhost:5043'
$env:DeviceSimulation__Enabled = 'true'
$env:DeviceSimulation__SimulatorPkiRoot = Join-Path $dataRoot 'sim-pki\plc'
$env:DeviceSimulation__PlcPort = '48420'
$env:DeviceSimulation__CameraPort = '50101'
$env:DeviceSimulation__Camera2Port = '50103'
$env:DeviceSimulation__ScalePort = '50102'
$env:Communication__OpcUaCertificateStorePath = $serverPki
$env:Inspection__OrchestrationEnabled = 'true'
$env:Inspection__WeightPolicy__PolicyVersion = 'WeightPolicy-V1'
$env:Inspection__WeightPolicy__TolerancePercent = '10'
$env:Inspection__RoutingPolicy__PolicyVersion = 'RoutingPolicy-V1'
$env:Inspection__RoutingPolicy__Priority = 'Upper'
$env:Paths__DataRoot = Join-Path $dataRoot 'data'
# 本地产线仿真：显式放宽 Runtime 投影基线（默认 fail-closed: Unknown/Maintenance/false）。
# 生产部署不得设置这些变量；正式模式切换随 Production.ChangeMode 命令化落地。
$env:Runtime__Projection__OperatingMode = 'Manual'
$env:Runtime__Projection__RuntimeState = 'Ready'
$env:Runtime__Projection__OperationalReady = 'true'
$env:LINE_ADMIN_PASSWORD = $AdminPassword
# 仿真现场约束（真实现场值属 TBC，未配置时配方保持 NotEvaluated fail-closed）。
$env:Recipes__SiteConstraints__GripperAndLabelRulesVersion = 'GLR-SIM-V1'
$env:Recipes__SiteConstraints__AllowedLabelFaces__0 = 'Front'
$env:Recipes__SiteConstraints__AllowedLabelFaces__1 = 'Back'
$env:Recipes__SiteConstraints__MinimumSupportRatio = '0.5'
$env:Recipes__SiteConstraints__MaximumCenterOfMassOffsetMm = '20'
$env:Recipes__SiteConstraints__PalletSpecification__Version = 'PALLET-SIM-V1'
$env:Recipes__SiteConstraints__PalletSpecification__UsableLengthMm = '1200'
$env:Recipes__SiteConstraints__PalletSpecification__UsableWidthMm = '1000'
$env:Recipes__SiteConstraints__PalletSpecification__MaximumHeightMm = '1800'
$env:Recipes__SiteConstraints__PalletSpecification__MaximumLoadKg = '1000'
$serverProcess = Start-Process -FilePath $serverExe -WorkingDirectory (Split-Path $serverExe) -PassThru -WindowStyle Hidden -RedirectStandardOutput $serverOut -RedirectStandardError $serverErr
Write-Host "Server PID=$($serverProcess.Id)"
$serverOut = Join-Path $dataRoot 'server-console.log'
$serverErr = Join-Path $dataRoot 'server-console.err.log'
$serverProcess = Start-Process -FilePath $serverExe -WorkingDirectory (Split-Path $serverExe) -PassThru -WindowStyle Hidden -RedirectStandardOutput $serverOut -RedirectStandardError $serverErr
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

# 8. 种子业务数据（能力/物料/配方/批次/P01 周期，经 HTTP 门禁）
$seedScript = Join-Path $root 'scripts\seed-local-line.mjs'
node $seedScript
if ($LASTEXITCODE -ne 0) { throw "业务数据种子失败（exit $LASTEXITCODE）" }

# 9. 最后启动模拟器：PLC 剧本等待客户端会话起跑，箱流进入已就绪的批次/周期
$simOut = Join-Path $dataRoot 'sim-console.log'
$simErr = Join-Path $dataRoot 'sim-console.err.log'
$simProcess = Start-Process -FilePath 'dotnet' -ArgumentList $simDll, $lineConfigPath, '--headless' -PassThru -WindowStyle Hidden -RedirectStandardOutput $simOut -RedirectStandardError $simErr
Set-Content -Path $simPidFile -Value $simProcess.Id
Write-Host "模拟器 PID=$($simProcess.Id)"

# 10. 证书信任：模拟器最后启动，其证书生成后拷入 Server 客户端信任目录
$simCerts = Join-Path $plcPkiRoot 'own\certs'
for ($wait = 0; $wait -lt 30 -and -not (Test-Path $simCerts); $wait++) { Start-Sleep -Milliseconds 500 }
$clientTrusted = Join-Path $serverPki 'trusted\certs'
if (Test-Path $simCerts) {
    New-Item -ItemType Directory -Force -Path $clientTrusted | Out-Null
    Copy-Item "$simCerts\*.der" $clientTrusted -Force
    Write-Host "证书信任完成"
} else {
    Write-Host "警告：模拟器证书未找到（$simCerts）"
}

Write-Host "=== LOCAL LINE STARTED ==="
Write-Host "HMI: http://localhost:5043"
Write-Host "LOGIN: line-admin"
Write-Host "PASSWORD: $AdminPassword"
Write-Host "BOXES: $Boxes (NG every $NgEvery)"
Write-Host "PID: server=$($serverProcess.Id) sim=$($simProcess.Id)"
Write-Host "DATA: $dataRoot"
