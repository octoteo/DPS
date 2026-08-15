# DPS Phase 0 Requirement Traceability Matrix

- 文档状态：Draft / Planning Traceability（Test Case/Evidence ID 列已补充）
- 日期：2026-08-14
- 业务基线：PRD `v2.0.0-DRAFT`
- 架构基线：SAD `v2.0.0-DRAFT`
- Device 语义输入：`dps-device-communication-architecture-v1.0.md`

> 本矩阵证明"需求已有计划落点"，不证明需求已实现、测试通过或评审批准。只有实际代码、自动化报告、HIL/FAT/SAT 和签署证据可以将状态改为 Verified/Accepted。
>
> **Test Case/Evidence ID 列说明（2026-08-14）：** 本列引用本 spec 实施中已创建的自动化测试与证据工件。`FT-*` 引用 `system-tests/crash-point/` 故障注入脚本；`system-tests/long-run/` 引用长稳测试框架；`.cs` 文件引用 `backend/tests/` 下对应测试类。引用仅证明测试工件存在，不证明现场 HIL/FAT/SAT 已通过；`SITE Blocked` 项的现场证据仍需签署后才能升级状态。

## 1. 状态定义

| 状态 | 含义 |
| --- | --- |
| `Draft Trace` | 已识别模块与测试落点，Contract/实现尚未冻结。 |
| `Contract Freeze Required` | 进入实现前必须冻结 DTO、状态机、错误码或 Endpoint。 |
| `SITE Blocked` | 依赖未签署现场事实，只能实现 Unconfigured/Simulation/Fault 分支。 |
| `Deviation Open` | 存在与 PRD/SAD 的显式偏离，必须满足偏离门禁。 |
| `Implemented` | 有代码但验证证据尚不足。 |
| `Verified` | 代码与适用自动化证据通过。 |
| `Accepted` | 完成所需评审/现场签署；不得由开发人员单方面标记。 |

## 2. Phase 0 Freeze Items

| Freeze ID | 冻结内容 | Authority / 输入 | 产物 | Verification | 当前状态 |
| --- | --- | --- | --- | --- | --- |
| `P0F-001` | PRD/SAD 状态、文档优先级和冲突规则 | PRD 1/44、SAD 1/40 | 批准记录、版本化基线清单 | 文档 Review | `Draft Trace` |
| `P0F-002` | API/Realtime/Command/Problem Details Contract | PRD 29、SAD 10/37 | `contracts/` Manifest、OpenAPI、Realtime Schema | Contract Diff/Test | `Contract Freeze Required` |
| `P0F-003` | ReleaseId、ContractVersion、双 SchemaVersion 兼容策略 | TECH-006、UPD-004/006 | Contract Versioning Policy、Release Manifest | Version Mismatch / Upgrade Test | `Contract Freeze Required` |
| `P0F-004` | Snapshot 与 SignalR 无缺口衔接 | RTM-002/003/005、SAD 10.6 | Buffer 或 Replay ADR/Schema | Gap/Epoch/Race Integration Test | `Contract Freeze Required` |
| `P0F-005` | Application/Transport Command 状态分层 | PRD 22/29、Device 33/34 | Command State Catalog | State Transition Contract Test | `Contract Freeze Required` |
| `P0F-006` | Logical Device、Quality、Freshness、Error 与 Config Revision | PRD 16～18、Device 5～55 | Device Contract/Schema | Binding/Quality/Protocol Contract Test | `Contract Freeze Required` |
| `P0F-007` | Permission、默认角色、Risk Level、再认证和 Mode Gate | PRD 5/30、SAD 22/36 | `contracts/operation-gate-matrix.json`、Permission Catalog、Server `CommandGateEvaluator` | `SecurityMatrixTests`、`PermissionBypassTests`、`StorageSecurityTests`；C#/TypeScript Matrix Parity、Direct API Authorization/Reauth/Reason/Version Test | `Implemented; Candidate Freeze` |
| `P0F-008` | `dps.db` SqlSugar + `identity.db` EF Identity 边界 | ADR-0002、SAD 20/22/25 | 双库 Schema/Migration/Backup Contract | Persistence/Restore Integration | `Deviation Open` |
| `P0F-008A` | 双库 Writable Readiness 与只读故障检测 | PRD NFR-REL/OPS、SAD 20/27 | 回滚写探针、BusyTimeout、Health/Bootstrap | `SqliteLockContentionTests`、`SchemaMismatchTests`、`BackupManifestGeneratorTests`；ReadOnly File Injection、Schema History 不变性；`system-tests/backup-restore/Run-BackupRestoreDrill.ps1` | `Implemented / Backup Drill Implemented` |
| `P0F-009` | LAN HTTP 风险、补偿控制和 HTTPS 迁移能力 | SEC-011、TECH-005/009、ADR-0003 | `SEC-RISK-001` 签署与证据 | Security/Network Gate | `Deviation Open` |
| `P0F-010` | SITE Canonical ID、Owner、ICD 与签署流程 | PRD 38、SAD 33 | SITE Mapping、ICD Template、Site Contract | Document/Hash/Signature Audit | `SITE Blocked` |
| `P0F-011` | Availability Claim、单节点边界、RTO/RPO/SLO | SAD ADR-003、NFR-REL/STAB | Availability/Recovery Plan | `system-tests/crash-point/FT-003~008`、`system-tests/long-run/`；Kill/Restart/Power-loss/Long-run；签署模板见 `docs/governance/availability-claim-template.md` | `Availability Template Established (pending sign-off)` |
| `P0F-012` | Requirement → Module → Contract → Test → Evidence | PRD 39/40、SAD 35/39 | 本矩阵及 Test Manifest | Traceability Audit | `Draft Trace` |

## 3. Functional / Contract Traceability

| Requirement | PRD | SAD | Backend / Frontend Module | Public Contract / Persistence | Planned Verification | Test Case / Evidence ID | 当前状态 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Product Boundary / Core Principles | 1～5 | 1～8 | Domain、Application、Runtime、Server、frontend stores/api | Fact-source rules、OperatingMode、RuntimeState | `ARCH-BOUNDARY-001` dependency test；architecture review | `ARCH-BOUNDARY-001` dependency test | `Draft Trace` |
| `MAT-001～006,010` P0 | 6 | 11、20 | Domain.Material、Application.Material、Persistence.SqlSugar、Material UI | Material DTO/Command、MaterialCode unique、Version/Audit | `UT-MAT-*`、`IT-MAT-DB-*`、`E2E-MAT-*` | `UT-MAT-*`、`IT-MAT-DB-*`、`E2E-MAT-*` | `Contract Freeze Required` |
| `CAP-001～007` P0 | 7 | 17、20 | Domain.Capability、Application.Capability、Persistence.SqlSugar、Runtime、Capability UI | Draft/Active/Superseded、DimensionPolicy、Operational subset、Material eligibility、Impact availability | `PackagingCapabilityProfileTests`、`SqlSugarCapabilityRepositoryTests`、`CapabilityApiTests`、`capabilities-view.spec.ts` | `PackagingCapabilityProfileTests`、`SqlSugarCapabilityRepositoryTests`、`CapabilityApiTests`、`capabilities-view.spec.ts` | `CAP-001～005 Implemented / SITE-007 blocks activation; CAP-006～007 pending Recipe/Pallet slices` |
| `PAL-001～007` P0 | 8 | 15、20 | Domain.Pallet、Application.Pallet、Runtime、Persistence、Pallet UI | PalletType、PalletStation、ProductionPallet、ExpectedVersion | `UT-PAL-*`、`IT-PAL-TX-*`、`E2E-PAL-*` | `UT-PAL-*`、`IT-PAL-TX-*`、`E2E-PAL-*`（HIL pending） | `SITE Blocked` |
| `RCP-001～006,008～012,015～016` P0 | 9 | 16、17、20 | Domain.Recipe、Application.Recipe、Persistence、Recipe Editor | Recipe lifecycle、immutable RecipeVersion、Layer/Weight snapshots、Publish Command | `UT-RCP-*`、`IT-RCP-PUBLISH-*`、`E2E-RCP-*` | `UT-RCP-*`、`IT-RCP-PUBLISH-*`、`E2E-RCP-*`（HIL pending） | `SITE Blocked` |
| `BAT-001～003` P0 | 10 | 11、20 | Domain.Batch、Application.Batch、Persistence、Batch UI | Batch lifecycle、FinishedMaterial match、Version | `UT-BAT-*`、`IT-BAT-*`、`E2E-BAT-*` | `UT-BAT-*`、`IT-BAT-*`、`E2E-BAT-*` | `Contract Freeze Required` |
| `INS-001～007,009～010` P0 | 11 | 12、20、21 | Domain.Inspection、Application.Inspection、Runtime、Communication、Persistence | S1 ReqSeq、CAM/Scale values、WeightPolicy、Decision、PhysicalAck | `UT-S1-*`、`CT-S1-ICD-*`、`IT-S1-TXA-TXB-*`、HIL | `UT-S1-*`、`CT-S1-ICD-*`、`IT-S1-TXA-TXB-*`（HIL pending） | `SITE Blocked` |
| `RTE-001～007` P0 | 12 | 13、20、21 | Domain.Routing、Application.Routing、Runtime、Communication、Persistence | S2 ReqSeq、RouteDomain、Reason、PhysicalAck | `UT-S2-*`、`CT-S2-ICD-*`、`IT-S2-TXA-TXB-*`、HIL | `UT-S2-*`、`CT-S2-ICD-*`、`IT-S2-TXA-TXB-*`（HIL pending） | `SITE Blocked` |
| `PLZ-001～008`, `ROB-001～004` P0 | 13～14 | 14～15、20～21 | Domain.Palletizing、Application.Palletizing、Runtime、Communication、Persistence | Pick ReqSeq、RobotTask、Pallet/Layer/BoxIndex/XYZR、CommandId/DoneSeq | `UT-PLZ-*`、`CT-ROBOT-ICD-*`、`IT-PLZ-TXB-*`、HIL/FAT | `UT-PLZ-*`、`CT-ROBOT-ICD-*`、`IT-PLZ-TXB-*`（HIL/FAT pending） | `SITE Blocked` |
| Box Identity / Barcode | 15 | 11.3、12～14 | Domain.BoxFlow、Application.MaterialResolver、Runtime、Persistence | BoxFlowId、TrackingId、Barcode Mapping、IdentityUncertain | `UT-IDENTITY-RESOLVE-*`、`IT-BOXFLOW-*`、HIL | `UT-IDENTITY-RESOLVE-*`、`IT-BOXFLOW-*`（HIL pending） | `SITE Blocked` |
| PLC OPC UA Contract | 16 | 18、21、29 | Communication.Abstractions、Communication.OpcUa、Runtime | LogicalPoint/Operation、NodeId Binding、Quality/Timestamp、Req/Result/Done | `CT-OPCUA-*`、certificate/reconnect tests、HIL | `Domec.DPS.Communication.OpcUa.Tests`（连接/证书拒绝/订阅/Read/Write/Reconnect/Session 重建）、`ProtocolSwitchingTests`（CustomTcp↔OpcUa 在线切换）、`PerformanceBenchmarkTests`（DataAge/Reconnect 分位数）（HIL pending） | `SITE Blocked` |
| `TCP-001～006` P0 | 17 | 19、21、29 | Communication.Abstractions、Communication.Tcp、Runtime、Diagnostics | DeviceProfile、Codec、Framing、Quality/Freshness、Raw Diagnostic DTO | `UT-CODEC-*`、`CT-TCP-*`、fault injection/HIL | `Domec.DPS.Communication.Tcp.Tests`（UT-CODEC/Framing/请求关联）、`Domec.DPS.Communication.Modbus.Tests`（MBAP/ValueCodec/ReadPlanner）、`FaultInjectionMatrixTests`（粘包/半包/非法帧/延迟孤儿/重复响应/断连重连/Modbus 超时与异常码）、`ProtocolSwitchingTests`（ModbusTcp↔CustomTcp）（HIL pending） | `SITE Blocked` |
| Device Diagnostics | 18 | 18～19、24 | Communication.*、Infrastructure.Diagnostics、Server、Device UI | DeviceHealth、ProtocolStatus、ConnectionEpoch、metrics | `IT-DEVICE-HEALTH-*`、component/E2E diagnostics | `DeviceRuntimeHealthCheck`（tags: operational，每设备 RuntimeState/Epoch/QueueDepth/LastError）、`Communication.Runtime.Tests`（状态机全转移/Epoch 污染防护/队列饱和背压）、`FaultInjectionMatrixTests.FT_宿主停止重启` | `Contract Freeze Required` |
| `UI2D-001～007` P0 | 19 | 23 | Contracts.ReadModel、Server Snapshot、frontend layout-model/2D | stable ObjectId、PlantLayoutDefinition、Runtime Overlay | `CT-LAYOUT-*`、visual/E2E、coordinate boundary review | `CT-LAYOUT-*`、visual/E2E（coordinate boundary review pending） | `SITE Blocked` |
| `UI3D-001～004,006` P0 | 20 | 23、26 | frontend 3D lazy module、Contracts.ReadModel | no production fact/command dependency | no-WebGL fallback、bundle scan、GPU/resource test | bundle scan、no-WebGL fallback test | `Draft Trace` |
| Alarm / Trace / Audit | 21 | 20、24 | Domain/Applications、Persistence、Server、frontend modules | Alarm/Event/Trace/Audit DTO、pagination | `UT-ALARM-*`、`IT-TRACE-AUDIT-*`、E2E/pagination | `UT-ALARM-*`、`IT-TRACE-AUDIT-*`、`PaginationPerformanceTests` | `Contract Freeze Required` |
| Command State Machines | 22、29 | 8、10、20～21、37 | Domain.Command、Application Pipeline、Runtime、Persistence、Server、frontend Command Client | CommandRequest/Receipt/Projection、Problem Details | `CT-CMD-STATE-*`、duplicate ×100、crash matrix | `CT-CMD-STATE-*`、`FT-003~008`（crash-point）、`BackpressureBenchmarkTests`、`OutcomePersistenceUnderSaturationTests` | `Contract Freeze Required` |
| Data Ownership / Consistency | 23 | 11、20、38 | Domain、Runtime、Persistence.SqlSugar | versions、unique constraints、Tx A/Tx B、immutable facts | `UT-INVARIANT-*`、`IT-DB-CONSTRAINT-*`、kill tests | `UT-INVARIANT-*`、`IT-DB-CONSTRAINT-*`、`SqliteLockContentionTests`、`SchemaMismatchTests` | `Contract Freeze Required` |
| Recipe Editor / Capability UI | 24～25 | 9、16～17 | Application Query/Command、Server、frontend recipe/capability | validation result、derived totals、disabledReason | component/E2E/visual + server bypass tests | component/E2E/visual、`PermissionBypassTests`（HIL pending） | `SITE Blocked` |
| `TECH-001～007,009～010` P0 | 27 | 6～10、22～23、28 | Server、Runtime、Contracts、KioskLauncher、frontend build | Windows Service、same-origin static assets、ReleaseId、Bootstrap/Snapshot | publish/offline/network/kill/version/dependency tests | `FT-003~008`（crash-point）、`system-tests/long-run/`、publish/offline/version/dependency tests | `Deviation Open` |
| `HMI-001～012,015～016` P0 | 28 | 9～10、22～23、26 | frontend shell/api/realtime/stores/components、Server | Bootstrap/Snapshot/Realtime、disabledReason、pagination | component/E2E/visual/storage/network audit | component/E2E/visual/storage/network audit | `Contract Freeze Required` |
| `API-001～008` P0 | 29 | 10、22、37 | Contracts、Application Pipeline、Server、frontend generated client | API v1、Command、Problem Details、ExpectedVersion、Anti-forgery | OpenAPI snapshot、Contract/authorization/idempotency tests | OpenAPI snapshot、`BackpressureBenchmarkTests`、`SecurityMatrixTests`、`PermissionBypassTests` | `Contract Freeze Required` |
| `RTM-001～005` P0 | 29 | 10 | Contracts、Runtime Projection、Server Hub、frontend realtime | RealtimeEnvelope、Event Catalog、ServerEpoch/SnapshotVersion/StreamSeq | `CT-RTM-*`、gap/epoch/reconnect/race tests | `CT-RTM-*`、`OutboxThroughputProfilingTests`、`OutboxHealthGateTests`、gap/epoch/reconnect/race tests | `Contract Freeze Required` |
| `SEC-001～014` P0 | 30 | 22、28 | Identity、Application Authorization、Server、Updater、frontend auth | Cookie、Anti-forgery、Permission、Reauth、SecurityAudit、CSP | auth/security/XSS/CSRF/session/ACL/network tests | `SecurityMatrixTests`、`PermissionBypassTests`、`StorageSecurityTests` | `Deviation Open` |
| `REC-001～009` P0 | 31 | 20～21、27、29 | Runtime.Recovery、Application.Recovery、Persistence、Communication、Recovery UI | ReconciliationCase、Recovery Action、Ready states | crash-point matrix、device/DB conflict、Recovery E2E/HIL | `FT-003~008`（crash-point）、device/DB conflict tests（Recovery E2E/HIL pending） | `SITE Blocked` |
| `BAK-001～004` P0 | 32 | 25、28 | Application.Backup、Persistence.SqlSugar、Identity、Infrastructure、Updater | dual-DB Backup Manifest/Hash/Schema/ReleaseId | online backup/integrity/tamper/restore tests | `BackupManifestGeneratorTests`、`system-tests/backup-restore/Run-BackupRestoreDrill.ps1` | `Deviation Open` |
| `UPD-001～007` P0 | 32 | 25、28 | Updater、Server、Persistence、Identity、frontend cache behavior | signed package、Release Manifest、Schema compatibility | wrong-signature/migration-failure/rollback/cache E2E | `FT-008`（upgrade interruption）、`SchemaMismatchTests`、wrong-signature/migration-failure/rollback/cache E2E | `Contract Freeze Required` |
| `MIG-UI-001～005` P0 | 34 | 23、29～30 | frontend modules/simulator、Server production configuration | Simulator exclusion、layout/coordinate contracts | production artifact scan、determinism/2D fallback tests | production artifact scan、determinism/2D fallback tests | `Draft Trace` |
| `MIG-DATA-001～006` P0 | 35 | 20、25、30、38 | Application.Migration、Persistence.SqlSugar、Identity、Updater | Migration Report、Dry Run、NeedsMapping、content hash | migration/rollback/ambiguous-data/in-flight recovery tests | `SchemaMismatchTests`、migration/rollback/ambiguous-data tests（in-flight recovery pending） | `SITE Blocked` |

## 4. Non-functional Traceability

| Requirement | Backend / Platform Design | Verification Evidence | Test Case / Evidence ID | 当前状态 |
| --- | --- | --- | --- | --- |
| `NFR-PERF-001～004` | Single Writer short transaction、I/O Worker、分页、bounded Channel | target hardware P50/P95/P99、queue/SQLite/network profiling | `PaginationPerformanceTests`、`BackpressureBenchmarkTests`、`OutboxThroughputProfilingTests`、`PerformanceBenchmarkTests`（设备 Read/Write/Invoke RTT、Observe DataAge、QueueDelay、Reconnect Duration 分位数，模拟器对端）（target hardware pending） | `SITE Blocked` |
| `NFR-RES-001～002` | bounded queues、backpressure、resource ownership/disposal | 8/24/72h CPU/Memory/Handle/WebSocket/GPU curves | `system-tests/long-run/`（8/24/72h target-machine report pending） | `SITE Blocked` |
| `NFR-REL-001～005` | Inbox/Outbox、CommandId/Seq unique、Tx A/Tx B、Recovery、DB fail closed | duplicate ×100、crash matrix、disk-full/corruption suspicion | `FT-003~008`（crash-point）、`SqliteLockContentionTests`、`SchemaMismatchTests`、`OutcomePersistenceUnderSaturationTests`、`OutboxHealthGateTests` | `Contract Freeze Required` |
| `NFR-STAB-001` | Windows Service Recovery、HostedService lifecycle、Kiosk isolation | staged 8/24/72h target-machine report | `system-tests/long-run/`（staged 8/24/72h target-machine report pending） | `SITE Blocked` |
| `NFR-SEC-001～003` | Identity、RBAC、Cookie/CSRF/CSP、ACL、SBOM/signing | security suite、storage scan、SBOM/license/vulnerability evidence | `SecurityMatrixTests`、`PermissionBypassTests`、`StorageSecurityTests`（SBOM/license/vulnerability pending） | `Deviation Open` |
| `NFR-SAFE-001～002` | DPS non-safety boundary、Bad/Unknown/Stale fail closed | safety responsibility sign-off、PLC/software negative HIL | safety responsibility sign-off、PLC/software negative HIL（pending） | `SITE Blocked` |
| `NFR-UX-001～003` | industrial shell、touch targets、numeric keypad、status redundancy | visual matrix、touch target-machine/operator tasks | visual matrix、touch target-machine/operator tasks（pending） | `Draft Trace` |
| `NFR-OBS-001～002` | TraceId/CorrelationId/BoxFlowId/ReqSeq/CommandId/DoneSeq、DeviceHealth | support bundle drill、cross-layer trace query、quality fault tests | support bundle drill、cross-layer trace query、quality fault tests | `Contract Freeze Required` |
| `NFR-MNT-001～002` | versioned config、diagnostics while OperationalReady=false | config replacement/rollback、PLC-offline startup E2E | config replacement/rollback、PLC-offline startup E2E（pending） | `SITE Blocked` |
| `NFR-COMP-001～002` | Windows/Edge compatibility matrix、controlled browser updates | target OS/browser install and regression report | target OS/browser install and regression report（pending） | `SITE Blocked` |
| `NFR-DATA-001` | dual schema/migration/backup/retention | restore drill、retention/archival test、schema audit | `BackupManifestGeneratorTests`、`system-tests/backup-restore/Run-BackupRestoreDrill.ps1`（retention/archival pending） | `Deviation Open` |

## 5. Permission Traceability

Atomic Permission Catalog 的 Draft 候选：

```text
Production.Read / Production.Control
Material.Read / Material.Edit
Recipe.Read / Recipe.Edit / Recipe.Publish
Pallet.Read / Pallet.Change
Batch.Read / Batch.Edit
Device.Read / Device.Debug / Device.Control
Calibration.Read / Calibration.Edit
Alarm.Read / Alarm.Acknowledge / Alarm.Reset
Trace.Read / Trace.Export
Report.Read / Report.Export
Audit.Read
System.Read / System.Configure
User.Manage / Role.Manage
Capability.Activate
Backup.Create / Backup.Restore
Upgrade.Install / Upgrade.Rollback
Recovery.Resolve
```

Phase 0 必须补充每个 Route/Query/Command 的 Permission、Risk Level、Reauthentication、OperatingMode、Quality/Freshness 和 State Gate；默认角色只是 Permission Set，不进入 Domain 业务分支。

## 6. First Vertical Slice Evidence Plan

| Slice | 覆盖 Requirement | 必需端到端证据 | Gate |
| --- | --- | --- | --- |
| Identity → Bootstrap → Snapshot → Live | TECH-006/007、HMI-005/015/016、API、RTM、SEC | Cookie/CSRF、Bootstrap、Snapshot、Hub 连续流、gap/epoch/resync、VersionMismatch | P0F-002/003/004/007 |
| Server-enforced Lock → Password Unlock → Live | SEC-003/004/013、SAD 22.1、HMI-008/015 | Cookie locked claim、permission/Snapshot/Hub block、Identity lockout、authoritative Bootstrap、recent reauth expiry | P0F-002/007 |
| Persisted Session → Revoke/Expiry/Permission Downgrade | SEC-004/005/013、SAD 22.1/22.2 | `identity.db.sessions`、Cookie validation、SecurityStamp、Hub revalidation、restart/replay | P0F-002/007/008 |
| Command Queue Saturation → Outcome Persistence | API-001/005、NFR-REL-001、SAD 20/21 | ADR-0007、bounded execution backpressure、Outcome direct consistency gate、retry without re-execution | P0F-001/004/006 |
| Command Audit History | HMI-011、API-003/004/006、SEC-014 | `Audit.Read`、Server pagination、sanitized list DTO、SqlSugar ordering index、API/Contract/Component tests | P0F-002/007/008 |
| Runtime Observability | NFR-OBS-001/002、NFR-MNT-002、REC-009 | `Device.Read`、Runtime cursor、Realtime delivery、双库 writable/schema、进程资源、sanitized Contract | P0F-002/003/008 |
| Versioned Material | MAT-001～005/010、API-001/002/004～006 | Active；create/query/edit、stale version 409、unique code、Command audit/lifecycle、Capability fail-closed；MAT-006 Capability validation 仍待后续垂片 | P0F-002/008 |
| Capability Activate + Recipe Publish | CAP/RCP P0、SEC-004 | Manual/permission/reauth/reason、immutable publish、NeedsRevalidation | P0F-005/007/010 |
| Command + Deterministic Simulator | API/RTM、MIG-UI-004/005、NFR-REL | 202→lifecycle、duplicate/mismatch、Stale block、production exclusion | P0F-002/004/005/006 |
| Outbox Delivery Ready → Hub Gate → HMI Stale/Recovery | RTM-001～007、HMI-015/016、NFR-REL/OBS | delivery health、Bootstrap/Snapshot、Hub authorization/reaper、bounded retry | P0F-003/004/008A |
| S1 Exactly-once | INS、TCP、REC、NFR-REL/OBS | ReqSeq dedup、quality/freshness、Tx A/outbox/ack/Tx B、crash recovery | P0F-006/008/010/011 |

## 7. Phase 0 Exit Review

- [ ] PRD/SAD 正式批准。评审 checklist 见 `docs/governance/prd-sad-review-checklist.md`，批准记录模板见 `docs/governance/prd-sad-approval-record-template.md`；复选框仅在评审结论为 `Approved` 或 `Approved with Conditions` 且全部条件已关闭后才勾选。
- [x] Contract Manifest 提升到 candidate（待 PRD/SAD 批准后提升到 2.0.0）。
- [ ] OpenAPI、Realtime Schema、Error/Command/Event Catalog 完整。当前 OpenAPI 可从运行中 Server 导出，Realtime JSON Schema/Contract Test 已建立；TypeScript 仍由 Zod 显式投影，自动 Client generation 待冻结后启用。
- [ ] Snapshot/SignalR 无缺口方案经 PoC 验证。测试见 `SnapshotGapTests.cs`（gap/epoch/reconnect/race 场景）；PoC 与 target hardware 验证仍待完成。
- [x] 双库 Schema/Migration/Backup/Restore 设计与测试计划批准。Backup/Restore 已实现并测试：`BackupManifestGeneratorTests`、`RestoreValidator`、`system-tests/backup-restore/Run-BackupRestoreDrill.ps1`；PLC/设备权威状态校验仍为 `TODO_SITE_CONFIRMATION`。
- [ ] `SEC-RISK-001` 获站点具名风险签署，或恢复 HTTPS 基线。签署模板见 `docs/governance/sec-risk-001-sign-off-template.md`；补偿控制证据见 `docs/governance/sec-risk-001-compensating-controls.md`。
- [ ] SITE Owner 与 ICD 模板得到责任方确认；实现所需值已签署。ICD 模板见 `docs/icd/site-contract-icd-template.md`；Owner 指派状态见 `docs/traceability/site-owner-tracking.md`。
- [ ] Availability Claim 与 RTO/RPO/SLO 冻结。签署模板见 `docs/governance/availability-claim-template.md`；所有未签署值保持 `TODO_SITE_CONFIRMATION`。
- [x] 每个 P0 Requirement 有独立 Test Case/Evidence ID，而非只停留在本矩阵的范围行。追踪矩阵已更新（本文件 §3、§4）。
