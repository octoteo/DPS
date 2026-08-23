---
documentId: DPS-RUNBOOK-CODE-SIGNING
title: Windows Authenticode 代码签名
version: 1.0.0
status: Active
canonical: false
documentType: release-runbook
---

# Windows Authenticode 代码签名 Runbook

## 一页签名流程

```mermaid
flowchart LR
    Package[已验证 Release 包] --> Pre[保存签名前 Manifest]
    Pre --> Sign[Authenticode + RFC 3161 Timestamp]
    Sign --> Verify[逐文件验证]
    Verify --> Manifest[重算签名后 Manifest]
    Manifest --> Evidence[release-signature-evidence.json]
    Evidence --> Archive[归档与离线复验]
```

| 中文概念 | Code / API 映射 | 含义 |
|---|---|---|
| 代码签名证书 | `Code Signing Certificate` | 对 Windows 可执行资产签名 |
| 证书指纹 | `Thumbprint` | 精确选择证书，禁止 Subject 模糊匹配 |
| 时间戳 | `RFC 3161 Timestamp` | 证明签名发生在证书有效期内 |
| 签名证据 | `release-signature-evidence.json` | 保存可复验签名摘要 |

`pack.ps1` 不读取私钥、不伪造签名，也不注入签名 Evidence。缺少证书、受信时间戳或目标环境时，Release 保持真实阻断状态。

## 前置条件

| 项目 | 门禁 |
|---|---|
| 证书 | PKCS#12/PFX 或受管密钥；包含 Code Signing EKU `1.3.6.1.5.5.7.3.3` |
| 算法 | RSA ≥ 3072 bit 或 ECDSA P-256 及以上 |
| 私钥 | HSM、TPM、受保护 Windows Certificate Store 或受管 Vault |
| 工具 | Windows SDK `signtool.exe` |
| 时间戳 | 配置的受信 RFC 3161 服务 |
| Release | 已通过 package verification 的不可变目录副本 |

禁止把 PFX、密码、私钥或 Secret 写入 Git、`artifacts/`、Release 目录或 Evidence。

## 签名目标

| 资产 | 路径模板 |
|---|---|
| Server | `server\Domec.DPS.Server.exe`、`server\Domec.DPS.Server.dll` |
| Updater | `tools\updater\Domec.DPS.Updater.exe` |
| Kiosk Launcher | `tools\kiosk-launcher\Domec.DPS.KioskLauncher.exe` |
| Native dependency | 经过明确清单识别的 `*.dll` |

不要签名 `release-manifest.sha256`、SBOM、JSON Evidence 或普通配置文件。

## 执行签名

以下命令只展示接口映射；真实 Release 路径、证书指纹与时间戳服务由受保护环境提供。

```powershell
$releaseRoot = '<ABSOLUTE_RELEASE_ROOT>'
$thumbprint = '<CERTIFICATE_THUMBPRINT>'
$timestampServer = '<TRUSTED_RFC3161_URL>'

$targets = @(
    'server\Domec.DPS.Server.exe',
    'server\Domec.DPS.Server.dll',
    'tools\updater\Domec.DPS.Updater.exe',
    'tools\kiosk-launcher\Domec.DPS.KioskLauncher.exe'
)

foreach ($relativePath in $targets) {
    $target = Join-Path $releaseRoot $relativePath
    if (-not (Test-Path -LiteralPath $target -PathType Leaf)) {
        throw "Signing target is missing: $relativePath"
    }
    & signtool sign /sha1 $thumbprint /tr $timestampServer /td SHA256 /fd SHA256 $target
    if ($LASTEXITCODE -ne 0) {
        throw "Signing failed: $relativePath"
    }
}
```

同一 Release 中的签名资产应使用同一证书与时间戳策略。时间戳失败时不得无声跳过；切换受信服务必须记录到 Evidence。

## 验证签名

```powershell
foreach ($relativePath in $targets) {
    $target = Join-Path $releaseRoot $relativePath
    & signtool verify /pa /all /v $target
    if ($LASTEXITCODE -ne 0) {
        throw "Signature verification failed: $relativePath"
    }

    $signature = Get-AuthenticodeSignature -LiteralPath $target
    if ($signature.Status -ne 'Valid') {
        throw "Invalid Authenticode status: $relativePath [$($signature.Status)]"
    }
}
```

| 检查 | 必须满足 |
|---|---|
| 文件签名 | `Valid` |
| 证书指纹 | 与配置的 Thumbprint 完全一致 |
| 时间戳 | 存在且可验证 |
| 文件 Hash | 与签名后 Manifest 一致 |
| 证据输出 | 不包含私钥、密码或 Secret |

## 重算 Manifest

签名会改变 PE 文件 Hash。必须保留签名前 Manifest，并重新生成签名后的 `release-manifest.sha256`。

1. 将原 `release-manifest.sha256` 保存为 `release-manifest.pre-sign.sha256`。
2. 按相对路径排序，重算除 Manifest 自身和签名 Evidence 外的全部文件 SHA256。
3. 重新运行 `scripts/Verify-Release.ps1`。
4. 在签名 Evidence 中记录两个 Manifest 的 Hash。

## 签名 Evidence

`release-signature-evidence.json` 至少包含：

```json
{
  "schemaVersion": "1.0.0",
  "releaseId": "<RELEASE_ID>",
  "signatureStatus": "PASS",
  "certificateThumbprint": "<THUMBPRINT>",
  "timestampServer": "<TRUSTED_RFC3161_URL>",
  "preSignManifestSha256": "<SHA256>",
  "postSignManifestSha256": "<SHA256>",
  "files": [
    {
      "path": "server/Domec.DPS.Server.exe",
      "sha256": "<SHA256>",
      "authenticodeStatus": "Valid"
    }
  ]
}
```

Engineering Smoke 可将签名结果记录为 `NOT_RUN`。Production 缺少有效签名策略或 Evidence 时不得伪造成 `PASS`。

## 证书失效

| 场景 | 行为 |
|---|---|
| 即将过期 | 在新证书可用后切换，并完整重跑签名与复验 |
| 已过期 | 禁止用于新 Release |
| 已吊销 | 停止使用、隔离证书、复核受影响 Release |
| 历史签名 | 只有时间戳与证书链仍有效时才保持有效结论 |
