# DPS 部署与发布

```mermaid
flowchart LR
    Full[Full profile] --> Release[Release profile]
    Release --> TBC[Production TBC Gate]
    TBC -->|通过| Package[确定性发布包]
    TBC -->|阻断| Blocked[BLOCKED_TBC / BLOCKED_ENVIRONMENT]
    Package --> Verify[离线复验]
    Verify --> Install[Windows Service 安装]
```

## 发布入口

Production Candidate 必须通过统一 Release profile：

```powershell
pwsh -NoProfile -File .\eng\verify.ps1 -Profile Release `
  -ReleaseId '<SEMVER_OR_RC>' `
  -ContractVersion '<CONTRACT_VERSION>'
```

Engineering Smoke 只验证软件与打包链：

```powershell
pwsh -NoProfile -File .\pack.ps1 `
  -ReleaseId '<ENGINEERING_SMOKE_ID>' `
  -ContractVersion '<CONTRACT_VERSION>' `
  -EngineeringSmoke
```

Smoke 强制标记 `productionCandidate=false`，不能作为正式交付包。

## 发布包内容

| 路径 | 内容 |
|---|---|
| `server/` | ASP.NET Core Server 与同源 HMI |
| `tools/updater/` | 初始化、Migration 与受控升级工具 |
| `tools/kiosk-launcher/` | Edge Kiosk 启动器 |
| `release-metadata.json` | ReleaseId、ContractVersion 与 ArtifactClass |
| `release-manifest.sha256` | 除自身外全部文件的 SHA256 |

离线复验：

```powershell
pwsh -NoProfile -File .\scripts\Verify-Release.ps1 `
  -ReleaseRoot '.\artifacts\release\<RELEASE_ID>' `
  -ExpectedReleaseId '<RELEASE_ID>' `
  -ExpectedContractVersion '<CONTRACT_VERSION>'
```

## 目标机门禁

1. 只使用签名/Hash 验证后的不可变 Release 目录。
2. `Paths:DataRoot` 必须位于 Release 目录之外，推荐 `%ProgramData%\Domec\DPS`。
3. 使用 [ACL 安装脚本](windows/Install-DpsAcl.ps1) 与 [ACL 验证脚本](windows/Test-DpsAcl.ps1) 配置最小权限。
4. 运行 `Domec.DPS.Updater initialize` 创建一次性管理员；禁止默认凭据。
5. 按版本化现场 Contract 配置 Host、Port、Firewall、HTTP/HTTPS、证书与 Session Lifetime。
6. 安装 Windows Service Recovery 与 KioskLauncher，执行 Health、Backup、Restore Smoke。
7. 验证目标机 .NET 10 ASP.NET Core Runtime 与发布基线一致。
8. 归档代码签名、SBOM、许可证与漏洞报告；缺失项保持真实阻断状态。

代码签名步骤见 [Authenticode Runbook](windows/code-signing-runbook.md)。`SEC-RISK-001` 允许的 LAN HTTP 偏离必须持续披露，默认配置不得开放未知 Host。
