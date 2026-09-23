#requires -Version 5.1
<#
.SYNOPSIS
    Git commit-msg hook: 验证提交信息必须包含简体中文描述。
.DESCRIPTION
    本脚本作为 Git commit-msg 钩子的执行引擎，从根源上杜绝纯英文提交。
    当检测到提交信息中不包含任何中文字符时，返回 exit code 1 物理拒绝提交。
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$CommitMsgFile
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $CommitMsgFile -PathType Leaf)) {
    Write-Error "提交信息文件不存在: $CommitMsgFile"
    exit 1
}

# 使用 UTF-8 编码读取提交信息全文
$rawLines = [System.IO.File]::ReadAllLines($CommitMsgFile, [System.Text.Encoding]::UTF8)

# 过滤掉 Git 默认的注释行 (# 开头) 与纯空白行
$meaningfulLines = @($rawLines | Where-Object {
    $line = $_.Trim()
    -not [string]::IsNullOrWhiteSpace($line) -and -not $line.StartsWith('#')
})

# 如果没有有效内容，交由 Git 自身拦截（空提交说明）
if ($meaningfulLines.Count -eq 0) {
    exit 0
}

$subject = $meaningfulLines[0].Trim()
$fullText = ($meaningfulLines -join "`n")

# 1. 豁免场景判断 (Bypass)
# 自动合并提交、自动回滚提交、以及 Git 内部交互式提交豁免检查
if ($subject -match '^(Merge |Revert |fixup!|squash!)') {
    exit 0
}

# 2. 中文字符检验 (Unicode CJK 基本汉字范围 \u4e00-\u9fa5)
$hasChinese = [regex]::IsMatch($fullText, '[\u4e00-\u9fa5]')

if (-not $hasChinese) {
    Write-Host ''
    Write-Host '================================================================================' -ForegroundColor Red
    Write-Host '[Git Hook 拒绝] 提交信息 (Commit Message) 必须包含简体中文描述！' -ForegroundColor Red
    Write-Host '================================================================================' -ForegroundColor Red
    Write-Host "当前提交主题: $subject" -ForegroundColor Yellow
    Write-Host ''
    Write-Host '规范要求:' -ForegroundColor Cyan
    Write-Host '  提交信息描述部分必须使用规范的简体中文，遵循 Conventional Commits 格式：'
    Write-Host '    <type>(<scope>): <简明扼要的中文动宾短语>' -ForegroundColor White
    Write-Host ''
    Write-Host '正例参考:' -ForegroundColor Green
    Write-Host '  feat(dict): 增加系统字典管理与缓存支持'
    Write-Host '  fix(auth): 修复超级管理员提权校验被拦截的缺陷'
    Write-Host '  docs(work-items): 记录 system-dict-domain 的全量验证证据'
    Write-Host '  chore(hooks): 引入 commit-msg 提交信息中文硬拦截门禁'
    Write-Host ''
    Write-Host '反例警示 (将被直接拦截):' -ForegroundColor Red
    Write-Host '  feat(dict): add system dictionary domain'
    Write-Host '  fix: fix bug in auth'
    Write-Host '================================================================================' -ForegroundColor Red
    Write-Host ''
    exit 1
}

exit 0
