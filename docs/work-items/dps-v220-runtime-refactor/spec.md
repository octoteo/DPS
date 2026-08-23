---
documentId: DPS-WI-V220-RUNTIME-REFACTOR
title: DPS v2.2 Runtime 与完整生产闭环重构
version: 1.0.0
status: Proposed
canonical: false
---

# DPS v2.2 Runtime 与完整生产闭环重构

## 目标变化图

```mermaid
flowchart LR
    当前[健康骨架 / 部分 Communication] --> 通讯[统一设备通讯]
    通讯 --> 生产[Production Single Writer]
    生产 --> 闭环[QR → Scale → S2 → Pick → Place]
    闭环 --> 恢复[Recovery / Reconciliation]
    恢复 --> 多终端[Terminal Trust / Control Lease]
```

| 中文概念 | Code / API 映射 | 目标 |
|---|---|---|
| 连接运行时 | `ConnectionRuntime` | 持有物理连接、重连、Epoch 与共享调度 |
| 设备运行时 | `DeviceRuntime` | 持有逻辑绑定、设备状态和连接引用 |
| 生产单一写入者 | `Production Single Writer` | 串行推进全部生产事实 |
| 恢复案件 | `RecoveryCase` | 承载 Unknown、对账和人工处置 |
| 控制租约 | `ControlLease` | 多终端持续控制的排他所有权 |

## 事实源

- `docs/product/prd.md`
- `docs/product/features/recipe.md`
- `docs/architecture/sad.md`
- `docs/architecture/core-business.md`
- `docs/architecture/device-communication.md`
- Contract、源码和测试用于校准当前实现，不覆盖以上目标事实。

## Current → Target

| 能力 | Current | Target |
|---|---|---|
| Communication | 已有实现，需要按统一运行时边界校准 | 连接/设备双 Runtime 与原子运行图 |
| Recipe/Batch/Production | 以源码与测试重新校准 | 版本化配方、批次快照和生产闭环 |
| Recovery | 已有基础设施，需核对完整恢复矩阵 | Unknown 一等状态和 W1～W5 对账 |
| 多终端控制 | 以源码与测试重新校准 | Terminal Trust、Lease 与本地主控权限 |

## 范围

- Communication、Recipe、Batch、QR/Scale、S2、Pick/Held/Replan/Place、Pallet 控制、Recovery 与多终端控制。
- 只增量改造现有健康骨架，不创建平行 Runtime、第二套设备框架或第二套业务身份。
- 每个能力切片独立建立 Work Item，实施前重新校准源码和测试证据。

## Non-goals

- 不猜测 PLC NodeId、错误码、IP/Port、机器人坐标或安全参数。
- 不在普通软件测试中宣称 HIL、FAT、SAT、72h 或 Production Ready。
- 不以计划中的旧测试数量、百分比或阶段状态作为当前事实。

## Contract 与兼容影响

- `BoxFlowId = Barcode`、Robot 固定服务域、`PalletStationId` 与 Pick/Place 分离保持不变。
- HTTP/API/Realtime 是否升级必须由对应切片基于实际 wire change 决定；本总 Work Item 不预先提升版本。
- Contract 变更必须同步 Schema、Contract Test、兼容策略和 `contracts/traceability.json`。
- Migration 必须追加版本，不改写已发布 Migration。

## 失败与恢复语义

```mermaid
stateDiagram-v2
    [*] --> 未派发
    未派发 --> 已派发
    已派发 --> 成功
    已派发 --> 远端拒绝
    已派发 --> 远端失败
    已派发 --> 结果未知
    结果未知 --> 恢复对账
```

| 中文结果 | Code / API 映射 | 处理 |
|---|---|---|
| 未派发 | `NotDispatched` | 可按同一请求语义重新调度 |
| 结果未知 | `DispatchedButUnknown` | 禁止盲重试，进入 Recovery |
| 协议拒绝 | `ProtocolRejected` | 不提升为远端业务失败 |
| 远端拒绝 | `RemoteRejected` | 保存拒绝 Evidence |
| 远端失败 | `RemoteFailed` | 按 Error Mapping 处理 |
| 成功 | `Succeeded` | 仍需满足对应业务完成条件 |

## TBC

现场参数、真实设备联调、PLC watchdog/dead-man、机械校准和长稳环境由 `contracts/tbc-register.json` 管理。软件边界可验证；Production Release 对阻断项 fail-closed。

## 验收矩阵

| 能力域 | 最低软件验收 |
|---|---|
| Communication | Runtime 边界、共享连接、Epoch、背压、Error Mapping 与版本门禁测试 |
| Recipe/Batch | 不可变发布、确定性排布、批次/在途快照与 TBC 资格测试 |
| Production | QR→Place 正常、重复、乱序、丢失响应和 crash-point 测试 |
| Recovery | Pending/Unknown/Held/Sequence Ambiguous 与重启对账测试 |
| Multi-terminal | Trust、Lease race、disconnect、revoke/takeover 与审计测试 |
| Release | Full PASS；真实环境项保持 `BLOCKED_TBC` 或 `BLOCKED_ENVIRONMENT` |
