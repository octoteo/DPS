# Deployment

发布包由根目录 `pack.ps1` 生成，支持 Windows PowerShell 5.1 与 PowerShell 7。正式 Production Candidate 命令仅可在 Contract 获批后使用；下列占位符必须替换为审批记录中的真实值：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\pack.ps1 `
  -ReleaseId '<APPROVED_RELEASE_ID>' `
  -ContractVersion '<APPROVED_CONTRACT_VERSION>'
```

当前 `2.0.0-draft` 只能使用仓库 README 记录的 `-EngineeringSmoke`，输出到 `artifacts/smoke/` 且强制标记 `productionCandidate=false`；它不属于本部署流程的正式交付包。

成功的 Release 目录至少包含：

- `server/`：ASP.NET Core Server 与 `wwwroot` HMI；
- `tools/updater/`：一次性初始化、数据库迁移和受控升级工具；
- `tools/kiosk-launcher/`：Edge Kiosk 启动器；
- `release-metadata.json`：ReleaseId、ContractVersion、ArtifactClass 和 `productionCandidate` 标记；
- `release-manifest.sha256`：覆盖除自身之外全部发布文件的 SHA256 manifest。

可在不依赖源码的情况下复验发布包：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Verify-Release.ps1 `
  -ReleaseRoot '.\artifacts\release\<APPROVED_RELEASE_ID>' `
  -ExpectedReleaseId '<APPROVED_RELEASE_ID>' `
  -ExpectedContractVersion '<APPROVED_CONTRACT_VERSION>'
```

生产安装必须在目标机上完成以下前置检查：

1. 使用签名/Hash 验证后的不可变 Release 目录。
2. 将 `Paths:DataRoot` 指向 Release 目录之外的持久化路径，Windows 推荐 `%ProgramData%\Domec\DPS`。
3. 由安装器为 Windows Service Account 设置最小 ACL；普通 HMI 用户不得直接读写数据库或 Data Protection Key。使用 `deploy/windows/Install-DpsAcl.ps1` 完成安装：
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\deploy\windows\Install-DpsAcl.ps1 `
     -DataRoot "$env:ProgramData\Domec\DPS" `
     -ServiceAccount '<DOMAIN\DpsServiceAccount>'
   ```
   安装后运行 `deploy/windows/Test-DpsAcl.ps1` 验证 ACL 配置是否符合预期（退出码 0 表示通过）：
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\deploy\windows\Test-DpsAcl.ps1 `
     -DataRoot "$env:ProgramData\Domec\DPS" `
     -ServiceAccount '<DOMAIN\DpsServiceAccount>'
   ```
   Server 启动时会自动校验 DataRoot 与 `data-protection-keys` 目录的 ACL；权限不正确时 Production 环境拒绝启动，Development 环境记录警告。如需在 Maintenance 模式下绕过校验进行修复，将 `DatabaseStartup:Mode` 设为 `Migrate`。
4. 运行 `Domec.DPS.Updater initialize` 创建一次性管理员；禁止默认账号/密码。
5. 按现场签署值配置 Host、Port、Firewall Allowlist、HTTP/HTTPS、证书和 `Security:SessionLifetimeMinutes`；Session Timeout 未配置为 5～1440 分钟整数时 Server 必须拒绝启动。
6. 安装 Windows Service Recovery、KioskLauncher 和日志目录后执行 Health/Backup/Restore Smoke Test。
7. 验证目标机已安装与发布基线一致的 .NET 10 ASP.NET Core Runtime；当前包为 framework-dependent deployment。
8. 将代码签名、SBOM、许可证清单、漏洞报告和审批记录作为独立证据归档。`pack.ps1` 不生成或伪造这些证据。

当前 `SEC-RISK-001` 允许隔离 LAN HTTP，但发布记录必须明确说明它未通过 HTTPS P0；模板默认保持 Host 未配置，避免误开放。
