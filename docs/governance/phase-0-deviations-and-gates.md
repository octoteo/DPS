# Phase 0 偏离登记与门禁

- 文档状态：Draft / Gate Open
- 日期：2026-08-11
- 适用范围：DPS v2.0.0-DRAFT 架构冻结与 Production Candidate 准入

> `Accepted` 的 ADR 只表示该工程方向已经记录，不表示 PRD/SAD、SITE Contract、安全偏离或 Production Candidate 已获正式批准。

## 1. 偏离与缺口登记

| ID | 类型 | 描述 | 决策/当前状态 | 生产影响 | 关闭条件 |
| --- | --- | --- | --- | --- | --- |
| `ARCH-DEV-001` | Architecture Deviation | SAD 当前描述单一 `dps.db`，实施决策改为 `dps.db` + `identity.db`。 | ADR-0002 已记录；Release Gate Open。 | 双库不能跨库原子提交；备份、恢复和 Schema 兼容需要双库证据。 | 双库 Schema/Migration、SecurityAudit、Backup Manifest、Restore Reconciliation 和故障测试全部通过。 |
| `SEC-RISK-001` | Security Deviation | 允许隔离 LAN 使用 HTTP，并允许本地/远端在相同 RBAC 下使用相同功能。 | ADR-0003 `Accepted with Risk`；站点风险签署未完成。 | 与 PRD `SEC-011`、`TECH-005/009` 和 SAD ADR-010/22.3 冲突；Cookie 无法启用 Secure，网络内容无机密性/完整性保护。 | 具名风险 Owner/站点/有效期签署；补偿控制和渗透/网络证据完成；发布报告明确该 P0 未通过，或迁移到 HTTPS 后关闭偏离。 |
| `DOC-GAP-001` | Documentation Gap | SAD 使用 `SITE-001..012 + WEB-001..003`，PRD 使用 `SITE-001..016`。 | 已由统一映射定义；源 SAD 尚未批准修订。 | Issue、配置和测试可能引用错误 ID；SAD 缺 Retention 项。 | 所有新工件仅使用 Canonical SITE ID；SAD 下一批准版本合并映射。 |
| `CONTRACT-GAP-001` | Contract Gap | PRD Command 状态图含 `Sending`，前端公共状态不含，Device 文档将其定义为 Transport 状态。 | Contract Policy 候选：公共 Application 状态不含 `Sending`。 | 不冻结会导致 HTTP/SignalR/UI 状态漂移。 | OpenAPI、Realtime Schema、C# 和 TypeScript 使用同一枚举并通过 Contract Test。 |
| `RTM-GAP-001` | Reliability Gap | “先 Snapshot、后连接 Hub”没有 Replay/Buffer 时存在事件丢失窗口。 | 方案待 Phase 0 冻结。 | HMI 可能显示连续但实际漏事件。 | 选择 Buffer 或 Replay 方案；完成缺号、乱序、Epoch、Snapshot 竞态测试。 |
| `HA-SCOPE-001` | Scope Gap | 当前 ADR-003 是单 Server/SQLite 单节点架构，不是跨主机 Active-Active HA。 | 待产品/交付确认 Availability Claim。 | “高可用”宣传可能超过可验证能力。 | 冻结单节点 RTO/RPO/SLO 与 SCM/UPS/Recovery 证据；若要求消除主机单点，另立架构变更。 |

## 2. 双数据库门禁

### 2.1 数据所有权

| 数据库 | 权威数据 | 禁止事项 |
| --- | --- | --- |
| `dps.db` / SqlSugar | Material、Recipe、Production、Command、Inbox/Outbox、生产 Audit、Recovery | 不保存密码哈希，不由 EF Identity 管理；生产写入不得绕过 Single Writer。 |
| `identity.db` / EF Core Identity | Users、Roles、Claims/Permissions、Password、Lockout、SecurityStamp、SecurityAudit | 不保存生产完成事实；不得通过跨库事务伪装原子性。 |

身份变更与 SecurityAudit 必须在 `identity.db` 同一事务完成。统一审计页面可以读取两个来源，或通过 Identity Outbox 投影到 `dps.db`；投影失败必须可观察和重试。

### 2.2 Migration Gate

- 两库分别维护 SchemaVersion、Migration History 和 Checksum。
- 生产禁止 Auto CodeFirst。
- 每个发布包声明支持的最小/最大双库 SchemaVersion。
- Migration 提供 Dry Run、升级前一致性备份、失败恢复和不可逆说明。
- 新版本 Server 不得在未识别 Schema 上启动 Operational Runtime。

### 2.3 Backup/Restore Gate

Backup Manifest 至少包含：

```text
ReleaseId
BackupEpoch
dpsDb.SchemaVersion / SHA256
identityDb.SchemaVersion / SHA256
ConfigurationVersion / SHA256
CreatedAtUtc
CreatedBy
BackupMethod
```

> **实现状态（2026-08-14）：** 已实现 `BackupManifestGenerator`（`backend/src/Domec.DPS.Persistence.SqlSugar/Backup/BackupManifestGenerator.cs`），生成符合上述字段的 `BackupManifest` JSON，包含双库 SHA256 和从 `schema_history` / `__EFMigrationsHistory` 读取的 SchemaVersion。首次安装时表不存在返回 `0000`。已通过 `BackupManifestGeneratorTests` 覆盖 Manifest 生成、SHA256 计算、JSON 序列化往返、VACUUM INTO 备份一致性和空库场景。DI 已在 `Persistence.SqlSugar/DependencyInjection.cs` 注册。

Restore 必须在 Maintenance/受控停机执行，并在恢复后校验：

1. 两库 integrity/schema；
2. Identity 与 Data Protection/Session 策略；
3. 未完成业务事务、Inbox/Outbox；
4. PLC/设备权威状态；
5. ReleaseId/Schema 兼容性；
6. 重新计算 ServiceReady/OperationalReady。

> **实现状态（2026-08-14）：** 已实现 `RestoreValidator`（`backend/src/Domec.DPS.Persistence.SqlSugar/Backup/RestoreValidator.cs`）和 `RestoreResult` 模型，覆盖以下校验项：
>
> | # | 校验项 | 实现状态 | 说明 |
> | --- | --- | --- | --- |
> | 1 | 双库 integrity/schema | ✅ 已实现 | `PRAGMA integrity_check`、`journal_mode=WAL`、`foreign_key_check` |
> | 2 | Identity 与 Data Protection/Session 策略一致性 | ✅ 已实现 | 校验 `sessions` 表存在性与行数；详细策略由 Identity 模块加载时重算 |
> | 3 | 未完成业务事务、Inbox/Outbox 可见性 | ✅ 已实现 | 查询 `command_records` 中 Validating/Accepted/Executing 状态和 `outbox_events` 未发布行 |
> | 4 | PLC/设备权威状态 | ⚠️ TODO_SITE_CONFIRMATION | 需要现场设备证据（HIL/FAT/SAT + 签署 ICD），软件层返回 Warning |
> | 5 | ReleaseId/Schema 兼容性 | ✅ 已实现 | 校验双库 SchemaVersion 与预期值一致；ReleaseId 严格匹配由调用方比对 BackupManifest |
> | 6 | ServiceReady/OperationalReady 重新计算 | ✅ 已实现 | 基于前述校验结果重新计算 `ServiceReady` 和 `OperationalReady` |
>
> 演练脚本：`system-tests/backup-restore/Run-BackupRestoreDrill.ps1`（兼容 Windows PowerShell 5.1 和 PowerShell 7，显式检查 native command 退出码，输出 JSON 报告）。

## 3. LAN HTTP 门禁

### 3.1 必须持续可见的非符合项

在 HTTP 模式下：

- `SEC-011` 不得标记 Passed。
- Cookie `Secure` 无法启用。
- 登录凭据、Cookie、Command 和状态可能被同网段监听或篡改。
- “离线”“内网”不能作为加密和完整性保护的等价替代。

### 3.2 最低补偿控制证据

| 控制 | 必需证据 |
| --- | --- |
| 独立 OT VLAN、禁止办公网/互联网路由 | 网络拓扑、交换机/路由 ACL、现场检查记录 |
| Windows Firewall Allowlist | 导出规则、端口扫描、批准客户端清单 |
| HttpOnly + SameSite=Strict Cookie | Integration Test、浏览器 Cookie 审计 |
| Anti-forgery | 跨站/缺 Token/错误 Token 测试 |
| RBAC 与后端逐命令授权 | 角色矩阵、直接 API 越权测试 |
| CommandId/ExpectedVersion/Audit | Idempotency、Conflict、Audit Contract Test |
| PLC/Server Mode、Quality、State、Interlock | HIL/FAT 负向测试 |
| Manual/Jog Hold Watchdog | Disconnect、PointerCancel、WindowBlur、Server Timeout 测试 |
| 可切换 HTTPS | 配置验证、证书 Runbook 或 PoC |

### 3.3 风险签署字段

Production Release 前必须填写，不能保留空白批准：

```text
SiteId
RiskOwner
Approver
AcceptedScope
EffectiveDate
Expiry/ReviewDate
ApprovedClientRange
CompensatingControlEvidence
ResidualRisk
RollbackToHttpsPlan
```

## 4. Phase 0 Exit Gate

以下全部完成前，状态保持 `Draft / Gate Open`：

- [ ] PRD v2.0.0 与 SAD v2.0.0 完成正式评审；当前不得勾选。
- [ ] ADR、Contract Versioning、Command/Error/Event Catalog 冻结。
- [ ] Snapshot/SignalR 无缺口握手通过 PoC 和测试。
- [ ] 双数据库 Schema、Migration、Backup/Restore Contract 冻结。
- [ ] `SEC-RISK-001` 完成站点级具名签署，或恢复 HTTPS 基线。
- [ ] `SITE-001..016` Owner 明确；实现所需项已签署，其余保持 Unconfigured/Unknown。
- [ ] PLC/TCP ICD 模板建立并由 PLC/设备方接受。
- [ ] OpenAPI/Realtime Schema 可生成，TypeScript Client 可重现生成。
- [ ] Requirement → Module → Contract → Test → Evidence Traceability 完整。
- [ ] Availability Claim、RTO/RPO 和单节点边界获得产品/交付确认。

## 5. Production Candidate Gate

Phase 0 Exit 不等于 Production Candidate。进入 Production Candidate 还必须具备：

- Contract、Security、Persistence、Protocol Integration 自动化测试报告；
- HIL/FAT 的真实 PLC/设备证据；
- 双库恢复演练；
- Server/Edge/SignalR/SQLite 故障注入与长稳报告；
- SBOM、漏洞、许可证、签名与 Release Manifest；
- 所有未通过 P0 和 Accepted Risk 的明确发布声明。
