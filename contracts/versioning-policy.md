---
documentId: DPS-CONTRACT-VERSIONING
title: DPS Contract 版本与兼容策略
version: 1.1.0
status: Active
canonical: true
documentType: contract-policy
---

# DPS Contract 版本与兼容策略

## 一页版本流

```mermaid
flowchart LR
    Author[DTO / Schema Authoring] --> Generate[生成 OpenAPI / Realtime Schema]
    Generate --> Diff[Compatibility Diff]
    Diff --> Test[Contract Test]
    Test --> Trace[Manifest / Traceability]
    Trace --> Gate[TBC / Release Gate]
    Gate -->|通过| Publish[发布]
    Gate -->|阻断| Blocked[BLOCKED_TBC / FAIL]
```

| 中文概念 | Code / API 映射 | 语义 |
|---|---|---|
| 发布身份 | `ReleaseId` | 同一包内 Server、HMI 与 Updater 的不可变 Build Identity |
| API 合同版本 | `apiContractVersion` | HTTP payload 与行为兼容性 |
| 实时合同版本 | `realtimeContractVersion` | SignalR Envelope 与 Event 兼容性 |
| 生产数据库版本 | `dpsSchemaVersion` | 生产数据库 Migration 版本 |
| 身份数据库版本 | `identitySchemaVersion` | `identity.db` Migration 版本 |
| 现场合同版本 | `siteContractVersion` | 现场配置 Revision 与 Hash |

适用范围包括 HTTP API、SignalR、Bootstrap/Snapshot、Command、Problem Details、数据库 Schema、SITE Contract 与发布包。

## 版本语义

| 变化 | SemVer | 示例 |
|---|---|---|
| 删除或改名字段、改变类型/单位/状态机、删除 Event 或 endpoint | Major | `2.x → 3.0` |
| 新增可选字段、Event Type、endpoint 或兼容枚举值 | Minor | `2.0 → 2.1` |
| 仅说明、错误文案或 Schema 注释 | Patch | `2.0.0 → 2.0.1` |
| 可迭代草案 | `-draft.N` | 每次同步 Manifest、Traceability 与 Test |
| 工程候选 | `-candidate` | 破坏性变更仍必须形成新版本 |

候选提升为稳定版本必须满足 Schema/Test、兼容性 Diff、Snapshot/Realtime、Manifest、阻断 TBC 与可复现 Evidence 门禁。

## HTTP API 规则

API Major 进入 route `/api/v1`。Minor/Patch 通过 Manifest、Bootstrap 与 OpenAPI 标识。

| 项目 | Contract |
|---|---|
| JSON 字段 | `camelCase` |
| 时间 | UTC ISO 8601 / RFC 3339 |
| 单位 | 重量、长度、角度显式携带单位 |
| DTO | 不暴露 Domain、ORM、Identity 或协议 SDK 类型 |
| 枚举 | 稳定字符串；发布后不得改名或复用 |
| 并发 | `version` + `expectedVersion` 或等价 ETag |
| 历史查询 | 必须分页 |

失败使用 `application/problem+json`，稳定字段为 `code`、`correlationId`、`fieldErrors`、`disabledReason` 与 `recoveryHint`。程序只按 `code` 分支，不依赖本地化文案。

## Command 生命周期

```mermaid
stateDiagram-v2
    [*] --> Requested
    Requested --> Validating
    Validating --> Accepted
    Validating --> Rejected
    Accepted --> Executing
    Executing --> Completed
    Executing --> Failed
    Executing --> TimedOut
    Executing --> Cancelled
    Executing --> Unknown
    Unknown --> Reconciling
    Reconciling --> Completed
    Reconciling --> Failed
```

| 规则 | 结果 |
|---|---|
| 相同 `commandId`、主体与 canonical payload | 返回已有状态，不重复业务效果 |
| 相同 `commandId` 但主体、类型或 payload 不同 | `409 CommandIdPayloadMismatch` |
| 旧 `expectedVersion` | `409 VersionConflict` |
| HTTP `202` | 只表示命令已持久化接收 |
| `Unknown` | 必须查询与对账，不自动解释为成功或失败 |

`Queued`、`Sending`、`ProtocolSucceeded`、`ProtocolRejected` 与 `ConnectionLost` 是 Transport 状态，不是机械完成。

## Session 与再认证

| 场景 | 行为 |
|---|---|
| Workstation Lock | 服务端持久化 Session 事实，不依赖 Pinia、DOM 或 LocalStorage |
| Locked Session | 阻断 Snapshot、Hub negotiation、Query、Command 与 Reauthenticate |
| Logout / Unlock | 保持可达；Unlock 复用 Identity lockout |
| Unlock 成功 | 重建 Cookie，不继承旧近期再认证 |
| 高风险 endpoint | 同时要求权限、`DPS.RecentReauthentication`、Reason 与业务门禁 |

## Realtime 合同

```mermaid
sequenceDiagram
    participant H as HMI
    participant B as Bootstrap API
    participant R as Runtime Hub
    participant S as Snapshot API
    H->>B: 获取 ReleaseId / Contract / serverEpoch
    H->>R: 连接并开始缓冲
    H->>S: 获取 Snapshot
    S-->>H: snapshotVersion + lastStreamSeq
    R-->>H: RuntimeEvent(streamSeq)
    H->>H: 丢弃旧序列并连续回放
```

统一 Envelope 包含 `serverEpoch`、`snapshotVersion`、`streamSeq`、`occurredAt`、`type` 与 `data`。

| 条件 | 客户端动作 |
|---|---|
| 同一 Epoch | `streamSeq` 严格单调递增 |
| 断线、缺号或乱序 | 重新 Bootstrap/Snapshot |
| `serverEpoch` 或 `ReleaseId` 变化 | 丢弃旧基线并完整重建 |
| Event 发布失败 | 不回滚已提交业务事实；Realtime 进入 Unready |

Snapshot 与 Hub 必须使用“先连接并缓冲”或 `afterStreamSeq` Replay，禁止无 Buffer/Replay 的有缺口衔接。

## Release 与数据库

| 领域 | 规则 |
|---|---|
| 发布包 | Server、HMI、Updater 的 `ReleaseId` 必须相同 |
| 版本不一致 | 进入 `VersionMismatch`，阻断高风险或依赖实时状态的 Command |
| Web Cache | `index.html` no-cache；Hash Asset 可 immutable；禁止 PWA Service Worker |
| Migration | 禁止 Production Auto CodeFirst；记录版本、Checksum、前置版本、Dry Run、Backup 与回滚 |
| 双库 | 不做分布式事务；跨库 Projection 使用 Outbox/补偿与可观察状态 |
| Backup | Manifest 记录两库 Hash、SchemaVersion、`ReleaseId` 与 BackupEpoch |

## 现场事实合同（SITE Contract）

现场事实使用 `SITE-001..SITE-022`，安全偏离使用 `SEC-RISK-*`，环境证据使用 `ENV-*`。未知值保持 `TODO_SITE_CONFIRMATION`、`Unconfigured` 或 `Unknown`。

演示 IP、Port、NodeId、重量、公差、坐标与厂商命令不得成为 Production Default。现场事实变化必须形成新版本、配置 Snapshot/Hash、Binding 校验和受影响测试。

状态、别名、发布影响与 Evidence 要求由 [TBC Register](tbc-register.json) 管理。

## 变更工作流

1. 更新 Authoring DTO 或 Schema。
2. 更新 `contract-manifest.json`。
3. 生成 OpenAPI、Realtime Schema 与前端类型。
4. 执行 Compatibility Diff 与 Contract Test。
5. 更新 `traceability.json` 和 `ReleaseId` 兼容策略。
6. 涉及现场事实时更新 `tbc-register.json` 与版本化配置。

## 发布门禁

| 阻断条件 | 状态 |
|---|---|
| Command、Payload、Error 或 Event Catalog 不闭合 | `FAIL` |
| Snapshot/Realtime 无缺口语义未实现 | `FAIL` |
| Schema 未生成或 Contract Test 失败 | `FAIL` |
| Production TBC 开放 | `BLOCKED_TBC` |
| 演示值绕过未配置状态 | `FAIL` |
| `SEC-RISK-001` 补偿控制 Evidence 缺失 | `BLOCKED_ENVIRONMENT` |
| 双数据库、Migration、Backup 或 Rollback 门禁失败 | `FAIL` |

机器入口见 [Contract Manifest](contract-manifest.json) 与 [Traceability](traceability.json)。
