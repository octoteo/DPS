#requires -Version 5.1

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
$canonicalFiles = @(
    'docs/product/prd.md',
    'docs/product/features/recipe.md',
    'docs/architecture/sad.md',
    'docs/architecture/core-business.md',
    'docs/architecture/device-communication.md'
)
$errors = New-Object System.Collections.Generic.List[string]

function Add-DocError {
    param([string]$Message)
    $errors.Add($Message)
}

foreach ($relativePath in $canonicalFiles) {
    $path = Join-Path $repositoryRoot $relativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        Add-DocError "${relativePath}: canonical path is missing"
        continue
    }

    $lines = [System.IO.File]::ReadAllLines($path)
    $text = [System.IO.File]::ReadAllText($path)
    if ($lines.Count -lt 8 -or $lines[0] -ne '---') {
        Add-DocError "${relativePath}: YAML metadata is missing"
    }
    foreach ($field in @('documentId:', 'title:', 'version:', 'status:', 'canonical:')) {
        if ($text -notmatch "(?m)^$([regex]::Escape($field))") {
            Add-DocError "${relativePath}: metadata field is missing: $field"
        }
    }
    if ($text -notmatch '(?s)```mermaid\s+flowchart') {
        Add-DocError "${relativePath}: summary flowchart is missing"
    }
    if ($text -notmatch ([char]0x672f).ToString() + ([char]0x8bed)) {
        Add-DocError "${relativePath}: terminology mapping is missing"
    }
    if ($text -notmatch 'stateDiagram-v2' -and $text -notmatch ([char]0x751f).ToString() + ([char]0x547d) + ([char]0x5468) + ([char]0x671f)) {
        Add-DocError "${relativePath}: lifecycle state diagram or explicit lifecycle note is missing"
    }
    if ($text -notmatch 'sequenceDiagram' -and $text -notmatch 'Contract') {
        Add-DocError "${relativePath}: sequence diagram or Contract reference is missing"
    }

    $inFence = $false
    $inMermaid = $false
    $mermaidOpen = 0
    $mermaidClose = 0
    $headingCount = 0
    $chineseHeadingCount = 0
    $definedIds = New-Object System.Collections.Generic.List[string]
    for ($index = 0; $index -lt $lines.Count; $index++) {
        $line = $lines[$index]
        if ($line -match '^```') {
            if (-not $inFence) {
                $inMermaid = $line -match '^```mermaid\s*$'
                if ($inMermaid) { $mermaidOpen++ }
            }
            elseif ($inMermaid) {
                $mermaidClose++
                $inMermaid = $false
            }
            $inFence = -not $inFence
            continue
        }
        if ($inFence) { continue }

        if ($line -match '^#{1,6}\s+') {
            $headingCount++
            if ($line -match '[\u4e00-\u9fff]') { $chineseHeadingCount++ }
        }
        if ($line.Length -gt 240 -and $line -notmatch '^\s*(\||>|#|---)') {
            Add-DocError "${relativePath}:$($index + 1): paragraph exceeds 240 characters"
        }
        if ($line -match '^\|\s*`([A-Z][A-Z0-9]+-[0-9]{3})`\s*\|') {
            $definedIds.Add($Matches[1])
        }
    }
    if ($inFence -or $mermaidOpen -ne $mermaidClose) {
        Add-DocError "${relativePath}: Markdown/Mermaid fence is not balanced"
    }
    if ($headingCount -gt 0 -and ($chineseHeadingCount / $headingCount) -lt 0.60) {
        Add-DocError "${relativePath}: fewer than 60% of headings use Chinese business concepts"
    }
    foreach ($duplicate in $definedIds | Group-Object | Where-Object { $_.Count -gt 1 }) {
        Add-DocError "${relativePath}: duplicate Requirement definition: $($duplicate.Name)"
    }

    $linkMatches = [regex]::Matches($text, '\[[^\]]+\]\(([^)]+)\)')
    foreach ($match in $linkMatches) {
        $target = $match.Groups[1].Value.Trim().Trim('<', '>')
        if ($target -match '^(?:https?://|mailto:|#)') { continue }
        $pathPart = ($target -split '#', 2)[0]
        if ([string]::IsNullOrWhiteSpace($pathPart)) { continue }
        $resolved = [System.IO.Path]::GetFullPath((Join-Path ([System.IO.Path]::GetDirectoryName($path)) $pathPart))
        if (-not (Test-Path -LiteralPath $resolved)) {
            Add-DocError "${relativePath}: broken relative link: $target"
        }
    }
}

$nameA = @('Git', 'Nexus') -join ''
$nameB = @('T', 'RAE') -join ''
$nameC = @('Code', ' Wiki') -join ''
$nameD = @('Agent', ' Pack') -join ''
$nameE = @('Super', 'powers') -join ''
$nameF = @('A', 'SH') -join ''
$hiddenPath = @('.tr', 'ae') -join ''
$patterns = @(
    [regex]::Escape($nameA),
    "(?<![A-Za-z])$([regex]::Escape($nameB))(?![A-Za-z])",
    [regex]::Escape($nameC),
    [regex]::Escape($nameD),
    [regex]::Escape($nameE),
    "(?<![A-Za-z])$([regex]::Escape($nameF))(?![A-Za-z])",
    [regex]::Escape($hiddenPath)
)

Push-Location $repositoryRoot
try {
    $trackedFiles = @(& git ls-files)
    foreach ($trackedFile in $trackedFiles) {
        if ($trackedFile -eq 'eng/check-docs.ps1') { continue }
        $fullPath = Join-Path $repositoryRoot $trackedFile
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { continue }
        if ([System.IO.Path]::GetExtension($fullPath) -match '^\.(zip|docx|png|jpg|jpeg|gif|ico|dll|exe|pdb)$') { continue }
        $content = [System.IO.File]::ReadAllText($fullPath)
        foreach ($pattern in $patterns) {
            if ($content -match $pattern) {
                Add-DocError "${trackedFile}: retired infrastructure reference is forbidden"
                break
            }
        }
    }
}
finally {
    Pop-Location
}

if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Host "DOC_ERROR: $_" -ForegroundColor Red }
    throw "Document verification failed with $($errors.Count) error(s)."
}

Write-Host "Document verification passed ($($canonicalFiles.Count) canonical documents)."
