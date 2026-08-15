# SITE Owner 指派追踪表

- 文档状态：Draft / Tracking
- 日期：2026-08-14
- 适用范围：DPS v2.0.0-DRAFT，SITE-001~016 现场签署追踪
- Canonical 编号：以 `docs/traceability/site-id-mapping.md` 为权威
- ICD 模板：以 `docs/icd/site-contract-icd-template.md` 为权威
- 默认状态：`Unconfigured`
- 默认 Owner / Approver：`TODO_SITE_CONFIRMATION`

> 本表只追踪 Owner/Approver 指派与 ICD 签署状态，不记录任何现场事实值。所有具名 Owner、Approver、签署日期、Contract Version、SHA256 都必须在责任方完成签字后才能写入；不得使用 RC3 演示值或开发估计值。
> 未签署项一律保持 `TODO_SITE_CONFIRMATION`、`Unconfigured`、`Unknown`，符合 AGENTS.md 工程规则 7 与 `docs/governance/phase-0-deviations-and-gates.md` 第 4 节 P0F-010。

## 1. 追踪表

| SiteId | SiteName | Owner | Approver | 签署状态 | ICD 版本 | 最后更新 |
| --- | --- | --- | --- | --- | --- | --- |
| `SITE-001` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-002` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-003` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-004` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-005` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-006` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-007` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-008` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-009` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-010` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-011` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-012` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-013` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-014` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-015` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |
| `SITE-016` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Unconfigured | - | - |

> `Owner` 与 `Approver` 列指具名人员/组织（如"张三 - 客户工艺部"）。`责任方` 是合约上的责任分类，不等于具名 Owner；责任方对照见下方第 2 节。

## 2. 责任方对照（来自 site-id-mapping.md）

责任方源自 `docs/traceability/site-id-mapping.md` 第 2 节 Canonical Mapping，仅用于 Owner/Approver 指派时的候选来源，不代表任何具体 Owner 已被指派。

| SiteId | 待确认项摘要 | 责任方（候选来源） | 必需签署工件 | 主要受影响 Contract |
| --- | --- | --- | --- | --- |
| `SITE-001` | S1 重量参考源、公差类型与数值 | 工艺/客户 | Weight Policy Sign-off | S1 Decision、Recipe Weight |
| `SITE-002` | CAM-01/02、SCALE-01 品牌、IP/Port、协议 | 设备供应商 | Device ICD / Network Sheet | TCP Adapter、Device Ledger |
| `SITE-003` | S1/S2/Pick1/Pick2/Robot OPC UA NodeId、时序、权限 | PLC | PLC OPC UA ICD | LogicalPoint、Req/Result/Done |
| `SITE-004` | 一箱唯一 TrackingId / Barcode 唯一性 | PLC/工艺 | Box Identity Contract | BoxFlow 关联与 Recovery |
| `SITE-005` | S2 双域同时可用时 UPPER/LOWER 优先级 | 产品/工艺 | Routing Policy Sign-off | RoutingTransaction |
| `SITE-006` | Robot1/2 服务 PalletStation 集合与共享可达区 | 机械/PLC | Reachability Matrix | Pallet Selection / Interlock |
| `SITE-007` | 历史尺寸范围的真实机械语义 | 机械/工艺 | Mechanical Capability Sheet | Packaging Capability |
| `SITE-008` | 抓具尺寸、最大箱重、旋转限制、标签方向 | 机械/机器人 | Gripper/Robot Constraint Sheet | Recipe Validation |
| `SITE-009` | PalletType、有效区域、最大高度/载荷 | 工艺/机械 | Pallet Specification | Recipe / Geometry |
| `SITE-010` | Barcode → FinishedMaterial/PackagingMaterial 正式映射 | 工艺/IT | Material Mapping Contract | Material Resolver |
| `SITE-011` | 下层输送与人工码垛区域最终关系 | 机械/工艺 | Line Flow Sign-off | Layout / Bypass Flow |
| `SITE-012` | S1/S2/Pick 端到端节拍预算 | 设备/PLC/软件 | Timing Budget | Timeout / Performance Gate |
| `SITE-013` | Edge/Windows 目标版本、更新策略 | 客户 IT/交付 | Client Compatibility Matrix | Kiosk / Browser Support |
| `SITE-014` | HTTPS 证书发行/轮换方案 | 客户 IT/交付 | PKI/TLS Runbook | Cookie/TLS/Deployment |
| `SITE-015` | 日志、追溯、审计、原始帧保留周期 | 客户/产品 | Retention Policy | Capacity / Archive / Compliance |
| `SITE-016` | HMI 不可用时是否允许继续新自动事务 | 工艺/PLC/客户 | HMI Offline Production Policy | Runtime Gate / Recovery |

## 3. 状态定义

| 状态 | 含义 | 进入条件 | 允许的下一状态 |
| --- | --- | --- | --- |
| `Unconfigured` | 未指派具名 Owner，无 ICD 草稿 | 默认初始状态 | `Drafted` |
| `Drafted` | 具名 Owner 已指派，ICD 草稿编制中 | Owner 字段从 `TODO_SITE_CONFIRMATION` 改为具名人员/组织 | `Reviewed`、`Unconfigured`（撤销指派，需审计记录） |
| `Reviewed` | ICD 评审中或评审完成待签署 | 评审会议召开，会议记录归档 | `Signed`、`Drafted`（要求返工，需审计记录） |
| `Signed` | ICD 已由责任方签署，工件具备 Version/Hash | 第 20 节签署表所有角色结论为 Approve / Pass | `Activated`、`Superseded`（被新版本取代） |
| `Activated` | SITE 配置已激活并验证，可作为生产事实源 | Schema/Binding Validation、Contract Test、HIL/FAT（如适用）通过；Activation Record 完整填写 | `Superseded`、`Superseded (Rolledback)` |
| `Superseded` | 被新版本取代，保留只读 | 新版本 `Activated` 后自动标记 | 终态 |
| `Superseded (Rolledback)` | Activated 后回滚，保留只读和回滚原因 | 回滚流程完成（见 ICD 模板第 22.3 节） | 终态 |

约束：

- 状态机与 `docs/icd/site-contract-icd-template.md` 第 0.1 节、`docs/traceability/site-id-mapping.md` 第 4 节保持一致。
- 禁止跳过 `Drafted`、`Reviewed` 直接进入 `Signed`。
- 任何回退必须保留审计证据（ChangeRequest、Review Minutes、Rollback Result）。
- 状态变化必须同步更新本追踪表的"最后更新"列，并保留变更原因链接到 ChangeRequest。

## 4. 指派流程

```text
1. SITE 清单确认
   ↓
2. 指派 Owner 和 Approver
   ↓
3. Owner 准备 ICD 草稿（基于 site-contract-icd-template.md）
   ↓
4. 评审会议
   ↓
5. 签署
   ↓
6. 激活
```

| 步骤 | 必需动作 | 责任方 | 输入 | 产物 | 本表更新 |
| --- | --- | --- | --- | --- | --- |
| 1. SITE 清单确认 | 产品/交付确认 SITE-001~016 全部纳入交付范围或标注 `Withdrawn` | 产品/交付 | PRD v2.0.0-DRAFT、site-id-mapping.md | SITE 清单确认记录 | SiteName 列从 `TODO_SITE_CONFIRMATION` 改为具名（如适用） |
| 2. 指派 Owner 和 Approver | 为每个 SITE 指派具名 Owner（首选第 2 节责任方候选来源）；指派具名 Approver（通常为客户/产品负责人） | 产品/交付 | SITE 清单、责任方对照表 | Owner/Approver 指派记录 | Owner、Approver 列从 `TODO_SITE_CONFIRMATION` 改为具名；状态置 `Drafted` |
| 3. Owner 准备 ICD 草稿 | Owner 复制 `docs/icd/site-contract-icd-template.md`，按 SITE 项填写草稿；未确认值保持 `TODO_SITE_CONFIRMATION` | Owner | ICD 模板、site-id-mapping.md | ICD 草稿（ContractVersion 待定） | 状态保持 `Drafted`；可补填 ICD 版本（带 `Draft` 标记） |
| 4. 评审会议 | Owner + Approver + 受影响责任方召开评审会议；记录异议与决策 | Owner + Approver + 受影响责任方 | ICD 草稿、Impact Analysis | Review Minutes、ICD 修订稿 | 状态置 `Reviewed`；更新最后更新列 |
| 5. 签署 | Approver 与受影响责任方按 ICD 模板第 20 节签署；生成 ContractVersion、SHA256、EffectiveAtUtc | Owner + Approver + 所有签署角色 | 评审完成的 ICD、Test Evidence（如适用） | Signed ICD（Version/Hash） | 状态置 `Signed`；ICD 版本列填写 ContractVersion；最后更新列填写签署日期 |
| 6. 激活 | 软件执行 Dry Run → Diff → Validation → Activation Audit；激活成功后填写 Activation Record | 软件/交付 | Signed ICD、Configuration Hash | Activation Record（见 ICD 模板第 21 节） | 状态置 `Activated`；最后更新列填写激活日期 |

约束：

- 任一步骤失败必须保留失败证据，状态回退到上一稳定状态，不得原地改写历史。
- 紧急变更（如安全/生产阻断）允许先行实施，但必须事后补齐流程并在 Activation Record 标注 `EmergencyChange`。
- 任何"激活"必须通过 Schema/Binding Validation、Contract Test，必要时通过 HIL/FAT；`Signed` 不等于 `Activated`。
- ICD 签署后变更必须创建新版本，原版本标记 `Superseded`，本表 ICD 版本列更新为新版本号并保留版本历史链接。

## 5. 引用与门禁

- Canonical SITE ID 与责任方：`docs/traceability/site-id-mapping.md`
- ICD 模板（含状态机、签署、变更管理、回滚）：`docs/icd/site-contract-icd-template.md`
- Phase 0 Exit Gate（P0F-010）：`docs/governance/phase-0-deviations-and-gates.md` 第 4 节
- Phase 0 Requirement Matrix（SITE Blocked 状态）：`docs/traceability/phase-0-requirement-matrix.md`
- Phase 0 Exit Gate 关闭条件之一："`SITE-001..016` Owner 明确；实现所需项已签署，其余保持 Unconfigured/Unknown"。本追踪表是该关闭条件的可审计证据。

## 6. 维护规则

- 本表由产品/交付负责维护；状态变更必须关联 ChangeRequest ID。
- 已 `Superseded` 或 `Superseded (Rolledback)` 的行保留只读，禁止删除或修改。
- 新增 SITE 项必须按 `site-id-mapping.md` 编号规则申请 Canonical ID，不得自行扩展 `SITE-017+`。
- 本表不替代 ICD 文件本身；任何最终签署值以 ICD 工件 SHA256 为准。
- 未签署前所有 `Owner`、`Approver`、`SiteName` 必须保持 `TODO_SITE_CONFIRMATION`；不得使用开发演示值或推测值。
