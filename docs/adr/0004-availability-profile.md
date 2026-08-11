# ADR-0004：首版可用性范围

- 状态：Accepted
- 日期：2026-08-11

## 决策

首版目标定义为 **Single-node High Reliability**：Windows Service 自动恢复、SQLite WAL、短事务、Single Writer、Inbox/Outbox、幂等 Command、Snapshot 重建、PLC/设备对账和可验证 Backup/Restore。

首版不宣称跨主机 Active-Active High Availability。SQLite 单写者、单 Server 和设备独占 Session 仍构成主机级单点；HMI/Edge 故障与 Server 进程崩溃可隔离或恢复，但整机、磁盘和站点级故障需要运维恢复。

## 待冻结指标

- `TODO_SITE_CONFIRMATION`：RTO。
- `TODO_SITE_CONFIRMATION`：RPO。
- `TODO_SITE_CONFIRMATION`：UPS 与断电保持时间。
- `TODO_SITE_CONFIRMATION`：Windows Service Recovery 次数与退避。
- `TODO_SITE_CONFIRMATION`：Backup 周期、异机副本和恢复演练频率。

## 未来跨主机 HA 的前置条件

如客户要求消除整机单点，必须另立架构版本并同时引入：可仲裁的 Leader Election、Fencing Token、外部高可用数据库、Data Protection Key 共享、SignalR Scale-out、设备 Session 主从切换和 PLC 侧唯一控制者 Contract。仅启动第二个 Server 进程不构成 HA，反而可能造成双写和重复机械动作。
