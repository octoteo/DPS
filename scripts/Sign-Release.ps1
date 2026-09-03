#requires -Version 5.1

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ReleaseRoot,

    [Parameter(Mandatory)]
    [string]$CertificateThumbprint,

    [Parameter(Mandatory)]
    [ValidatePattern('^https://')]
    [string]$TimestampServer,

    [Parameter(Mandatory)]
    [string]$TrustedCertificatePath,

    [Parameter()]
    [string]$SignToolPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-Sha256 {
    param([Parameter(Mandatory)][string]$Path)
    $stream = [System.IO.File]::OpenRead($Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return ([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
        $stream.Dispose()
    }
}

function Get-CertificateSha256 {
    param([Parameter(Mandatory)][System.Security.Cryptography.X509Certificates.X509Certificate2]$Certificate)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return ([BitConverter]::ToString($sha.ComputeHash($Certificate.RawData))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
}

function Get-RelativeChildPath {
    param([Parameter(Mandatory)][string]$Root, [Parameter(Mandatory)][string]$Path)
    $canonicalRoot = [System.IO.Path]::GetFullPath($Root).TrimEnd([char[]]'\/')
    $rootPrefix = $canonicalRoot + [System.IO.Path]::DirectorySeparatorChar
    $canonicalPath = [System.IO.Path]::GetFullPath($Path)
    if (-not $canonicalPath.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Signing path is outside the Release root: $canonicalPath"
    }
    return $canonicalPath.Substring($rootPrefix.Length).Replace('\', '/')
}

$canonicalRoot = [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $ReleaseRoot).Path).TrimEnd([char[]]'\/')
$reparsePoints = @(
    Get-ChildItem -LiteralPath $canonicalRoot -Force -Recurse |
        Where-Object { ($_.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0 }
)
if ($reparsePoints.Count -gt 0) {
    throw "Release contains forbidden reparse point(s): $($reparsePoints.FullName -join ', ')"
}
$trustedCertificateFullPath = [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $TrustedCertificatePath).Path)
$releaseRootPrefix = $canonicalRoot + [System.IO.Path]::DirectorySeparatorChar
if ($trustedCertificateFullPath.StartsWith(
        $releaseRootPrefix,
        [System.StringComparison]::OrdinalIgnoreCase)) {
    throw 'Trusted signing certificate must be provisioned outside the untrusted Release root.'
}
$normalizedThumbprint = $CertificateThumbprint.Replace(' ', '').ToUpperInvariant()
if ($normalizedThumbprint -notmatch '^[0-9A-F]{40}$') {
    throw 'CertificateThumbprint must be an exact SHA-1 certificate thumbprint.'
}

$certificateCandidates = @(
    Get-ChildItem -LiteralPath 'Cert:\CurrentUser\My' -ErrorAction SilentlyContinue
    Get-ChildItem -LiteralPath 'Cert:\LocalMachine\My' -ErrorAction SilentlyContinue
) | Where-Object {
    $_.Thumbprint -eq $normalizedThumbprint -and $_.HasPrivateKey
}
if ($certificateCandidates.Count -eq 0) {
    throw "A signing certificate with private key was not found for thumbprint '$normalizedThumbprint'."
}
$certificate = $certificateCandidates[0]

$hasCodeSigningEku = $false
foreach ($extension in $certificate.Extensions) {
    if ($extension -is [System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]) {
        foreach ($oid in $extension.EnhancedKeyUsages) {
            if ($oid.Value -eq '1.3.6.1.5.5.7.3.3') { $hasCodeSigningEku = $true }
        }
    }
}
if (-not $hasCodeSigningEku) {
    throw 'Selected signing certificate lacks the Code Signing EKU.'
}
$now = [DateTime]::UtcNow
if ($now -lt $certificate.NotBefore.ToUniversalTime() -or
    $now -gt $certificate.NotAfter.ToUniversalTime()) {
    throw 'Selected signing certificate is not currently valid.'
}
$keyUsageExtension = @(
    $certificate.Extensions |
        Where-Object { $_ -is [System.Security.Cryptography.X509Certificates.X509KeyUsageExtension] }
) | Select-Object -First 1
if ($null -ne $keyUsageExtension -and
    ($keyUsageExtension.KeyUsages -band [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature) -eq 0) {
    throw 'Selected signing certificate does not permit digital signatures.'
}
$rsaPublicKey = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($certificate)
$ecdsaPublicKey = [System.Security.Cryptography.X509Certificates.ECDsaCertificateExtensions]::GetECDsaPublicKey($certificate)
try {
    $strongKey = ($null -ne $rsaPublicKey -and $rsaPublicKey.KeySize -ge 3072) -or
        ($null -ne $ecdsaPublicKey -and $ecdsaPublicKey.KeySize -ge 256)
}
finally {
    if ($null -ne $rsaPublicKey) { $rsaPublicKey.Dispose() }
    if ($null -ne $ecdsaPublicKey) { $ecdsaPublicKey.Dispose() }
}
if (-not $strongKey) {
    throw 'Selected signing certificate must use RSA-3072 or ECDSA P-256 (or stronger).'
}

$trustedCertificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
    $trustedCertificateFullPath)
$certificateSha256 = Get-CertificateSha256 -Certificate $certificate
$trustedCertificateSha256 = Get-CertificateSha256 -Certificate $trustedCertificate
if ($certificateSha256 -ne $trustedCertificateSha256) {
    throw "Trusted certificate does not match the selected signing certificate: '$trustedCertificateSha256' != '$certificateSha256'."
}

if ([string]::IsNullOrWhiteSpace($SignToolPath)) {
    $signTool = Get-Command 'signtool.exe' -ErrorAction SilentlyContinue
    if ($null -eq $signTool) {
        throw 'signtool.exe is required to create a Production Candidate.'
    }
    $SignToolPath = $signTool.Source
}
elseif (-not [System.IO.File]::Exists($SignToolPath)) {
    throw "SignToolPath does not exist: $SignToolPath"
}

$targets = @(
    'server\Domec.DPS.Server.exe',
    'server\Domec.DPS.Server.dll',
    'tools\updater\Domec.DPS.Updater.exe',
    'tools\kiosk-launcher\Domec.DPS.KioskLauncher.exe'
)
$certificateStoreArguments = @('/s', 'My')
if ($certificate.PSPath -match 'LocalMachine') {
    $certificateStoreArguments += '/sm'
}
foreach ($relativePath in $targets) {
    $target = Join-Path $canonicalRoot $relativePath
    if (-not [System.IO.File]::Exists($target)) {
        throw "Signing target is missing: $relativePath"
    }

    & $SignToolPath sign @certificateStoreArguments /sha1 $normalizedThumbprint /tr $TimestampServer /td SHA256 /fd SHA256 $target
    if ($LASTEXITCODE -ne 0) {
        throw "Authenticode signing failed: $relativePath"
    }

    & $SignToolPath verify /pa /all /v $target
    if ($LASTEXITCODE -ne 0) {
        throw "Authenticode verification failed after signing: $relativePath"
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $target
    if ($signature.Status -ne 'Valid' -or $null -eq $signature.SignerCertificate) {
        throw "Invalid Authenticode status after signing: $relativePath [$($signature.Status)]"
    }
    if ($null -eq $signature.TimeStamperCertificate) {
        throw "Authenticode signature is missing a trusted timestamp: $relativePath"
    }
    if ((Get-CertificateSha256 -Certificate $signature.SignerCertificate) -ne $certificateSha256) {
        throw "Authenticode signer differs from the pinned package signer: $relativePath"
    }
}

$manifestPath = Join-Path $canonicalRoot 'release-manifest.sha256'
$manifestSignaturePath = Join-Path $canonicalRoot 'release-manifest.p7s'
$entries = Get-ChildItem -LiteralPath $canonicalRoot -File -Recurse -Force |
    Where-Object {
        -not $_.FullName.Equals($manifestPath, [System.StringComparison]::OrdinalIgnoreCase) -and
        -not $_.FullName.Equals($manifestSignaturePath, [System.StringComparison]::OrdinalIgnoreCase)
    } |
    Sort-Object FullName |
    ForEach-Object {
        $relativePath = Get-RelativeChildPath -Root $canonicalRoot -Path $_.FullName
        "$(Get-Sha256 -Path $_.FullName)  $relativePath"
    }
[System.IO.File]::WriteAllLines($manifestPath, $entries, [System.Text.UTF8Encoding]::new($false))

try {
    Add-Type -AssemblyName System.Security.Cryptography.Pkcs
}
catch {
    throw "System.Security.Cryptography.Pkcs is required to sign the Release manifest: $($_.Exception.Message)"
}
$manifestBytes = [System.IO.File]::ReadAllBytes($manifestPath)
$signedCms = [System.Security.Cryptography.Pkcs.SignedCms]::new(
    [System.Security.Cryptography.Pkcs.ContentInfo]::new($manifestBytes),
    $true)
$cmsSigner = [System.Security.Cryptography.Pkcs.CmsSigner]::new($certificate)
$cmsSigner.IncludeOption = [System.Security.Cryptography.X509Certificates.X509IncludeOption]::EndCertOnly
$signedCms.ComputeSignature($cmsSigner)
[System.IO.File]::WriteAllBytes($manifestSignaturePath, $signedCms.Encode())

Write-Output 'RELEASE_SIGNING=PASS'
Write-Output "SIGNER_CERTIFICATE_SHA256=$certificateSha256"
Write-Output "SIGNED_ASSET_COUNT=$($targets.Count)"
Write-Output "MANIFEST_SHA256=$(Get-Sha256 -Path $manifestPath)"
