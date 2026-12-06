#requires -Version 5.1
<#
.SYNOPSIS
    FT-008: hard-interrupt a real program upgrade, recover it, then prove a
    complete upgrade and coordinated rollback.

.DESCRIPTION
    Uses an FT_FAULT_INJECTION-only Updater build. Production publish does not
    contain the pause hook. The child process pauses after its durable journal
    records TargetReleaseActivated; the harness kills it, runs recover-upgrade,
    retries the upgrade, and completes rollback.
#>
[CmdletBinding()]
param(
    [switch]$DryRun,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [int]$Port = 5043
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
Import-Module (Join-Path $scriptRoot 'CrashPoint-Harness.psm1') -Force
$repoRoot = Resolve-DpsRepoRoot

if ($DryRun) {
    Write-Host '=== FT-008 REAL UPGRADE INTERRUPTION - DRY RUN ==='
    Write-Host '1. Publish an FT_FAULT_INJECTION-only Updater.'
    Write-Host '2. Create two detached-CMS signed test Release packages.'
    Write-Host '3. Initialize dual databases and an installed current Release.'
    Write-Host '4. Hard-kill upgrade after durable TargetReleaseActivated.'
    Write-Host '5. recover-upgrade must restore program, both databases and configuration.'
    Write-Host '6. Retry upgrade, hard-kill rollback after its durable program switch, and recover it.'
    Write-Host '7. Retry rollback with an independent safety backup.'
    exit 0
}

function Assert-LastExitCode {
    param([Parameter(Mandatory)][string]$Operation)
    if ($LASTEXITCODE -ne 0) { throw "$Operation failed with exit code $LASTEXITCODE." }
}


function ConvertTo-ProcessArgumentsString {
    # Untyped + manual null/empty handling: PS 5.1 param binding of [string[]]
    # rejects arrays containing $null elements (e.g. optional script params).
    param($Items)
    # PS 5.1 (.NET Framework) ProcessStartInfo has no ArgumentList; build a quoted
    # arguments string. Standard Windows quoting: wrap in quotes, double inner quotes.
    $list = @($Items) | Where-Object { $null -ne $_ -and "$_".Trim().Length -gt 0 }
    return (($list | ForEach-Object { '"' + (("$_") -replace '"', '\\"') + '"' }) -join ' ')
}

function Get-Sha256Lower {
    param([Parameter(Mandatory)][string]$Path)
    $resolvedPath = (Resolve-Path -LiteralPath $Path).ProviderPath
    $stream = [System.IO.File]::OpenRead($resolvedPath)
    $sha256 = [System.Security.Cryptography.SHA256]::Create()
    try {
        return [BitConverter]::ToString($sha256.ComputeHash($stream)).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
        $stream.Dispose()
    }
}

function Write-JsonUtf8 {
    param([Parameter(Mandatory)][object]$Value, [Parameter(Mandatory)][string]$Path)
    [System.IO.File]::WriteAllText(
        $Path,
        (($Value | ConvertTo-Json -Depth 20) + [Environment]::NewLine),
        [System.Text.UTF8Encoding]::new($false))
}

function Write-TestReleasePackage {
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$ReleaseId,
        [Parameter(Mandatory)][string]$CompatibleSourceReleaseId,
        [Parameter(Mandatory)][System.Security.Cryptography.X509Certificates.X509Certificate2]$Certificate
    )
    $wwwroot = Join-Path $Root 'server/wwwroot'
    New-Item -ItemType Directory -Force -Path $wwwroot | Out-Null
    [System.IO.File]::WriteAllText(
        (Join-Path $wwwroot 'index.html'),
        '<!doctype html><title>DPS FT-008</title>',
        [System.Text.UTF8Encoding]::new($false))
    Write-JsonUtf8 -Path (Join-Path $wwwroot 'release-manifest.json') -Value ([ordered]@{
        releaseId = $ReleaseId
        contractVersion = '2.1.0'
        artifactClass = 'ProductionCandidate'
    })
    Write-JsonUtf8 -Path (Join-Path $Root 'server/appsettings.json') -Value ([ordered]@{
        Release = [ordered]@{
            ServerReleaseId = $ReleaseId
            HmiReleaseId = $ReleaseId
            ApiContractVersion = '2.1.0'
            RealtimeContractVersion = '2.1.0'
        }
    })
    Write-JsonUtf8 -Path (Join-Path $Root 'release-metadata.json') -Value ([ordered]@{
        schemaVersion = '2.0.0'
        productId = 'Domec.DPS'
        releaseId = $ReleaseId
        contractVersion = '2.1.0'
        productionCandidate = $true
        artifactClass = 'ProductionCandidate'
        sourceCommit = ('a' * 40)
        compatibleSourceReleaseIds = @($CompatibleSourceReleaseId)
    })
    # Normalize: RunRoot may contain 8.3 short names (ADMINI~1) while
    # Get-ChildItem FullName is long-form; StartsWith would then never match.
    $Root = [System.IO.Path]::GetFullPath($Root)
    $manifestPath = Join-Path $Root 'release-manifest.sha256'
    $signaturePath = Join-Path $Root 'release-manifest.p7s'
    $entries = Get-ChildItem -LiteralPath $Root -File -Recurse |
        Where-Object { $_.FullName -ne $manifestPath -and $_.FullName -ne $signaturePath } |
        Sort-Object FullName |
        ForEach-Object {
            # PS 5.1 has no [System.IO.Path]::GetRelativePath; relativize manually.
            $full = $_.FullName
            $relative = $full.Replace('\', '/')
            if ($full.StartsWith($Root, [System.StringComparison]::OrdinalIgnoreCase)) {
                $relative = $full.Substring($Root.Length).TrimStart('\', '/').Replace('\', '/')
            }
            "$(Get-Sha256Lower -Path $_.FullName)  $relative"
        }
    [System.IO.File]::WriteAllLines(
        $manifestPath,
        $entries,
        [System.Text.UTF8Encoding]::new($false))
    # Windows PowerShell 5.1 (.NET Framework): SignedCms lives in System.Security.
    try { Add-Type -AssemblyName System.Security.Cryptography.Pkcs -ErrorAction Stop }
    catch { Add-Type -AssemblyName System.Security -ErrorAction Stop }
    $cms = [System.Security.Cryptography.Pkcs.SignedCms]::new(
        [System.Security.Cryptography.Pkcs.ContentInfo]::new(
            [System.IO.File]::ReadAllBytes($manifestPath)),
        $true)
    $signer = [System.Security.Cryptography.Pkcs.CmsSigner]::new($Certificate)
    # .NET Framework CmsSigner defaults to SHA-1 (property is DigestAlgorithm on
    # Framework, HashAlgorithm on Core); the Updater contract requires SHA-256.
    $signer.DigestAlgorithm = [System.Security.Cryptography.Oid]::new('2.16.840.1.101.3.4.2.1')
    $signer.IncludeOption = [System.Security.Cryptography.X509Certificates.X509IncludeOption]::EndCertOnly
    $cms.ComputeSignature($signer)
    [System.IO.File]::WriteAllBytes($signaturePath, $cms.Encode())
}

function Copy-TestDirectory {
    param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Destination)
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    Get-ChildItem -LiteralPath $Source -Force | Copy-Item -Destination $Destination -Recurse -Force
}

function Invoke-Updater {
    param(
        [Parameter(Mandatory)][string]$UpdaterDll,
        [Parameter(Mandatory)][string[]]$Arguments,
        [string]$StandardInput = '',
        [hashtable]$Environment = @{}
    )
    $psi = [System.Diagnostics.ProcessStartInfo]::new('dotnet')
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.Arguments = ConvertTo-ProcessArgumentsString (@($UpdaterDll) + @($Arguments))
    foreach ($name in $Environment.Keys) { $psi.Environment[$name] = [string]$Environment[$name] }
    $process = [System.Diagnostics.Process]::Start($psi)
    if (-not [string]::IsNullOrEmpty($StandardInput)) { $process.StandardInput.Write($StandardInput) }
    $process.StandardInput.Close()
    $stdoutTask = $process.StandardOutput.ReadToEndAsync()
    $stderrTask = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    return [ordered]@{
        ExitCode = $process.ExitCode
        StdOut = $stdoutTask.GetAwaiter().GetResult()
        StdErr = $stderrTask.GetAwaiter().GetResult()
    }
}

function Get-ReleaseId {
    param([Parameter(Mandatory)][string]$ReleaseDirectory)
    return (Get-Content -LiteralPath (Join-Path $ReleaseDirectory 'release-metadata.json') -Raw |
        ConvertFrom-Json).releaseId
}

$testEnvironment = New-TestEnvironment -RepoRoot $repoRoot -TestName 'FT-008' -Port $Port
$evidence = @()
$status = 'Pass'
$description = 'Real upgrade and rollback interruption, durable recovery, successful retry and coordinated rollback.'
$certificate = $null
$rsa = $null

try {
    $publishRoot = Join-Path $testEnvironment.RunRoot 'updater-ft'
    $updaterProject = Get-DpsUpdaterProjectPath -RepoRoot $repoRoot
    & dotnet publish $updaterProject --configuration $Configuration --output $publishRoot `
        -p:DefineConstants=FT_FAULT_INJECTION --nologo
    Assert-LastExitCode -Operation 'FT Updater publish'
    $updaterDll = Join-Path $publishRoot 'Domec.DPS.Updater.dll'
    if (-not (Test-Path -LiteralPath $updaterDll -PathType Leaf)) {
        throw "FT Updater output is missing: $updaterDll"
    }

    $rsa = [System.Security.Cryptography.RSA]::Create(3072)
    $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
        'CN=DPS FT-008 Package Signer',
        $rsa,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $oids = [System.Security.Cryptography.OidCollection]::new()
    [void]$oids.Add([System.Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3'))
    $request.CertificateExtensions.Add(
        [System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($oids, $true))
    $request.CertificateExtensions.Add(
        [System.Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new(
            [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature,
            $true))
    $certificate = $request.CreateSelfSigned(
        [DateTimeOffset]::UtcNow.AddMinutes(-1),
        [DateTimeOffset]::UtcNow.AddDays(1))
    $trustDirectory = Join-Path $testEnvironment.RunRoot 'trust'
    New-Item -ItemType Directory -Path $trustDirectory | Out-Null
    $trustedCertificatePath = Join-Path $trustDirectory 'release-signer.cer'
    [System.IO.File]::WriteAllBytes(
        $trustedCertificatePath,
        $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))

    $currentPackage = Join-Path $testEnvironment.RunRoot 'package-1.2.3'
    $targetPackage = Join-Path $testEnvironment.RunRoot 'package-1.3.0'
    Write-TestReleasePackage -Root $currentPackage -ReleaseId '1.2.3' `
        -CompatibleSourceReleaseId '1.1.0' -Certificate $certificate
    Write-TestReleasePackage -Root $targetPackage -ReleaseId '1.3.0' `
        -CompatibleSourceReleaseId '1.2.3' -Certificate $certificate

    $initialize = Invoke-Updater -UpdaterDll $updaterDll -Arguments @(
        'initialize', '--data-root', $testEnvironment.DataRoot,
        '--user', 'ft008-admin', '--display-name', 'FT-008 Administrator', '--password-stdin') `
        -StandardInput "FT008-Temporary-Passw0rd!`n"
    if ($initialize.ExitCode -ne 0) { throw "Updater initialize failed: $($initialize.StdErr)" }

    $installRoot = Join-Path $testEnvironment.RunRoot 'install'
    Copy-TestDirectory -Source $currentPackage -Destination (Join-Path $installRoot 'current')
    $configurationPath = Join-Path $testEnvironment.DataRoot 'site-configuration.json'
    [System.IO.File]::WriteAllText(
        $configurationPath,
        '{"revision":1}',
        [System.Text.UTF8Encoding]::new($false))
    $recoveryOutput = Join-Path $testEnvironment.RunRoot 'pre-upgrade-backup'
    $markerPath = Join-Path $testEnvironment.RunRoot 'upgrade-pause.marker'
    $upgradeArguments = @(
        'upgrade-ft', '--install-root', $installRoot, '--data-root', $testEnvironment.DataRoot,
        '--package', $targetPackage, '--trusted-certificate', $trustedCertificatePath,
        '--current-trusted-certificate', $trustedCertificatePath,
        '--expected-product-id', 'Domec.DPS', '--expected-current-release-id', '1.2.3',
        '--expected-target-release-id', '1.3.0', '--expected-contract-version', '2.1.0',
        '--recovery-output', $recoveryOutput, '--created-by', 'ft008-operator',
        '--configuration', $configurationPath, '--configuration-version', 'site-ft008-v1')

    $psi = [System.Diagnostics.ProcessStartInfo]::new('dotnet')
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.Environment['DPS_FT_UPGRADE_PAUSE_MARKER'] = $markerPath
    $psi.Arguments = ConvertTo-ProcessArgumentsString (@($updaterDll) + @($upgradeArguments))
    $upgradeProcess = [System.Diagnostics.Process]::Start($psi)

    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(45)
    while (-not (Test-Path -LiteralPath $markerPath -PathType Leaf) -and
        -not $upgradeProcess.HasExited -and [DateTimeOffset]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 100
    }
    if ($upgradeProcess.HasExited) {
        throw "Upgrade exited before crash point. stderr=$($upgradeProcess.StandardError.ReadToEnd())"
    }
    if (-not (Test-Path -LiteralPath $markerPath -PathType Leaf)) {
        & taskkill /PID $($upgradeProcess.Id) /T /F 2>&1 | Out-Null
        throw 'Timed out waiting for durable TargetReleaseActivated crash point.'
    }

    $journalPath = Join-Path $testEnvironment.DataRoot '.dps-upgrade-incomplete.json'
    if (-not (Test-Path -LiteralPath $journalPath -PathType Leaf)) {
        throw 'Crash-point marker exists but the durable upgrade journal is missing.'
    }
    if ((Get-ReleaseId -ReleaseDirectory (Join-Path $installRoot 'current')) -ne '1.3.0') {
        throw 'Target program was not active at the declared crash point.'
    }
    & taskkill /PID $($upgradeProcess.Id) /T /F 2>&1 | Out-Null
    $upgradeProcess.WaitForExit(5000) | Out-Null
    $evidence = Add-Evidence -Evidence $evidence -Description 'Hard kill after durable phase' `
        -Value 'PASS: observed TargetReleaseActivated and killed the independent Updater process tree.'

    $recover = Invoke-Updater -UpdaterDll $updaterDll -Arguments @(
        'recover-upgrade', '--data-root', $testEnvironment.DataRoot)
    if ($recover.ExitCode -ne 0) { throw "recover-upgrade failed: $($recover.StdErr)" }
    if ((Get-ReleaseId -ReleaseDirectory (Join-Path $installRoot 'current')) -ne '1.2.3') {
        throw 'recover-upgrade did not restore the source Release.'
    }
    if (Test-Path -LiteralPath $journalPath) { throw 'recover-upgrade left the journal behind.' }
    foreach ($databaseName in @('production.db', 'identity.db')) {
        if ((Get-Sha256Lower -Path (Join-Path $testEnvironment.DataRoot $databaseName)) -ne
            (Get-Sha256Lower -Path (Join-Path $recoveryOutput $databaseName))) {
            throw "Recovered $databaseName differs from the pre-upgrade backup."
        }
    }
    $evidence = Add-Evidence -Evidence $evidence -Description 'Crash recovery' `
        -Value 'PASS: source program and both databases recovered; journal cleared.'

    $migrationFailureRecovery = Join-Path $testEnvironment.RunRoot 'pre-upgrade-migration-failure-backup'
    $migrationFailureArguments = @($upgradeArguments)
    $migrationFailureArguments[[Array]::IndexOf($migrationFailureArguments, '--recovery-output') + 1] = `
        $migrationFailureRecovery
    $migrationFailure = Invoke-Updater -UpdaterDll $updaterDll -Arguments $migrationFailureArguments `
        -Environment @{ DPS_FT_FAIL_MIGRATION = 'true' }
    if ($migrationFailure.ExitCode -ne 5 -or
        $migrationFailure.StdErr -notmatch 'automatically rolled back') {
        throw "Injected Migration failure did not trigger automatic rollback: $($migrationFailure.StdErr)"
    }
    if ((Get-ReleaseId -ReleaseDirectory (Join-Path $installRoot 'current')) -ne '1.2.3' -or
        (Test-Path -LiteralPath $journalPath)) {
        throw 'Injected Migration failure did not restore the source Release and clear the journal.'
    }
    foreach ($databaseName in @('production.db', 'identity.db')) {
        if ((Get-Sha256Lower -Path (Join-Path $testEnvironment.DataRoot $databaseName)) -ne
            (Get-Sha256Lower -Path (Join-Path $migrationFailureRecovery $databaseName))) {
            throw "Migration-failure rollback $databaseName differs from its recovery backup."
        }
    }
    $evidence = Add-Evidence -Evidence $evidence -Description 'Migration failure rollback' `
        -Value 'PASS: injected Migration failure automatically restored program, dual databases and journal state.'

    $retryRecovery = Join-Path $testEnvironment.RunRoot 'pre-upgrade-retry-backup'
    $retryArguments = @($upgradeArguments)
    $retryArguments[[Array]::IndexOf($retryArguments, '--recovery-output') + 1] = $retryRecovery
    $retry = Invoke-Updater -UpdaterDll $updaterDll -Arguments $retryArguments
    if ($retry.ExitCode -ne 0 -or
        (Get-ReleaseId -ReleaseDirectory (Join-Path $installRoot 'current')) -ne '1.3.0') {
        throw "Upgrade retry failed: $($retry.StdErr)"
    }

    [System.IO.File]::WriteAllText(
        $configurationPath,
        '{"revision":2}',
        [System.Text.UTF8Encoding]::new($false))
    $safetyOutput = Join-Path $testEnvironment.RunRoot 'pre-rollback-safety'
    $rollbackArguments = @(
        'rollback-ft', '--install-root', $installRoot, '--data-root', $testEnvironment.DataRoot,
        '--trusted-certificate', $trustedCertificatePath, '--expected-current-release-id', '1.3.0',
        '--current-trusted-certificate', $trustedCertificatePath,
        '--safety-output', $safetyOutput, '--created-by', 'ft008-operator',
        '--configuration', $configurationPath, '--configuration-version', 'site-ft008-v2')
    $lastUpgradePath = Join-Path $installRoot 'last-upgrade.json'
    $lastUpgradeHash = Get-Sha256Lower -Path $lastUpgradePath
    $rollbackMarkerPath = Join-Path $testEnvironment.RunRoot 'rollback-pause.marker'
    $rollbackPsi = [System.Diagnostics.ProcessStartInfo]::new('dotnet')
    $rollbackPsi.UseShellExecute = $false
    $rollbackPsi.RedirectStandardOutput = $true
    $rollbackPsi.RedirectStandardError = $true
    $rollbackPsi.CreateNoWindow = $true
    $rollbackPsi.Environment['DPS_FT_ROLLBACK_PAUSE_MARKER'] = $rollbackMarkerPath
    $rollbackPsi.Arguments = ConvertTo-ProcessArgumentsString (@($updaterDll) + @($rollbackArguments))
    $rollbackProcess = [System.Diagnostics.Process]::Start($rollbackPsi)

    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(45)
    while (-not (Test-Path -LiteralPath $rollbackMarkerPath -PathType Leaf) -and
        -not $rollbackProcess.HasExited -and [DateTimeOffset]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 100
    }
    if ($rollbackProcess.HasExited) {
        throw "Rollback exited before crash point. stderr=$($rollbackProcess.StandardError.ReadToEnd())"
    }
    if (-not (Test-Path -LiteralPath $rollbackMarkerPath -PathType Leaf)) {
        & taskkill /PID $($rollbackProcess.Id) /T /F 2>&1 | Out-Null
        throw 'Timed out waiting for durable RollbackSourceActivated crash point.'
    }
    if ((Get-ReleaseId -ReleaseDirectory (Join-Path $installRoot 'current')) -ne '1.2.3' -or
        -not (Test-Path -LiteralPath $journalPath -PathType Leaf)) {
        throw 'Rollback crash point was not reached after its durable program switch.'
    }
    & taskkill /PID $($rollbackProcess.Id) /T /F 2>&1 | Out-Null
    $rollbackProcess.WaitForExit(5000) | Out-Null

    $recoverRollback = Invoke-Updater -UpdaterDll $updaterDll -Arguments @(
        'recover-upgrade', '--data-root', $testEnvironment.DataRoot)
    if ($recoverRollback.ExitCode -ne 0) {
        throw "Interrupted rollback recovery failed: $($recoverRollback.StdErr)"
    }
    if ((Get-ReleaseId -ReleaseDirectory (Join-Path $installRoot 'current')) -ne '1.3.0' -or
        (Test-Path -LiteralPath $journalPath)) {
        throw 'Interrupted rollback recovery did not reactivate the pre-rollback target Release.'
    }
    if ((Get-Content -LiteralPath $configurationPath -Raw) -ne '{"revision":2}') {
        throw 'Interrupted rollback recovery did not restore the pre-rollback configuration.'
    }
    if ((Get-Sha256Lower -Path $lastUpgradePath) -ne $lastUpgradeHash) {
        throw 'Interrupted rollback recovery did not restore the original Upgrade receipt.'
    }
    foreach ($databaseName in @('production.db', 'identity.db')) {
        if ((Get-Sha256Lower -Path (Join-Path $testEnvironment.DataRoot $databaseName)) -ne
            (Get-Sha256Lower -Path (Join-Path $safetyOutput $databaseName))) {
            throw "Interrupted rollback recovery $databaseName differs from its safety backup."
        }
    }
    $evidence = Add-Evidence -Evidence $evidence -Description 'Rollback hard-kill recovery' `
        -Value 'PASS: target program, safety-backup data/configuration and original Upgrade receipt recovered.'

    $retrySafetyOutput = Join-Path $testEnvironment.RunRoot 'pre-rollback-safety-retry'
    $retryRollbackArguments = @($rollbackArguments)
    $retryRollbackArguments[[Array]::IndexOf($retryRollbackArguments, '--safety-output') + 1] = `
        $retrySafetyOutput
    $rollback = Invoke-Updater -UpdaterDll $updaterDll -Arguments $retryRollbackArguments
    if ($rollback.ExitCode -ne 0) { throw "rollback-ft failed: $($rollback.StdErr)" }
    if ((Get-ReleaseId -ReleaseDirectory (Join-Path $installRoot 'current')) -ne '1.2.3') {
        throw 'Rollback did not reactivate the source Release.'
    }
    if ((Get-Content -LiteralPath $configurationPath -Raw) -ne '{"revision":1}') {
        throw 'Rollback did not restore the pre-upgrade configuration.'
    }
    foreach ($databaseName in @('production.db', 'identity.db')) {
        if ((Get-Sha256Lower -Path (Join-Path $testEnvironment.DataRoot $databaseName)) -ne
            (Get-Sha256Lower -Path (Join-Path $retryRecovery $databaseName))) {
            throw "Rollback $databaseName differs from the pre-upgrade backup."
        }
    }
    if (-not (Test-Path -LiteralPath $retrySafetyOutput -PathType Container)) {
        throw 'Rollback safety backup is missing.'
    }
    if (Test-Path -LiteralPath $journalPath) { throw 'Rollback left the journal behind.' }
    $auditCount = @(Get-ChildItem -LiteralPath (Join-Path $installRoot 'audit') -Filter '*.json').Count
    if ($auditCount -lt 3) { throw "Expected at least three audit records; found $auditCount." }
    $evidence = Add-Evidence -Evidence $evidence -Description 'Retry and rollback' `
        -Value "PASS: upgrade retry, coordinated rollback, safety backup and $auditCount audit records."
}
catch {
    $status = 'Fail'
    $evidence = Add-Evidence -Evidence $evidence -Description 'Unhandled failure' -Value $_.Exception.Message
}
finally {
    if ($null -ne $certificate) { $certificate.Dispose() }
    if ($null -ne $rsa) { $rsa.Dispose() }
}

$report = New-TestReport -FaultId 'FT-008' -Status $status -Description $description `
    -Evidence $evidence -CrashPoint 'TargetReleaseActivated / RollbackSourceActivated'
$reportPath = Write-TestReport -Env $testEnvironment -Report $report
Write-Host "REPORT=$reportPath"
if ($status -eq 'Pass') {
    Write-Host 'FT-008: PASS'
    exit 0
}
Write-Host 'FT-008: FAIL'
exit 1
