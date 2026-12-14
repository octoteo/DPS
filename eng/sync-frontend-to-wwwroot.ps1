#requires -Version 5.1

<#
.SYNOPSIS
    将 frontend/dist 的前端构建产物同步到后端 Server 的 wwwroot，并做指纹校验。

.DESCRIPTION
    存在理由（Why）：
    开发/联调环境常常只执行 `pnpm build`（产出 frontend/dist），
    却没有把产物同步到 backend/src/Domec.DPS.Server/wwwroot。
    于是后端长期服务上一次（甚至数天前）的旧前端，造成：
      - 新页面逻辑不生效（例如不调用新增的可开单成品端点）；
      - 新旧契约错配（旧 frontend 打旧 contractVersion 的 API）；
      - 排查时误判为业务数据问题，而非部署问题。

    本脚本把「同步 → 校验」收敛成一条可重复执行的命令，
    并写入 build-fingerprint.json（含内容哈希），
    用于检测「版本号相同但内容不同」的静默漂移。

.PARAMETER Force
    即使指纹一致也强制重新同步。

.PARAMETER CheckOnly
    只校验，不同步。用于 CI / 启动前健康检查。

.EXAMPLE
    powershell -NoProfile -File ./eng/sync-frontend-to-wwwroot.ps1
    powershell -NoProfile -File ./eng/sync-frontend-to-wwwroot.ps1 -CheckOnly
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
$frontendDist = Join-Path $repositoryRoot 'frontend/dist'
$serverWwwroot = Join-Path $repositoryRoot 'backend/src/Domec.DPS.Server/wwwroot'
$fingerprintName = 'build-fingerprint.json'
$textExtensions = @('.js', '.css', '.html', '.json', '.svg')

if (-not (Test-Path -LiteralPath $frontendDist -PathType Container)) {
    throw "未找到前端构建产物：$frontendDist。请先执行 pnpm --dir frontend build。"
}

function Get-AssetHashes {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [string[]]$Exclude = @()
    )

    $result = [ordered]@{}
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        return $result
    }

    $files = Get-ChildItem -LiteralPath $Path -Recurse -File |
        Where-Object { $textExtensions -contains $_.Extension } |
        Sort-Object -Property FullName

    foreach ($file in $files) {
        $relative = $file.FullName.Substring($Path.Length).TrimStart('\', '/').Replace('\', '/')
        if ($Exclude -contains $relative) { continue }
        $result[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
    return $result
}

function Get-HashDigest {
    param([Parameter(Mandatory = $true)]$Hashes)

    $joined = ($Hashes.Keys | ForEach-Object { "$_=$($Hashes[$_])" }) -join "`n"
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($joined)
        $digest = $sha.ComputeHash($bytes)
        return ([System.BitConverter]::ToString($digest) -replace '-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
}

function Read-Manifest {
    param([Parameter(Mandatory = $true)][string]$Root)

    $manifestPath = Join-Path $Root 'release-manifest.json'
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { return $null }
    try {
        return Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    }
    catch {
        return $null
    }
}

Write-Host '[1/4] 计算来源与目标的指纹...'
$sourceHashes = Get-AssetHashes -Path $frontendDist
$sourceFingerprint = Get-HashDigest -Hashes $sourceHashes
$sourceManifest = Read-Manifest -Root $frontendDist

$targetHashes = Get-AssetHashes -Path $serverWwwroot -Exclude @($fingerprintName)
$targetFingerprint = if ($targetHashes.Count -gt 0) { Get-HashDigest -Hashes $targetHashes } else { $null }
$targetManifest = Read-Manifest -Root $serverWwwroot

$sourceReleaseId = if ($sourceManifest) { $sourceManifest.releaseId } else { '<unknown>' }
$sourceContract = if ($sourceManifest) { $sourceManifest.contractVersion } else { '<unknown>' }
$targetReleaseId = if ($targetManifest) { $targetManifest.releaseId } else { '<missing>' }
$targetContract = if ($targetManifest) { $targetManifest.contractVersion } else { '<missing>' }

Write-Host ("  来源 dist    : {0}…  releaseId={1}  contract={2}" -f $sourceFingerprint.Substring(0, 16), $sourceReleaseId, $sourceContract)
$targetShort = if ($targetFingerprint) { $targetFingerprint.Substring(0, 16) + '…' } else { '<不存在>' }
Write-Host ("  目标 wwwroot : {0}  releaseId={1}  contract={2}" -f $targetShort, $targetReleaseId, $targetContract)

$inSync = ($targetFingerprint -eq $sourceFingerprint)

if ($CheckOnly) {
    if ($inSync) {
        Write-Host '前端产物与后端 wwwroot 指纹一致，无需同步。'
        Write-Host 'SYNC_STATUS=IN_SYNC'
        exit 0
    }

    Write-Warning '前端产物与后端 wwwroot 不一致：'
    if ($targetReleaseId -ne $sourceReleaseId) {
        Write-Warning ("  releaseId 漂移：wwwroot={0}，dist={1}" -f $targetReleaseId, $sourceReleaseId)
    }
    if ($targetContract -ne $sourceContract) {
        Write-Warning ("  contractVersion 漂移：wwwroot={0}，dist={1}" -f $targetContract, $sourceContract)
    }
    Write-Host 'SYNC_STATUS=OUT_OF_SYNC'
    exit 1
}

if ($inSync -and -not $Force) {
    Write-Host '[2/4] 指纹一致，跳过同步（如需强制同步请加 -Force）。'
}
else {
    Write-Host '[2/4] 同步 frontend/dist -> wwwroot ...'

    if (-not (Test-Path -LiteralPath $serverWwwroot -PathType Container)) {
        New-Item -ItemType Directory -Path $serverWwwroot -Force | Out-Null
    }

    # 先清空旧资产：避免旧哈希文件（如 index-XXXX.js）残留，
    # 否则浏览器或缓存仍可能命中旧包，问题会以「改了没生效」的形式复发。
    # 保留 .gitkeep 使该目录在版本库中始终存在。
    Get-ChildItem -LiteralPath $serverWwwroot -Force |
        Where-Object { $_.Name -ne '.gitkeep' } |
        Remove-Item -Recurse -Force

    Copy-Item -Path (Join-Path $frontendDist '*') -Destination $serverWwwroot -Recurse -Force
    Write-Host ("  已同步至 {0}" -f $serverWwwroot)
}

Write-Host '[3/4] 写入构建指纹...'
$fingerprint = [ordered]@{
    fingerprint     = $sourceFingerprint
    assetCount      = $sourceHashes.Count
    releaseId       = $sourceReleaseId
    contractVersion = $sourceContract
    artifactClass   = if ($sourceManifest) { $sourceManifest.artifactClass } else { $null }
    syncedAtUtc     = [DateTime]::UtcNow.ToString('O')
    source          = 'frontend/dist'
}
$fingerprintPath = Join-Path $serverWwwroot $fingerprintName
$fingerprintJson = $fingerprint | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($fingerprintPath, $fingerprintJson, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("  已写入 {0}" -f $fingerprintPath)

Write-Host '[4/4] 校验同步结果...'
$afterHashes = Get-AssetHashes -Path $serverWwwroot -Exclude @($fingerprintName)
$mismatch = New-Object System.Collections.Generic.List[string]
foreach ($key in $sourceHashes.Keys) {
    if (-not $afterHashes.Contains($key)) {
        $mismatch.Add("缺失: $key")
    }
    elseif ($afterHashes[$key] -ne $sourceHashes[$key]) {
        $mismatch.Add("内容不一致: $key")
    }
}
foreach ($key in $afterHashes.Keys) {
    if (-not $sourceHashes.Contains($key)) {
        $mismatch.Add("目标多余: $key")
    }
}
if ($mismatch.Count -gt 0) {
    $mismatch | ForEach-Object { Write-Warning ("  {0}" -f $_) }
    throw ("同步校验失败：{0} 个资产与来源不一致。" -f $mismatch.Count)
}
Write-Host ("  逐文件校验通过（{0} 个资产完全一致）。" -f $sourceHashes.Count)

if ($sourceContract -ne $targetContract -and $targetContract -ne '<missing>') {
    Write-Warning ("契约版本已从 {0} 变更为 {1}，请确认后端 Runtime 配置同步更新（架构不变量 11）。" -f $targetContract, $sourceContract)
}

Write-Host ''
Write-Host 'SYNC_STATUS=SYNCED'
Write-Host ("FINGERPRINT={0}" -f $sourceFingerprint)
Write-Host ("RELEASE_ID={0}" -f $sourceReleaseId)
Write-Host ("CONTRACT_VERSION={0}" -f $sourceContract)
