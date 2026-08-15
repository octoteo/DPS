# SITE / WEB 待确认项统一映射

- 文档状态：Draft / DOC-GAP-001 Resolved（待 SAD 下一批准版本合并）
- 日期：2026-08-11（初稿）；2026-08-14（DOC-GAP-001 状态更新）
- 权威编号：`SITE-001`～`SITE-016`
- 默认状态：`TODO_SITE_CONFIRMATION`
- 关联工件：
  - ICD 模板：`docs/icd/site-contract-icd-template.md`
  - Owner 指派追踪：`docs/traceability/site-owner-tracking.md`
  - Phase 0 Gate：`docs/governance/phase-0-deviations-and-gates.md` 第 4 节 P0F-010
  - Requirement Matrix：`docs/traceability/phase-0-requirement-matrix.md`

> 本映射只统一编号和责任，不代表任何现场值已经确认。实际值只有在对应 Contract/ICD 由责任方签字并形成 Version/Hash 后，才能进入 Production Configuration。
> 具名 Owner、Approver 指派与签署状态追踪以 `docs/traceability/site-owner-tracking.md` 为权威；本文件 §2/§2.1 中的"责任方"和"Owner"列仅指合约上的责任分类（如"工艺/客户"），不等于已指派的具名人员。所有具名 Owner/Approver 在指派前一律保持 `TODO_SITE_CONFIRMATION`。

## 0. DOC-GAP-001 状态

| 字段 | 值 |
| --- | --- |
| Gap ID | `DOC-GAP-001` |
| 类型 | Documentation Gap |
| 描述 | SAD 使用 `SITE-001..012 + WEB-001..003`，PRD 使用 `SITE-001..016`。 |
| 历史状态 | Open（映射未统一；SAD 旧 `WEB-*` 编号与 PRD Canonical SITE ID 共存） |
| 当前状态 | **Resolved**（映射一致性已整理；本文件 §1～§2.1 提供完整 Canonical 对照） |
| 关闭条件 | 所有新工件仅使用 Canonical SITE ID；SAD 下一批准版本合并映射。 |
| 剩余动作 | SAD v2.0.0 下一次批准修订时，将 §33.1 的 `SITE-001..012 + WEB-001..003` 合并为 `SITE-001..016`，并补齐 `SITE-015`（Retention）缺项。在 SAD 合并完成前，本映射文件作为权威 Canonical ID 来源，所有新工件（Issue、Test Case、Contract、Config、ADR、偏离登记）必须仅使用 `SITE-001`～`SITE-016`。 |
| 影响范围 | SAD §33.1 现场 TBC 表；不影响 PRD §38.1（已是 Canonical）；不影响 SITE 现场值（保持 `TODO_SITE_CONFIRMATION`）。 |
| 关联文档 | [phase-0-deviations-and-gates.md §1](../governance/phase-0-deviations-and-gates.md)、[prd-sad-review-checklist.md §2.4 §3.1](../governance/prd-sad-review-checklist.md) |

> `Resolved` 仅指映射编号一致性已整理，不表示 SAD 已批准修订，也不表示任何 SITE 现场值已签署。SAD 下一批准版本完成合并前，`DOC-GAP-001` 在 `phase-0-deviations-and-gates.md` 中保持可见，直至关闭条件全部满足。

## 1. 编号规则

1. PRD v2.0.0-DRAFT 的 `SITE-001`～`SITE-016` 是唯一 Canonical ID。
2. SAD 中 `WEB-001`～`WEB-003` 仅作为历史 Alias，不再创建新的 `WEB-*` 待确认项。
3. 已分配 ID 不删除、不复用；取消项标记 `Withdrawn` 并保留原因。
4. 一个 SITE 项可以拆成多份签署附件，但必须共享 Canonical ID 和明确的版本关系。
5. 所有未签署值使用 `TODO_SITE_CONFIRMATION`、`Unconfigured` 或 `Unknown`，不得写入 RC3 演示值。

## 2. Canonical Mapping

| Canonical ID | SAD 历史 Alias | 待确认项 | 责任方 | 必需签署工件 | 主要受影响 Contract | 当前状态 |
| --- | --- | --- | --- | --- | --- | --- |
| `SITE-001` | — | S1 重量参考源、公差类型与数值 | 工艺/客户 | Weight Policy Sign-off | S1 Decision、Recipe Weight | `TODO_SITE_CONFIRMATION` |
| `SITE-002` | — | CAM-01/02、SCALE-01 品牌、IP/Port、DPS Client/Server 角色、协议 | 设备供应商 | Device ICD / Network Sheet | TCP Adapter、Device Ledger | `TODO_SITE_CONFIRMATION` |
| `SITE-003` | — | S1/S2/Pick1/Pick2/Robot OPC UA NodeId、类型、时序、权限和错误码 | PLC | PLC OPC UA ICD | LogicalPoint、Req/Result/Done | `TODO_SITE_CONFIRMATION` |
| `SITE-004` | — | 一箱唯一 TrackingId / Barcode 唯一性 | PLC/工艺 | Box Identity Contract | BoxFlow 关联与 Recovery | `TODO_SITE_CONFIRMATION` |
| `SITE-005` | — | S2 双域同时可用时 UPPER/LOWER 优先级 | 产品/工艺 | Routing Policy Sign-off | RoutingTransaction | `TODO_SITE_CONFIRMATION` |
| `SITE-006` | — | Robot1/2 服务 PalletStation 集合与共享可达区 | 机械/PLC | Reachability Matrix | Pallet Selection / Interlock | `TODO_SITE_CONFIRMATION` |
| `SITE-007` | — | 历史尺寸范围的真实机械语义 | 机械/工艺 | Mechanical Capability Sheet | Packaging Capability | `TODO_SITE_CONFIRMATION` |
| `SITE-008` | — | 抓具尺寸、最大箱重、旋转限制、标签方向 | 机械/机器人 | Gripper/Robot Constraint Sheet | Recipe Validation | `TODO_SITE_CONFIRMATION` |
| `SITE-009` | — | PalletType、有效区域、最大高度/载荷 | 工艺/机械 | Pallet Specification | Recipe / Geometry | `TODO_SITE_CONFIRMATION` |
| `SITE-010` | — | Barcode → FinishedMaterial/PackagingMaterial 正式映射 | 工艺/IT | Material Mapping Contract | Material Resolver | `TODO_SITE_CONFIRMATION` |
| `SITE-011` | — | 下层输送与人工码垛区域最终关系 | 机械/工艺 | Line Flow Sign-off | Layout / Bypass Flow | `TODO_SITE_CONFIRMATION` |
| `SITE-012` | — | S1/S2/Pick 端到端节拍预算 | 设备/PLC/软件 | Timing Budget | Timeout / Performance Gate | `TODO_SITE_CONFIRMATION` |
| `SITE-013` | `WEB-001` | Edge/Windows 目标版本、更新策略、企业策略 | 客户 IT/交付 | Client Compatibility Matrix | Kiosk / Browser Support | `TODO_SITE_CONFIRMATION` |
| `SITE-014` | `WEB-002` | HTTPS 证书发行/轮换方案 | 客户 IT/交付 | PKI/TLS Runbook | Cookie/TLS/Deployment | `TODO_SITE_CONFIRMATION` |
| `SITE-015` | SAD v2 缺项 | 日志、追溯、审计、原始帧保留周期 | 客户/产品 | Retention Policy | Capacity / Archive / Compliance | `TODO_SITE_CONFIRMATION` |
| `SITE-016` | `WEB-003` | HMI 不可用时是否允许继续新自动事务 | 工艺/PLC/客户 | HMI Offline Production Policy | Runtime Gate / Recovery | `TODO_SITE_CONFIRMATION` |

## 2.1 PRD/SAD 映射对照表

> 本对照表用于关闭 `DOC-GAP-001`：以 PRD `SITE-001`～`SITE-016` 为 Canonical ID，将 SAD 旧 `SITE-001..012 + WEB-001..003` 全部对齐到 Canonical 编号。`PRD 引用` 列指向 PRD v2.0.0-DRAFT 的章节；`SAD 旧 ID` 列指向 SAD v2.0.0-DRAFT §33.1 现场 TBC 表中的历史编号；`Owner` 与 `签署状态` 保持与 §2 Canonical Mapping 一致，不引入新现场值。所有 `签署状态` 在责任方完成签字前保持 `TODO_SITE_CONFIRMATION`。

| Canonical SITE ID | PRD 引用 | SAD 旧 ID | Owner | 签署状态 |
| --- | --- | --- | --- | --- |
| `SITE-001` | PRD §38.1 现场 TBC | `SITE-001`（SAD §33.1） | 工艺/客户 | `TODO_SITE_CONFIRMATION` |
| `SITE-002` | PRD §38.1 现场 TBC | `SITE-002`（SAD §33.1） | 设备供应商 | `TODO_SITE_CONFIRMATION` |
| `SITE-003` | PRD §38.1 现场 TBC | `SITE-003`（SAD §33.1） | PLC | `TODO_SITE_CONFIRMATION` |
| `SITE-004` | PRD §38.1 现场 TBC | `SITE-004`（SAD §33.1） | PLC/工艺 | `TODO_SITE_CONFIRMATION` |
| `SITE-005` | PRD §38.1 现场 TBC | `SITE-005`（SAD §33.1） | 产品/工艺 | `TODO_SITE_CONFIRMATION` |
| `SITE-006` | PRD §38.1 现场 TBC | `SITE-006`（SAD §33.1） | 机械/PLC | `TODO_SITE_CONFIRMATION` |
| `SITE-007` | PRD §38.1 现场 TBC | `SITE-007`（SAD §33.1） | 机械/工艺 | `TODO_SITE_CONFIRMATION` |
| `SITE-008` | PRD §38.1 现场 TBC | `SITE-008`（SAD §33.1） | 机械/机器人 | `TODO_SITE_CONFIRMATION` |
| `SITE-009` | PRD §38.1 现场 TBC | `SITE-009`（SAD §33.1） | 工艺/机械 | `TODO_SITE_CONFIRMATION` |
| `SITE-010` | PRD §38.1 现场 TBC | `SITE-010`（SAD §33.1） | 工艺/IT | `TODO_SITE_CONFIRMATION` |
| `SITE-011` | PRD §38.1 现场 TBC | `SITE-011`（SAD §33.1） | 机械/工艺 | `TODO_SITE_CONFIRMATION` |
| `SITE-012` | PRD §38.1 现场 TBC | `SITE-012`（SAD §33.1） | 设备/PLC/软件 | `TODO_SITE_CONFIRMATION` |
| `SITE-013` | PRD §38.1 现场 TBC | `WEB-001`（SAD §33.1） | 客户 IT/交付 | `TODO_SITE_CONFIRMATION` |
| `SITE-014` | PRD §38.1 现场 TBC | `WEB-002`（SAD §33.1） | 客户 IT/交付 | `TODO_SITE_CONFIRMATION` |
| `SITE-015` | PRD §38.1 现场 TBC | SAD v2 缺项（待 SAD 下一批准版本补齐 Retention 项） | 客户/产品 | `TODO_SITE_CONFIRMATION` |
| `SITE-016` | PRD §38.1 现场 TBC | `WEB-003`（SAD §33.1） | 工艺/PLC/客户 | `TODO_SITE_CONFIRMATION` |

合计 16 项 Canonical SITE ID（`SITE-001`～`SITE-016`），覆盖 SAD 旧 12 项 `SITE-*` + 3 项 `WEB-*` + 1 项 SAD v2 缺项（`SITE-015` Retention）。所有 `签署状态` 保持 `TODO_SITE_CONFIRMATION`，本对照表不引入任何现场值变更。

## 3. Alias 处理

| 历史 ID | Canonical ID | 处理 |
| --- | --- | --- |
| `WEB-001` | `SITE-013` | 文档、Issue、Test Case 和配置迁移到 Canonical ID；历史记录保留 Alias。 |
| `WEB-002` | `SITE-014` | 文档、Issue、Test Case 和配置迁移到 Canonical ID；历史记录保留 Alias。 |
| `WEB-003` | `SITE-016` | 文档、Issue、Test Case 和配置迁移到 Canonical ID；历史记录保留 Alias。 |

`SEC-RISK-001` 是安全偏离，不属于 SITE 编号，不得改名为 `SITE-014` 或其他 SITE ID。

## 4. 状态机

```text
Unconfigured → Drafted → Reviewed → Signed → Activated → Superseded
                                                       │
                                                       └── 回滚后标记 Superseded (Rolledback)
```

| 状态 | 含义 | 允许的下一状态 |
| --- | --- | --- |
| `Unconfigured` | 未指派具名 Owner，无 ICD 草稿。所有字段保持 `TODO_SITE_CONFIRMATION`。 | `Drafted` |
| `Drafted` | 具名 Owner 已指派，ICD 草稿编制中。 | `Reviewed`、`Unconfigured`（撤销指派，需审计记录） |
| `Reviewed` | ICD 评审中或评审完成待签署。 | `Signed`、`Drafted`（要求返工） |
| `Signed` | 责任方完成签字，工件具备 Version/Hash。 | `Activated`、`Superseded` |
| `Activated` | Server 完成 Schema/Binding 校验、受影响测试和受控激活。 | `Superseded`、`Superseded (Rolledback)` |
| `Superseded` | 被新版本取代，保留只读。 | 终态 |
| `Superseded (Rolledback)` | `Activated` 后回滚，保留只读和回滚原因。 | 终态 |

- `Unconfigured` 是状态枚举值（指 ICD 工件生命周期阶段）；`TODO_SITE_CONFIRMATION` 是字段占位符（指具体现场值未签署）。`Unconfigured` 状态下所有字段值必须为 `TODO_SITE_CONFIRMATION`、`Unknown` 或 `Unconfigured`，不得使用演示值。
- `Signed`：责任方完成签字，工件具备 Version/Hash。
- `Activated`：Server 完成 Schema/Binding 校验、受影响测试和受控激活。
- 签字不自动等于激活；激活失败必须保持上一 Active Version。
- 现场值发生变化必须形成新版本，不能原地覆盖已签署工件。
- 状态机与 `docs/icd/site-contract-icd-template.md` 第 0.1 节、`docs/traceability/site-owner-tracking.md` 第 3 节保持一致；任何变更必须三处同步更新。
- 具名 Owner/Approver 指派与状态变更的审计追踪见 `docs/traceability/site-owner-tracking.md`。

## 5. Gate

进入相关生产功能前必须满足：

- 代码、数据库 Seed、Simulation 和前端不包含对应 SITE 项的演示生产默认值。
- Contract/ICD 使用 `docs/icd/site-contract-icd-template.md` 或经批准的等价模板。
- Owner/Approver 指派与签署状态在 `docs/traceability/site-owner-tracking.md` 中可审计追踪；未指派项保持 `Unconfigured`，具名字段保持 `TODO_SITE_CONFIRMATION`。
- 签署工件进入 Release Evidence，并记录 SHA256、Owner 和生效日期。
- Contract Test/HIL/FAT Test Case 明确引用 Canonical SITE ID。
- 配置导入执行 Dry Run、Diff、Validation 和 Activation Audit。
- `Phase 0 Exit Gate` P0F-010 关闭条件："`SITE-001..016` Owner 明确；实现所需项已签署，其余保持 Unconfigured/Unknown"（见 `docs/governance/phase-0-deviations-and-gates.md` 第 4 节）。本映射文件与 `site-owner-tracking.md` 共同构成该关闭条件的可审计证据。
