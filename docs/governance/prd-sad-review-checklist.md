# PRD/SAD v2.0.0 评审 Checklist

- 文档状态：Draft / Pre-Review
- 日期：2026-08-14
- 适用范围：DPS PRD `v2.0.0-DRAFT` 与 SAD `v2.0.0-DRAFT` 正式评审准入
- 关联门禁：[Phase 0 偏离登记与门禁 §4 Phase 0 Exit Gate](./phase-0-deviations-and-gates.md)
- 关联矩阵：[Phase 0 Requirement Traceability Matrix](../traceability/phase-0-requirement-matrix.md)
- 关联映射：[SITE ID 统一映射](../traceability/site-id-mapping.md)
- 默认占位符：`TODO_SITE_CONFIRMATION`

> 本 checklist 用于 PRD/SAD v2.0.0-DRAFT 正式评审准入。所有签字字段在评审会议完成前必须保持 `TODO_SITE_CONFIRMATION`，不得伪造任何批准或签署。`Approved` 仅在评审会议形成正式结论后由具名签字人填写。

## 1. 评审前置条件

### 1.1 文档版本确认

| 项 | 当前值 | 评审准入条件 |
| --- | --- | --- |
| PRD 版本 | `v2.0.0-DRAFT`（2026-08-10） | 必须为 v2.0.0-DRAFT；不接受 v1.3.0 或更早版本作为评审对象 |
| SAD 版本 | `v2.0.0-DRAFT`（2026-08-10） | 必须为 v2.0.0-DRAFT；不接受 SAD v1.1 WPF 基线作为评审对象 |
| 需求基线 | PRD v1.3.0-DRAFT（2026-08-08） | 仅作为业务语义历史追踪输入，不参与冲突裁决 |
| 原型参考 | DPS V2.7.0-RC3（2026-08-09） | 仅作为迁移/视觉/交互输入，不参与业务冲突裁决 |
| SITE 映射基线 | `docs/traceability/site-id-mapping.md` | Canonical ID 为 `SITE-001`～`SITE-016`；SAD 旧 `WEB-001`～`WEB-003` 仅作为历史 Alias |
| ADR 基线 | ADR-0001～ADR-0007 | 所有 ADR 状态已记录；`Accepted` 不等于 PRD/SAD 已批准 |
| 偏离登记 | `phase-0-deviations-and-gates.md` | `ARCH-DEV-001`、`SEC-RISK-001`、`DOC-GAP-001`、`CONTRACT-GAP-001`、`RTM-GAP-001`、`HA-SCOPE-001` 已登记 |

### 1.2 评审参与方确认

| 角色 | 责任 | 签字字段 | 当前状态 |
| --- | --- | --- | --- |
| 产品（Product） | 确认业务范围、P0/P1/P2 优先级、运行模式、安全边界 | `Product.Signatory` | `TODO_SITE_CONFIRMATION` |
| 架构（Architecture） | 确认架构分层、ADR、双数据库、Realtime、Command Backpressure | `Architecture.Signatory` | `TODO_SITE_CONFIRMATION` |
| 交付（Delivery） | 确认部署形态、Release Manifest、Migration、Upgrade | `Delivery.Signatory` | `TODO_SITE_CONFIRMATION` |
| 安全（Security） | 确认 `SEC-RISK-001`、补偿控制、RBAC、Cookie/CSRF/CSP | `Security.Signatory` | `TODO_SITE_CONFIRMATION` |
| 现场（Site） | 确认 SITE Contract Owner、ICD 模板接受、PLC/设备/机械签字链路 | `Site.Signatory` | `TODO_SITE_CONFIRMATION` |

> 任一参与方未签字前，评审结论不得标记为 `Approved`。最多可标记为 `Approved with Conditions`，并在条件清单中明确缺失签字方与关闭条件。

### 1.3 评审材料齐套性

- [ ] PRD v2.0.0-DRAFT 全文可访问。
- [ ] SAD v2.0.0-DRAFT 全文可访问。
- [ ] ADR-0001～ADR-0007 全部可访问。
- [ ] `phase-0-deviations-and-gates.md` 当前状态可访问。
- [ ] `phase-0-requirement-matrix.md` 当前矩阵可访问。
- [ ] `site-id-mapping.md` 当前映射可访问。
- [ ] `dps-platform-implementation.md` 当前实施计划可访问。
- [ ] `dps-device-communication-architecture-v1.0.md` 作为设备语义输入可访问。
- [ ] RC3 资产 SHA256 清单可访问（仅作迁移/视觉输入）。

## 2. PRD 差异清单（与 v1.3.0 的主要差异）

### 2.1 架构基线变更

| 项 | PRD v1.3.0 | PRD v2.0.0-DRAFT | 评审确认 |
| --- | --- | --- | --- |
| HMI 技术路线 | .NET 10 WPF / XAML | Vue 3 + TypeScript + Vite，运行于 Microsoft Edge Kiosk | `TODO_SITE_CONFIRMATION` |
| 后台宿主 | WPF 应用宿主 | `Domec.DPS.Server.exe`（.NET 10 / ASP.NET Core Windows Service） | `TODO_SITE_CONFIRMATION` |
| 部署形态 | 单 WPF 应用 | Server + Edge Kiosk + KioskLauncher + Updater 四件套 | `TODO_SITE_CONFIRMATION` |
| UI/后台通信 | 进程内调用 | REST API（查询/命令）+ SignalR（实时推送） | `TODO_SITE_CONFIRMATION` |
| 浏览器故障影响 | N/A | 浏览器关闭/刷新/崩溃不得清空 OPC UA/TCP 会话与生产状态机 | `TODO_SITE_CONFIRMATION` |
| 离线/CDN 依赖 | N/A | 不依赖互联网与 CDN；目标工控机不安装 Node.js | `TODO_SITE_CONFIRMATION` |
| 安全边界 | DPS 不替代 PLC/安全 PLC | 保持不变；并新增 LAN HTTP `SEC-RISK-001` 偏离 | `TODO_SITE_CONFIRMATION` |
| 业务语义 | v1.3.0 业务基线 | 完全保留（Material/RecipeVersion/ProductionPallet、S1/S2/最终抓取点语义不变） | `TODO_SITE_CONFIRMATION` |

### 2.2 新增/修改的 P0 Requirement 列表

| Requirement 域 | 新增/修改项 | PRD 章节 | 评审确认 |
| --- | --- | --- | --- |
| TECH-001～007, 009～010 | Windows Service、同源静态资源、ReleaseId、Bootstrap/Snapshot、KioskLauncher、Edge Kiosk 故障隔离、可签名升级 | 27 | `TODO_SITE_CONFIRMATION` |
| HMI-001～012, 015～016 | Web HMI Bootstrap/Snapshot/Realtime、disabledReason、分页、状态冗余、Touch 目标、数字键盘 | 28 | `TODO_SITE_CONFIRMATION` |
| API-001～008 | REST API v1、Command、Problem Details、ExpectedVersion、Anti-forgery、Idempotency | 29 | `TODO_SITE_CONFIRMATION` |
| RTM-001～005 | RealtimeEnvelope、Event Catalog、ServerEpoch/SnapshotVersion/StreamSeq、Gap/Epoch/Resync | 29 | `TODO_SITE_CONFIRMATION` |
| SEC-001～014 | Cookie、Anti-forgery、Permission、Reauth、SecurityAudit、CSP、ACL、SBOM/签名 | 30 | `TODO_SITE_CONFIRMATION` |
| BAK-001～004 | 双库 Backup Manifest/Hash/Schema/ReleaseId、在线备份/恢复 | 32 | `TODO_SITE_CONFIRMATION` |
| UPD-001～007 | 签名升级包、Release Manifest、Schema 兼容、回滚、缓存失效 | 32 | `TODO_SITE_CONFIRMATION` |
| MIG-UI-001～005 | RC3 视觉/布局迁移、Simulator 排除、坐标/2D fallback 契约 | 34 | `TODO_SITE_CONFIRMATION` |
| MIG-DATA-001～006 | Migration Report、Dry Run、NeedsMapping、内容 Hash、回滚、in-flight 恢复 | 35 | `TODO_SITE_CONFIRMATION` |

### 2.3 移除的 Requirement

| 项 | PRD v1.3.0 处理 | PRD v2.0.0 处理 | 评审确认 |
| --- | --- | --- | --- |
| WPF/XAML 专属实现约束 | 作为 P0 实现 | 由 Web HMI 等价约束替代，原文移除 | `TODO_SITE_CONFIRMATION` |
| 单进程 WPF 应用宿主 | 作为 P0 实现 | 由 `Domec.DPS.Server.exe` Windows Service + Edge Kiosk 替代 | `TODO_SITE_CONFIRMATION` |

### 2.4 待确认项（标注 TODO_SITE_CONFIRMATION）

| SITE ID | 待确认项 | 责任方 | 当前状态 |
| --- | --- | --- | --- |
| SITE-001 | S1 重量参考源、公差类型与数值 | 工艺/客户 | `TODO_SITE_CONFIRMATION` |
| SITE-002 | CAM-01/02、SCALE-01 品牌、IP/Port、协议 | 设备供应商 | `TODO_SITE_CONFIRMATION` |
| SITE-003 | OPC UA NodeId、类型、时序、权限、错误码 | PLC | `TODO_SITE_CONFIRMATION` |
| SITE-004 | 一箱唯一 TrackingId / Barcode 唯一性 | PLC/工艺 | `TODO_SITE_CONFIRMATION` |
| SITE-005 | S2 双域同时可用时 UPPER/LOWER 优先级 | 产品/工艺 | `TODO_SITE_CONFIRMATION` |
| SITE-006 | Robot1/2 服务 PalletStation 集合与共享可达区 | 机械/PLC | `TODO_SITE_CONFIRMATION` |
| SITE-007 | 历史尺寸范围的真实机械语义 | 机械/工艺 | `TODO_SITE_CONFIRMATION` |
| SITE-008 | 抓具尺寸、最大箱重、旋转限制、标签方向 | 机械/机器人 | `TODO_SITE_CONFIRMATION` |
| SITE-009 | PalletType、有效区域、最大高度/载荷 | 工艺/机械 | `TODO_SITE_CONFIRMATION` |
| SITE-010 | Barcode → FinishedMaterial/PackagingMaterial 映射 | 工艺/IT | `TODO_SITE_CONFIRMATION` |
| SITE-011 | 下层输送与人工码垛区域最终关系 | 机械/工艺 | `TODO_SITE_CONFIRMATION` |
| SITE-012 | S1/S2/Pick 端到端节拍预算 | 设备/PLC/软件 | `TODO_SITE_CONFIRMATION` |
| SITE-013 | Edge/Windows 目标版本、更新策略 | 客户 IT/交付 | `TODO_SITE_CONFIRMATION` |
| SITE-014 | HTTPS 证书发行/轮换方案 | 客户 IT/交付 | `TODO_SITE_CONFIRMATION` |
| SITE-015 | 日志、追溯、审计、原始帧保留周期 | 客户/产品 | `TODO_SITE_CONFIRMATION` |
| SITE-016 | HMI 不可用时是否允许继续新自动事务 | 工艺/PLC/客户 | `TODO_SITE_CONFIRMATION` |

> 完整映射见 [site-id-mapping.md](../traceability/site-id-mapping.md)。评审不签署现场值，仅确认 SITE ID 与 Owner 列表完整。

## 3. SAD 差异清单

### 3.1 架构分层变更

| 项 | SAD v1.1（WPF 基线） | SAD v2.0.0-DRAFT | 评审确认 |
| --- | --- | --- | --- |
| 分层 | WPF 单体内分层 | Backend（Domain/Application/Runtime/Server/Persistence/Communication/Identity/Updater）+ Frontend（Vue HMI）+ Contracts + System Tests | `TODO_SITE_CONFIRMATION` |
| Backend Runtime | 与 UI 同进程 | `Domec.DPS.Server.exe` Windows Service，单写者运行时协调器 | `TODO_SITE_CONFIRMATION` |
| Frontend 职责 | 全功能 HMI | 仅显示与用户输入；不直接操作 OPC UA/TCP/SQLite/SignalR connection | `TODO_SITE_CONFIRMATION` |
| Contracts | 隐式 | 显式 OpenAPI、Realtime JSON Schema、Version Policy、Manifest | `TODO_SITE_CONFIRMATION` |
| 边界依赖 | 无强约束 | `Domec.DPS.Domain` 不依赖 Framework/Persistence/Identity/设备 Driver | `TODO_SITE_CONFIRMATION` |

### 3.2 ADR 差异清单

| ADR | 决策 | 状态 | 关联偏离/缺口 | 评审确认 |
| --- | --- | --- | --- | --- |
| ADR-0002 | 双数据库架构（`dps.db` SqlSugar + `identity.db` EF Core Identity） | Accepted | `ARCH-DEV-001`（双库不能跨库原子提交；备份/恢复/Schema 需双库证据） | `TODO_SITE_CONFIRMATION` |
| ADR-0003 | LAN HTTP 安全偏离（隔离 LAN 内允许 HTTP；远端与本机相同 RBAC） | Accepted with Risk | `SEC-RISK-001`（与 PRD `SEC-011`、`TECH-005/009` 冲突；Cookie 无法启用 `Secure`；站点风险签署未完成） | `TODO_SITE_CONFIRMATION` |
| ADR-0004 | 可用性范围（Single-node High Reliability；不宣称跨主机 Active-Active HA） | Accepted | `HA-SCOPE-001`（需冻结单节点 RTO/RPO/SLO 与 SCM/UPS/Recovery 证据） | `TODO_SITE_CONFIRMATION` |
| ADR-0005 | 持久化 Session（`identity.db.sessions`；Cookie 每请求重验证；旧 Cookie 重放防护；Hub 周期撤销） | Accepted | — | `TODO_SITE_CONFIRMATION` |
| ADR-0006 | Realtime Delivery（Snapshot + SignalR Hub；ServerEpoch/SnapshotVersion/StreamSeq；缺口/Epoch/Resync 握手） | Accepted | `RTM-GAP-001`（先 Snapshot 后连接 Hub 存在事件丢失窗口；需 Buffer 或 Replay 方案） | `TODO_SITE_CONFIRMATION` |
| ADR-0007 | Command Backpressure（Bounded Channel；HTTP 202 ≠ 机械完成；Outcome 一致性门禁；幂等序列） | Accepted | — | `TODO_SITE_CONFIRMATION` |

### 3.3 SAD 与 PRD 一致性检查

- [ ] SAD 引用的 PRD 章节号与 PRD v2.0.0-DRAFT 一致。
- [ ] SAD 未引入 PRD 未声明的业务语义变更。
- [ ] SAD 中所有 `TODO_SITE_CONFIRMATION` 与 `site-id-mapping.md` 的 Canonical SITE ID 一致（不再使用 `WEB-*` 作为新工件编号）。
- [ ] SAD 中所有引用 SITE ID 处不与 PRD `SITE-001`～`SITE-016` 冲突。
- [ ] SAD 未将 RC3 演示值写入生产默认值或 Schema Seed。

## 4. P0 完整性检查

### 4.1 P0 Requirement → SAD 架构落点

| Requirement 域 | PRD 章节 | SAD 架构落点 | 评审确认 |
| --- | --- | --- | --- |
| Product Boundary / Core Principles | 1～5 | 1～8 | `TODO_SITE_CONFIRMATION` |
| MAT-001～006, 010 | 6 | 11、20 | `TODO_SITE_CONFIRMATION` |
| CAP-001～007 | 7 | 17、20 | `TODO_SITE_CONFIRMATION` |
| PAL-001～007 | 8 | 15、20 | `TODO_SITE_CONFIRMATION` |
| RCP-001～006, 008～012, 015～016 | 9 | 16、17、20 | `TODO_SITE_CONFIRMATION` |
| BAT-001～003 | 10 | 11、20 | `TODO_SITE_CONFIRMATION` |
| INS-001～007, 009～010 | 11 | 12、20、21 | `TODO_SITE_CONFIRMATION` |
| RTE-001～007 | 12 | 13、20、21 | `TODO_SITE_CONFIRMATION` |
| PLZ-001～008, ROB-001～004 | 13～14 | 14～15、20～21 | `TODO_SITE_CONFIRMATION` |
| Box Identity / Barcode | 15 | 11.3、12～14 | `TODO_SITE_CONFIRMATION` |
| PLC OPC UA Contract | 16 | 18、21、29 | `TODO_SITE_CONFIRMATION` |
| TCP-001～006 | 17 | 19、21、29 | `TODO_SITE_CONFIRMATION` |
| Device Diagnostics | 18 | 18～19、24 | `TODO_SITE_CONFIRMATION` |
| UI2D-001～007 | 19 | 23 | `TODO_SITE_CONFIRMATION` |
| UI3D-001～004, 006 | 20 | 23、26 | `TODO_SITE_CONFIRMATION` |
| Alarm / Trace / Audit | 21 | 20、24 | `TODO_SITE_CONFIRMATION` |
| Command State Machines | 22、29 | 8、10、20～21、37 | `TODO_SITE_CONFIRMATION` |
| Data Ownership / Consistency | 23 | 11、20、38 | `TODO_SITE_CONFIRMATION` |
| Recipe Editor / Capability UI | 24～25 | 9、16～17 | `TODO_SITE_CONFIRMATION` |
| TECH-001～007, 009～010 | 27 | 6～10、22～23、28 | `TODO_SITE_CONFIRMATION` |
| HMI-001～012, 015～016 | 28 | 9～10、22～23、26 | `TODO_SITE_CONFIRMATION` |
| API-001～008 | 29 | 10、22、37 | `TODO_SITE_CONFIRMATION` |
| RTM-001～005 | 29 | 10 | `TODO_SITE_CONFIRMATION` |
| SEC-001～014 | 30 | 22、28 | `TODO_SITE_CONFIRMATION` |
| REC-001～009 | 31 | 20～21、27、29 | `TODO_SITE_CONFIRMATION` |
| BAK-001～004 | 32 | 25、28 | `TODO_SITE_CONFIRMATION` |
| UPD-001～007 | 32 | 25、28 | `TODO_SITE_CONFIRMATION` |
| MIG-UI-001～005 | 34 | 23、29～30 | `TODO_SITE_CONFIRMATION` |
| MIG-DATA-001～006 | 35 | 20、25、30、38 | `TODO_SITE_CONFIRMATION` |
| NFR-PERF/RES/REL/STAB/SEC/SAFE/UX/OBS/MNT/COMP/DATA | 各章 | 各章 | `TODO_SITE_CONFIRMATION` |

### 4.2 P0 Requirement → Contract/Module

> 完整矩阵见 [phase-0-requirement-matrix.md](../traceability/phase-0-requirement-matrix.md) §3。评审只确认矩阵覆盖率与缺口，不替代 Contract Freeze。

- [ ] 每个 P0 Requirement 在矩阵中存在一行。
- [ ] 每行有明确的 Backend/Frontend Module。
- [ ] 每行有明确的 Public Contract/Persistence。
- [ ] `CONTRACT-GAP-001`（Command `Sending` 状态分层）已列入 Contract Freeze 必修项。

### 4.3 P0 Requirement → Test Plan

- [ ] 每个 P0 Requirement 有独立 Test Case/Evidence ID（不仅停留在矩阵范围行）。
- [ ] SITE Blocked 项已明确 Unconfigured/Simulation/Fault 分支测试。
- [ ] Deviation Open 项已列入偏离门禁证据计划。
- [ ] HIL/FAT/SAT 证据路径已在矩阵 Verification 列声明。

### 4.4 缺失项清单

| 类型 | 缺失项 | 关联 Requirement | 关闭条件 | 当前状态 |
| --- | --- | --- | --- | --- |
| Contract Gap | Command `Sending` 状态分层未冻结 | TECH/HMI/API/RTM/Command State Machines | OpenAPI、Realtime Schema、C#、TypeScript 使用同一枚举并通过 Contract Test | `CONTRACT-GAP-001 Open` |
| Reliability Gap | Snapshot/SignalR 无缺口方案未冻结 | RTM-001～005、HMI-015/016 | 选择 Buffer 或 Replay 方案；完成缺号/乱序/Epoch/Snapshot 竞态测试 | `RTM-GAP-001 Open` |
| Scope Gap | Availability Claim、RTO/RPO/SLO 未冻结 | NFR-REL/STAB、SAD ADR-003 | 冻结单节点 RTO/RPO/SLO 与 SCM/UPS/Recovery 证据；若要求消除主机单点，另立架构变更 | `HA-SCOPE-001 Open` |
| Documentation Gap | SAD 旧编号未合并到 Canonical SITE ID | 全部 SITE 引用 | 所有新工件仅使用 Canonical SITE ID；SAD 下一批准版本合并映射 | `DOC-GAP-001 Resolved（待 SAD 下一批准版本合并）` |
| Architecture Deviation | 双数据库 Schema/Migration/Backup/Restore 证据 | BAK-001～004、NFR-DATA-001 | 双库 Schema/Migration、SecurityAudit、Backup Manifest、Restore Reconciliation、故障测试全部通过 | `ARCH-DEV-001 Open` |
| Security Deviation | LAN HTTP 站点具名签署未完成 | SEC-011、TECH-005/009 | 具名风险 Owner/站点/有效期签署；补偿控制和渗透/网络证据完成；或迁移到 HTTPS 后关闭偏离 | `SEC-RISK-001 Open` |

## 5. 冲突规则确认

### 5.1 PRD 与 SAD 冲突时的裁决规则

| 优先级 | 文档 | 裁决范围 |
| --- | --- | --- |
| 1（最高） | AGENTS.md 工程规则 + 现场事实门禁 | 跨文档工程边界、安全边界、SITE 现场事实 |
| 2 | PRD v2.0.0-DRAFT（业务语义、P0 范围、安全边界、运行模式） | 业务语义、需求优先级、安全边界 |
| 3 | SAD v2.0.0-DRAFT（架构决策、ADR、技术栈、部署形态） | 架构决策、技术实现 |
| 4 | ADR-0001～ADR-0007 | 单一架构决策点；与 PRD/SAD 冲突时回归上层 |
| 5 | `phase-0-deviations-and-gates.md` | 已登记偏离；不替代上述文档 |

> 当 PRD 与 SAD 在业务语义、安全边界、SITE ID 上发生冲突时，以 PRD 为准；当冲突涉及架构实现决策（双数据库、LAN HTTP、可用性、Realtime、Command Backpressure）时，以 SAD 对应 ADR 为准，但必须在偏离登记中持续可见，直至关闭。

### 5.2 旧 PRD v1.3.0 的处理

- 旧 PRD v1.3.0-DRAFT 只保留历史追踪价值，不参与业务冲突裁决。
- 业务语义以 PRD v2.0.0-DRAFT 为准；v1.3.0 中已废止的历史结论（如 Product 一条记录同时表示成品/纸箱尺寸/配方、配方独立维护纸箱长宽高、A～L 表"单重"作为包装物料自身重量等）不得作为评审依据。
- v1.3.0 中保留的业务语义（Material/RecipeVersion/ProductionPallet、S1/S2/最终抓取点语义、PLC/TCP 责任和恢复原则）已在 v2.0.0-DRAFT 中显式继承，由 v2.0.0-DRAFT 承担裁决。

### 5.3 RC3 的处理

- DPS V2.7.0-RC3 仅作为迁移、视觉和交互输入。
- RC3 不参与业务冲突裁决，不参与架构决策。
- RC3 中的演示值、原型值、推断值不得写入生产默认值、Schema Seed、配置或 SITE 签署字段。
- RC3 资产 SHA256 已冻结，仅作迁移参考；不进入 Release Evidence。

### 5.4 评审冲突记录字段

```text
ConflictId: TODO_SITE_CONFIRMATION
ConflictDescription: TODO_SITE_CONFIRMATION
AffectedDocuments: TODO_SITE_CONFIRMATION
AffectedRequirements: TODO_SITE_CONFIRMATION
RulingDocument: TODO_SITE_CONFIRMATION
RulingRationale: TODO_SITE_CONFIRMATION
ResolvedBy: TODO_SITE_CONFIRMATION
ResolutionDate: TODO_SITE_CONFIRMATION
FollowupAction: TODO_SITE_CONFIRMATION
```

## 6. 评审签字字段

### 6.1 评审会议信息

```text
ReviewDate: TODO_SITE_CONFIRMATION
ReviewLocation: TODO_SITE_CONFIRMATION
ReviewMeetingId: TODO_SITE_CONFIRMATION
Facilitator: TODO_SITE_CONFIRMATION
Scribe: TODO_SITE_CONFIRMATION
```

### 6.2 评审文档版本

```text
PRD.Version: v2.0.0-DRAFT
PRD.Date: 2026-08-10
SAD.Version: v2.0.0-DRAFT
SAD.Date: 2026-08-10
ADR.Baseline: ADR-0001～ADR-0007
SITE.Mapping: docs/traceability/site-id-mapping.md
```

### 6.3 参与人签字

| 角色 | 姓名 | 职务 | 联系渠道 | 签字日期 | 签字 Hash |
| --- | --- | --- | --- | --- | --- |
| 产品 | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 架构 | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 交付 | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 安全 | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 现场 | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |

### 6.4 评审结论

```text
ReviewConclusion: TODO_SITE_CONFIRMATION
# 允许值：Approved | Approved with Conditions | Rejected
# Approved: 全部 5 方签字且无未关闭条件
# Approved with Conditions: 至少 1 方签字但存在未关闭条件；条件清单见 §6.5
# Rejected: 任何参与方明确否决或关键 P0 完整性缺失
DecisionDate: TODO_SITE_CONFIRMATION
NextReviewDate: TODO_SITE_CONFIRMATION
```

### 6.5 条件清单（如果有）

```text
ConditionsCount: TODO_SITE_CONFIRMATION
# 每个条件包含：ConditionId、Description、Owner、DueDate、CloseCriteria、Status
Condition-001.Id: TODO_SITE_CONFIRMATION
Condition-001.Description: TODO_SITE_CONFIRMATION
Condition-001.Owner: TODO_SITE_CONFIRMATION
Condition-001.DueDate: TODO_SITE_CONFIRMATION
Condition-001.CloseCriteria: TODO_SITE_CONFIRMATION
Condition-001.Status: TODO_SITE_CONFIRMATION
# 后续条件按相同结构追加 Condition-002、Condition-003...
```

### 6.6 归档要求

- [ ] 评审会议纪要归档至 `docs/governance/` 并记录 SHA256。
- [ ] 评审结论与签字字段进入 Release Evidence。
- [ ] 评审中识别的冲突与条件登记至 `phase-0-deviations-and-gates.md`（若属于偏离/缺口范畴）。
- [ ] `dps-platform-implementation.md` 中"PRD/SAD 技术路线批准"复选框仅在评审结论为 `Approved` 或 `Approved with Conditions` 且全部条件已关闭后勾选。
- [ ] 若结论为 `Approved with Conditions`，未关闭条件必须在每个 Release Evidence 报告中持续可见，直至全部关闭。
- [ ] 若结论为 `Rejected`，触发文档修订流程；修订后重新进入本 checklist 评审。
