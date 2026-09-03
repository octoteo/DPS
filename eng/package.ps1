#requires -Version 5.1

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9A-Za-z][0-9A-Za-z._-]{2,63}$')]
    [string]$ReleaseId,

    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$')]
    [string]$ContractVersion,

    [Parameter()]
    [switch]$EngineeringSmoke,

    [Parameter()]
    [switch]$SkipSbom,

    [Parameter()]
    [string[]]$CompatibleSourceReleaseIds = @(),

    [Parameter()]
    [string]$SigningCertificateThumbprint,

    [Parameter()]
    [string]$TimestampServer,

    [Parameter()]
    [string]$TrustedCertificatePath,

    [Parameter()]
    [string]$SignToolPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($EngineeringSmoke) {
    if ($ReleaseId -notmatch '(?i)(?:^|[-._])(engineering|smoke)(?:$|[-._])') {
        throw 'Engineering smoke ReleaseId must contain an engineering or smoke token.'
    }
    $artifactLane = 'smoke'
    $artifactClass = 'Development'
    $productionCandidate = $false
}
else {
    if ($ReleaseId -notmatch '^\d+\.\d+\.\d+(?:-(?:rc|candidate)\.\d+)?(?:\+[0-9A-Za-z.-]+)?$') {
        throw 'Production Candidate ReleaseId must be a SemVer release or an explicit rc/candidate sequence.'
    }
    if ($ContractVersion -match '(?i)draft') {
        throw 'Production Candidate packaging requires an approved, non-draft ContractVersion.'
    }
    if ($SkipSbom) {
        throw 'Production Candidate packaging cannot skip SBOM, vulnerability, or license gates.'
    }
    if ($CompatibleSourceReleaseIds.Count -eq 0) {
        throw 'Production Candidate packaging requires at least one explicit CompatibleSourceReleaseIds value.'
    }
    foreach ($requiredSigningValue in @{
        SigningCertificateThumbprint = $SigningCertificateThumbprint
        TimestampServer = $TimestampServer
        TrustedCertificatePath = $TrustedCertificatePath
    }.GetEnumerator()) {
        if ([string]::IsNullOrWhiteSpace([string]$requiredSigningValue.Value)) {
            throw "Production Candidate packaging requires -$($requiredSigningValue.Key)."
        }
    }

    $artifactLane = 'release'
    $artifactClass = 'ProductionCandidate'
    $productionCandidate = $true
}

foreach ($command in @('dotnet', 'corepack', 'git')) {
    if ($null -eq (Get-Command $command -ErrorAction SilentlyContinue)) {
        throw "Required command is unavailable: $command"
    }
}

function Invoke-DpsNative {
    param(
        [Parameter(Mandatory = $true)][string]$Executable,
        [Parameter(Mandatory = $true)][string[]]$Arguments
    )

    Write-Host "> $Executable $($Arguments -join ' ')"
    $previousErrorActionPreference = $ErrorActionPreference
    try {
        # Windows PowerShell 5.1 wraps native stderr as ErrorRecord. Preserve it
        # in the packaging log, but use the native exit code as the gate.
        $ErrorActionPreference = 'Continue'
        & $Executable @Arguments 2>&1 | ForEach-Object { Write-Output $_ }
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousErrorActionPreference
    }
    if ($exitCode -ne 0) {
        throw "Command failed (exit $exitCode): $Executable $($Arguments -join ' ')"
    }
}

function Assert-NativeSuccess {
    param([Parameter(Mandatory)][string]$CommandName)
    if ($LASTEXITCODE -ne 0) {
        throw "$CommandName failed with exit code $LASTEXITCODE."
    }
}

function Get-Sha256 {
    param([Parameter(Mandatory)][string]$Path)
    $stream = [System.IO.File]::OpenRead($Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return ([System.BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
        $stream.Dispose()
    }
}

function Get-RelativeChildPath {
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$Path
    )
    $canonicalRoot = [System.IO.Path]::GetFullPath($Root).TrimEnd([char[]]'\/')
    $prefix = $canonicalRoot + [System.IO.Path]::DirectorySeparatorChar
    $canonicalPath = [System.IO.Path]::GetFullPath($Path)
    if (-not $canonicalPath.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Path is outside the expected root: $canonicalPath"
    }
    return $canonicalPath.Substring($prefix.Length).Replace('\', '/')
}

function Write-ReleaseManifest {
    param(
        [Parameter(Mandatory)][string]$Root
    )
    $manifestPath = Join-Path $Root 'release-manifest.sha256'
    $manifestSignaturePath = Join-Path $Root 'release-manifest.p7s'
    $entries = Get-ChildItem -LiteralPath $Root -File -Recurse -Force |
        Where-Object {
            -not $_.FullName.Equals($manifestPath, [System.StringComparison]::OrdinalIgnoreCase) -and
            -not $_.FullName.Equals($manifestSignaturePath, [System.StringComparison]::OrdinalIgnoreCase)
        } |
        Sort-Object FullName |
        ForEach-Object {
            $relative = Get-RelativeChildPath -Root $Root -Path $_.FullName
            $hash = Get-Sha256 -Path $_.FullName
            "$hash  $relative"
        }
    [System.IO.File]::WriteAllLines(
        $manifestPath,
        $entries,
        [System.Text.UTF8Encoding]::new($false))
}

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$sourceCommit = (& git -C $root rev-parse HEAD).Trim()
Assert-NativeSuccess -CommandName 'git rev-parse HEAD'
if ($sourceCommit -notmatch '^[0-9a-f]{40}$') {
    throw "Unable to resolve a full source commit: '$sourceCommit'."
}
if (-not $EngineeringSmoke) {
    $dirtyPaths = @(& git -C $root status --porcelain --untracked-files=all)
    Assert-NativeSuccess -CommandName 'git status --porcelain'
    if ($dirtyPaths.Count -gt 0) {
        throw 'Production Candidate packaging requires a clean source worktree.'
    }
}
$artifactsRoot = [System.IO.Path]::GetFullPath((Join-Path $root 'artifacts'))
$laneRoot = [System.IO.Path]::GetFullPath((Join-Path $artifactsRoot $artifactLane))
$output = [System.IO.Path]::GetFullPath((Join-Path $laneRoot $ReleaseId))
$stagingRoot = [System.IO.Path]::GetFullPath((Join-Path $artifactsRoot ".staging\$artifactLane"))
$stagingOutput = [System.IO.Path]::GetFullPath(
    (Join-Path $stagingRoot "$ReleaseId-$([System.Guid]::NewGuid().ToString('N'))"))
$frontendDist = [System.IO.Path]::GetFullPath((Join-Path $root 'frontend\dist'))
$verificationScript = Join-Path $root 'scripts\Verify-Release.ps1'
$contractManifestPath = Join-Path $root 'contracts\contract-manifest.json'
$signingScript = Join-Path $root 'scripts\Sign-Release.ps1'

function Assert-PathUnderRoot {
    param(
        [Parameter(Mandatory)]
        [string]$Parent,

        [Parameter(Mandatory)]
        [string]$Child,

        [Parameter(Mandatory)]
        [string]$Description
    )

    $canonicalParent = [System.IO.Path]::GetFullPath($Parent).TrimEnd([char[]]'\/')
    $parentPrefix = $canonicalParent + [System.IO.Path]::DirectorySeparatorChar
    $canonicalChild = [System.IO.Path]::GetFullPath($Child)
    if (-not $canonicalChild.StartsWith($parentPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "$Description resolves outside '$canonicalParent': $canonicalChild"
    }
}

function Assert-RequiredFile {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    if (-not [System.IO.File]::Exists($Path)) {
        throw "Required file does not exist: $Path"
    }
}

function Get-RequiredJsonValue {
    param(
        [Parameter(Mandatory)]
        [object]$Object,

        [Parameter(Mandatory)]
        [string]$PropertyName,

        [Parameter(Mandatory)]
        [string]$Context
    )

    $property = $Object.PSObject.Properties[$PropertyName]
    if ($null -eq $property -or $null -eq $property.Value) {
        throw "$Context is missing required property '$PropertyName'."
    }

    return $property.Value
}

function Assert-EqualValue {
    param(
        [Parameter(Mandatory)]
        [string]$Name,

        [AllowNull()]
        [object]$Actual,

        [AllowNull()]
        [object]$Expected
    )

    if (-not [object]::Equals([string]$Actual, [string]$Expected)) {
        throw "$Name mismatch. Expected '$Expected', found '$Actual'."
    }
}

Assert-PathUnderRoot -Parent $artifactsRoot -Child $laneRoot -Description 'Artifact lane'
Assert-PathUnderRoot -Parent $laneRoot -Child $output -Description 'Release output'
Assert-PathUnderRoot -Parent $artifactsRoot -Child $stagingRoot -Description 'Staging root'
Assert-PathUnderRoot -Parent $stagingRoot -Child $stagingOutput -Description 'Staging output'
Assert-RequiredFile -Path $verificationScript
Assert-RequiredFile -Path $contractManifestPath

$contractManifest = [System.IO.File]::ReadAllText($contractManifestPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
$productId = [string](Get-RequiredJsonValue -Object $contractManifest -PropertyName 'productId' -Context 'Contract manifest')
if ([string]::IsNullOrWhiteSpace($productId)) {
    throw 'Contract manifest productId must be configured.'
}
$contractStatus = Get-RequiredJsonValue -Object $contractManifest -PropertyName 'status' -Context 'Contract manifest'
$contractFreezeStatus = Get-RequiredJsonValue -Object $contractManifest -PropertyName 'freezeStatus' -Context 'Contract manifest'
$apiContract = Get-RequiredJsonValue -Object $contractManifest -PropertyName 'api' -Context 'Contract manifest'
$realtimeContract = Get-RequiredJsonValue -Object $contractManifest -PropertyName 'realtime' -Context 'Contract manifest'
$apiContractVersion = Get-RequiredJsonValue -Object $apiContract -PropertyName 'contractVersion' -Context 'API Contract manifest'
$realtimeContractVersion = Get-RequiredJsonValue -Object $realtimeContract -PropertyName 'contractVersion' -Context 'Realtime Contract manifest'
Assert-EqualValue -Name 'API Contract manifest version' -Actual $apiContractVersion -Expected $ContractVersion
Assert-EqualValue -Name 'Realtime Contract manifest version' -Actual $realtimeContractVersion -Expected $ContractVersion
if ($EngineeringSmoke) {
    if (-not [string]::Equals(
            [string]$contractStatus,
            'Active engineering baseline',
            [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Engineering smoke packaging requires the active engineering Contract baseline, found '$contractStatus'."
    }
}
else {
    if (-not [string]::Equals(
            [string]$contractFreezeStatus,
            'frozen',
            [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Production Candidate packaging requires freezeStatus 'frozen', found '$contractFreezeStatus'."
    }

    & (Join-Path $PSScriptRoot 'check-production-capabilities.ps1')
    & (Join-Path $PSScriptRoot 'check-tbc.ps1') -Production

    $databaseSchemas = Get-RequiredJsonValue -Object $contractManifest -PropertyName 'databaseSchemas' -Context 'Contract manifest'
    foreach ($databaseName in @('dpsDb', 'identityDb')) {
        $schemaVersion = Get-RequiredJsonValue -Object $databaseSchemas -PropertyName $databaseName -Context 'Database Schema manifest'
        if ([string]::IsNullOrWhiteSpace([string]$schemaVersion) -or
            [string]$schemaVersion -match '(?i)(unfrozen|draft|unknown)') {
            throw "Production Candidate packaging requires a frozen $databaseName schema version."
        }
    }

    $sourceDocuments = @(Get-RequiredJsonValue -Object $contractManifest -PropertyName 'sourceDocuments' -Context 'Contract manifest')
    foreach ($document in $sourceDocuments) {
        Assert-EqualValue -Name "Canonical source status ($($document.path))" -Actual $document.status -Expected 'active'
    }
}

$previousReleaseId = [System.Environment]::GetEnvironmentVariable('DPS_RELEASE_ID', 'Process')
$previousContractVersion = [System.Environment]::GetEnvironmentVariable('DPS_CONTRACT_VERSION', 'Process')
$previousDraftPermission = [System.Environment]::GetEnvironmentVariable('DPS_ALLOW_DRAFT_CONTRACT', 'Process')
$previousArtifactClass = [System.Environment]::GetEnvironmentVariable('DPS_ARTIFACT_CLASS', 'Process')
$previousCI = [System.Environment]::GetEnvironmentVariable('CI', 'Process')
$stagingCreated = $false
$promoted = $false

Push-Location $root
try {
    [System.Environment]::SetEnvironmentVariable('CI', 'true', 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_RELEASE_ID', $ReleaseId, 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_CONTRACT_VERSION', $ContractVersion, 'Process')
    [System.Environment]::SetEnvironmentVariable(
        'DPS_ALLOW_DRAFT_CONTRACT',
        $(if ($EngineeringSmoke) { 'true' } else { $null }),
        'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_ARTIFACT_CLASS', $artifactClass, 'Process')

    Invoke-DpsNative -Executable 'corepack' -Arguments @('pnpm@10.26.1', '--dir', '.\frontend', 'install', '--frozen-lockfile')
    Invoke-DpsNative -Executable 'corepack' -Arguments @('pnpm@10.26.1', '--dir', '.\frontend', 'lint')
    Invoke-DpsNative -Executable 'corepack' -Arguments @('pnpm@10.26.1', '--dir', '.\frontend', 'lint:style')
    Invoke-DpsNative -Executable 'corepack' -Arguments @('pnpm@10.26.1', '--dir', '.\frontend', 'format:check')
    Invoke-DpsNative -Executable 'corepack' -Arguments @('pnpm@10.26.1', '--dir', '.\frontend', 'test:unit')
    Invoke-DpsNative -Executable 'corepack' -Arguments @('pnpm@10.26.1', '--dir', '.\frontend', 'test:integration')
    Invoke-DpsNative -Executable 'corepack' -Arguments @('pnpm@10.26.1', '--dir', '.\frontend', 'build')

    if (-not [System.IO.Directory]::Exists($frontendDist)) {
        throw "Frontend build did not create dist: $frontendDist"
    }
    $frontendFiles = @(Get-ChildItem -LiteralPath $frontendDist -File -Recurse -Force)
    if ($frontendFiles.Count -eq 0) {
        throw "Frontend dist is empty: $frontendDist"
    }

    $frontendIndexPath = Join-Path $frontendDist 'index.html'
    $frontendManifestPath = Join-Path $frontendDist 'release-manifest.json'
    Assert-RequiredFile -Path $frontendIndexPath
    Assert-RequiredFile -Path $frontendManifestPath

    $frontendManifest = [System.IO.File]::ReadAllText($frontendManifestPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
    Assert-EqualValue `
        -Name 'Frontend ReleaseId' `
        -Actual (Get-RequiredJsonValue -Object $frontendManifest -PropertyName 'releaseId' -Context 'Frontend release manifest') `
        -Expected $ReleaseId
    Assert-EqualValue `
        -Name 'Frontend ContractVersion' `
        -Actual (Get-RequiredJsonValue -Object $frontendManifest -PropertyName 'contractVersion' -Context 'Frontend release manifest') `
        -Expected $ContractVersion
    Assert-EqualValue `
        -Name 'Frontend ArtifactClass' `
        -Actual (Get-RequiredJsonValue -Object $frontendManifest -PropertyName 'artifactClass' -Context 'Frontend release manifest') `
        -Expected $artifactClass

    Invoke-DpsNative -Executable 'dotnet' -Arguments @('restore', '.\backend\DPS.slnx', '--locked-mode')
    Invoke-DpsNative -Executable 'dotnet' -Arguments @('test', '.\backend\DPS.slnx', '--configuration', 'Release', '--no-restore', '--logger', 'trx;LogFileName=package-test.trx', '--results-directory', 'artifacts\test-results\package', '--', 'RunConfiguration.MaxCpuCount=4')

    New-Item -ItemType Directory -Force -Path $stagingOutput | Out-Null
    $stagingCreated = $true

    Invoke-DpsNative -Executable 'dotnet' -Arguments @(
        'publish', '.\backend\src\Domec.DPS.Server\Domec.DPS.Server.csproj',
        '--configuration', 'Release',
        '--self-contained', 'false',
        '--no-restore',
        '--output', (Join-Path $stagingOutput 'server'),
        '-p:ContinuousIntegrationBuild=true',
        '-p:IncludeFrontendAssets=true',
        "-p:ReleaseId=$ReleaseId")
    Invoke-DpsNative -Executable 'dotnet' -Arguments @(
        'publish', '.\backend\src\Domec.DPS.Updater\Domec.DPS.Updater.csproj',
        '--configuration', 'Release',
        '--self-contained', 'false',
        '--no-restore',
        '--output', (Join-Path $stagingOutput 'tools\updater'),
        '-p:ContinuousIntegrationBuild=true')
    Invoke-DpsNative -Executable 'dotnet' -Arguments @(
        'publish', '.\backend\src\Domec.DPS.KioskLauncher\Domec.DPS.KioskLauncher.csproj',
        '--configuration', 'Release',
        '--self-contained', 'false',
        '--no-restore',
        '--output', (Join-Path $stagingOutput 'tools\kiosk-launcher'),
        '-p:ContinuousIntegrationBuild=true')
    Invoke-DpsNative -Executable 'dotnet' -Arguments @(
        'publish', '.\backend\src\Domec.DPS.Seeder\Domec.DPS.Seeder.csproj',
        '--configuration', 'Release',
        '--self-contained', 'false',
        '--no-restore',
        '--output', (Join-Path $stagingOutput 'tools\seeder'),
        '-p:ContinuousIntegrationBuild=true')

    $publishedSettingsPath = Join-Path $stagingOutput 'server\appsettings.json'
    $publishedHmiRoot = Join-Path $stagingOutput 'server\wwwroot'
    $requiredPublishedFiles = @(
        (Join-Path $stagingOutput 'server\Domec.DPS.Server.dll'),
        $publishedSettingsPath,
        (Join-Path $publishedHmiRoot 'index.html'),
        (Join-Path $publishedHmiRoot 'release-manifest.json'),
        (Join-Path $stagingOutput 'tools\updater\Domec.DPS.Updater.dll'),
        (Join-Path $stagingOutput 'tools\kiosk-launcher\Domec.DPS.KioskLauncher.dll'),
        (Join-Path $stagingOutput 'tools\seeder\Domec.DPS.Seeder.dll')
    )
    foreach ($requiredPublishedFile in $requiredPublishedFiles) {
        Assert-RequiredFile -Path $requiredPublishedFile
    }

    $publishedSettings = [System.IO.File]::ReadAllText($publishedSettingsPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
    $publishedRelease = Get-RequiredJsonValue -Object $publishedSettings -PropertyName 'Release' -Context 'Published Server settings'
    $publishedRelease.ServerReleaseId = $ReleaseId
    $publishedRelease.HmiReleaseId = $ReleaseId
    $publishedRelease.ApiContractVersion = $ContractVersion
    $publishedRelease.RealtimeContractVersion = $ContractVersion
    $publishedSettingsJson = $publishedSettings | ConvertTo-Json -Depth 20
    [System.IO.File]::WriteAllText(
        $publishedSettingsPath,
        $publishedSettingsJson + [System.Environment]::NewLine,
        [System.Text.UTF8Encoding]::new($false))

    $releaseMetadata = [ordered]@{
        schemaVersion = '2.0.0'
        productId = $productId
        releaseId = $ReleaseId
        contractVersion = $ContractVersion
        productionCandidate = $productionCandidate
        artifactClass = $artifactClass
        sourceCommit = $sourceCommit
        compatibleSourceReleaseIds = @($CompatibleSourceReleaseIds | Sort-Object -Unique)
    }
    $releaseMetadataPath = Join-Path $stagingOutput 'release-metadata.json'
    [System.IO.File]::WriteAllText(
        $releaseMetadataPath,
        ($releaseMetadata | ConvertTo-Json -Depth 5) + [System.Environment]::NewLine,
        [System.Text.UTF8Encoding]::new($false))

    $sbomPath = Join-Path $stagingOutput 'sbom.cdx.json'
    $vulnerabilityReportPath = Join-Path $stagingOutput 'vulnerability-report.json'
    $licenseInventoryPath = Join-Path $stagingOutput 'license-inventory.json'

    if (-not $SkipSbom) {
        $generateSbomScript = Join-Path $root 'scripts\Generate-Sbom.ps1'
        $scanVulnerabilitiesScript = Join-Path $root 'scripts\Scan-Vulnerabilities.ps1'
        $generateLicenseInventoryScript = Join-Path $root 'scripts\Generate-LicenseInventory.ps1'
        Assert-RequiredFile -Path $generateSbomScript
        Assert-RequiredFile -Path $scanVulnerabilitiesScript
        Assert-RequiredFile -Path $generateLicenseInventoryScript

        & $generateSbomScript -ReleaseRoot $stagingOutput -OutputPath $sbomPath -RepositoryRoot $root
        if (-not [System.IO.File]::Exists($sbomPath)) {
            throw "Generate-Sbom.ps1 did not produce $sbomPath"
        }

        $vulnerabilityArguments = @{
            ReleaseRoot = $stagingOutput
            SbomPath = $sbomPath
            OutputPath = $vulnerabilityReportPath
            RepositoryRoot = $root
        }
        if (-not $EngineeringSmoke) {
            $vulnerabilityArguments['RequireAutomated'] = $true
            $vulnerabilityArguments['FailOnSeverity'] = 'High'
        }
        & $scanVulnerabilitiesScript @vulnerabilityArguments
        if (-not [System.IO.File]::Exists($vulnerabilityReportPath)) {
            throw "Scan-Vulnerabilities.ps1 did not produce $vulnerabilityReportPath"
        }

        $licenseArguments = @{
            ReleaseRoot = $stagingOutput
            OutputPath = $licenseInventoryPath
            RepositoryRoot = $root
        }
        if (-not $EngineeringSmoke) {
            $licenseArguments['FailOnUnknown'] = $true
        }
        & $generateLicenseInventoryScript @licenseArguments
        if (-not [System.IO.File]::Exists($licenseInventoryPath)) {
            throw "Generate-LicenseInventory.ps1 did not produce $licenseInventoryPath"
        }

    }

    if ($EngineeringSmoke) {
        Write-ReleaseManifest -Root $stagingOutput
    }
    else {
        Assert-RequiredFile -Path $signingScript
        $signingArguments = @{
            ReleaseRoot = $stagingOutput
            CertificateThumbprint = $SigningCertificateThumbprint
            TimestampServer = $TimestampServer
            TrustedCertificatePath = $TrustedCertificatePath
        }
        if (-not [string]::IsNullOrWhiteSpace($SignToolPath)) {
            $signingArguments['SignToolPath'] = $SignToolPath
        }
        & $signingScript @signingArguments
    }

    $verificationArguments = @{
        ReleaseRoot = $stagingOutput
        ExpectedReleaseId = $ReleaseId
        ExpectedContractVersion = $ContractVersion
        FrontendDist = $frontendDist
        ExpectedProductId = $productId
    }
    if ($EngineeringSmoke) {
        $verificationArguments['EngineeringSmoke'] = $true
    }
    else {
        $verificationArguments['TrustedCertificatePath'] = $TrustedCertificatePath
    }
    & $verificationScript @verificationArguments

    # Boot smoke (deployability gate): the staged output must actually boot,
    # migrate a fresh data root and serve the anonymous bootstrap projection.
    # Runs on a TEMP COPY so runtime writes never contaminate the staged tree.
    $bootRoot = Join-Path ([System.IO.Path]::GetTempPath()) "dps-package-boot-$([Guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Force -Path $bootRoot | Out-Null
    # The staged artifact root contains server\ and tools\; the boot copy
    # needs the server subtree only (runtime writes stay in the temp copy).
    Copy-Item -LiteralPath (Join-Path $stagingOutput 'server') -Destination (Join-Path $bootRoot 'server') -Recurse

    $bootPort = 18080
    while ($null -ne (Get-NetTCPConnection -LocalPort $bootPort -State Listen -ErrorAction SilentlyContinue)) {
        $bootPort++
    }

    # Install-flow seed: the packaged seeder creates the first administrator
    # (RequiresPasswordChange=true) exactly like a controlled installation.
    $bootSeed = [Guid]::NewGuid().ToString('N').Substring(0, 10)
    $bootCredential = 'Boot-{0}!2026' -f $bootSeed
    # The seeder ships in tools\seeder inside the staged tree; it writes only
    # to the boot data root, so it may run straight from the staged tree.
    $seederExecutable = Join-Path $stagingOutput 'tools\seeder\Domec.DPS.Seeder.exe'
    if (-not [System.IO.File]::Exists($seederExecutable)) {
        $seederExecutable = Join-Path $stagingOutput 'tools\seeder\Domec.DPS.Seeder.dll'
    }
    Invoke-DpsNative -Executable $seederExecutable -Arguments @(
        '--db', (Join-Path $bootRoot 'server\data\identity.db'),
        '--user', 'boot-smoke-admin',
        '--password', $bootCredential
    )

    $serverExecutable = Join-Path $bootRoot 'server\Domec.DPS.Server.exe'
    if (-not [System.IO.File]::Exists($serverExecutable)) {
        $serverExecutable = Join-Path $bootRoot 'server\Domec.DPS.Server.dll'
    }
    $bootArguments = @($serverExecutable)
    if ($serverExecutable.EndsWith('.dll', [System.StringComparison]::OrdinalIgnoreCase)) {
        $bootArguments = @($serverExecutable)
    }

    $previousBootEnvironment = @{}
    foreach ($bootVariable in @('ASPNETCORE_ENVIRONMENT', 'ASPNETCORE_URLS', 'DPS_ARTIFACT_CLASS', 'DPS_ALLOW_DRAFT_CONTRACT', 'DPS_RELEASE_ID', 'DPS_CONTRACT_VERSION')) {
        $previousBootEnvironment[$bootVariable] = [System.Environment]::GetEnvironmentVariable($bootVariable, 'Process')
    }
    [System.Environment]::SetEnvironmentVariable('ASPNETCORE_ENVIRONMENT', 'Development', 'Process')
    [System.Environment]::SetEnvironmentVariable('ASPNETCORE_URLS', "http://localhost:$bootPort", 'Process')

    $bootProcess = $null
    try {
        if ($serverExecutable.EndsWith('.dll', [System.StringComparison]::OrdinalIgnoreCase)) {
            $bootProcess = Start-Process -FilePath 'dotnet' -ArgumentList $bootArguments -WorkingDirectory (Join-Path $bootRoot 'server') -PassThru -WindowStyle Hidden
        }
        else {
            $bootProcess = Start-Process -FilePath $serverExecutable -WorkingDirectory (Join-Path $bootRoot 'server') -PassThru -WindowStyle Hidden
        }

        $healthReady = $false
        $bootstrapReady = $false
        $deadline = [DateTime]::UtcNow.AddSeconds(90)
        while ([DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Milliseconds 500
            if ($bootProcess.HasExited) {
                throw "Packaged server exited during boot smoke (exit code $($bootProcess.ExitCode))."
            }
            try {
                $health = Invoke-WebRequest -UseBasicParsing -Uri "http://localhost:$bootPort/health/live" -TimeoutSec 3
                if ($health.StatusCode -eq 200) { $healthReady = $true; break }
            }
            catch {
                # not ready yet
            }
        }
        if (-not $healthReady) {
            throw "Packaged server did not become healthy within 90s on port $bootPort."
        }

        $bootstrapResponse = Invoke-WebRequest -UseBasicParsing -Uri "http://localhost:$bootPort/api/v1/bootstrap" -TimeoutSec 10
        if ($bootstrapResponse.StatusCode -ne 200) {
            throw "Packaged server bootstrap probe returned $($bootstrapResponse.StatusCode)."
        }
        $bootstrapReady = $true
        Write-Output "BOOT_SMOKE=PASS (port $bootPort, health+bootstrap OK)"

        # First-install experience E2E against the packaged server:
        # login -> forced password change (SEC-001) -> overview -> projections.
        [System.Environment]::SetEnvironmentVariable('E2E_BASE_URL', "http://localhost:$bootPort", 'Process')
        [System.Environment]::SetEnvironmentVariable('E2E_USER', 'boot-smoke-admin', 'Process')
        [System.Environment]::SetEnvironmentVariable('E2E_PASSWORD', $bootCredential, 'Process')
        Invoke-DpsNative -Executable 'corepack' -Arguments @('pnpm@10.26.1', '--dir', '.\frontend', 'test:e2e:real')
    }
    finally {
        if ($null -ne $bootProcess -and -not $bootProcess.HasExited) {
            try { Stop-Process -Id $bootProcess.Id -Force -ErrorAction SilentlyContinue } catch { }
        }
        foreach ($bootVariable in $previousBootEnvironment.Keys) {
            [System.Environment]::SetEnvironmentVariable($bootVariable, $previousBootEnvironment[$bootVariable], 'Process')
        }
        Remove-Item -LiteralPath $bootRoot -Recurse -Force -ErrorAction SilentlyContinue
        if (-not $healthReady -or -not $bootstrapReady) {
            # Keep the failure loud: a staged artifact that cannot boot must not promote.
            throw 'Boot smoke failed: packaged server health/bootstrap probe did not pass.'
        }
    }

    New-Item -ItemType Directory -Force -Path $laneRoot | Out-Null
    if (Test-Path -LiteralPath $output) {
        Assert-PathUnderRoot -Parent $laneRoot -Child $output -Description 'Existing release output'
        Remove-Item -LiteralPath $output -Recurse -Force
    }
    Move-Item -LiteralPath $stagingOutput -Destination $output
    $promoted = $true

    Write-Output "PACKAGE_MODE=$(if ($EngineeringSmoke) { 'EngineeringSmoke' } else { 'ProductionCandidate' })"
    Write-Output "PACKAGE_OUTPUT=$output"
    Write-Output "PACKAGE_SBOM=$(if ($SkipSbom) { 'Skipped' } else { 'Generated' })"
}
finally {
    if ($stagingCreated -and -not $promoted -and (Test-Path -LiteralPath $stagingOutput)) {
        Assert-PathUnderRoot -Parent $stagingRoot -Child $stagingOutput -Description 'Failed staging output'
        Remove-Item -LiteralPath $stagingOutput -Recurse -Force
    }

    [System.Environment]::SetEnvironmentVariable('DPS_RELEASE_ID', $previousReleaseId, 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_CONTRACT_VERSION', $previousContractVersion, 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_ALLOW_DRAFT_CONTRACT', $previousDraftPermission, 'Process')
    [System.Environment]::SetEnvironmentVariable('DPS_ARTIFACT_CLASS', $previousArtifactClass, 'Process')
    [System.Environment]::SetEnvironmentVariable('CI', $previousCI, 'Process')
    Pop-Location
}
