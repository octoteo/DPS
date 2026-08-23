---
documentId: ADR-0007
title: 命令执行背压与 Outcome 优先持久化
version: 1.0.0
status: Accepted
canonical: true
documentType: architecture-decision
---

# ADR-0007：命令执行背压与 Outcome 优先持久化

## 决策摘要图

```mermaid
flowchart LR
    Submit[外部 Submit] --> Persist[Accepted / Executing 持久化]
    Persist --> Queue[有界 Execution Queue]
    Queue --> Executor[机械 Executor]
    Executor --> Outcome[Outcome]
    Outcome --> Gate[RuntimeConsistencyGate]
    Gate --> Store[Store + Outbox]
```

| 中文概念 | Code / API 映射 | 含义 |
|---|---|---|
| 执行背压 | `WriteAsync` | 队列饱和时等待，不制造业务失败 |
| 结果优先持久化 | `RecordOutcomeAsync` | Outcome 不与新 Submit 争用同一通道 |
| 一致性门禁 | `RuntimeConsistencyGate` | 原子 Load、Transition、Store 与 Outbox |

## 问题

旧实现使用 bounded channel 的 `TryWrite`。队列饱和时可能留下没有 Executor 的 `Executing`；机械 Outcome 与外部 Submit 共用容量池，也可能被新请求延迟。

## 决策

1. Command 依次持久化 `Accepted`、`Executing`，再进入执行队列。
2. 有界队列使用 `WriteAsync` 背压，不把容量解释为机械失败。
3. Outcome 直接经 `RuntimeConsistencyGate` 原子落库，不经过 Submit channel。
4. Outcome 持久化失败指数退避重试，Executor 不重复执行动作。
5. 新 Submit 在生产队列满时得到明确 Capacity error，不静默丢弃。
6. 进程停止遗留的 `Accepted/Executing` 在重启后转为 `Unknown` 并对账。

## 后果与验证

| 结果 | 验证 |
|---|---|
| 内存队列有界，吞吐受 Executor 能力约束 | 容量 4、阻塞 Executor、6 个 Command 的饱和测试 |
| Outcome 不被 Submit 洪峰饿死 | 前 5 个 Outcome 可落库并释放容量 |
| 持久化失败不重复机械动作 | 注入失败后 Executor 仍只调用一次 |
| 崩溃后不猜测结果 | Recovery 将遗留状态收敛为 `Unknown` |
