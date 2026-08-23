#requires -Version 5.1

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
$errors = New-Object System.Collections.Generic.List[string]
$extensions = @('.json', '.cs', '.ts', '.vue', '.js', '.mjs', '.ps1', '.yml', '.yaml', '.config')
$secretPattern = '(?i)(password|api[_-]?key|client[_-]?secret|access[_-]?token)\s*[=:]\s*["''][^"'']{8,}["'']'

Push-Location $repositoryRoot
try {
    foreach ($relativePath in @(& git ls-files backend/src frontend/src deploy scripts eng '*.json')) {
        $path = Join-Path $repositoryRoot $relativePath
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        if ([System.IO.Path]::GetExtension($path) -notin $extensions) { continue }
        $lineNumber = 0
        foreach ($line in [System.IO.File]::ReadLines($path)) {
            $lineNumber++
            if ($line -match $secretPattern -and $line -notmatch '(?i)(TODO_SITE_CONFIRMATION|environment|placeholder|example|redacted)') {
                $errors.Add("${relativePath}:${lineNumber}: possible embedded secret")
            }
        }
    }
}
finally {
    Pop-Location
}

if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Host "SECRET_ERROR: $_" -ForegroundColor Red }
    throw "Secret scan failed with $($errors.Count) finding(s)."
}

Write-Host 'Tracked production source secret scan passed.'
