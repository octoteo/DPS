---
documentId: DPS-WI-PRODUCTION-SINGLE-WRITER-KERNEL
title: Production Single Writer 与设备副作用日志内核
version: 1.0.0
status: Completed
canonical: false
---

# Production Single Writer 与设备副作用日志内核

## 目标事务图

```mermaid
sequenceDiagram
    participant C as Command Runtime
    participant W as Production Single Writer
    participant DB as production.db
    participant D as Device Dispatch Worker
    participant IO as DeviceRuntime
    C->>W: 已持久化 Command
    W->>DB: Tx A：业务意图 + Device Outbox + Realtime Outbox
    D->>DB: 领取 Outbox + 写 Dispatch Journal
    D->>IO: 派发 I/O（不持有 Single Writer）
    IO-->>D: 结果或无法证明
    D->>W: SideEffectResult
    W->>DB: Tx B：Inbox 去重 + 业务事实 + Audit + Realtime Outbox
```

| 中文概念 | Code / Schema | 不变量 |
|---|---|---|
| 生产单一写入者 | `ProductionCoordinator` | 所有业务事实提交串行；不得等待设备网络 I/O |
| 业务意图 | `production_intents` | 与设备 Outbox 在 Tx A 原子提交 |
| 设备发件箱 | `device_outbox` | 派发前持久化；同一 `idempotency_key` 只允许一个副作用 |
| 派发日志 | `device_dispatch_journal` | 调用设备前先记录 Dispatch；已派发未终结一律不可证明为失败 |
| 设备收件箱 | `device_inbox` | 按 `result_id` 去重；重复结果不得重复推进业务事实 |
| 副作用审计 | `side_effect_audit` | 保存稳定结果分类、协议码与 Evidence，不覆盖原始记录 |

## 范围

- 保持 `ProductionCommandStatus` 的现有成员和 wire 表达不变。
- 在 Application 层新增与协议无关的副作用意图、派发结果和持久化端口。
- 把现有 Command Executor 的业务写入调度到 `ProductionCoordinator` 的单读者队列。
- 新增独立 Device Dispatch Worker；网络 I/O 只发生在 Worker，结果回送 Single Writer。
- 在 `0006` 后追加 Migration `0007`，不修改 `0001..0006` 的 SQL 或 checksum。
- 为 Tx A、Dispatch、Tx B、重复结果和重启未终结派发提供故障注入测试。

## 非目标

- 本工作项不定义 S1、S2、Pick、Place 的具体 PLC Binding、序列位宽或完成条件。
- 本工作项不创建 `RecoveryCase`；只保留 R8 可消费的 Unknown 与 Dispatch Evidence。
- 本工作项不把设备传输成功解释为机械动作完成。
- 不猜测现场设备地址、ErrorCode 或超时值。

## 状态与结果语义

```mermaid
stateDiagram-v2
    [*] --> NotDispatched
    NotDispatched --> DispatchedButUnknown: Dispatch 后取消/超时/断线/进程终止
    NotDispatched --> ProtocolRejected: 本地协议或 Binding 拒绝
    NotDispatched --> RemoteRejected: 远端明确拒绝
    NotDispatched --> RemoteFailed: 远端明确执行失败
    NotDispatched --> Succeeded: 远端结果满足对应完成 Contract
```

| `SideEffectOutcome` | Command 映射 | 重试规则 |
|---|---|---|
| `NotDispatched` | 保持可调度状态 | 仅允许同一持久化意图与幂等键重新领取 |
| `DispatchedButUnknown` | `Unknown` | 禁止自动生成等价副作用，交由恢复对账 |
| `ProtocolRejected` | `Failed` | 保存原始协议码；未知映射 fail-closed |
| `RemoteRejected` | `Rejected` | 保存远端拒绝 Evidence |
| `RemoteFailed` | `Failed` | 保存远端失败 Evidence |
| `Succeeded` | `Completed` | Tx B 原子推进事实、Audit 与 Realtime Outbox |

## Contract 与兼容影响

- `ProductionCommandStatus` 不新增、删除或重命名成员。
- 副作用结果是内部 Application/Persistence Contract；本工作项不新增 HTTP endpoint 或 Realtime event。
- `command_records` 与 `outbox_events` 保持既有列和读取兼容性。
- 新表由 `0007` 追加；既有 `0006` 数据库可原地升级，ValidateOnly 对缺少 `0007` fail-closed。

## Crash-point 规则

| 崩溃点 | 恢复结论 |
|---|---|
| Tx A 前/回滚 | 无 Device Outbox；`NotDispatched` |
| Tx A 后、领取前 | Outbox 保持 Pending，可按同一幂等键领取 |
| Dispatch Journal 后、I/O 前 | 无法证明未派发；重启标记 `DispatchedButUnknown` |
| I/O 返回后、Tx B 前 | 无法证明业务已提交；重启标记 `DispatchedButUnknown` |
| Tx B 后、Ack 前 | Inbox `result_id` 去重；重放不重复推进 |

## 验收矩阵

| ID | 条件 | Evidence |
|---|---|---|
| `WI-PSW-001` | Tx A 原子提交业务意图、Device Outbox、Command 与 Realtime Outbox | Persistence Integration Test |
| `WI-PSW-002` | Device I/O 执行期间 Single Writer 仍可提交无关命令 | Runtime Concurrency Test |
| `WI-PSW-003` | Dispatch 后取消、超时、断线或未捕获异常统一成为 `DispatchedButUnknown` | Fault Injection Test |
| `WI-PSW-004` | 重复 `result_id` 只提交一次业务事实与 Audit | Idempotency Test |
| `WI-PSW-005` | 重启时未终结 Dispatch 保留 Journal 并进入 Unknown | Recovery Test |
| `WI-PSW-006` | `0006` 原地升级到 `0007`，历史 Migration checksum 不变 | Migration Test |

## 实现映射

| 边界 | 实现 |
|---|---|
| Application Contract | `backend/src/Domec.DPS.Application/Commands/ProductionSideEffects.cs` |
| Single Writer | `backend/src/Domec.DPS.Runtime/Commands/ProductionCoordinator.cs`、`ISingleWriterCommandExecutor` |
| Device Dispatch | `backend/src/Domec.DPS.Runtime/Commands/DeviceSideEffectDispatchWorker.cs` |
| Tx A / Tx B / Journal | `backend/src/Domec.DPS.Persistence.SqlSugar/Commands/SqlSugarProductionSideEffectStore.cs` |
| Migration | `BusinessDatabaseMigrator` 的追加版本 `0007` |
| 并发与崩溃验证 | `ProductionSideEffectRuntimeTests`、`SqlSugarProductionSideEffectStoreTests` |
