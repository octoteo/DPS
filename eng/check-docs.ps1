#requires -Version 5.1

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'common.ps1')

$repositoryRoot = Get-DpsRepositoryRoot
$errors = New-Object System.Collections.Generic.List[string]
$canonicalDocuments = New-Object System.Collections.Generic.List[object]
$requirementDefinitions = New-Object System.Collections.Generic.List[object]

function Add-DocError {
    param([string]$Message)
    $errors.Add($Message)
}

function Get-FrontMatter {
    param([string[]]$Lines, [string]$RelativePath)
    if ($Lines.Count -lt 3 -or $Lines[0] -ne '---') {
        Add-DocError "${RelativePath}: YAML front matter is missing"
        return $null
    }
    $end = -1
    for ($index = 1; $index -lt $Lines.Count; $index++) {
        if ($Lines[$index] -eq '---') { $end = $index; break }
    }
    if ($end -lt 0) {
        Add-DocError "${RelativePath}: YAML front matter is not closed"
        return $null
    }
    $metadata = @{}
    for ($index = 1; $index -lt $end; $index++) {
        if ($Lines[$index] -match '^([A-Za-z][A-Za-z0-9]*):\s*(.+?)\s*$') {
            $metadata[$Matches[1]] = $Matches[2].Trim('"', "'")
        }
    }
    return [pscustomobject]@{ Values = $metadata; EndLine = $end + 1 }
}

function Test-OrderedHeadings {
    param([string]$RelativePath, [string[]]$Headings, [string[]]$Required)
    $cursor = -1
    foreach ($requiredHeading in $Required) {
        $found = -1
        for ($index = $cursor + 1; $index -lt $Headings.Count; $index++) {
            if ($Headings[$index] -match $requiredHeading) { $found = $index; break }
        }
        if ($found -lt 0) {
            Add-DocError "${RelativePath}: required heading is missing or out of order: $requiredHeading"
            return
        }
        $cursor = $found
    }
}

function Test-RelativeLinks {
    param([string]$Text, [string]$Path, [string]$RelativePath)
    foreach ($match in [regex]::Matches($Text, '\[[^\]]+\]\(([^)]+)\)')) {
        $target = $match.Groups[1].Value.Trim().Trim('<', '>')
        if ($target -match '^(?:https?://|mailto:|#)') { continue }
        $pathPart = ($target -split '#', 2)[0]
        if ([string]::IsNullOrWhiteSpace($pathPart)) { continue }
        try {
            $resolved = [System.IO.Path]::GetFullPath((Join-Path ([System.IO.Path]::GetDirectoryName($Path)) $pathPart))
            if (-not (Test-Path -LiteralPath $resolved)) {
                Add-DocError "${RelativePath}: broken relative link: $target"
            }
        }
        catch { Add-DocError "${RelativePath}: invalid relative link: $target" }
    }
}

function Test-ParagraphsAndFences {
    param([string[]]$Lines, [string]$RelativePath, [int]$FrontMatterEnd)
    $inFence = $false
    $inMermaid = $false
    $mermaidOpen = 0
    $mermaidClose = 0
    $paragraph = New-Object System.Collections.Generic.List[string]
    $paragraphStart = 0
    for ($index = $FrontMatterEnd; $index -le $Lines.Count; $index++) {
        $line = if ($index -lt $Lines.Count) { $Lines[$index] } else { '' }
        if ($line -match '^```') {
            if ($paragraph.Count -gt 0) {
                $value = ($paragraph -join ' ').Trim()
                if ($value.Length -gt 240) { Add-DocError "${RelativePath}:${paragraphStart}: paragraph exceeds 240 characters ($($value.Length))" }
                $paragraph.Clear()
            }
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
        if ([string]::IsNullOrWhiteSpace($line) -or $line -match '^\s*(?:#{1,6}\s+|\||>|---$|[-*+]\s+|\d+[.)]\s+)') {
            if ($paragraph.Count -gt 0) {
                $value = ($paragraph -join ' ').Trim()
                if ($value.Length -gt 240) { Add-DocError "${RelativePath}:${paragraphStart}: paragraph exceeds 240 characters ($($value.Length))" }
                $paragraph.Clear()
            }
            continue
        }
        if ($paragraph.Count -eq 0) { $paragraphStart = $index + 1 }
        $paragraph.Add($line.Trim())
    }
    if ($inFence -or $mermaidOpen -ne $mermaidClose) {
        Add-DocError "${RelativePath}: Markdown or Mermaid fence is not balanced"
    }
}

function Test-CodeMarkers {
    param([string[]]$Lines, [string]$RelativePath, [int]$FrontMatterEnd)
    $inFence = $false
    for ($index = $FrontMatterEnd; $index -lt $Lines.Count; $index++) {
        $line = $Lines[$index]
        if ($line -match '^```') { $inFence = -not $inFence; continue }
        if ($inFence) { continue }
        $plain = [regex]::Replace($line, '`[^`]+`', '')
        $plain = [regex]::Replace($plain, '\[[^\]]+\]\([^)]+\)', '')
        if ($plain -match '(?<![A-Za-z0-9])/(?:api|hubs)/[A-Za-z0-9_./{}-]+') {
            Add-DocError "${RelativePath}:$($index + 1): API or Hub path must use backticks"
        }
        if ($plain -match '(?<![A-Za-z0-9_.-])[A-Za-z0-9_.-]+\.(?:json|schema|ps1|cs|ts|vue|db)(?![A-Za-z0-9_.-])') {
            Add-DocError "${RelativePath}:$($index + 1): file or schema identifier must use backticks"
        }
    }
}

Push-Location $repositoryRoot
try {
    $trackedMarkdown = @(& git ls-files -- '*.md')
    foreach ($relativePath in $trackedMarkdown) {
        $path = Join-Path $repositoryRoot $relativePath
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        $lines = [System.IO.File]::ReadAllLines($path, [System.Text.Encoding]::UTF8)
        $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
        if ($text -notmatch '(?m)^canonical:\s*true\s*$') { continue }

        $frontMatter = Get-FrontMatter $lines $relativePath
        if ($null -eq $frontMatter) { continue }
        foreach ($field in @('documentId', 'title', 'version', 'status', 'canonical', 'documentType')) {
            if (-not $frontMatter.Values.ContainsKey($field)) { Add-DocError "${relativePath}: metadata field is missing: $field" }
        }
        if ($frontMatter.Values['canonical'] -ne 'true') { Add-DocError "${relativePath}: canonical metadata must be true" }
        $documentType = $frontMatter.Values['documentType']
        $canonicalDocuments.Add([pscustomobject]@{ Path = $relativePath; DocumentType = $documentType; Metadata = $frontMatter.Values })

        $headings = @($lines | Where-Object { $_ -match '^#{1,6}\s+' })
        foreach ($heading in $headings) {
            if ($heading -notmatch '[\u4e00-\u9fff]' -and $heading -notmatch 'Code\s*/?\s*API\s+Mapping') {
                Add-DocError "${relativePath}: heading must use a Chinese business concept: $heading"
            }
        }
        if ($text -notmatch '(?s)```mermaid\s+(?:flowchart|stateDiagram-v2|sequenceDiagram|erDiagram)') {
            Add-DocError "${relativePath}: summary Mermaid diagram is missing"
        }
        if ($text -notmatch '\u4e2d\u6587(?:\u4e1a\u52a1)?\u6982\u5ff5' -or $text -notmatch 'Code\s*/\s*API') {
            Add-DocError "${relativePath}: Chinese terminology and Code/API mapping table is missing"
        }

        $structuredType = $documentType -match '^(product-overview|feature-prd|architecture-overview|domain-architecture|integration-architecture)$'
        if ($structuredType -and $text -notmatch 'stateDiagram-v2' -and $text -notmatch '(?m)^\u751f\u547d\u5468\u671f(?:\uff1a|:)\u4e0d\u6d89\u53ca\u3002?\s*$') {
            Add-DocError "${relativePath}: lifecycle diagram or explicit not-applicable statement is missing"
        }
        $hasContractLink = $text -match '\[[^\]]+\]\([^)]*contracts[^)]*\)'
        if ($structuredType -and $text -notmatch 'sequenceDiagram' -and -not $hasContractLink) {
            Add-DocError "${relativePath}: interaction sequence or explicit Contract link is missing"
        }

        switch ($documentType) {
            'product-overview' {
                Test-OrderedHeadings $relativePath $headings @('\u4e00\u9875\u4e1a\u52a1\u5168\u666f','\u4e2d\u6587\u4e1a\u52a1\u6982\u5ff5','\u7528\u6237\u4e0e\u76ee\u6807','\u7aef\u5230\u7aef\u4e1a\u52a1\u6d41\u7a0b','\u80fd\u529b\u57df\u7d22\u5f15','\u8de8\u57df\u4e1a\u52a1\u89c4\u5219','\u5f02\u5e38\u4e0e\u6062\u590d','\u9a8c\u6536\u6807\u51c6','Code\s*/?\s*API\s+Mapping')
            }
            'feature-prd' {
                Test-OrderedHeadings $relativePath $headings @('\u80fd\u529b\u6458\u8981\u56fe','\u4e2d\u6587\u672f\u8bed','\u4e3b\u6d41\u7a0b','\u751f\u547d\u5468\u671f','\u51b3\u7b56\u89c4\u5219','\u5f02\u5e38.*\u6062\u590d','HMI','\u9a8c\u6536\u77e9\u9635','Code\s*/?\s*API\s+Mapping')
            }
            'architecture-overview' {
                Test-OrderedHeadings $relativePath $headings @('\u4e00\u9875\u7cfb\u7edf\u4e0a\u4e0b\u6587','\u67b6\u6784\u8fb9\u754c\u4e0e\u4f9d\u8d56','\u6838\u5fc3\u7ec4\u4ef6\u5173\u7cfb','Command.*Query.*Realtime','Runtime.*\u72b6\u6001.*\u6062\u590d','Persistence.*Device.*Security','\u90e8\u7f72\u4e0e\u53d1\u5e03','Failure Mode','Architecture Gate','Code\s*/?\s*API\s+Mapping')
            }
        }

        if ($structuredType -and $text -match '\u4fee\u8ba2\u8bb0\u5f55|\u6279\u51c6\u72b6\u6001|\u6b63\u5f0f\u8bc4\u5ba1\u7ed3\u8bba|\u7248\u672c\u7ee7\u627f\u4e0e\u8986\u76d6\u77e9\u9635|\u5b9e\u65bd\u9636\u6bb5\u4e0e\u7248\u672c\u8ba1\u5212|Coding Agent') {
            Add-DocError "${relativePath}: legacy version, approval, or agent-progress content is forbidden"
        }
        if ($text -match '(?m)^\*\*\u6587\u6863\u7248\u672c|^\*\*\u6587\u6863\u72b6\u6001|^\|\s*\u6587\u6863\u7248\u672c\s*\|') {
            Add-DocError "${relativePath}: document version/status must exist only in metadata"
        }

        Test-ParagraphsAndFences $lines $relativePath $frontMatter.EndLine
        Test-CodeMarkers $lines $relativePath $frontMatter.EndLine
        Test-RelativeLinks $text $path $relativePath

        for ($index = $frontMatter.EndLine; $index -lt $lines.Count; $index++) {
            if ($lines[$index] -match '^\|\s*`?([A-Z][A-Z0-9]*(?:-[A-Z0-9]+)*-[0-9]{3})`?\s*\|') {
                $requirementDefinitions.Add([pscustomobject]@{ Id = $Matches[1]; Path = $relativePath; Line = $index + 1 })
            }
        }
    }

    foreach ($duplicate in $requirementDefinitions | Group-Object Id | Where-Object { $_.Count -gt 1 }) {
        $locations = @($duplicate.Group | ForEach-Object { "$($_.Path):$($_.Line)" }) -join ', '
        Add-DocError "duplicate Requirement definition $($duplicate.Name): $locations"
    }

    $manifestPath = Join-Path $repositoryRoot 'contracts/contract-manifest.json'
    $manifest = Read-DpsJson -Path $manifestPath
    foreach ($source in @($manifest.sourceDocuments)) {
        $sourcePath = [System.IO.Path]::GetFullPath((Join-Path (Split-Path $manifestPath -Parent) $source.path))
        $document = @($canonicalDocuments | Where-Object { [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot $_.Path)) -eq $sourcePath })
        if ($document.Count -ne 1) { Add-DocError "contract-manifest.json: source document is missing or not canonical: $($source.path)" }
        elseif ($document[0].Metadata['version'] -ne $source.version) { Add-DocError "contract-manifest.json: version differs from metadata: $($source.path)" }
    }

    $nameA = @('Git', 'Nexus') -join ''
    $nameB = @('T', 'RAE') -join ''
    $nameC = @('Code', ' Wiki') -join ''
    $nameD = @('Agent', ' Pack') -join ''
    $nameE = @('Super', 'powers') -join ''
    $nameF = @('A', 'SH') -join ''
    $hiddenPath = @('.tr', 'ae') -join ''
    $patterns = @([regex]::Escape($nameA),"(?<![A-Za-z])$([regex]::Escape($nameB))(?![A-Za-z])",[regex]::Escape($nameC),[regex]::Escape($nameD),[regex]::Escape($nameE),"(?<![A-Za-z])$([regex]::Escape($nameF))(?![A-Za-z])",[regex]::Escape($hiddenPath))
    foreach ($trackedFile in @(& git ls-files)) {
        if ($trackedFile -eq 'eng/check-docs.ps1') { continue }
        $fullPath = Join-Path $repositoryRoot $trackedFile
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { continue }
        # 仅对文本文件做“退役引用”扫描；二进制格式会被 ReadAllText 误读并在被 Office 占用时抛 IOException。
        # 之前只列了 docx 漏掉 xlsx，导致 docs 目录的现场信号交互表被 Excel 打开时直接阻断整条文档门禁。
        if ([System.IO.Path]::GetExtension($fullPath) -match '^\.(zip|docx|doc|xlsx|xls|pptx|ppt|pdf|png|jpg|jpeg|gif|ico|dll|exe|pdb)$') { continue }
        $content = [System.IO.File]::ReadAllText($fullPath, [System.Text.Encoding]::UTF8)
        foreach ($pattern in $patterns) {
            if ($content -match $pattern) { Add-DocError "${trackedFile}: retired infrastructure reference is forbidden"; break }
        }
    }
}
finally { Pop-Location }

if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Host "DOC_ERROR: $_" -ForegroundColor Red }
    throw "Document verification failed with $($errors.Count) error(s)."
}
Write-Host "Document verification passed ($($canonicalDocuments.Count) canonical documents)."
