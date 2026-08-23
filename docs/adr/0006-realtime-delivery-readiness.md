---
documentId: ADR-0006
title: Realtime 交付就绪
version: 1.0.0
status: Accepted
canonical: true
documentType: architecture-decision
---

# ADR-0006：Realtime 交付就绪

## 决策摘要图

```mermaid
flowchart LR
    Outbox[Realtime Outbox] --> Dispatcher[Dispatcher]
    Dispatcher --> SignalR[SignalR]
    Dispatcher --> Readiness[Delivery Readiness]
    Readiness --> Health[ServiceReady]
    Readiness --> Bootstrap[Bootstrap / Snapshot]
    Readiness --> Hub[Runtime Hub Gate]
```

| 中文概念 | Code / API 映射 | 含义 |
|---|---|---|
| 实时交付就绪 | `RealtimeDeliveryReady` | Outbox 到 SignalR 发布循环健康 |
| 服务就绪 | `ServiceReady` | 对外统一投影交付状态 |
| 连接回收 | `Connection Reaper` | 就绪丢失后断开旧 Hub |

## 决策

| 条件 | 行为 |
|---|---|
| 未完成首次成功周期 | Realtime Delivery 为 Unready |
| 读取/发布失败或 Outbox 损坏 | Unready，Poison Event Fail Stop |
| 超过 15 秒没有成功周期 | Unready |
| Unready 时新建 Hub | 拒绝连接 |
| Unready 时已建 Hub | Connection Reaper 强制断开 |
| Command Submit | 返回 Problem Details `503` |
| Command Status Query | 保持开放用于对账 |
| HMI | 清除快照、标记 Stale，每 5 秒完整 Bootstrap |

该 Readiness 只证明 Server Outbox 到 SignalR 的发布循环，不证明 PLC、Robot、Camera、Scale 或 OperationalReady。
