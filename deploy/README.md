# DPS 部署与发布

```mermaid
flowchart LR
    Full[Full profile] --> Release[Release profile]
    Release --> Capability[Production Capability Gate]
    Capability -->|通过| TBC[Production TBC Gate]
    Capability -->|阻断| Incomplete[FAIL: draft / PlannedDisabled]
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
  -ContractVersion '<CONTRACT_VERSION>' `
  -CompatibleSourceReleaseIds '<INSTALLED_RELEASE_ID>' `
  -SigningCertificateThumbprint '<THUMBPRINT>' `
  -TimestampServer 'https://<TRUSTED_RFC3161_ENDPOINT>' `
  -TrustedCertificatePath '<OUTSIDE_RELEASE_ROOT>\dps-release-signer.cer'
```

Engineering Smoke 只验证软件与打包链：

```powershell
pwsh -NoProfile -File .\pack.ps1 `
  -ReleaseId '<ENGINEERING_SMOKE_ID>' `
  -ContractVersion '<CONTRACT_VERSION>' `
  -EngineeringSmoke
```

Smoke 强制标记 `productionCandidate=false`，不能作为正式交付包。

当前 `contracts/operation-gate-matrix.json` 仍为 `draft`，且存在 `PlaceholderDisabled` / `PlannedDisabled` 能力。`eng/check-production-capabilities.ps1` 会在 Production TBC 之前阻断 Release；不得用 Engineering Smoke、初始化工具或静态 HMI 页面替代这些能力的实现证据。

## 发布包内容

| 路径 | 内容 |
|---|---|
| `server/` | ASP.NET Core Server 与同源 HMI |
| `tools/updater/` | 初始化与 Migration 工具；在 `Upgrade.Install`/`Upgrade.Rollback` 激活并通过 FT-008 前不得描述为受控升级工具 |
| `tools/kiosk-launcher/` | Edge Kiosk 启动器 |
| `release-metadata.json` | ProductId、目标 ReleaseId、ContractVersion、ArtifactClass 与显式兼容来源版本 |
| `release-manifest.sha256` | 除自身与 detached signature 外全部文件的 SHA256 |
| `release-manifest.p7s` | 由独立 Trust Anchor 固定验证的 Manifest detached CMS 签名 |

离线复验：

```powershell
pwsh -NoProfile -File .\scripts\Verify-Release.ps1 `
  -ReleaseRoot '.\artifacts\release\<RELEASE_ID>' `
  -ExpectedReleaseId '<RELEASE_ID>' `
  -ExpectedContractVersion '<CONTRACT_VERSION>' `
  -ExpectedProductId 'Domec.DPS' `
  -TrustedCertificatePath '<OUTSIDE_RELEASE_ROOT>\dps-release-signer.cer'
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

代码签名步骤见 [Authenticode Runbook](windows/code-signing-runbook.md)。目标机可先执行 `Domec.DPS.Updater verify-upgrade-package`，它校验外置 Trust Anchor、signed Manifest、完整 Hash inventory、ProductId、来源/目标 ReleaseId 兼容性、ContractVersion、Server/HMI ReleaseId 和 PE Authenticode；该命令只验证，不安装。`SEC-RISK-001` 允许的 LAN HTTP 偏离必须持续披露，默认配置不得开放未知 Host。

## 一体机一键智能部署与离线交付（推荐现场实施）

为降低现场手工执行多道指令的出错风险，DPS 提供全自动一键部署套件与 100% 自包含离线安装包，支持工业一体机在纯无网（隔离内网/断开外网）环境下开箱即用。

### 1. 离线安装包自动化构建（工程端）

在集成工程环境中，可通过自动化脚本一键构建包含已验证生产主数据的纯净离线安装包：

```powershell
pwsh -NoProfile -File .\eng\build-offline-package.ps1 -ReleaseId '2.7.0'
```

构建过程自动完成：
- Release 模式编译 C# 后台核心与运维工具；
- 纯本地 Vite 构建生产前端 HMI（0 外部 CDN 依赖）；
- 抽取清洗已验证的生产主数据（物料23、托盘20、工位20、标定22、配方13、设备台账6），物理清空运行流水并执行 SQLite `VACUUM` 紧凑净化；
- 预置 EdgeLink 仿真证书模板与 PKI 信任链；
- 打包并生成 SHA256 校验清单（输出至 `artifacts/release/DPS-<ReleaseId>-offline.zip`）。

### 2. 一体机部署与运维脚本套件

发布包根目录下提供原生 PowerShell 脚本及传统批处理入口：

| 脚本文件 | 适用场景 | 说明 |
|---|---|---|
| `一键部署.ps1` / `.bat` | 初次安装 / 覆盖更新 | 内置 UAC 智能提权并锁定工作目录，自动处理旧服务与端口冲突，一键完成全系统安装与开机守护 |
| `一键卸载.ps1` / `.bat` | 环境清理 / 重新初始化 | 平滑停止并注销 Windows 服务与守护进程，移除启动快捷方式，**自动安全归档现有数据库备份**后清理程序目录 |
| `退出触控全屏.ps1` | 现场维护 / 桌面调试 | 仅安全退出 Edge Kiosk 触控全屏与守护进程，**保持后台核心服务持续运行**，便于操作员调出系统桌面 |

### 3. 一键部署流程（一体机现场）

1. 将 `DPS-<ReleaseId>-offline.zip` 解压至工控一体机任意目录（如 `D:\DPS-Release\`）；
2. 右键单击 `一键部署.ps1` 选择 **“使用 PowerShell 运行”**（或右键管理员运行 `一键部署.bat`）；
3. 脚本自动执行以下 7 个步骤：
   - **步骤 1/7**：检测一体机系统环境（.NET 10 Runtime、Edge），平滑停止可能冲突的旧服务以释放 5180 端口；
   - **步骤 2/7**：多级向上回溯并定位发布包根目录，验证 `server/` 与 `tools/` 完整性；
   - **步骤 3/7**：创建数据目录 `%ProgramData%\Domec\DPS` 并应用严格的 Windows ACL 权限加固；
   - **步骤 4/7**：解压并释放程序文件至不可变目录 `C:\Program Files\Domec\DPS\current`；
   - **步骤 5/7**：装载纯净生产主数据并初始化 SQLite 双库与安全管理员凭据；
   - **步骤 6/7**：注册 Windows Service `Domec DPS Server`，配置崩溃后自动恢复策略，并在公共启动项注册 `Domec.DPS.KioskLauncher` 触控全屏守护；
   - **步骤 7/7**：受控启动后台服务，轮询 `/health/service-ready`，就绪后输出绿色健康报告并自动调出 Edge Kiosk 全屏 HMI。

### 4. 纯离线无网环境保障

- **零外部请求**：前端资源完全本地打包，所有字体、图表与运行时均来自本地 ASP.NET Core 同源服务，绝不发起公网 CDN 请求；
- **全要素自包含**：离线包内集成所需的主数据数据库、PKI 证书模板及 Windows 守护工具；
- **独立闭环验证**：工控机完全脱离外网连接时，安装耗时通常 < 15 秒，一次性达到健康就绪状态。

## 受控离线升级与回滚

安装目录采用 `InstallRoot/current` 作为 Windows Service 与 Kiosk 的当前程序根；DataRoot、现场配置、Trust Anchor 和 Recovery Backup 必须位于可替换程序目录之外。Updater 必须从受信 U 盘或稳定管理目录运行，不能从 `InstallRoot/current` 自我替换。

停止 Server 后执行；DataRoot 排他锁证明 Runtime 已退出。若仍存在活动 Command、Device side effect/dispatch 或未完成 RobotTask，升级在任何备份和目录切换前 fail-closed：

```powershell
& 'E:\DPS-Release\tools\updater\Domec.DPS.Updater.exe' upgrade `
  --install-root 'C:\Program Files\Domec\DPS' `
  --data-root 'C:\ProgramData\Domec\DPS' `
  --package 'E:\DPS-Release' `
  --trusted-certificate 'C:\ProgramData\Domec\Trust\dps-release-signer.cer' `
  --current-trusted-certificate 'C:\ProgramData\Domec\Trust\current-release-signer.cer' `
  --expected-product-id 'Domec.DPS' `
  --expected-current-release-id '<CURRENT_RELEASE_ID>' `
  --expected-target-release-id '<TARGET_RELEASE_ID>' `
  --expected-contract-version '<TARGET_CONTRACT_VERSION>' `
  --recovery-output 'E:\DPS-Backup\pre-upgrade-<UTC_STAMP>' `
  --created-by '<AUTHENTICATED_OPERATOR>' `
  --configuration 'C:\ProgramData\Domec\DPS\site-configuration.json' `
  --configuration-version '<SITE_CONFIGURATION_VERSION>'
```

流程完成：包复验、复制后复验、双库+配置 Recovery Backup、durable Journal、同卷目录切换、显式 Migration/Validate、Release identity 复核与审计。失败自动恢复旧程序、双库和配置；硬中断后 Runtime 因 `.dps-upgrade-incomplete.json` 拒绝启动，必须从外部 Updater 收敛：

```powershell
& 'E:\DPS-Release\tools\updater\Domec.DPS.Updater.exe' recover-upgrade `
  --data-root 'C:\ProgramData\Domec\DPS'
```

升级成功后，`last-upgrade.json` 保存旧程序目录和 pre-upgrade backup 的受控回滚引用。回滚先为当前版本创建独立 safety backup，再同时恢复旧程序、旧 Schema 数据和配置：

```powershell
& 'E:\DPS-Release\tools\updater\Domec.DPS.Updater.exe' rollback `
  --install-root 'C:\Program Files\Domec\DPS' `
  --data-root 'C:\ProgramData\Domec\DPS' `
  --trusted-certificate 'C:\ProgramData\Domec\Trust\dps-release-signer.cer' `
  --current-trusted-certificate 'C:\ProgramData\Domec\Trust\current-release-signer.cer' `
  --expected-current-release-id '<CURRENT_RELEASE_ID>' `
  --safety-output 'E:\DPS-Backup\pre-rollback-<UTC_STAMP>' `
  --created-by '<AUTHENTICATED_OPERATOR>' `
  --configuration 'C:\ProgramData\Domec\DPS\site-configuration.json' `
  --configuration-version '<SITE_CONFIGURATION_VERSION>'
```

升级/回滚成功只证明离线软件事务完成；服务仍保持停止。受控启动、Health/Bootstrap、Edge 新资源加载、PLC/设备对账完成前不得宣称 `OperationalReady`。

## 离线手动备份

Server 必须先停止；Updater 通过同一个 DataRoot 排他锁证明 Runtime 已退出。输出目录必须不存在，工具不会覆盖已有备份：

```powershell
& '.\tools\updater\Domec.DPS.Updater.exe' backup `
  --data-root 'C:\ProgramData\Domec\DPS' `
  --output 'E:\DPS-Backup\20260901T120000Z' `
  --release-id '<RELEASE_ID>' `
  --created-by '<OPERATOR_ID>' `
  --configuration 'C:\ProgramData\Domec\DPS\site-configuration.json' `
  --configuration-version '<SITE_CONFIGURATION_VERSION>'
```

成功输出包含 `production.db`、`identity.db`、`backup-manifest.json` 与可选的 `configuration/site-configuration.json`。双库使用 SQLite `VACUUM INTO`，发布前执行 `integrity_check`；Manifest 记录两库 Hash、SchemaVersion、ReleaseId、Actor 与配置 Hash。

Restore 或转移介质前必须独立复验：

```powershell
& '.\tools\updater\Domec.DPS.Updater.exe' verify-backup `
  --backup 'E:\DPS-Backup\20260901T120000Z' `
  --expected-release-id '<RELEASE_ID>'
```

任一数据库、配置快照、SchemaVersion、Hash 或 ReleaseId 不一致均返回非零退出码。

受控停机 Restore 必须使用带配置快照、且与当前 Updater Schema/ReleaseId 兼容的备份。`--recovery-output` 必须是不存在的新目录，用于保存替换前的双库和配置：

```powershell
& '.\tools\updater\Domec.DPS.Updater.exe' restore `
  --data-root 'C:\ProgramData\Domec\DPS' `
  --backup 'E:\DPS-Backup\20260901T120000Z' `
  --expected-release-id '<RELEASE_ID>' `
  --recovery-output 'E:\DPS-Backup\pre-restore-20260901T130000Z' `
  --created-by '<OPERATOR_ID>' `
  --configuration-target 'C:\ProgramData\Domec\DPS\site-configuration.json' `
  --current-configuration-version '<CURRENT_SITE_CONFIGURATION_VERSION>'
```

Restore 逐阶段写入 `.dps-restore-incomplete.json`。异常会自动恢复 pre-restore snapshot；进程硬中断时 Server 看到该 Journal 会拒绝启动，需执行：

```powershell
& '.\tools\updater\Domec.DPS.Updater.exe' recover-restore `
  --data-root 'C:\ProgramData\Domec\DPS'
```

恢复成功后仍必须执行 PLC/设备对账与现场验收，不能把软件层 Restore 成功等同于 Operational Ready。

当前 Updater 提供受控停机 Backup/Restore 与离线程序 Upgrade/Rollback，不代表周期备份或在线 HMI 管理已完成。HTTP `Backup.Create`、`Backup.Restore`、`Upgrade.Install`、`Upgrade.Rollback` 仍保持 `PlannedDisabled`，Production Release 继续 fail-closed。
