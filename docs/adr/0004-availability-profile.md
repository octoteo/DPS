---
documentId: ADR-0004
title: 单节点高可靠可用性 Profile
version: 1.0.0
status: Accepted
canonical: true
documentType: architecture-decision
---

# ADR-0004：单节点高可靠可用性 Profile

## 决策摘要图

```mermaid
flowchart LR
    Service[Windows Service Recovery] --> Reliable[Single-node High Reliability]
    WAL[SQLite WAL / Single Writer] --> Reliable
    Recovery[Inbox / Outbox / Reconcile] --> Reliable
    Reliable -. 不等于 .-> HA[跨主机 Active-Active HA]
```

| 中文概念 | Code / API 映射 | 含义 |
|---|---|---|
| 单节点高可靠 | `Single-node High Reliability` | 单机内可恢复，不消除主机级单点 |
| 恢复时间目标 | `RTO` | 由现场目标与演练 Evidence 冻结 |
| 恢复点目标 | `RPO` | 由备份策略与演练 Evidence 冻结 |

## 决策

首版采用 Windows Service 自动恢复、SQLite WAL、短事务、Single Writer、Inbox/Outbox、幂等 Command、Snapshot 重建、设备对账与可验证 Backup/Restore。

首版不宣称跨主机 Active-Active High Availability。整机、磁盘与站点故障仍需要运维恢复。

## 待确认指标

| 项目 | 当前状态 |
|---|---|
| RTO / RPO | `TODO_SITE_CONFIRMATION` |
| UPS 与断电保持时间 | `TODO_SITE_CONFIRMATION` |
| Service Recovery 次数与退避 | `TODO_SITE_CONFIRMATION` |
| Backup 周期、异机副本与演练频率 | `TODO_SITE_CONFIRMATION` |

如未来要求跨主机 HA，必须同时设计 Leader Election、Fencing Token、外部高可用数据库、Data Protection Key 共享、SignalR Scale-out、设备 Session 切换和 PLC 唯一控制者 Contract。
