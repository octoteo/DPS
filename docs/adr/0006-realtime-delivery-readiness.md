# ADR-0006：Realtime Outbox Delivery 纳入 ServiceReady

- 状态：Accepted
- 日期：2026-08-11

## 决策

- SignalR Transport Connected 不等于 Runtime Event Delivery 可用。
- `RealtimeOutboxDispatcher` 必须记录最近成功周期、最近尝试、连续失败、批次大小和稳定 Failure Code。
- 未完成首次成功周期、读取失败、发布失败、Outbox 不变量损坏或超过 15 秒没有成功周期时，Realtime Delivery 为 Unready。
- Bootstrap、Runtime Snapshot 和 `/health/service-ready` 必须投影同一 Delivery Readiness。
- Runtime Hub 新连接必须满足 `DPS.RealtimeDeliveryReady`；Delivery 变为 Unready 后，Connection Reaper 强制断开现有 Runtime Hub。
- Delivery Unready 时统一 Command Submit 入口返回 Problem Details 503；Command Status Query 继续开放用于对账。
- HMI 在 `ServiceReady=false` 时清除 Runtime Snapshot、保持 Stale，并以 5 秒低频执行完整 Bootstrap 重试；不得继续显示 Live。

## 边界

- Delivery Readiness 只证明 Server Outbox → SignalR 发布循环健康，不证明 PLC、Robot、Camera、Scale 或 OperationalReady。
- Poison Event 仍执行 Fail Stop，防止客户端在没有序列缺口信号的情况下无限保持过期投影。
- 当前 15 秒 Stale 门槛属于平台运行策略，不是现场设备超时；如需修改必须同步 Manifest、Options Validation 和 Fault Test。

## 验证

- Health State 初始、成功、失败、过期与恢复 Unit Test。
- Corrupt Outbox / Publish Retry Runtime Test。
- Health、Bootstrap、Snapshot、Hub Negotiate 和 Connection Reaper Integration Test。
- HMI Stale → 低频 Bootstrap → Snapshot → Live Integration Test。
