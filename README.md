# DPS

DPS 是面向工业现场的 ASP.NET Core 10 + Vue 3 模块化 Monorepo。仓库根目录负责统一构建、测试、打包、Contract 和发布证据；前后端保持明确边界。

## 目录

- `frontend/`：Vue 3 + TypeScript Web HMI。
- `backend/`：ASP.NET Core Runtime、Identity、Persistence、Device Adapter 与工具。
- `contracts/`：生成和冻结的 OpenAPI、Realtime 与设备 Contract。
- `system-tests/`：跨进程、故障矩阵和长稳测试。
- `deploy/`：Windows Service、Kiosk、升级与发布配置。
- `docs/`：PRD、SAD、ADR、计划与追踪证据。
- `reference/`：只读原型和视觉参考。

## 当前基线

PRD/SAD 仍为 `v2.0.0-DRAFT`。在 Phase 0 评审、现场 Contract 和 ICD 冻结前，工程可继续实现与验证，但不得宣称已经成为 Production Candidate。

LAN HTTP 是用户确认的部署决定，登记为 `SEC-RISK-001`。它需要隔离 OT VLAN、Firewall allowlist 和可审计的风险接受，并不满足原 PRD 的 HTTPS 安全门禁。

## 常用命令

### 工具前置

- Windows PowerShell 5.1 或 PowerShell 7；脚本避免依赖单一 Shell 版本，并显式检查每个 native command 的退出码。
- `.NET SDK 10.0.302`，以 `global.json` 为准。
- Node.js 22、Corepack 和 `pnpm 10.26.1`，以 `frontend/package.json` 的 `packageManager` 为准；根脚本统一通过 `corepack pnpm` 调用锁定版本。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\test.ps1
```

`build.ps1` 始终生成带 `artifactClass=Development` 的开发产物，并通过显式 draft 工程模式运行完整 artifact scanner；它不能生成 Production Candidate。

当前 Contract 仍是 `2.0.0-draft`，只能通过显式 Engineering Smoke 模式验证工程链，不能伪造 RC 或 Production Candidate 版本：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\pack.ps1 `
  -EngineeringSmoke `
  -ReleaseId '0.1.0-engineering-smoke' `
  -ContractVersion '2.0.0-draft'
```

Engineering Smoke 固定输出到 `artifacts/smoke/`，并在 `release-metadata.json` 中写入 `productionCandidate=false`。正式模式不带 `-EngineeringSmoke`，继续拒绝 draft Contract 和 development/smoke ReleaseId；只有 Contract 获批后才能使用。

`pack.ps1` 会运行前后端门禁，将 Vue `dist` 原样发布到 Server `wwwroot`，并发布 Updater 与 KioskLauncher。成功前会验证 HMI/Server ReleaseId、ContractVersion、完整文件集合和 SHA256 manifest。当前 Smoke 包的独立复验命令：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Verify-Release.ps1 `
  -EngineeringSmoke `
  -ReleaseRoot .\artifacts\smoke\0.1.0-engineering-smoke `
  -ExpectedReleaseId '0.1.0-engineering-smoke' `
  -ExpectedContractVersion '2.0.0-draft'
```

该 Smoke Test 不能替代 PRD/SAD 审批、现场 Contract、HIL/FAT/SAT、安全签署或 Production Candidate 批准。发布脚本不会伪造代码签名、SBOM、许可证或漏洞报告；这些证据必须由正式 Release Pipeline 独立生成并归档。

开发阶段也可分别执行：

```powershell
dotnet build .\backend\DPS.slnx
corepack pnpm@10.26.1 --dir .\frontend install --frozen-lockfile
corepack pnpm@10.26.1 --dir .\frontend typecheck
corepack pnpm@10.26.1 --dir .\frontend test:unit
corepack pnpm@10.26.1 --dir .\frontend test:integration
```

直接调用 Frontend `build` 时必须自行提供 Release/Contract 环境变量；优先使用根 `build.ps1`，避免生成未标识的产物。
