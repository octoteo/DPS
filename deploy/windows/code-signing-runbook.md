# DPS Windows Authenticode 代码签名 Runbook

> 适用范围：DPS 发布包 `artifacts/release/<ReleaseId>` 与 `artifacts/smoke/<ReleaseId>` 下的所有 Windows 可执行与本地代码资产。
> 适用对象：Domec 发布工程师、现场安装工程师。
> 状态：人工/CI 步骤。`pack.ps1` **不会** 自动签名、伪造签名或注入签名证据。

## 1. 前置条件

### 1.1 证书要求

1. **类型**：PKCS#12 / PFX 形式的 Authenticode 代码签名证书，由公认 CA（例如 DigiCert、Sectigo、GlobalSign、Entrust）或现场运营 CA 颁发；不接受自签名证书用于现场 Production Candidate。
2. **密钥用法**：必须包含 Code Signing EKU (`1.3.6.1.5.5.7.3.3`)。
3. **密钥长度**：RSA ≥ 3072 bit 或 ECDSA P-256 及以上。
4. **有效期**：剩余有效期应 ≥ 6 个月，颁发日期早于发布日，过期日不应早于下一次 Release Candidate 评审日期。
5. **私钥保护**：私钥必须保存在 HSM、TPM、Windows 证书存储的 `CurrentUser\My` 强私钥保护下，或托管密钥 vault；禁止将 PFX 明文落盘到 `artifacts/` 或 Release 目录。

### 1.2 证书存储位置

- **Preferred**：Windows 证书存储 `Cert:\LocalMachine\My`（机器级，CI 场景）或 `Cert:\CurrentUser\My`（交互式签名场景）。
- **导入命令（仅在受控跳板机执行）**：

  ```powershell
  $pwd = Read-Host -AsSecureString -Prompt 'PFX password'
  Import-PfxCertificate -FilePath '<CA-issued-codesigning>.pfx' `
      -CertStoreLocation Cert:\LocalMachine\My -Password $pwd
  ```

- 记录证书指纹 `Thumbprint`，后续 `signtool` 调用通过 `//sha1 <Thumbprint>` 指定。

### 1.3 工具准备

- Windows SDK 自带的 `signtool.exe`（推荐版本 10.0.22621 或以上）。
- PowerShell 5.1 与 PowerShell 7 均可调用 `signtool`，签名动作不依赖 PowerShell 版本。
- 在跳板机上将 `signtool.exe` 加入 `PATH`，或在脚本中通过绝对路径引用。

## 2. 签名步骤

### 2.1 待签名资产清单

DPS 发布包中需要 Authenticode 签名的资产：

| 资产 | 路径模板 | 备注 |
| --- | --- | --- |
| Server 主入口 | `server\Domec.DPS.Server.exe`、`server\Domec.DPS.Server.dll` | ASP.NET Core framework-dependent deployment |
| Updater 工具 | `tools\updater\Domec.DPS.Updater.exe` | 用于现场初始化与升级 |
| KioskLauncher | `tools\kiosk-launcher\Domec.DPS.KioskLauncher.exe` | 用于 Edge Kiosk 启动 |
| 本机依赖 DLL | 任何 `bin\*.dll` 形式的本机模块 | 通常 DPS 不包含本机模块，仅在引入 P/Invoke 或 native dependency 时增加 |

> 不要签名 `release-manifest.sha256` 自身；签名证据应作为独立文件附加（见 §6）。

### 2.2 标准签名命令

在跳板机或 CI runner 上，从 Release 目录逐文件签名：

```powershell
$releaseRoot = '<绝对路径>\artifacts\release\<APPROVED_RELEASE_ID>'
$thumbprint  = '<证书 SHA1 指纹>'
$tsServer    = 'http://timestamp.digicert.com'

$signTargets = @(
    (Join-Path $releaseRoot 'server\Domec.DPS.Server.exe'),
    (Join-Path $releaseRoot 'server\Domec.DPS.Server.dll'),
    (Join-Path $releaseRoot 'tools\updater\Domec.DPS.Updater.exe'),
    (Join-Path $releaseRoot 'tools\kiosk-launcher\Domec.DPS.KioskLauncher.exe')
)

foreach ($target in $signTargets) {
    if (-not (Test-Path -LiteralPath $target)) {
        throw "Signature target missing: $target"
    }
    & signtool sign /sha1 $thumbprint /tr $tsServer /td SHA256 /fd SHA256 `
        /v $target
    if ($LASTEXITCODE -ne 0) {
        throw "signtool failed for $target (exit $LASTEXITCODE)"
    }
}
```

关键选项说明：

- `/sha1 <Thumbprint>`：通过证书指纹指定签名证书，避免使用Subject Name 模糊匹配。
- `/fd SHA256`：摘要算法使用 SHA-256。
- `/tr <RFC 3161 时间戳服务器>`：使用 RFC 3161 时间戳服务器。
- `/td SHA256`：时间戳摘要算法使用 SHA-256。
- 不使用 `/v` 之外的 verbose 级别，避免暴露证书私钥信息。

### 2.3 批量签名（可选）

如发布工程倾向于一次性签名所有可执行模块，可枚举 `*.exe` 与本地 `*.dll`：

```powershell
Get-ChildItem -LiteralPath $releaseRoot -Recurse -File -Force `
    -Include '*.exe' |
    ForEach-Object {
        & signtool sign /sha1 $thumbprint /tr $tsServer /td SHA256 /fd SHA256 $_.FullName
        if ($LASTEXITCODE -ne 0) {
            throw "signtool failed for $($_.FullName)"
        }
    }
```

> 此命令不会触碰 manifest 文件；签名后必须重新计算 SHA256（见 §5）。

## 3. 签名验证步骤

### 3.1 基本验证

```powershell
& signtool verify /pa /v <path-to-signed-exe>
if ($LASTEXITCODE -ne 0) {
    throw "Signature verification failed for <path>"
}
```

- `/pa`：使用 Windows Authenticode 默认策略。
- `/v`：输出签名链与时间戳信息。

### 3.2 PowerShell 原生验证

```powershell
Get-AuthenticodeSignature -FilePath '<signed-file>' |
    Select-Object Status, StatusMessage, SignerCertificate, TimeStamperCertificate
```

`Status` 必须为 `Valid`。如果 `Status` 为 `HashMismatch`、`NotTrusted`、`NotSigned`，禁止该 Release 进入现场部署。

### 3.3 批量验证

```powershell
Get-ChildItem -LiteralPath $releaseRoot -Recurse -File -Force -Include '*.exe' |
    ForEach-Object {
        $sig = Get-AuthenticodeSignature -FilePath $_.FullName
        [pscustomobject]@{
            File = $_.FullName
            Status = $sig.Status
            Signer = $sig.SignerCertificate.Subject
            Timestamper = $sig.TimeStamperCertificate.Subject
        }
    }
```

## 4. 时间戳服务器配置

| 时间戳服务器 | URL | 备注 |
| --- | --- | --- |
| DigiCert | `http://timestamp.digicert.com` | RFC 3161，默认推荐 |
| Sectigo (Comodo) | `http://timestamp.sectigo.com` | RFC 3161 |
| GlobalSign | `http://timestamp.globalsign.com/scripts/timestamp.dll` | legacy + RFC 3161 兼容 |
| Microsoft | `http://timestamp.microsoft.com` | 偶发排队 |

要求：

1. 任何 Release 必须使用 RFC 3161 时间戳（`/tr`），不接受 `/t` 形式。
2. 同一 Release 内所有签名文件应使用相同时间戳服务器，便于复核。
3. 时间戳服务器失败时不得绕过签名；必须重试或切换到第二可信时间戳服务器，并将切换记录写入发布记录。

## 5. 证书过期处理

1. **过期前 90 天**：发布工程师应在密钥管理流程中生成新证书请求，并触发现场运营评审。
2. **过期前 30 天**：新证书必须完成证书链验证，签发一个空载测试二进制，验证时间戳通过后才能用于正式 Release。
3. **已过期证书**：禁止用于新 Release 签名。已发布的、且时间戳仍有效的历史 Release 不受影响；如时间戳也失效或证书被吊销，需触发现场事故流程。
4. **证书吊销**：若 CA 通报吊销，发布工程师必须立即停止使用该证书、移除机器级证书存储、并复核所有用该证书签名的 Release，记录到 `release-signature-evidence.json` 的 `revocationReview` 字段。

## 6. 签名证据归档要求

### 6.1 证据文件

每次 Release 签名完成后，必须在 Release 根目录生成 `release-signature-evidence.json`（不进入 `release-manifest.sha256`，因为签名后哈希会改变）：

```json
{
  "releaseId": "<APPROVED_RELEASE_ID>",
  "contractVersion": "<APPROVED_CONTRACT_VERSION>",
  "signedAt": "2026-08-14T08:00:00Z",
  "signerCertificateThumbprint": "<SHA1 指纹>",
  "signerCertificateSubject": "CN=...",
  "signerCertificateValidFrom": "2025-01-01T00:00:00Z",
  "signerCertificateValidTo": "2027-01-01T00:00:00Z",
  "timestampServer": "http://timestamp.digicert.com",
  "signedFiles": [
    {
      "path": "server/Domec.DPS.Server.exe",
      "signatureStatus": "Valid",
      "signerSubject": "CN=...",
      "timestampSubject": "CN=..."
    }
  ],
  "revocationReview": null,
  "notes": "Optional human notes"
}
```

### 6.2 SHA256 重算

签名后所有签名文件的 SHA256 与 `release-manifest.sha256` 不再一致。归档时必须：

1. 保留签名前的 `release-manifest.sha256` 作为 `release-manifest.pre-sign.sha256`。
2. 重新生成 `release-manifest.sha256`，覆盖签名后的文件哈希。
3. 在 `release-signature-evidence.json` 中记录两个 manifest 的 SHA256，作为前后一致性证据。

### 6.3 归档位置

签名证据与重算后的 manifest 与 Release 一同归档到 release lane，存放于 Release 根目录；与 `release-metadata.json`、`sbom.cdx.json`、`license-inventory.json`、`vulnerability-report.json` 并列。

## 7. 与 `pack.ps1` 的边界

- `pack.ps1` 在调用 `scripts/Generate-Sbom.ps1`、`scripts/Scan-Vulnerabilities.ps1`、`scripts/Generate-LicenseInventory.ps1` 之后即完成发布包构建，不会自动签名。
- 签名是独立的人工或 CI 步骤，需要：
  1. 拥有可访问证书私钥的跳板机或 CI runner；
  2. 显式调用本 Runbook §2 中的 `signtool` 命令；
  3. 完成 §3 中的验证；
  4. 完成 §6 中的证据归档。
- 若跳过签名（例如 Engineering Smoke 流程），必须在 release 记录中显式声明 `signatureStatus: skipped`，并由现场评审签字接受。
- `pack.ps1` 与本 Runbook 都不会写入虚假签名状态、伪造证书指纹或捏造时间戳证据。
