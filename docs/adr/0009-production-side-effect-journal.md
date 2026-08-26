---
documentId: ADR-0009
title: Production Single Writer 与设备副作用日志
version: 1.0.0
status: Accepted
canonical: true
---

# ADR-0009：Production Single Writer 与设备副作用日志

## 决策

```mermaid
flowchart LR
    Command --> Writer[Production Single Writer]
    Writer --> TxA[Tx A: Intent + Device Outbox + Realtime Outbox]
    TxA --> Worker[Device Dispatch Worker]
    Worker --> Journal[Dispatch Journal]
    Journal --> Device[DeviceRuntime]
    Device --> Result[SideEffectResult]
    Result --> Writer
    Writer --> TxB[Tx B: Inbox + Fact + Audit + Realtime Outbox]
```

- 生产或配置事实写入由 `ISingleWriterCommandExecutor` 显式标记，并只在 `ProductionCoordinator` 的串行边界内执行。
- `ICommandExecutor` 本身不代表可进入 Single Writer；慢计算和外部 I/O 不得占用 Writer。
- 设备副作用在调用 I/O 前必须先持久化业务意图与 `device_outbox`，并在每次调用前写 `device_dispatch_journal`。
- Device Dispatch Worker 独立执行网络 I/O；结果通过 `IProductionCoordinator` 返回 Writer。
- Tx B 原子提交 Command/业务意图终态、`device_inbox` 去重、`side_effect_audit` 与 Realtime Outbox。
- Dispatch Journal 已提交后发生取消、超时、断线、异常或进程终止，统一收敛为 `DispatchedButUnknown`，禁止自动生成等价副作用。

## 原因

仅把命令状态写成 `Executing` 后直接调用设备，会在进程崩溃时丢失“是否已派发”的证据；把设备调用放进数据库事务或 Single Writer，又会让网络延迟冻结全部生产事实写入。持久化 Outbox/Inbox 和独立 Dispatch Journal 可以把这两个失败域分开，同时保留可恢复、可审计的关联。

## 兼容性

- 公开 `ProductionCommandStatus` 枚举保持不变。
- `SideEffectOutcome` 是独立内部状态机，不能替代 Command 状态。
- Migration 只追加 `0007`；`0001..0006` 的版本、SQL 与 checksum 不变。
- 本 ADR 不把传输成功解释为机械完成；具体工位必须提供能证明完成的业务 Contract。

## 后果

| 后果 | 处理 |
|---|---|
| 需要两个后台路径 | Command Execution 与 Device Dispatch 独立监控、独立重试 |
| 可能产生 Unknown | Recovery 使用 Journal 与现场事实对账，不盲重试 |
| Result 重放 | `device_inbox.result_id` 去重 |
| 未注册 Dispatcher | 不领取 Outbox，保持 `NotDispatched`，不得循环制造 Audit |
| Realtime 断线或序列缺口 | Client 重新 Bootstrap/Snapshot |
