# DPS Contract 版本与兼容策略

- Policy Version：`1.0.0`
- 状态：Active engineering baseline
- 适用范围：HTTP API、SignalR、Bootstrap/Snapshot、Command、Problem Details、数据库 Schema、SITE Contract 与发布包。

## 版本轴

| 版本 | 语义 |
|---|---|
| Product Version | 产品功能版本 |
| `ReleaseId` | 同一发布包内 Server/HMI/Updater 的不可变 Build Identity |
| API Contract Version | HTTP payload 与行为兼容性 |
| Realtime Contract Version | SignalR Envelope/Event 兼容性 |
| DPS Schema Version | `dps.db` Migration 版本 |
| Identity Schema Version | `identity.db` Migration 版本 |
| SITE Contract Version | 版本化现场参数与配置 Hash |

## SemVer

- Major：删除/改名字段、改变类型或单位、收紧既有有效值、改变状态机语义、删除 Event/endpoint。
- Minor：新增可选字段、Event Type、endpoint 或兼容枚举值。
- Patch：不改变机器语义的说明、错误文案和 Schema 注释修正。
- `-draft.N`：仍可迭代；每次变更同步 Manifest、Traceability 与 Contract Test。
- `-candidate`：工程候选；兼容性约束等同已发布版本，破坏性变更必须形成新版本。

从 `2.0.0-candidate` 提升为 `2.0.0` 必须满足：Schema/Test 全绿、兼容性 Diff 可接受、Snapshot/Realtime 语义确定、Manifest 同步、阻断 TBC 关闭。是否提升由可复现 Evidence 决定，不依赖会议或签字状态。

## HTTP API

API Major 固定进入 route `/api/v1`。Minor/Patch 通过 Manifest、Bootstrap 和 OpenAPI 标识。

- JSON 字段使用 `camelCase`。
- 时间使用 UTC ISO 8601/RFC 3339；HMI 本地化显示。
- 重量、长度、角度必须明确单位。
- DTO 不暴露 Domain、SqlSugar、EF Identity 或协议 SDK 类型。
- 枚举序列化为稳定字符串；已发布值不得改名或复用。
- 并发资源携带 `version`，写入使用 `expectedVersion` 或等价 ETag。
- 历史查询必须分页。

失败使用 `application/problem+json`：

```text
code
correlationId
fieldErrors?
disabledReason?
recoveryHint?
```

`code` 是机器 Contract；`title/detail` 可本地化，不用于程序分支。

## Command Contract

```text
commandId
expectedVersion?
reason?
clientTimestamp
payload
```

Application Command 状态：

```text
Requested → Validating → Accepted → Executing
→ Completed / Rejected / Failed / TimedOut / Cancelled / Unknown
```

`Queued`、`Sending`、`ProtocolSucceeded`、`ProtocolRejected` 与 `ConnectionLost` 是 Transport 状态，不等于机械完成。

- 相同 `commandId`、主体和 canonical payload 返回已有状态，不重复业务效果。
- 相同 `commandId` 但主体、类型或 payload 不同，返回 `409 CommandIdPayloadMismatch`。
- 旧 `expectedVersion` 返回 `409 VersionConflict`。
- HTTP `202` 只表示命令已持久化接收。
- `Unknown` 必须进入查询/对账，不能自动解释为成功或失败。

## Session 与再认证

- Workstation Lock 是 Server-signed Cookie claim，不是 Pinia、DOM 或 LocalStorage 事实。
- Locked Session 阻断 Snapshot、Hub negotiation、Query、Command 与 Reauthenticate；Logout/Unlock 保持可达。
- Unlock 使用当前用户密码并复用 Identity lockout；成功后重建 Cookie，不继承旧近期再认证。
- 高风险 endpoint 同时要求权限、`DPS.RecentReauthentication`、Reason 和业务门禁。

## Realtime Contract

Hub 是 `/hubs/runtime`，客户端方法是 `RuntimeEvent`。统一 Envelope：

```text
serverEpoch
snapshotVersion
streamSeq
occurredAt
type
data
```

- `serverEpoch` 在 Server Runtime 每次启动时变化。
- `streamSeq` 在同一 Epoch 内严格单调递增。
- Snapshot 携带完成时的最后序列。
- 断线、缺号、乱序、Epoch 或 `ReleaseId` 变化后重新 Bootstrap/Snapshot。
- Event 只在业务事务 commit 后发布；SignalR 失败不回滚业务事实。

Snapshot 与 Hub 必须使用“先连接并缓冲”或 `afterStreamSeq` Replay，禁止无 Buffer/Replay 的有缺口衔接。

## Release 与数据库

- Server、HMI、Updater Manifest 的 `ReleaseId` 必须相同。
- HMI Bootstrap 同时校验 `ReleaseId` 和 Contract Major。
- 不一致时进入 `VersionMismatch`，阻断高风险和依赖实时状态的 Command。
- `index.html` 使用 no-cache，Hash Asset 可 immutable cache；禁止 PWA Service Worker。
- `dps.db` 与 `identity.db` 分别维护 SchemaVersion 和 Migration History。
- 禁止 Production 启动时 Auto CodeFirst。
- Migration 记录版本、Checksum、前置版本、Dry Run、Backup 与回滚语义。
- 两库没有分布式事务；跨库 Projection 使用显式 Outbox/补偿和可观察状态。
- Backup Manifest 记录两库 Hash、SchemaVersion、`ReleaseId` 与 BackupEpoch。

## SITE Contract

现场事实统一使用 `SITE-001`～`SITE-016`。未知值保持 `TODO_SITE_CONFIRMATION`、`Unconfigured` 或 `Unknown`；演示 IP、Port、NodeId、重量、公差、坐标与厂商命令不得成为 Production Default。

现场事实变化必须形成新版本，重新生成配置 Snapshot/Hash，执行 Binding 校验和受影响测试，再受控激活。状态与发布影响由 `tbc-register.json` 管理。

## Change workflow

Contract 变更在同一 Change 中完成：

1. 更新 Authoring DTO/Schema。
2. 更新 `contract-manifest.json`。
3. 生成 OpenAPI/Realtime Schema。
4. 执行兼容性 Diff。
5. 更新前端生成类型。
6. 更新 Contract Test。
7. 更新 `traceability.json`。
8. 记录 `ReleaseId` 兼容策略。
9. 涉及现场事实时更新 `tbc-register.json` 和版本化配置。

## Release gate

以下任一成立时不得发布 Production：

- Command/Payload/Error/Event Catalog 不闭合。
- Snapshot/Realtime 无缺口语义未实现。
- OpenAPI/Realtime Schema 未生成或 Contract Test 失败。
- Production 阻断 TBC 仍开放。
- 实现使用演示值绕过 `TODO_SITE_CONFIRMATION`。
- `SEC-RISK-001` 补偿控制 Evidence 缺失。
- 双数据库、迁移、Backup 或 rollback 门禁失败。
