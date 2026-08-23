#requires -Version 5.1

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'eng/verify.ps1') -Profile Full
