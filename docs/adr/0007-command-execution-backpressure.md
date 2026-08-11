# ADR-0007：Command Execution Queue 背压与 Outcome 优先持久化

- 状态：Accepted（Engineering Baseline）
- 日期：2026-08-11
- 适用范围：Single-node High Reliability Runtime

## Context

Command 已持久化为 `Executing` 后，原实现使用 bounded execution channel 的 `TryWrite`。队列饱和时 Runtime 尝试再写一次 `Failed`；若该持久化也失败，当前进程可能留下没有 Executor 的 `Executing`。此外，机械 Outcome 原先与外部 Submit 共用 Coordinator channel，Submit 洪峰可能推迟已发生结果的持久化。

HTTP `202 Accepted` 不能以牺牲已发生机械结果或制造幽灵 Command 为代价。外部新意图可以被背压或在尚未持久化前拒绝，内部 Outcome 不得因相同容量池而丢失。

## Decision

1. Command 先以事务持久化 `Accepted`，再持久化 `Executing`，之后才进入 execution queue。
2. Execution queue 保持 bounded，但使用 `WriteAsync` 背压，不因瞬时容量饱和把已接受 Command 标记为业务失败。
3. Outcome 不再经过 Submit channel；`RecordOutcomeAsync` 直接通过 `RuntimeConsistencyGate` 执行 Load → Transition → Store/Outbox 原子写入。
4. Outcome 持久化失败由 `CommandExecutionWorker` 指数退避重试；Executor 不重复执行机械动作。
5. Coordinator 因 execution queue 饱和而等待时，新的未接受 Submit 最终填满 production queue 并得到明确 Capacity error，不静默丢弃。
6. Host 在已持久化 `Executing`、尚未入队或尚未获得最终 Outcome 时停止，下一次启动按既有 Recovery 规则转为 `Unknown` 并要求对账，不推断成功或失败。

## Consequences

- Execution throughput 受真实 Executor 能力约束，内存队列保持有界。
- 内部 Outcome 不与外部 Submit 争抢同一 Coordinator channel，避免饱和死锁。
- 队列容量不再被解释为机械/业务失败；容量是 Backpressure，不是 Domain outcome。
- 该设计仍不是跨节点 HA。进程崩溃后的在途 Command 必须结合 PLC/设备权威证据完成 Recovery/HIL 验证。

## Verification

- execution capacity=4、1 个阻塞 Executor、6 个 Command 的饱和测试；
- 第 6 个 Submit 被背压，但前 5 个 Outcome 可持续落库并释放容量；
- 全部 Command 最终 `Completed`，不存在 `ExecutionQueueCapacityExceeded`；
- Outcome 持久化注入失败后重试，机械 Executor 仅调用一次；
- 启动 Recovery 将遗留 `Accepted/Executing` 收敛为 `Unknown`。
