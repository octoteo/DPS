# DPS 工业平台实施计划

- 状态：Executing
- 基线日期：2026-08-11
- 产品/架构基线：PRD/SAD `v2.0.0-DRAFT`

## 权威基线

1. `DPS_PRD_v2.0.0_ASPNETCore_Vue_生产级产品需求文档.md`
2. `DPS_SAD_v2.0.0_ASPNETCore_Vue_生产级架构设计.md`
3. `dps-device-communication-architecture-v1.0.md`
4. HTML 拆分方案与 RC3 仅作为迁移、视觉和交互输入

旧 PRD v1.3.0 只保留历史追踪价值，不参与业务冲突裁决。

## 工程边界

- `frontend/`：Vue HMI、Query/Command Client、Realtime Coordinator 和可重建 Projection。
- `backend/`：ASP.NET Core Runtime、生产事实、Identity、Persistence、Device Adapter 和发布工具。
- `contracts/`：OpenAPI、Realtime Schema、Version Policy 和 Manifest。
- `system-tests/`：故障矩阵、HIL、长稳和发布验收。

## 阶段

### Phase 0 — Baseline 与 Contract

- [x] 统一 Monorepo 与 Git 根。
- [x] 冻结 RC3 参考资产和 SHA256。
- [x] 建立 Requirement Matrix、SITE Mapping、ICD Template、ADR 与偏离登记。
- [ ] PRD/SAD 技术路线批准。评审 checklist 见 `docs/governance/prd-sad-review-checklist.md`，批准记录模板见 `docs/governance/prd-sad-approval-record-template.md`；复选框仅在评审结论为 `Approved` 或 `Approved with Conditions` 且全部条件已关闭后才勾选。
- [ ] 现场 `SITE-001～016` 责任人、值与签署状态冻结。
- [ ] OpenAPI、Realtime、Snapshot/Stream handoff 和全部 Command payload 冻结。

### Phase 1 — Platform Skeleton

- [x] .NET 10 Solution 分层、Central Package Management、Lockfile 与 NuGet Audit。
- [x] Vue 3/TypeScript strict、Router、Pinia、SignalR、Zod、Vitest、Playwright 基线。
- [x] Identity + Anti-forgery + Permission、Bootstrap、Snapshot、SignalR 和首个 Command 垂片。
- [x] SqlSugar 显式 Migration、WAL、Command Inbox/Outbox、Single Writer 与测试。
- [x] 从运行中的 Server 导出 OpenAPI，并建立 Realtime JSON Schema/Contract Test；TypeScript 仍由 Zod 显式投影，自动 Client generation 待冻结后启用。
- [x] Updater 一次性管理员、双库显式 Migration、DataRoot 跨进程独占锁与 Server `ValidateOnly` 生产门禁。
- [ ] Data Protection Key/数据库目录的可执行 ACL 安装与启动校验。
- [x] Durable Outbox 投递/重试、ServerEpoch supersede、Accepted/Executing 启动恢复为 Unknown、内部 Outcome 背压与故障注入测试。
- [x] `dps.db`/`identity.db` Readiness 使用事务回滚写探针，磁盘只读或写权限丢失不得误报 Writable。
- [x] Realtime Outbox Delivery Health 纳入 Health/Bootstrap/Snapshot/Hub Gate，HMI 在恢复前保持 Stale。

### Phase 2 — Industrial Shell 与认证

- [x] Login、First Password Change 与 Logout 同源 Cookie/Anti-forgery UX。
- [x] Server-enforced Lock/Unlock、Identity lockout-aware 解锁与 High-risk Reauthentication 基础 UX/Policy。
- [x] `identity.db` 持久化 Session Authority、Cookie 每请求重验证、旧 Cookie 重放防护与 Runtime Hub 周期撤销。
- [x] Shell 全局状态、Recovery/Offline/VersionMismatch/Critical Alarm Banner 与工业组件测试。
- [x] Route/Query/Command → Permission → Risk → Mode/RuntimeState/Readiness Gate 机器矩阵、Server Pipeline 与前端 fail-closed 投影。

### Phase 3～7 — 业务与设备

- [ ] Read-only Overview/Alarm/Trace/Report/Audit/Observability。
  - [x] Command Audit History：`Audit.Read`、SqlSugar Server Pagination、敏感字段排除与 Vue 只读页。
  - [x] Runtime Observability：`Device.Read`、Runtime/Realtime/双库/进程资源只读诊断与敏感字段排除。
- [ ] Material、Capability、Recipe、ProductionPallet 与版本并发。
  - [x] Versioned Material：FinishedGoods/Packaging、Server Pagination、Code 唯一、Create/Edit、ExpectedVersion CAS、Command lifecycle 与 Capability fail-closed。
  - [ ] Packaging Capability、Material Import/Export、Reverse References、引用感知停用/删除策略。
- [ ] Logical Device、Diagnostics、Manual/Jog Watchdog。
  - [x] 设备通信平台（`implement-device-communication-platform` spec，13/13 Task 完成）：L1 强类型 Profile（GantryRobot/Conveyor/CodeReader/Scale.V1）、L2 Binding/Timing/台账契约与 JSON Schema（`contracts/device/`）、L3 Communication.Runtime（状态机/Connection Epoch/有界优先级队列/受控重连/在线重载滚动替换）、L4 三协议 Driver（OpcUa=OPCFoundation SDK、ModbusTcp=自实现 MBAP、CustomTcp=Codec 框架，技术选型见 `docs/adr/0008-device-communication-technology-choices.md`）、台账持久化与 `Device.Ledger*` Command 激活、写操作审计、`Domec.DPS.Simulation` 三协议模拟器；P0 验收：Protocol Switching 双向用例（应用层调用代码零修改）、故障注入矩阵可自动化子集（FT-006 更新）、性能基准（模拟器对端 RTT/DataAge/QueueDelay/Reconnect 分位数）。
  - [ ] Manual/Jog Watchdog、HIL/target hardware 与现场 `TODO_SITE_CONFIRMATION` 值签署。
- [ ] Versioned 1973×532 SVG 2D 和可选 Three.js 3D。
- [ ] Users/Roles/Settings/Calibration/Backup/Upgrade/Recovery。

### Phase 8 — 硬化与交付

- [ ] XSS/CSRF/Session/Permission/Storage/CSP 安全矩阵。
- [ ] SBOM、License、漏洞报告、Source Map 与同源网络审计。
- [ ] 性能、GPU/内存/连接泄漏和 8/24/72h 长稳。
- [ ] HIL、FAT、SAT、安全签署、客户验收和 Release Evidence。
- [x] Windows PowerShell 5.1/PowerShell 7 兼容构建脚本与 `productionCandidate=false` Engineering Smoke 发布链验证。

## 当前明确偏离

- `SEC-RISK-001`：隔离 LAN 内使用 HTTP，与原 HTTPS P0 冲突；不得宣称通过该安全门禁。
- `dps.db` 使用 SqlSugar，`identity.db` 使用 EF Core Identity；双库 Backup/Restore 与 Schema Manifest 必须原子编排或明确失败。
- 可用性为 Single-node High Reliability，不宣称跨主机 Active-Active。

## 当前工程证据（2026-08-15 设备通信平台）

- Backend：全量回归 14 个测试项目 630 通过 / 0 失败（含 `Domec.DPS.Communication.IntegrationTests` 11/11：Protocol Switching 双向、故障注入 7 场景、性能基准）；`dotnet build backend/DPS.slnx` 0 warning。
- Frontend：typecheck/ESLint/Stylelint/Prettier 全部通过；75 Unit/Component test（1 skipped 为既有计划项）+ 25 Integration test 通过；操作门矩阵前端投影与后端 `operation-gate-matrix.json` 深度一致（含 `DeviceLedgerList` 查询与 `Device.LedgerSave/Activate` 命令）。
- 性能基准（模拟器对端、Development 环境，非 target hardware 声明）：Write RTT P99 0.48ms、Invoke RTT P99 0.28ms、Read（快照读，无设备 I/O）P99 0ms、Observe DataAge P50 62.6ms（OPC UA 采样/发布间隔 100ms 主导）、QueueDelay 上界 P99 0ms/Max 13ms、Reconnect Duration P50 2.0s（生产默认退避节奏主导）。
- 修复记录：`DeviceRuntimeHost` 在线重载 WhenAll 自锁死（重载信号与 consumer 完成的因果倒置）与重载后 `DeviceStateStore` Epoch/Version 基线重置缺失（新会话更新被旧 Version 高水位拒绝）；前端操作门契约漂移（Device.Ledger 条目与 `Device.Configure` 权限补齐）。
- Production 边界：`Domec.DPS.Simulation` 不进 Production build（pack/build 脚本与 Architecture Test 双重约束）。

## 当前工程证据（2026-08-11）

- Backend：24 个项目可在锁定依赖模式还原；210 个 Unit/Integration/Architecture/Contract test 通过，0 warning。
- Frontend：60 个 Unit/Component test、25 个 Integration test 通过；typecheck、ESLint、Stylelint、Prettier 与 Development artifact scan 通过；1366×768/1920×1080 Light/Dark Edge 视觉检查 0 console error/warning。
- Release：`0.1.0-engineering-smoke-durable-outcomes` 已验证 HMI/Server/Updater/KioskLauncher、397 项 SHA256 manifest、ReleaseId/ContractVersion/ArtifactClass 一致性与 `dist → wwwroot` 映射；`productionCandidate=false`。
- Reference：RC3 69 文件、11,084,672 bytes 与源目录 SHA256 比对通过。

这些证据只证明当前工程 baseline 可复现，不替代真实 Hub/Kestrel 竞态、磁盘只读/磁盘满、会话主动撤销、ACL、HIL/FAT/SAT 或现场签署。

## Phase 0 Exit Review

与 [Phase 0 Requirement Traceability Matrix §7](../traceability/phase-0-requirement-matrix.md) 和 [Phase 0 偏离登记与门禁 §4](../governance/phase-0-deviations-and-gates.md) 保持同步。

- [ ] PRD/SAD 正式批准。评审 checklist 见 `docs/governance/prd-sad-review-checklist.md`，批准记录模板见 `docs/governance/prd-sad-approval-record-template.md`；复选框仅在评审结论为 `Approved` 或 `Approved with Conditions` 且全部条件已关闭后才勾选。
- [x] Contract Manifest 提升到 candidate（待 PRD/SAD 批准后提升到 2.0.0）。
- [ ] OpenAPI、Realtime Schema、Error/Command/Event Catalog 完整。当前 OpenAPI 可从运行中 Server 导出，Realtime JSON Schema/Contract Test 已建立；TypeScript 仍由 Zod 显式投影，自动 Client generation 待冻结后启用。
- [ ] Snapshot/SignalR 无缺口方案经 PoC 验证。测试见 `SnapshotGapTests.cs`（gap/epoch/reconnect/race 场景）；PoC 与 target hardware 验证仍待完成。
- [x] 双库 Schema/Migration/Backup/Restore 设计与测试计划批准。Backup/Restore 已实现并测试：`BackupManifestGeneratorTests`、`RestoreValidator`、`system-tests/backup-restore/Run-BackupRestoreDrill.ps1`；PLC/设备权威状态校验仍为 `TODO_SITE_CONFIRMATION`。
- [ ] `SEC-RISK-001` 获站点具名风险签署，或恢复 HTTPS 基线。签署模板见 `docs/governance/sec-risk-001-sign-off-template.md`；补偿控制证据见 `docs/governance/sec-risk-001-compensating-controls.md`。
- [ ] SITE Owner 与 ICD 模板得到责任方确认；实现所需值已签署。ICD 模板见 `docs/icd/site-contract-icd-template.md`；Owner 指派状态见 `docs/traceability/site-owner-tracking.md`。
- [ ] Availability Claim 与 RTO/RPO/SLO 冻结。签署模板见 `docs/governance/availability-claim-template.md`；所有未签署值保持 `TODO_SITE_CONFIRMATION`。
- [x] 每个 P0 Requirement 有独立 Test Case/Evidence ID，而非只停留在本矩阵的范围行。追踪矩阵已更新（`docs/traceability/phase-0-requirement-matrix.md` §3、§4）。

## 完成定义

只有所有适用 P0 Requirement 均有代码、自动化/HIL/FAT/SAT 证据，现场 Contract 已签署，生产构建无 Simulator/CDN/秘密且发布门禁全部通过，才可将目标标记为完成。Phase 0 Draft 状态或 HTTP 安全偏离未关闭时不得称为 Production Candidate。
