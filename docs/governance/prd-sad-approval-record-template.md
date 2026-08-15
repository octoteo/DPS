# PRD/SAD v2.0.0 批准记录模板

- 文档状态：Draft / Awaiting Review Sign-off
- 模板版本：1.0
- 日期：2026-08-14
- 关联 checklist：[PRD/SAD v2.0.0 评审 Checklist](./prd-sad-review-checklist.md)
- 关联门禁：[Phase 0 偏离登记与门禁 §4 Phase 0 Exit Gate](./phase-0-deviations-and-gates.md)
- 关联实施计划：[DPS 工业平台实施计划](../plans/dps-platform-implementation.md)
- 默认占位符：`TODO_SITE_CONFIRMATION`

> 本模板用于记录 PRD v2.0.0-DRAFT 与 SAD v2.0.0-DRAFT 正式评审会议的结论与签字。所有字段在评审会议形成正式结论前必须保持 `TODO_SITE_CONFIRMATION`，不得伪造任何签字或批准。`Approved` 仅在评审会议形成正式结论后由具名签字人填写，并由四眼原则复核。

## 1. 评审会议信息

```text
ReviewMeetingId: TODO_SITE_CONFIRMATION
ReviewDate: TODO_SITE_CONFIRMATION
# 评审日期（UTC），不得早于签字日期
ReviewStartTime: TODO_SITE_CONFIRMATION
# 评审开始时间（本地时区 + UTC）
ReviewEndTime: TODO_SITE_CONFIRMATION
ReviewLocation: TODO_SITE_CONFIRMATION
# 评审地点或会议平台（线上/线下）
Facilitator: TODO_SITE_CONFIRMATION
# 评审主持人（姓名 / 职务 / 联系渠道）
Scribe: TODO_SITE_CONFIRMATION
# 评审记录人（姓名 / 职务 / 联系渠道）
MeetingMinutesRef: TODO_SITE_CONFIRMATION
# 评审会议纪要引用（路径或文档 ID + SHA256）
```

### 1.1 参与人清单

| 角色 | 姓名 | 职务 | 联系渠道 | 所属组织 | 出席状态 |
| --- | --- | --- | --- | --- | --- |
| 产品 | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 架构 | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 交付 | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 安全 | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 现场 | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |

> 出席状态允许值：`Present`、`Absent`、`Proxy`（代理人，需附授权依据）、`Written Review`（书面评审，需附 SHA256）。任一角色为 `Absent` 时评审结论不得标记为 `Approved`。

## 2. 评审文档版本

```text
PRD.Title: DPS · 多麦智能码垛系统 生产级产品需求文档（PRD）—— ASP.NET Core + Vue 技术路线同步版
PRD.Version: v2.0.0-DRAFT
PRD.Date: 2026-08-10
PRD.Path: docs/DPS_PRD_v2.0.0_ASPNETCore_Vue_生产级产品需求文档.md
PRD.SHA256: TODO_SITE_CONFIRMATION

SAD.Title: DPS · 多麦智能码垛系统 系统架构设计文档（SAD）—— ASP.NET Core + Vue 生产级架构
SAD.Version: v2.0.0-DRAFT
SAD.Date: 2026-08-10
SAD.Path: docs/DPS_SAD_v2.0.0_ASPNETCore_Vue_生产级架构设计.md
SAD.SHA256: TODO_SITE_CONFIRMATION

ADR.Baseline: ADR-0001～ADR-0007
ADR.Path: docs/adr/
ADR.SHA256: TODO_SITE_CONFIRMATION

RequirementMatrix.Path: docs/traceability/phase-0-requirement-matrix.md
RequirementMatrix.SHA256: TODO_SITE_CONFIRMATION

SITE.Mapping.Path: docs/traceability/site-id-mapping.md
SITE.Mapping.SHA256: TODO_SITE_CONFIRMATION

DeviationsAndGates.Path: docs/governance/phase-0-deviations-and-gates.md
DeviationsAndGates.SHA256: TODO_SITE_CONFIRMATION

ImplementationPlan.Path: docs/plans/dps-platform-implementation.md
ImplementationPlan.SHA256: TODO_SITE_CONFIRMATION

ReviewChecklist.Path: docs/governance/prd-sad-review-checklist.md
ReviewChecklist.SHA256: TODO_SITE_CONFIRMATION
```

> SHA256 在评审会议当天计算并填入，作为评审对象不可篡改的证据。评审会议结束后任何文档变更必须形成新版本并重新进入评审。

## 3. 评审结论

```text
ReviewConclusion: TODO_SITE_CONFIRMATION
# 允许值：
#   Approved               - 全部 5 方签字且无未关闭条件
#   Approved with Conditions - 至少 1 方签字但存在未关闭条件；条件清单见 §4
#   Rejected               - 任何参与方明确否决或关键 P0 完整性缺失
DecisionDate: TODO_SITE_CONFIRMATION
# 评审结论形成日期（UTC）
NextReviewDate: TODO_SITE_CONFIRMATION
# 下次复核日期（UTC）；Approved with Conditions 必填， Approved 可填 N/A
```

### 3.1 评审依据

| 评审依据 | 引用 | 评审确认 |
| --- | --- | --- |
| 评审 Checklist 完整性 | [prd-sad-review-checklist.md](./prd-sad-review-checklist.md) §1～§6 | `TODO_SITE_CONFIRMATION` |
| PRD 差异清单（与 v1.3.0） | [prd-sad-review-checklist.md](./prd-sad-review-checklist.md) §2 | `TODO_SITE_CONFIRMATION` |
| SAD 差异清单（含 ADR-0002～ADR-0007） | [prd-sad-review-checklist.md](./prd-sad-review-checklist.md) §3 | `TODO_SITE_CONFIRMATION` |
| P0 完整性检查 | [prd-sad-review-checklist.md](./prd-sad-review-checklist.md) §4 | `TODO_SITE_CONFIRMATION` |
| 冲突规则确认 | [prd-sad-review-checklist.md](./prd-sad-review-checklist.md) §5 | `TODO_SITE_CONFIRMATION` |
| SITE ID 映射一致性（DOC-GAP-001 Resolved） | [site-id-mapping.md](../traceability/site-id-mapping.md) §0 §2.1 | `TODO_SITE_CONFIRMATION` |
| Phase 0 偏离登记（ARCH-DEV-001 / SEC-RISK-001 / CONTRACT-GAP-001 / RTM-GAP-001 / HA-SCOPE-001） | [phase-0-deviations-and-gates.md](./phase-0-deviations-and-gates.md) §1 | `TODO_SITE_CONFIRMATION` |

### 3.2 结论语义

- **Approved**：PRD v2.0.0-DRAFT 与 SAD v2.0.0-DRAFT 通过评审，可作为 Production Candidate 重构基线；`dps-platform-implementation.md` 中"PRD/SAD 技术路线批准"复选框可勾选；Phase 0 Exit Gate 中"PRD v2.0.0 与 SAD v2.0.0 完成正式评审"可勾选。
- **Approved with Conditions**：PRD/SAD 通过评审但存在未关闭条件；条件必须登记到 §4 条件清单并设定 Owner 与 DueDate；每个条件在关闭前必须在 Release Evidence 报告中持续可见；`dps-platform-implementation.md` 中"PRD/SAD 技术路线批准"复选框在全部条件关闭后才可勾选。
- **Rejected**：PRD/SAD 未通过评审；触发文档修订流程；修订后重新进入 [prd-sad-review-checklist.md](./prd-sad-review-checklist.md) 评审；`dps-platform-implementation.md` 中"PRD/SAD 技术路线批准"复选框不得勾选。

## 4. 条件清单（如果有）

> 仅在 `ReviewConclusion = Approved with Conditions` 时填写。每个条件必须有独立 `ConditionId`、`Owner`、`DueDate`、`CloseCriteria`、`Status`。条件状态变更必须形成新版本记录，不得原地覆盖。

```text
ConditionsCount: TODO_SITE_CONFIRMATION
# 条件总数；Approved 填 0，Rejected 填 N/A
```

| ConditionId | Description | Owner | DueDate (UTC) | CloseCriteria | Status |
| --- | --- | --- | --- | --- | --- |
| `CONDITION-001` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `CONDITION-002` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `CONDITION-003` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `CONDITION-004` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `CONDITION-005` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |

> Status 允许值：`Open`、`In Progress`、`Closed`、`Withdrawn`（需附理由）。条件关闭必须由 Owner 签字并由四眼原则复核。`Closed` 条件不删除，保留为审计证据。

### 4.1 已识别的强制条件候选（评审会议必须确认是否纳入 §4）

以下条件候选源自 [phase-0-deviations-and-gates.md](./phase-0-deviations-and-gates.md) §1 中尚未关闭的偏离/缺口。评审会议必须逐项确认是否作为 `Approved with Conditions` 的条件：

| 偏离/缺口 ID | 描述 | 候选关闭条件 | 是否纳入 §4 |
| --- | --- | --- | --- |
| `ARCH-DEV-001` | SAD 当前描述单一 `dps.db`，实施决策改为 `dps.db` + `identity.db` | 双库 Schema/Migration、SecurityAudit、Backup Manifest、Restore Reconciliation 和故障测试全部通过 | `TODO_SITE_CONFIRMATION` |
| `SEC-RISK-001` | 隔离 LAN 使用 HTTP，与原 HTTPS P0 冲突 | 具名风险 Owner/站点/有效期签署；补偿控制和渗透/网络证据完成；或迁移到 HTTPS 后关闭偏离 | `TODO_SITE_CONFIRMATION` |
| `CONTRACT-GAP-001` | PRD Command 状态图含 `Sending`，前端公共状态不含 | OpenAPI、Realtime Schema、C#、TypeScript 使用同一枚举并通过 Contract Test | `TODO_SITE_CONFIRMATION` |
| `RTM-GAP-001` | Snapshot/SignalR 无 Replay/Buffer 时存在事件丢失窗口 | 选择 Buffer 或 Replay 方案；完成缺号、乱序、Epoch、Snapshot 竞态测试 | `TODO_SITE_CONFIRMATION` |
| `HA-SCOPE-001` | ADR-003 是单节点架构，不是跨主机 Active-Active HA | 冻结单节点 RTO/RPO/SLO 与 SCM/UPS/Recovery 证据；若要求消除主机单点，另立架构变更 | `TODO_SITE_CONFIRMATION` |
| `DOC-GAP-001` | SAD 旧编号未合并到 Canonical SITE ID | SAD 下一批准版本合并 `SITE-001`～`SITE-016`（已 Resolved，剩余动作 = SAD 合并） | `TODO_SITE_CONFIRMATION` |

## 5. 签字字段

### 5.1 五方签字（必填）

```text
Product.Signatory: TODO_SITE_CONFIRMATION
Product.SignatoryTitle: TODO_SITE_CONFIRMATION
Product.SignatoryContact: TODO_SITE_CONFIRMATION
Product.SignatureDate: TODO_SITE_CONFIRMATION
Product.SignatureHash: TODO_SITE_CONFIRMATION

Architecture.Signatory: TODO_SITE_CONFIRMATION
Architecture.SignatoryTitle: TODO_SITE_CONFIRMATION
Architecture.SignatoryContact: TODO_SITE_CONFIRMATION
Architecture.SignatureDate: TODO_SITE_CONFIRMATION
Architecture.SignatureHash: TODO_SITE_CONFIRMATION

Delivery.Signatory: TODO_SITE_CONFIRMATION
Delivery.SignatoryTitle: TODO_SITE_CONFIRMATION
Delivery.SignatoryContact: TODO_SITE_CONFIRMATION
Delivery.SignatureDate: TODO_SITE_CONFIRMATION
Delivery.SignatureHash: TODO_SITE_CONFIRMATION

Security.Signatory: TODO_SITE_CONFIRMATION
Security.SignatoryTitle: TODO_SITE_CONFIRMATION
Security.SignatoryContact: TODO_SITE_CONFIRMATION
Security.SignatureDate: TODO_SITE_CONFIRMATION
Security.SignatureHash: TODO_SITE_CONFIRMATION

Site.Signatory: TODO_SITE_CONFIRMATION
Site.SignatoryTitle: TODO_SITE_CONFIRMATION
Site.SignatoryContact: TODO_SITE_CONFIRMATION
Site.SignatureDate: TODO_SITE_CONFIRMATION
Site.SignatureHash: TODO_SITE_CONFIRMATION
```

### 5.2 签字规则

1. **四眼原则**：`Approver` 与 `RiskOwner` 必须分离；同一自然人不得同时签署多个角色。
2. **现场具名**：所有签字必须是现场可追溯的自然人或岗位责任人；不得填写团队名或"客户"。
3. **签字 Hash**：签字 Hash 为签字工件的 SHA256，签字时由系统计算并冻结，不可篡改。
4. **签字不可逆**：签字后工件 Version/Hash 不可篡改；现场值或文档变更必须形成新版本并重新签字。
5. **未签字占位**：未完成签字的字段必须保持 `TODO_SITE_CONFIRMATION`，不得写入空白、`N/A` 或演示值。
6. **代理签字**：如使用代理签字，必须附授权依据（授权人、授权范围、授权有效期），并在 §1.1 出席状态中标记为 `Proxy`。

### 5.3 签字状态机

签字工件遵循 [site-id-mapping.md](../traceability/site-id-mapping.md) §4 状态机：

```text
TODO_SITE_CONFIRMATION
→ Drafted
→ Reviewed
→ Signed
→ Activated
→ Superseded
```

- `Signed`：责任方完成签字，工件具备 Version/Hash。
- `Activated`：Server 完成 Schema/Binding 校验、受影响测试和受控激活。
- 签字不自动等于激活；激活失败必须保持上一 Active Version。

## 6. 归档要求

### 6.1 评审工件归档

1. **工件不可变性**：批准记录签署后 Version/SHA256 进入 Release Evidence，不得原地覆盖。新版本必须通过状态机 `Superseded` 流程。
2. **Release Manifest 关联**：`ReleaseId`、`dpsDb.SchemaVersion`、`identityDb.SchemaVersion`、`ConfigurationVersion` 与批准记录 Hash 双向关联。
3. **会议纪要归档**：评审会议纪要（含出席、议题、讨论、异议、结论）归档至 `docs/governance/` 并记录 SHA256。
4. **冲突与条件登记**：评审中识别的冲突与条件登记至 [phase-0-deviations-and-gates.md](./phase-0-deviations-and-gates.md)（若属于偏离/缺口范畴）。
5. **追溯矩阵更新**：批准记录 ID、版本和 Hash 进入 [Phase 0 Requirement Traceability Matrix](../traceability/phase-0-requirement-matrix.md) 的 Security Evidence 列。
6. **实施计划勾选**：`dps-platform-implementation.md` 中"PRD/SAD 技术路线批准"复选框仅在评审结论为 `Approved` 或 `Approved with Conditions` 且全部条件已关闭后勾选。

### 6.2 持续可见性

- 评审结论为 `Approved with Conditions` 时，未关闭条件必须在每个 Release Evidence 报告中持续可见，直至全部关闭。
- 评审结论为 `Rejected` 时，触发文档修订流程；修订后重新进入 [prd-sad-review-checklist.md](./prd-sad-review-checklist.md) 评审。
- 已批准的 PRD/SAD 如发生业务语义、安全边界、P0 范围、架构决策、ADR、SITE ID 变更，必须重新进入评审流程，不得原地覆盖已批准版本。

### 6.3 复核跟踪

- `NextReviewDate` 进入运维日历，到期前 30 天触发复核提醒。
- 评审结论为 `Approved with Conditions` 时，条件 `DueDate` 进入运维日历，到期前 14 天触发跟进提醒。
- 条件超期未关闭必须升级至 `Facilitator` 与对应角色签字人，并形成新版本批准记录。

### 6.4 归档字段

```text
ApprovalRecord.Id: TODO_SITE_CONFIRMATION
# 批准记录唯一 ID（如 APPROVAL-2026-XXX-001）
ApprovalRecord.Version: TODO_SITE_CONFIRMATION
# 批准记录版本（如 1.0）
ApprovalRecord.SHA256: TODO_SITE_CONFIRMATION
# 批准记录工件 SHA256
ApprovalRecord.ArchivePath: TODO_SITE_CONFIRMATION
# 归档路径（如 docs/governance/archive/）
ApprovalRecord.ArchiveDate: TODO_SITE_CONFIRMATION
# 归档日期（UTC）
ApprovalRecord.ArchivedBy: TODO_SITE_CONFIRMATION
# 归档执行人（姓名 / 职务 / 联系渠道）
```
