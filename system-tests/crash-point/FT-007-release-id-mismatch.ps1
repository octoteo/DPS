#requires -Version 5.1
<#
.SYNOPSIS
    FT-007: ReleaseId mismatch - verify VersionMismatch detection and
    high-risk action blocking.

.DESCRIPTION
    Fault injection: Configure the DPS Server with a ReleaseId that does not
    match the HMI's expected ReleaseId.  The server exposes release IDs via
    the /api/v1/bootstrap and /health/version endpoints; the HMI (frontend)
    compares these with its compiled-in __HMI_RELEASE_ID__ and transitions
    to clientState='VersionMismatch' when they differ.

    Invariants verified:
    1. The BootstrapResponse correctly exposes serverReleaseId, hmiReleaseId,
       apiContractVersion, and realtimeContractVersion.
    2. When the server's releaseId differs from the HMI's expected releaseId,
       the mismatch is detectable by comparing bootstrap.serverReleaseId with
       the expected HMI release ID.
    3. The /health/version endpoint returns the ReleaseOptions for diagnostics.
    4. The mismatch detection covers all four contract fields:
       serverReleaseId, hmiReleaseId, apiContractVersion, realtimeContractVersion.

    Architecture note:
    The actual high-risk action blocking is performed CLIENT-SIDE by the HMI
    (frontend/src/stores/runtime.store.ts):
    - acceptBootstrap() sets clientState='VersionMismatch' when any of the four
      fields differ from the compiled-in __HMI_RELEASE_ID__ / __CONTRACT_VERSION__.
    - dangerousActionsAllowed getter returns false when clientState != 'Live'
      or bootstrap.serverReleaseId != __HMI_RELEASE_ID__.
    This test verifies the SERVER-SIDE contract exposure that enables the
    client-side block.

    Reference:
      backend/src/Domec.DPS.Server/ReleaseOptions.cs
      backend/src/Domec.DPS.Server/Endpoints/PlatformEndpoints.cs (GetBootstrapAsync)
      backend/src/Domec.DPS.Contracts/Bootstrap/BootstrapResponse.cs
      frontend/src/stores/runtime.store.ts (acceptBootstrap, dangerousActionsAllowed)

.PARAMETER DryRun
    Parse and print the plan without starting processes.

.PARAMETER Configuration
    .NET build configuration (Debug or Release).

.PARAMETER Port
    HTTP port for the test server.
#>
[CmdletBinding()]
param(
    [switch]$DryRun,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [int]$Port = 5043
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$modulePath = Join-Path $scriptRoot 'CrashPoint-Harness.psm1'
Import-Module $modulePath -Force

$repoRoot = Resolve-DpsRepoRoot

# The "expected HMI release ID" simulates the compiled-in __HMI_RELEASE_ID__
# that the frontend uses for comparison.
$expectedHmiReleaseId = '0.1.0-test'
$expectedContractVersion = '2.1.0-candidate'

# ---------------------------------------------------------------------------
# DryRun
# ---------------------------------------------------------------------------
if ($DryRun) {
    Write-Host '=== FT-007 ReleaseId Mismatch - DRY RUN ==='
    Write-Host "Configuration       : $Configuration"
    Write-Host "Port                : $Port"
    Write-Host "Expected HMI ReleaseId : $expectedHmiReleaseId"
    Write-Host "Expected ContractVer  : $expectedContractVersion"
    Write-Host ''
    Write-Host 'Planned actions:'
    Write-Host '  1. Start server with MATCHING ReleaseId'
    Write-Host '  2. Verify bootstrap exposes all four contract fields correctly'
    Write-Host '  3. Simulate client-side check: no mismatch detected'
    Write-Host '  4. Stop server'
    Write-Host '  5. Start server with MISMATCHED ReleaseId (different serverReleaseId)'
    Write-Host '  6. Verify bootstrap exposes the mismatched ReleaseId'
    Write-Host '  7. Simulate client-side check: VersionMismatch detected'
    Write-Host '  8. Verify /health/version returns ReleaseOptions'
    Write-Host '  9. Test mismatch on each contract field independently:'
    Write-Host '     - serverReleaseId mismatch'
    Write-Host '     - hmiReleaseId mismatch'
    Write-Host '     - apiContractVersion mismatch'
    Write-Host '     - realtimeContractVersion mismatch'
    Write-Host ' 10. Output JSON report'
    Write-Host ''
    Write-Host 'Expected invariants:'
    Write-Host '  - Bootstrap exposes all four contract fields'
    Write-Host '  - Mismatch on any field is detectable by client comparison'
    Write-Host '  - /health/version returns ReleaseOptions for diagnostics'
    Write-Host '  - High-risk actions blocked client-side when mismatch detected'
    Write-Host '=== END DRY RUN ==='
    exit 0
}

# ---------------------------------------------------------------------------
# Helper: simulate the frontend's acceptBootstrap check.
# Returns $true if the bootstrap is accepted (no mismatch), $false otherwise.
# ---------------------------------------------------------------------------
function Test-BootstrapAcceptance {
    param(
        $Bootstrap,
        [string]$ExpectedHmiReleaseId,
        [string]$ExpectedContractVersion
    )
    $mismatches = @()
    if ($Bootstrap.serverReleaseId -ne $ExpectedHmiReleaseId) {
        $mismatches += "serverReleaseId: $($Bootstrap.serverReleaseId) != $ExpectedHmiReleaseId"
    }
    if ($Bootstrap.hmiReleaseId -ne $ExpectedHmiReleaseId) {
        $mismatches += "hmiReleaseId: $($Bootstrap.hmiReleaseId) != $ExpectedHmiReleaseId"
    }
    if ($Bootstrap.apiContractVersion -ne $ExpectedContractVersion) {
        $mismatches += "apiContractVersion: $($Bootstrap.apiContractVersion) != $ExpectedContractVersion"
    }
    if ($Bootstrap.realtimeContractVersion -ne $ExpectedContractVersion) {
        $mismatches += "realtimeContractVersion: $($Bootstrap.realtimeContractVersion) != $ExpectedContractVersion"
    }
    return @{
        Accepted = ($mismatches.Count -eq 0)
        Mismatches = $mismatches
    }
}

# ---------------------------------------------------------------------------
# Test execution
# ---------------------------------------------------------------------------
$evidence = @()
$testStatus = 'Pass'
$testDescription = 'ReleaseId mismatch; verify VersionMismatch detection and high-risk action blocking.'

# We need multiple server instances with different ReleaseId configurations.
# We reuse the same data root but restart the server with different env vars.

Write-TestLog -Message 'FT-007 START: ReleaseId mismatch detection.' -Env (New-TestEnvironment -RepoRoot $repoRoot -TestName 'FT-007-init' -Port $Port)

$env = New-TestEnvironment -RepoRoot $repoRoot -TestName 'FT-007' -Port $Port `
    -ServerReleaseId $expectedHmiReleaseId `
    -HmiReleaseId $expectedHmiReleaseId `
    -ApiContractVersion $expectedContractVersion `
    -RealtimeContractVersion $expectedContractVersion

try {
    # Step 1: Initialize and start server with MATCHING ReleaseId.
    Write-TestLog -Env $env -Message 'Step 1: Initialize and start server with matching ReleaseId.'
    Initialize-TestDataRoot -Env $env -Configuration $Configuration
    Start-DpsServer -Env $env -Configuration $Configuration | Out-Null

    # Step 2: Verify bootstrap exposes all four contract fields.
    Write-TestLog -Env $env -Message 'Step 2: Verify bootstrap contract fields (matching).'
    $bootstrapMatch = Get-Bootstrap -Env $env
    $evidence = Add-Evidence -Evidence $evidence -Description 'Matching: serverReleaseId' -Value $bootstrapMatch.serverReleaseId
    $evidence = Add-Evidence -Evidence $evidence -Description 'Matching: hmiReleaseId' -Value $bootstrapMatch.hmiReleaseId
    $evidence = Add-Evidence -Evidence $evidence -Description 'Matching: apiContractVersion' -Value $bootstrapMatch.apiContractVersion
    $evidence = Add-Evidence -Evidence $evidence -Description 'Matching: realtimeContractVersion' -Value $bootstrapMatch.realtimeContractVersion

    # Verify all fields are present and non-empty.
    $allFieldsPresent = -not [string]::IsNullOrWhiteSpace($bootstrapMatch.serverReleaseId) -and
                        -not [string]::IsNullOrWhiteSpace($bootstrapMatch.hmiReleaseId) -and
                        -not [string]::IsNullOrWhiteSpace($bootstrapMatch.apiContractVersion) -and
                        -not [string]::IsNullOrWhiteSpace($bootstrapMatch.realtimeContractVersion)
    $evidence = Add-Evidence -Evidence $evidence -Description 'All four contract fields present' -Value $allFieldsPresent
    if (-not $allFieldsPresent) {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: contract fields present' -Value 'FAIL'
        $testStatus = 'Fail'
    } else {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: contract fields present' -Value 'PASS'
    }

    # Step 3: Simulate client-side acceptance check (should pass).
    $acceptanceMatch = Test-BootstrapAcceptance -Bootstrap $bootstrapMatch `
        -ExpectedHmiReleaseId $expectedHmiReleaseId -ExpectedContractVersion $expectedContractVersion
    $evidence = Add-Evidence -Evidence $evidence -Description 'Matching: client acceptance' -Value $acceptanceMatch.Accepted
    if ($acceptanceMatch.Accepted) {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: matching -> accepted' -Value 'PASS'
        Write-TestLog -Env $env -Message 'PASS: Matching ReleaseId accepted by client check.'
    } else {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: matching -> accepted' -Value 'FAIL'
        Write-Warning "FAIL: Matching ReleaseId was not accepted. Mismatches: $($acceptanceMatch.Mismatches -join '; ')"
        $testStatus = 'Fail'
    }

    # Step 4: Verify /health/version returns ReleaseOptions.
    Write-TestLog -Env $env -Message 'Step 4: Verify /health/version endpoint.'
    $healthVersion = Get-HealthVersion -Env $env
    $evidence = Add-Evidence -Evidence $evidence -Description '/health/version serverReleaseId' -Value $healthVersion.serverReleaseId
    $evidence = Add-Evidence -Evidence $evidence -Description '/health/version hmiReleaseId' -Value $healthVersion.hmiReleaseId
    $evidence = Add-Evidence -Evidence $evidence -Description '/health/version apiContractVersion' -Value $healthVersion.apiContractVersion
    $evidence = Add-Evidence -Evidence $evidence -Description '/health/version realtimeContractVersion' -Value $healthVersion.realtimeContractVersion

    if ($healthVersion.serverReleaseId -eq $expectedHmiReleaseId) {
        $evidence = Add-Evidence -Evidence $evidence -Description '/health/version exposes correct ReleaseId' -Value 'PASS'
    } else {
        $evidence = Add-Evidence -Evidence $evidence -Description '/health/version exposes correct ReleaseId' -Value 'FAIL'
        $testStatus = 'Fail'
    }

    # Stop the server before testing mismatches.
    Stop-DpsServer -Env $env -TimeoutSeconds 10
    Start-Sleep -Seconds 2

    # Step 5: Test mismatch on serverReleaseId.
    Write-TestLog -Env $env -Message 'Step 5: Test mismatch on serverReleaseId.'
    $env.ServerReleaseId = '0.2.0-mismatch-server'
    $env.HmiReleaseId = $expectedHmiReleaseId
    Start-DpsServer -Env $env -Configuration $Configuration | Out-Null

    $bootstrapServerMismatch = Get-Bootstrap -Env $env
    $evidence = Add-Evidence -Evidence $evidence -Description 'ServerReleaseId mismatch: bootstrap.serverReleaseId' -Value $bootstrapServerMismatch.serverReleaseId

    $acceptanceServerMismatch = Test-BootstrapAcceptance -Bootstrap $bootstrapServerMismatch `
        -ExpectedHmiReleaseId $expectedHmiReleaseId -ExpectedContractVersion $expectedContractVersion
    $evidence = Add-Evidence -Evidence $evidence -Description 'ServerReleaseId mismatch: detected' -Value (-not $acceptanceServerMismatch.Accepted)
    $evidence = Add-Evidence -Evidence $evidence -Description 'ServerReleaseId mismatch: reasons' -Value ($acceptanceServerMismatch.Mismatches -join '; ')

    if (-not $acceptanceServerMismatch.Accepted) {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: serverReleaseId mismatch -> VersionMismatch' -Value 'PASS'
        Write-TestLog -Env $env -Message 'PASS: serverReleaseId mismatch detected.'
    } else {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: serverReleaseId mismatch -> VersionMismatch' -Value 'FAIL'
        Write-Warning 'FAIL: serverReleaseId mismatch was not detected.'
        $testStatus = 'Fail'
    }

    Stop-DpsServer -Env $env -TimeoutSeconds 10
    Start-Sleep -Seconds 2

    # Step 6: Test mismatch on hmiReleaseId.
    Write-TestLog -Env $env -Message 'Step 6: Test mismatch on hmiReleaseId.'
    $env.ServerReleaseId = $expectedHmiReleaseId
    $env.HmiReleaseId = '0.3.0-mismatch-hmi'
    Start-DpsServer -Env $env -Configuration $Configuration | Out-Null

    $bootstrapHmiMismatch = Get-Bootstrap -Env $env
    $evidence = Add-Evidence -Evidence $evidence -Description 'HmiReleaseId mismatch: bootstrap.hmiReleaseId' -Value $bootstrapHmiMismatch.hmiReleaseId

    $acceptanceHmiMismatch = Test-BootstrapAcceptance -Bootstrap $bootstrapHmiMismatch `
        -ExpectedHmiReleaseId $expectedHmiReleaseId -ExpectedContractVersion $expectedContractVersion
    $evidence = Add-Evidence -Evidence $evidence -Description 'HmiReleaseId mismatch: detected' -Value (-not $acceptanceHmiMismatch.Accepted)

    if (-not $acceptanceHmiMismatch.Accepted) {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: hmiReleaseId mismatch -> VersionMismatch' -Value 'PASS'
        Write-TestLog -Env $env -Message 'PASS: hmiReleaseId mismatch detected.'
    } else {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: hmiReleaseId mismatch -> VersionMismatch' -Value 'FAIL'
        $testStatus = 'Fail'
    }

    Stop-DpsServer -Env $env -TimeoutSeconds 10
    Start-Sleep -Seconds 2

    # Step 7: Test mismatch on apiContractVersion.
    Write-TestLog -Env $env -Message 'Step 7: Test mismatch on apiContractVersion.'
    $env.HmiReleaseId = $expectedHmiReleaseId
    $env.ApiContractVersion = '3.0.0-mismatch-api'
    Start-DpsServer -Env $env -Configuration $Configuration | Out-Null

    $bootstrapApiMismatch = Get-Bootstrap -Env $env
    $evidence = Add-Evidence -Evidence $evidence -Description 'ApiContractVersion mismatch: bootstrap.apiContractVersion' -Value $bootstrapApiMismatch.apiContractVersion

    $acceptanceApiMismatch = Test-BootstrapAcceptance -Bootstrap $bootstrapApiMismatch `
        -ExpectedHmiReleaseId $expectedHmiReleaseId -ExpectedContractVersion $expectedContractVersion
    $evidence = Add-Evidence -Evidence $evidence -Description 'ApiContractVersion mismatch: detected' -Value (-not $acceptanceApiMismatch.Accepted)

    if (-not $acceptanceApiMismatch.Accepted) {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: apiContractVersion mismatch -> VersionMismatch' -Value 'PASS'
        Write-TestLog -Env $env -Message 'PASS: apiContractVersion mismatch detected.'
    } else {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: apiContractVersion mismatch -> VersionMismatch' -Value 'FAIL'
        $testStatus = 'Fail'
    }

    Stop-DpsServer -Env $env -TimeoutSeconds 10
    Start-Sleep -Seconds 2

    # Step 8: Test mismatch on realtimeContractVersion.
    Write-TestLog -Env $env -Message 'Step 8: Test mismatch on realtimeContractVersion.'
    $env.ApiContractVersion = $expectedContractVersion
    $env.RealtimeContractVersion = '3.0.0-mismatch-rt'
    Start-DpsServer -Env $env -Configuration $Configuration | Out-Null

    $bootstrapRtMismatch = Get-Bootstrap -Env $env
    $evidence = Add-Evidence -Evidence $evidence -Description 'RealtimeContractVersion mismatch: bootstrap.realtimeContractVersion' -Value $bootstrapRtMismatch.realtimeContractVersion

    $acceptanceRtMismatch = Test-BootstrapAcceptance -Bootstrap $bootstrapRtMismatch `
        -ExpectedHmiReleaseId $expectedHmiReleaseId -ExpectedContractVersion $expectedContractVersion
    $evidence = Add-Evidence -Evidence $evidence -Description 'RealtimeContractVersion mismatch: detected' -Value (-not $acceptanceRtMismatch.Accepted)

    if (-not $acceptanceRtMismatch.Accepted) {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: realtimeContractVersion mismatch -> VersionMismatch' -Value 'PASS'
        Write-TestLog -Env $env -Message 'PASS: realtimeContractVersion mismatch detected.'
    } else {
        $evidence = Add-Evidence -Evidence $evidence -Description 'Invariant: realtimeContractVersion mismatch -> VersionMismatch' -Value 'FAIL'
        $testStatus = 'Fail'
    }

    # Step 9: Document the client-side blocking behavior.
    $evidence = Add-Evidence -Evidence $evidence -Description 'Client-side blocking' -Value 'When VersionMismatch is detected, the HMI sets clientState=VersionMismatch. The dangerousActionsAllowed getter returns false, blocking all high-risk Commands. See frontend/src/stores/runtime.store.ts.'
    $evidence = Add-Evidence -Evidence $evidence -Description 'Architecture' -Value 'Server exposes release IDs via /api/v1/bootstrap and /health/version. Client compares with compiled-in __HMI_RELEASE_ID__ and __CONTRACT_VERSION__. High-risk action blocking is enforced client-side.'

    Write-TestLog -Env $env -Message "FT-007 result: $testStatus"
}
catch {
    $testStatus = 'Fail'
    $evidence = Add-Evidence -Evidence $evidence -Description 'Unhandled exception' -Value $_.Exception.Message
    Write-Error "FT-007 failed: $($_.Exception.Message)"
}
finally {
    if ($null -ne $env.ServerProcess -and -not $env.ServerProcess.HasExited) {
        try { Stop-DpsServer -Env $env -TimeoutSeconds 5 } catch {}
    }
}

# ---------------------------------------------------------------------------
# Output report
# ---------------------------------------------------------------------------
$report = New-TestReport -FaultId 'FT-007' -Status $testStatus -Description $testDescription -Evidence $evidence -CrashPoint 'ReleaseIdMismatch'
$reportPath = Write-TestReport -Env $env -Report $report

if ($testStatus -eq 'Pass') {
    Write-Host 'FT-007: PASS'
    exit 0
} else {
    Write-Host 'FT-007: FAIL'
    exit 1
}
