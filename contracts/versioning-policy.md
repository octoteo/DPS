# DPS Contract Versioning Policy

- 文档状态：Draft
- Policy Version：`1.0.0-draft.1`
- 日期：2026-08-14
- 适用范围：HTTP API、SignalR、Bootstrap/Snapshot、Command、Problem Details、数据库 Schema、SITE ICD、发布包

> 本策略是 Phase 0 冻结候选，不构成 PRD/SAD 批准。Production Candidate 版本必须经过产品、架构、前端、后端、测试、PLC/设备和交付评审。

## 1. 版本轴

DPS 不用单一版本号掩盖不同兼容边界：

| 版本 | 语义 | 示例 |
| --- | --- | --- |
| Product Version | 产品功能版本 | `2.0.0` |
| ReleaseId | 同一发布包内 Server/HMI/Updater 的不可变 Build Identity | CI 生成，不手填 |
| API Contract Version | HTTP payload 与行为兼容性 | `2.0.0-candidate` |
| Realtime Contract Version | SignalR Envelope/Event 兼容性 | `2.0.0-candidate` |
| DPS Schema Version | `dps.db` Schema/Migration 版本 | Phase 0 待冻结 |
| Identity Schema Version | `identity.db` Schema/Migration 版本 | Phase 0 待冻结 |
| SITE Contract Version | 已签署现场 ICD/机械/工艺 Contract 版本 | Site 独立版本 |

## 2. SemVer 规则

公共 Contract 使用 SemVer：

- Major：删除/改名字段、改变字段类型或单位、收紧既有有效值、改变状态机语义、删除 Event/Endpoint。
- Minor：新增可选字段、新增 Event Type、新增 Endpoint、新增兼容枚举值。
- Patch：不改变机器语义的说明、错误文案和 Schema 注释修正。
- `-draft.N`：尚未冻结的 Phase 0 候选；允许迭代，但每次变更仍需更新 Manifest、Traceability 和 Contract Test。
- `-candidate`：工程已准备冻结的 Phase 0 候选；OpenAPI、Realtime JSON Schema、Command/Error/Event Catalog 与 Contract Test 已对齐，但仍需 PRD/SAD 批准、SITE-001~016 签署以及 Phase 0 Freeze Gate 闭合后才能提升为正式 `2.0.0`。candidate 期间兼容性约束等同已冻结版本，任何破坏性变更必须形成新版本和 Change Record。

### 2.1 candidate 期间的兼容性约束

- candidate 不允许引入破坏性变更；如需破坏性变更，必须先回退至 `-draft.N` 并重新进入 Freeze Gate。
- candidate 不允许隐式提升为正式 `2.0.0`；提升动作必须由 PRD/SAD 批准记录、`contract-manifest.json` 中 `freezeStatus` 字段同步更新为 `frozen`，并同步生成新版本 OpenAPI/Realtime Schema。
- candidate 期间发现的所有不一致必须以 Contract Test 失败或 TODO 形式记录，不得在未批准情况下静默修改 Schema。

已冻结版本禁止直接覆盖；任何变化形成新版本和 Change Record。

## 2.2 从 candidate 提升至 2.0.0 的条件

以下条件全部满足后，才能将 Contract 版本从 `2.0.0-candidate` 提升为 `2.0.0`：

1. PRD/SAD 评审通过并签字，且 `sourceDocuments` 中 PRD/SAD 状态由 `draft` 改为 `approved`。
2. SITE-001~016 中所有 SITE-dependent Contract 由责任方签字；其余 SITE 项保持 `TODO_SITE_CONFIRMATION`，但实现不得使用替代演示值激活。
3. Snapshot/SignalR 无缝衔接方案已在 PRD/SAD 中选定一个并冻结。
4. OpenAPI、Realtime JSON Schema 与 Contract Test 全部通过，且 Schema `$id` / `contractVersion` 字段同步更新为 `2.0.0`。
5. `contract-manifest.json` 中 `freezeStatus` 由 `candidate` 改为 `frozen`，并记录 `frozenDate`。
6. HTTP `SEC-RISK-001` 偏离和双数据库交付门禁仍按 `docs/governance/phase-0-deviations-and-gates.md` 处理。

## 3. HTTP API

### 3.1 路由

API Major 固定进入 Route：`/api/v1`。Minor/Patch 不进入 URL，通过 Contract Manifest、Bootstrap 和 OpenAPI 标识。

### 3.2 DTO

- JSON 字段采用 `camelCase`。
- 时间使用 UTC ISO 8601/RFC 3339 表达；前端只负责本地化显示。
- 重量、长度、角度必须由字段名或 Unit 字段明确，不允许依赖页面上下文猜测。
- API DTO 不暴露 Domain Entity、SqlSugar Entity、EF Identity Entity 或协议 SDK 类型。
- 枚举序列化为稳定字符串；已发布值不得改名或复用。
- 需要并发保护的资源携带 `version`，写入使用 `expectedVersion` 或标准 ETag/If-Match 等价机制。
- 历史查询必须分页；分页 Contract 在首个历史 Endpoint 合入前冻结。

### 3.3 Problem Details

所有失败使用 `application/problem+json`，扩展字段固定为：

```text
code
correlationId
fieldErrors?
disabledReason?
recoveryHint?
```

`code` 是机器 Contract；`title/detail` 可以本地化，不用于程序分支。

## 4. Command Contract

公共命令请求：

```text
commandId
expectedVersion?
reason?
clientTimestamp
payload
```

公共 Application Command 状态冻结候选为：

```text
Requested
Validating
Accepted
Executing
Completed
Rejected
Failed
TimedOut
Cancelled
Unknown
```

`Queued`、`Sending`、`ProtocolSucceeded`、`ProtocolRejected`、`ConnectionLost` 是 Transport 状态，不得解释为机械完成。

幂等规则：

- 相同 `commandId`、相同主体和相同 canonical payload 返回已有命令状态，不重复产生业务效果。
- 相同 `commandId` 但主体、Command Type 或 payload 不同，返回 `409 CommandIdPayloadMismatch`。
- 旧 `expectedVersion` 返回 `409 VersionConflict`。
- HTTP `202 Accepted` 只表示命令已被持久化接收；最终状态由 SignalR 或 `GET /api/v1/commands/{id}` 提供。
- `Unknown` 必须进入查询/对账路径，不能自动解释为成功或失败。

### 4.1 Session Lock 与近期再认证

- Workstation Lock 是 Server-signed Cookie claim，不是 Pinia/DOM/LocalStorage 事实。
- Locked Session 的 Permission Policy 必须阻断 Snapshot、Hub negotiation、Query/Command 和 Reauthenticate；Logout/Unlock 保持可达。
- Unlock 必须使用当前用户密码并复用 Identity lockout；成功后重建 Cookie 且不得继承旧近期再认证。
- Reauthenticate 成功只签发 5 分钟有界 claim；高风险 Endpoint 必须同时要求权限、`DPS.RecentReauthentication`、Reason 以及业务门禁。
- 凭据校验失败的 `401` 不等于原 Cookie Session 失效；前端只对 Unlock/Reauthenticate 使用该显式例外，其余 `401` 仍清理 Session。

## 5. Realtime Contract

Hub 固定为 `/hubs/runtime`，客户端方法冻结候选为 `RuntimeEvent`。所有 Event 使用同一 Envelope：

```text
serverEpoch
snapshotVersion
streamSeq
occurredAt
type
data
```

序列规则：

- `serverEpoch` 在 Server Runtime 每次启动时变化。
- `streamSeq` 在同一 Epoch 内严格单调递增。
- Snapshot 携带应用完成时的 `lastStreamSeq`；当前前端字段名暂为 `streamSeq`，冻结时必须统一命名与语义。
- 断线、缺号、乱序、Epoch 变化或 ReleaseId 变化后，客户端进入 Stale/VersionMismatch 并重新 Bootstrap/Snapshot。
- Event 只能在对应业务事务 Commit 后发布；SignalR 失败不得回滚已提交业务事实。

### 5.1 Snapshot/Hub 无缝衔接

Phase 0 必须从以下方案中冻结一个：

1. Hub 先连接并缓冲 Event，再获取 Snapshot，丢弃 `streamSeq <= lastStreamSeq` 后连续应用；或
2. Snapshot 后用 `afterStreamSeq` 订阅 Server 的有界 Replay Buffer。

禁止使用“先 Snapshot、后连接 Hub、没有 Replay/Buffer”的有缺口方案。

## 6. ReleaseId 与兼容行为

生产部署采用 Server/HMI 同包发布：

- Server、HMI、Updater Manifest 的 ReleaseId 必须相同。
- HMI 在 Bootstrap 同时校验 ReleaseId 和 Contract Major。
- ReleaseId 不一致时进入 `VersionMismatch`，阻断所有高风险和依赖实时状态的 Command。
- `index.html` 使用 no-cache；Hash Asset 可 immutable cache；不使用 PWA Service Worker。
- 升级后 ReleaseId 变化必须重新 Bootstrap/Snapshot，不能沿用旧内存 Projection。

## 7. 数据库 Schema

`dps.db` 与 `identity.db` 分别拥有独立 SchemaVersion 和 Migration History：

- 禁止生产启动时 Auto CodeFirst。
- Migration 包含版本、Checksum、前置版本、Dry Run 结果、Backup 要求和 Rollback/不可逆说明。
- 发布 Manifest 声明支持的最小/最大 SchemaVersion。
- 两库不存在分布式事务；任何跨库 Projection 必须通过显式 Outbox/补偿和可观察状态完成。
- Backup Manifest 必须同时记录两个数据库的 Hash、SchemaVersion、ReleaseId 和 BackupEpoch。

## 8. SITE Contract

现场事实采用 `SITE-001`～`SITE-016` 作为唯一编号。未签署值必须保持 `TODO_SITE_CONFIRMATION`/Unconfigured/Unknown；演示 IP、Port、NodeId、重量、公差、坐标和厂家命令不得成为 Production Default。

SITE Contract 的破坏性变化必须：

1. 形成新 Site Contract Version；
2. 重新生成配置 Snapshot 与 Hash；
3. 完成 Binding Compile/Validate；
4. 执行受影响的 Protocol Contract/HIL Test；
5. 经责任方重新签字后激活。

## 9. Change Workflow

任何 Contract 变更必须在同一 Change 中完成：

1. 更新 Authoring DTO/Schema；
2. 更新 `contract-manifest.json`；
3. 生成并提交 OpenAPI/Realtime Schema；
4. 执行兼容性 Diff；
5. 更新前端生成类型；
6. 更新 Contract Test；
7. 更新 Phase 0 Traceability；
8. 记录 ReleaseId 兼容策略；
9. 若涉及现场事实，更新并重新签署 SITE Contract。

## 10. Freeze Gate

以下任一成立时 Contract 仍为 Draft：

- PRD/SAD 未评审批准；
- Command Type/Payload 或 Error Code Catalog 未闭合；
- Snapshot/SignalR 无缝衔接方案未冻结；
- OpenAPI/Realtime Schema 未生成或 Contract Test 未通过；
- 必需 SITE 项仍未签署且实现使用了替代演示值；
- HTTP 风险接受和双数据库交付门禁未满足。
