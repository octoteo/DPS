# SEC-RISK-001 站点级风险签署模板

- 文档状态：Draft / Awaiting Site Sign-off
- 风险编号：SEC-RISK-001
- 关联 ADR：[ADR-0003 LAN HTTP 安全偏离](../adr/0003-lan-http-security-deviation.md)
- 关联门禁：[Phase 0 偏离登记与门禁 §3 LAN HTTP 门禁](./phase-0-deviations-and-gates.md)
- 默认占位符：`TODO_SITE_CONFIRMATION`
- 日期：2026-08-14

> 本模板仅提供签署字段结构与填写说明。任何字段在站点具名签署完成前必须保持 `TODO_SITE_CONFIRMATION`，不得写入演示值、RC3 占位或未经现场确认的数值。

## 1. 偏离背景

DPS 在隔离 LAN 内允许现场客户端通过 HTTP 访问服务器，远端与本机在相同 RBAC 权限下拥有相同功能。该决策已在 [ADR-0003](../adr/0003-lan-http-security-deviation.md) 以 `Accepted with Risk` 状态记录，但不表示 PRD/SAD、SITE Contract、安全偏离或 Production Candidate 已获正式批准。

`Accepted` 的 ADR 只表示工程方向已经记录，`SEC-RISK-001` 必须在 Production Release 前完成站点级具名签署，或恢复 HTTPS 基线后关闭偏离。在签署完成前：

- `SEC-011` 不得标记 Passed。
- Cookie `Secure` 无法启用。
- 登录凭据、Cookie、Command 和状态可能被同网段监听或篡改。
- “离线”“内网”不能作为加密和完整性保护的等价替代。

## 2. 已知风险清单

源自 ADR-0003，签署方必须确认已阅读并理解：

1. HTTP 无法保护登录凭据、Cookie、命令内容和设备状态的机密性与完整性。
2. 离线网络本身不能防止同网段监听、篡改、Session Hijack 或恶意终端接入。
3. 该决定与 PRD/SAD 的 HTTPS P0 要求冲突，发布证据必须明确标记，不得宣称通过该门禁。
4. Cookie 在 HTTP 模式下无法启用 `Secure`，必须在风险报告中持续可见。
5. 补偿控制（独立 OT VLAN、Firewall Allowlist、Anti-forgery、RBAC、`commandId`、`expectedVersion`、审计、Server/PLC Interlock、Manual/Jog Hold Watchdog）只能降低而非消除残余风险。

## 3. 签署字段

以下 10 个字段在 Production Release 前必须填写，不能保留空白批准。所有未签署值使用 `TODO_SITE_CONFIRMATION`。

```text
SiteId: TODO_SITE_CONFIRMATION
RiskOwner: TODO_SITE_CONFIRMATION
Approver: TODO_SITE_CONFIRMATION
AcceptedScope: TODO_SITE_CONFIRMATION
EffectiveDate: TODO_SITE_CONFIRMATION
Expiry/ReviewDate: TODO_SITE_CONFIRMATION
ApprovedClientRange: TODO_SITE_CONFIRMATION
CompensatingControlEvidence: TODO_SITE_CONFIRMATION
ResidualRisk: TODO_SITE_CONFIRMATION
RollbackToHttpsPlan: TODO_SITE_CONFIRMATION
```

### 3.1 字段填写说明

| 字段 | 填写说明 | 允许值示例 |
| --- | --- | --- |
| `SiteId` | 站点唯一标识。使用 `docs/traceability/site-id-mapping.md` 中的 Canonical SITE ID（`SITE-001`～`SITE-016`）或现场正式站点编号；不得使用 `WEB-*` 历史 Alias。一个站点可拆成多份签署附件，但必须共享 Canonical ID 和明确版本关系。 | `SITE-013` |
| `RiskOwner` | 站点级具名风险 Owner，必须是现场可追溯的自然人或岗位责任人，包含姓名、职务、联系渠道与签署日期。不得填写团队名或“客户”。 | `张三 / 客户 IT 主管 / it-lead@site` |
| `Approver` | 批准人，必须与 `RiskOwner` 分离（四眼原则）或由更高授权层级签署。同样需要姓名、职务、联系渠道与签署日期。 | `李四 / 工厂厂长 / plant-manager@site` |
| `AcceptedScope` | 明确接受 HTTP 偏离的范围：受影响站点、网络段、客户端集合、DPS 服务端节点、生效 ReleaseId 和 SchemaVersion。范围外站点必须保持 HTTPS 或 `Unconfigured`。 | `SITE-013 OT VLAN, ReleaseId=dps-2.0.0-rc3, SchemaVersion=...` |
| `EffectiveDate` | 签署生效日期（UTC），不得早于签署日期。在生效日期前不得激活 HTTP 模式。 | `2026-09-01T00:00:00Z` |
| `Expiry/ReviewDate` | 签署过期或强制复核日期（UTC）。到期后偏离自动失效，必须重新签署或恢复 HTTPS。建议最长不超过 12 个月。 | `2027-08-31T00:00:00Z` |
| `ApprovedClientRange` | 批准通过 HTTP 访问 DPS 的客户端地址范围（CIDR 或显式 IP 列表），必须与 Windows Firewall Allowlist 和 OT VLAN ACL 一致。范围外客户端必须被 Firewall 拒绝。 | `192.168.10.0/24` |
| `CompensatingControlEvidence` | 引用 [sec-risk-001-compensating-controls.md](./sec-risk-001-compensating-controls.md) 中 9 项补偿控制证据的 Version/SHA256 与归档位置。每项控制必须 `Pass` 或明确标注 `SITE Blocked` 并附缓解措施。 | `CC-01: topo-v1.0.0.sha256=...` |
| `ResidualRisk` | 在补偿控制全部落实后仍然存在的残余风险描述、影响评级（Low/Medium/High）和接受理由。必须明确残余风险不消除 HTTP 的机密性/完整性缺陷。 | `Medium / 同网段监听窗口期残留` |
| `RollbackToHttpsPlan` | 回滚到 HTTPS 基线的计划：触发条件、执行步骤、证书 Runbook（关联 `SITE-014`）、回滚验证测试、负责人和预计完成时间。不得为空或“待定”。 | `触发: 安全事件或签署到期; Runbook: docs/runbooks/https-rollback.md` |

### 3.2 状态机

签署工件遵循 `docs/traceability/site-id-mapping.md` §4 的状态机：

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
- 现场值发生变化必须形成新版本，不能原地覆盖已签署工件。

## 4. 签署流程步骤

1. **草拟（Drafted）**：交付工程师基于本模板填写 `SiteId`、`AcceptedScope`、`ApprovedClientRange`、`CompensatingControlEvidence` 引用，其余字段保持 `TODO_SITE_CONFIRMATION`。生成 Version 和 SHA256。
2. **补偿控制验证**：现场按 [sec-risk-001-compensating-controls.md](./sec-risk-001-compensating-controls.md) 完成 9 项控制证据采集。`SITE Blocked` 项必须附缓解措施并由 `RiskOwner` 确认。
3. **评审（Reviewed）**：`RiskOwner` 评审补偿控制证据完整性、`ResidualRisk` 准确性和 `RollbackToHttpsPlan` 可执行性。评审意见记录在工件版本历史。
4. **签署（Signed）**：`RiskOwner` 与 `Approver` 双方签字（四眼原则），填写 `EffectiveDate` 与 `Expiry/ReviewDate`。签署后工件 Version/Hash 不可篡改。
5. **激活（Activated）**：Server 完成 Schema/Binding 校验、受影响测试和受控激活。激活审计记录 `ReleaseId`、`SchemaVersion`、激活时间和签署工件 Hash。
6. **归档**：签署工件进入 Release Evidence，并记录 SHA256、Owner 和生效日期（见 §5）。
7. **复核或回滚**：到达 `Expiry/ReviewDate` 前必须重新签署或执行 `RollbackToHttpsPlan`。发生安全事件时立即触发回滚评估。

## 5. 签署后归档要求

签署完成并激活后，必须满足以下归档要求：

1. **工件不可变性**：签署工件版本与 SHA256 进入 Release Evidence，不得原地覆盖。新版本必须通过状态机 `Superseded` 流程。
2. **Release Manifest 关联**：`ReleaseId`、`dpsDb.SchemaVersion`、`identityDb.SchemaVersion`、`ConfigurationVersion` 与签署工件 Hash 双向关联。
3. **发布声明**：Production Release 报告必须明确声明 `SEC-RISK-001` 已具名签署，但 `SEC-011`（HTTPS P0）仍未通过，不得宣称通过该门禁。
4. **持续可见性**：Cookie `Secure` 无法启用、HTTP 模式残余风险必须在风险报告和发布声明中持续可见，直至恢复 HTTPS 基线。
5. **复核跟踪**：`Expiry/ReviewDate` 进入运维日历，到期前 30 天触发复核提醒。
6. **回滚就绪**：`RollbackToHttpsPlan` 引用的 Runbook、证书（关联 `SITE-014`）和验证测试必须保持就绪状态，每季度演练一次。
7. **追溯矩阵**：签署工件 ID、版本和 Hash 进入 Requirement → Module → Contract → Test → Evidence Traceability 矩阵的 Security Evidence 列。
