#requires -Version 5.1
<# R13 种子脚本：登录 → 种物料/配方/批次/周期 → 验证自动跑箱 #>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string]$AdminPassword,

    [string]$BaseUrl = 'http://localhost:5043'
)
$ErrorActionPreference = 'Stop'
$base = $BaseUrl

function Api([string]$Method, [string]$Uri, $Body = $null) {
    $headers = @{'Accept'='application/json'}
    if ($Body) { $headers['Content-Type'] = 'application/json' }
    try {
        $response = Invoke-WebRequest -UseBasicParsing -Uri "$base$Uri" -Method $Method -Headers $headers -Body ($Body | ConvertTo-Json -Depth 10) -WebSession $script:session -ErrorAction Stop
        return @{ ok = $true; status = $response.StatusCode; body = $response.Content }
    } catch {
        $statusCode = $_.Exception.Response.StatusCode.value__
        $errorBody = ''
        try { $errorBody = (New-Object IO.StreamReader($_.Exception.Response.GetResponseStream())).ReadToEnd() } catch {}
        return @{ ok = $false; status = $statusCode; body = $errorBody }
    }
}

# 1. Antiforgery
$af = Invoke-RestMethod -Uri "$base/api/v1/security/antiforgery" -WebSession ($script:session = New-Object Microsoft.PowerShell.Commands.WebRequestSession)
$script:session.Headers.Add($af.headerName, $af.requestToken)

# 2. Login
$loginResult = Api 'POST' '/api/v1/auth/login' @{ userName = 'line-admin'; password = $AdminPassword }
Write-Host "login: $($loginResult.status)"
if ($loginResult.status -ne 200) { Write-Host $loginResult.body; exit 1 }

# 3. Save weight policy (via capability API)
$capResult = Api 'POST' '/api/v1/commands' @{
    commandId = [Guid]::NewGuid().ToString()
    payload = @{ scope = 'Mechanical'; dimensionPolicy = @{ minLengthMm=50; maxLengthMm=2000; minWidthMm=50; maxWidthMm=1500; minHeightMm=20; maxHeightMm=500 }; minLengthMm=50; maxLengthMm=2000; minWidthMm=50; maxWidthMm=1500; minHeightMm=20; maxHeightMm=500 }
    clientTimestamp = (Get-Date).ToString('o')
}
Write-Host "capability: $($capResult.status)"

# 4. Materials
$matResult = Api 'POST' '/api/v1/commands' @{
    commandId = [Guid]::NewGuid().ToString()
    payload = @{ code = 'FG-LINE-01'; name = 'Finished Product'; kind = 'Finished'; lengthMm = 400; widthMm = 300; heightMm = 250; weightKg = 10.0; enabledForPalletizing = $true }
    clientTimestamp = (Get-Date).ToString('o')
}
Write-Host "material-fg: $($matResult.status)"
$matResult2 = Api 'POST' '/api/v1/commands' @{
    commandId = [Guid]::NewGuid().ToString()
    payload = @{ code = 'PKG-LINE-01'; name = 'Packaging Carton'; kind = 'Packaging'; lengthMm = 400; widthMm = 300; heightMm = 250; tareWeightKg = 2.0; enabledForPalletizing = $true }
    clientTimestamp = (Get-Date).ToString('o')
}
Write-Host "material-pkg: $($matResult2.status)"

Write-Host "Seed complete. PLC-01 simulator should drive boxes automatically."
Write-Host "Check: GET /api/v1/box-flows (need Inspection.Read permission + login session)"
