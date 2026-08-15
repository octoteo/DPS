# DPS Availability Claim 签署模板

- 文档状态：Draft / Awaiting Site Sign-off
- 关联 ADR：[ADR-0004 首版可用性范围](../adr/0004-availability-profile.md)
- 关联偏离：[Phase 0 偏离登记与门禁 §1 `HA-SCOPE-001`](./phase-0-deviations-and-gates.md)
- 关联矩阵：[Phase 0 Requirement Traceability Matrix `P0F-011`](../traceability/phase-0-requirement-matrix.md)
- 关联故障矩阵：[system-tests/fault-matrix.md](../../system-tests/fault-matrix.md)
- 默认占位符：`TODO_SITE_CONFIRMATION`
- 日期：2026-08-14

> 本模板仅提供 Availability Claim 签署字段结构与填写说明。任何指标在站点具名签署完成前必须保持 `TODO_SITE_CONFIRMATION`，不得写入演示值、RC3 占位或未经现场确认的数值。本模板推动签署流程，但不实际签署任何值。

## 1. 架构边界声明

DPS 首版可用性目标定义为 **Single-node High Reliability**，依据 [ADR-0004](../adr/0004-availability-profile.md)。

### 1.1 可宣称能力

- Windows Service 自动恢复（崩溃后按签署的退避策略重启）。
- SQLite WAL 模式、短事务、Single Writer、Inbox/Outbox、幂等 Command。
- Snapshot 重建、PLC/设备对账和可验证 Backup/Restore。
- HMI/Edge 故障与 Server 进程崩溃可隔离或恢复。

### 1.2 不宣称能力

DPS 首版**不宣称跨主机 Active-Active High Availability**。仅启动第二个 Server 进程不构成 HA，反而可能造成双写和重复机械动作。跨主机 HA 需另立架构版本，前置条件见 [ADR-0004](../adr/0004-availability-profile.md)。

### 1.3 主机级单点

以下为不可消除的主机级单点，签署方必须确认已阅读并理解：

| 单点 | 说明 | 缓解机制 |
| --- | --- | --- |
| SQLite 单写者 | 生产事实写入依赖单一 SQLite 文件的单写者锁 | WAL、短事务、BusyTimeout、Single Writer 串行化 |
| 单 Server 进程 | DPS Runtime、Hub、Pipeline 运行在单一 Windows Service 进程 | Windows Service Recovery、ReconciliationCase 收敛 |
| 设备独占 Session | PLC/设备在同一时间只接受一个 DPS 控制者 | Recovery 对账、ReqSeq/DoneSeq 幂等、Recovery Action Matrix |

整机、磁盘和站点级故障需要运维恢复，不在 Single-node High Reliability 范围内。

## 2. 待签署指标

以下 8 项指标在 Production Release 前必须完成站点具名签署。所有未签署值使用 `TODO_SITE_CONFIRMATION`。

| 指标 | 定义 | 建议值 | 签署值 |
| --- | --- | --- | --- |
| RTO | 从故障到恢复生产的最长时间 | ≤ 15 分钟 | `TODO_SITE_CONFIRMATION` |
| RPO | 可接受的最大数据损失窗口 | 由 WAL checkpoint + Outbox 周期决定 | `TODO_SITE_CONFIRMATION` |
| UPS 保持时间 | 断电后系统能优雅关闭的最短时间 | ≥ 5 分钟 | `TODO_SITE_CONFIRMATION` |
| Service Recovery 次数 | Windows Service 崩溃后自动重启次数 | 3 次 | `TODO_SITE_CONFIRMATION` |
| Service Recovery 退避 | 重启间隔 | 30s/60s/120s | `TODO_SITE_CONFIRMATION` |
| Backup 周期 | 全量备份频率 | 每日 | `TODO_SITE_CONFIRMATION` |
| 异机副本 | 备份副本保留位置和数量 | ≥ 1 份异机 | `TODO_SITE_CONFIRMATION` |
| 恢复演练频率 | Backup/Restore 演练频率 | 每季度 | `TODO_SITE_CONFIRMATION` |

### 2.1 指标填写说明

- `建议值` 仅供讨论，不构成承诺；签署方可在评审会议中调整。
- `签署值` 必须在签署会议中由 `RiskOwner` 与 `Approver` 共同确认后填写，不得由开发人员单方面写入。
- RPO 建议值依据 WAL checkpoint 间隔与 Outbox 投递周期；实际值需结合现场 SQLite 配置和 Outbox health gate 表现确认。
- UPS 保持时间需与现场 UPS 硬件规格和 Windows 关机策略匹配，软件层只负责优雅关闭，不保证断电后数据完整。
- Service Recovery 次数与退避必须与 Windows Service `sc.exe failure` 配置一致，并在部署 Runbook 中记录。

## 3. 故障恢复能力矩阵

| 故障类型 | 恢复机制 | 验证证据 | 状态 |
| --- | --- | --- | --- |
| 进程崩溃 | Recovery Service + Unknown 收敛 | `FT-003`（`system-tests/crash-point/FT-003-server-kill.ps1`） | Automated |
| SQLite 只读 | `OperationalReady=false` | `FT-004`（`system-tests/crash-point/FT-004-sqlite-readonly.ps1`） | Automated |
| SignalR 断线 | Bootstrap/Snapshot 重建 | `FT-002`（Unit/integration baseline） | Baseline |
| 设备超时 | TimedOut/Unknown outcome | `FT-006`（`system-tests/crash-point/FT-006-device-timeout.ps1`） | Script (pending HIL) |
| 磁盘满 | `OperationalReady=false` | `FT-004`（`system-tests/crash-point/FT-004-sqlite-readonly.ps1`） | Automated |
| 断电 | UPS + Recovery | `TODO`（需现场 UPS 证据与断电演练） | SITE Blocked |
| 双库损坏 | Backup/Restore 演练 | `BackupManifestGeneratorTests`、`system-tests/backup-restore/Run-BackupRestoreDrill.ps1` | Implemented |

### 3.1 矩阵状态说明

- `Automated`：故障注入脚本已实现且可在 CI/受控环境运行；target hardware 验证仍建议在 FAT/SAT 补充。
- `Baseline`：Unit/Integration 层已有覆盖，端到端 E2E 或 target hardware 验证待补强。
- `Script (pending HIL)`：脚本已实现，但设备侧行为需要真实 PLC/设备 HIL 证据。
- `SITE Blocked`：依赖现场硬件（UPS、断电演练）和签署，软件层无法独立验证。
- `Implemented`：实现与自动化测试已就绪，恢复演练需按签署频率定期执行。

## 4. 签署字段

以下字段在 Production Release 前必须填写，不能保留空白批准。所有未签署值使用 `TODO_SITE_CONFIRMATION`。

```text
SiteId: TODO_SITE_CONFIRMATION
RiskOwner: TODO_SITE_CONFIRMATION
Approver: TODO_SITE_CONFIRMATION
EffectiveDate: TODO_SITE_CONFIRMATION
ExpiryDate: TODO_SITE_CONFIRMATION
```

### 4.1 字段填写说明

| 字段 | 填写说明 | 允许值示例 |
| --- | --- | --- |
| `SiteId` | 站点唯一标识。使用 `docs/traceability/site-id-mapping.md` 中的 Canonical SITE ID（`SITE-001`～`SITE-016`）或现场正式站点编号。 | `SITE-013` |
| `RiskOwner` | 站点级具名可用性风险 Owner，必须是现场可追溯的自然人或岗位责任人，包含姓名、职务、联系渠道与签署日期。不得填写团队名或"客户"。 | `张三 / 客户 IT 主管 / it-lead@site` |
| `Approver` | 批准人，必须与 `RiskOwner` 分离（四眼原则）或由更高授权层级签署。同样需要姓名、职务、联系渠道与签署日期。 | `李四 / 工厂厂长 / plant-manager@site` |
| `EffectiveDate` | 签署生效日期（UTC），不得早于签署日期。在生效日期前不得激活 Availability Claim。 | `2026-09-01T00:00:00Z` |
| `ExpiryDate` | 签署过期或强制复核日期（UTC）。到期后 Availability Claim 自动失效，必须重新签署。建议最长不超过 12 个月。 | `2027-08-31T00:00:00Z` |

### 4.2 签署状态机

签署工件遵循 `docs/traceability/site-id-mapping.md` §4 的状态机：

```text
Unconfigured → Drafted → Reviewed → Signed → Activated → Superseded
```

| 状态 | 含义 | 允许的下一状态 |
| --- | --- | --- |
| `Unconfigured` | 未指派 Owner，无 Availability Claim 草稿 | `Drafted`（指派 Owner 后进入草稿） |
| `Drafted` | Owner 已指派，建议值已填写供讨论 | `Reviewed`、`Unconfigured`（撤销指派） |
| `Reviewed` | 评审会议完成，待签署 | `Signed`、`Drafted`（要求返工） |
| `Signed` | `RiskOwner` 与 `Approver` 双方签字，工件具备 Version/Hash | `Activated`、`Superseded`（被新版本取代） |
| `Activated` | Server 完成 Schema/Binding 校验、受影响测试和受控激活 | `Superseded` |
| `Superseded` | 被新版本取代，保留只读 | 终态 |

- 禁止跳过 `Reviewed` 直接 `Signed`；禁止跳过 `Signed` 直接 `Activated`。
- `Signed` 不自动等于 `Activated`；激活失败必须保持上一 Active Version。
- 现场值发生变化必须形成新版本，不能原地覆盖已签署工件。

## 5. HA-SCOPE-001 关闭条件

`HA-SCOPE-001`（Scope Gap）在以下全部条件满足后才可关闭：

- [ ] Availability Claim 已签署（`Signed` 或 `Activated`）。
- [ ] 单节点边界已明确（本模板 §1 架构边界声明已由签署方确认）。
- [ ] RTO/RPO/SLO 已确认（本模板 §2 待签署指标全部填写签署值）。
- [ ] 故障恢复能力已验证（本模板 §3 故障恢复能力矩阵中 `SITE Blocked` 项已签署或附缓解措施）。

> 关闭 `HA-SCOPE-001` 不等于消除主机单点。如客户要求消除整机单点，必须另立架构变更并满足 [ADR-0004](../adr/0004-availability-profile.md) 中跨主机 HA 的前置条件。

## 6. 签署流程

本流程推动 Availability Claim 从草拟到激活与定期复核，**不实际签署任何值**。所有签署动作必须由具名责任方在评审会议中完成。

1. **产品/交付确认 Availability Claim 范围**：产品与交付确认本模板 §1 架构边界声明、§2 待签署指标清单和 §3 故障恢复能力矩阵覆盖了首版 Single-node High Reliability 范围。确认不宣称跨主机 Active-Active HA。指派 `SiteId` 与 `RiskOwner`，状态从 `Unconfigured` 进入 `Drafted`。
2. **填写建议值供讨论**：交付工程师基于本模板 §2 建议值填写草案，结合现场 UPS 规格、Windows Service 配置和 Backup/Restore 演练结果调整。所有 `签署值` 保持 `TODO_SITE_CONFIRMATION`。生成 Version 和 SHA256。
3. **评审会议**：`RiskOwner` 评审架构边界、指标建议值、故障恢复能力矩阵和现场证据完整性。评审意见记录在工件版本历史。状态进入 `Reviewed`。
4. **签署**：`RiskOwner` 与 `Approver` 双方签字（四眼原则），填写全部 `签署值`、`EffectiveDate` 与 `ExpiryDate`。签署后工件 Version/Hash 不可篡改。状态进入 `Signed`。
5. **归档**：签署工件进入 Release Evidence，记录 SHA256、Owner、Approver 和生效日期。`ReleaseId`、`dpsDb.SchemaVersion`、`identityDb.SchemaVersion` 与签署工件 Hash 双向关联。状态进入 `Activated`。
6. **定期复核**：建议每年或在每次重大变更（架构、UPS、Windows Service 配置、Backup 策略）后重新评审。到达 `ExpiryDate` 前必须重新签署；发生可用性事件时立即触发复核。新版本通过 `Superseded` 流程取代旧版本，禁止原地覆盖。

## 7. 签署后归档要求

签署完成并激活后，必须满足以下归档要求：

1. **工件不可变性**：签署工件版本与 SHA256 进入 Release Evidence，不得原地覆盖。新版本必须通过状态机 `Superseded` 流程。
2. **Release Manifest 关联**：`ReleaseId`、双库 SchemaVersion 与签署工件 Hash 双向关联。
3. **发布声明**：Production Release 报告必须明确声明 Availability Claim 已具名签署，且可用性范围为 Single-node High Reliability，不宣称跨主机 Active-Active HA。
4. **持续可见性**：主机级单点（SQLite 单写者、单 Server 进程、设备独占 Session）必须在风险报告和发布声明中持续可见。
5. **复核跟踪**：`ExpiryDate` 进入运维日历，到期前 30 天触发复核提醒。
6. **Backup 演练就绪**：`恢复演练频率` 引用的 `Run-BackupRestoreDrill.ps1` 和 `RestoreValidator` 必须保持就绪状态，按签署频率定期执行。
7. **追溯矩阵**：签署工件 ID、版本和 Hash 进入 Requirement → Module → Contract → Test → Evidence Traceability 矩阵的 Availability Evidence 列（关联 `P0F-011`）。
