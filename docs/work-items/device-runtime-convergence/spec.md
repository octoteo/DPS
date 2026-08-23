---
documentId: DPS-WI-DEVICE-RUNTIME-CONVERGENCE
title: 统一设备通讯 Runtime 收敛
version: 1.0.0
status: Completed
canonical: false
---

# 统一设备通讯 Runtime 收敛

## 目标运行图

```mermaid
flowchart LR
    App[Application / IDeviceIo] --> Device[DeviceRuntime]
    Device --> Binding[Compiled Binding]
    Device --> Connection[ConnectionRuntime]
    Connection --> Scheduler[有界公平 Scheduler]
    Scheduler --> Driver[OPC UA / Modbus TCP / Custom TCP]
    Graph[ActiveRuntimeGraphSnapshot] --> Device
    Graph --> Connection
```

| 中文概念 | Code / Contract | 不变量 |
|---|---|---|
| 逻辑设备运行时 | `DeviceRuntime` | 不拥有 Session/Socket，只持 Binding 与连接引用 |
| 连接运行时 | `ConnectionRuntime` | 独占物理连接、重连、Epoch 与共享 Scheduler |
| 读取模式 | `ReadMode` | `CacheOnly / PreferCache / RequireFresh` 不可混淆 |
| 激活运行图 | `ActiveRuntimeGraphSnapshot` | 整图不可变并一次原子替换 |
| PLC 错误映射 | `PlcErrorMappingCatalog` | 版本化；未知原值保留并 fail-closed |

## 范围

- 多个引用同一 Connection Profile 的 Logical Device 共享一个 `ConnectionRuntime`。
- 当前 PLC 连接 ID 使用台账 Connection Profile canonical name；正式 PLC Profile 为 `PLC-01.OPCUA`。
- 连接级队列区分 Recovery、Production Command、Fresh Read、Observation，并在类别及 Logical Device 间公平调度。
- `Read/Write/Observe/Invoke` 的 sync/async 入口共享同一 Runtime 与 `DeviceIoOptions`。
- Runtime Graph 完成 Validate → Compile → Probe 后形成不可变候选；激活时一次替换 Device、Connection、Mapping Revision，候选失败保留旧 Active Snapshot。
- 保留现有三协议 Driver、Binding Compiler、Device State Store 与健康投影。

## 非目标

- 不在本工作项实现生产业务 Single Writer、设备 Outbox 或 RecoveryCase。
- 不把 Safety 急停映射到软件优先级队列。
- 不猜测现场 PLC ErrorCode 数值、Interface Version 或真实 Endpoint。

## Contract 与兼容影响

- 现有 async I/O 调用继续可用，默认读取语义为 `CacheOnly`。
- 新增明确携带 `DeviceIoOptions` 的 sync/async overload；同步入口有界等待且不能绕过 Scheduler。
- Connection Profile reference 成为连接共享身份；同一 ID 下协议或 Endpoint 不一致时整图拒绝。
- 未知 PLC ErrorCode 返回稳定合同异常并保留 `RawCode`。

## 失败与恢复

| 场景 | 结果 |
|---|---|
| 共享连接断开 | 所有 lease 收到同一根因，重连后 ConnectionEpoch 增加 |
| 旧 lease 回流 | 旧 Epoch 结果与通知丢弃 |
| Production 队列满 | 显式背压失败，不静默丢弃 |
| Observation 过载 | 允许拒绝/合并，但不能饿死 Production Command |
| 候选图编译失败 | 保留旧 Active Snapshot |
| 未知 PLC ErrorCode | `PLC_ERROR_CODE_UNKNOWN`，原始值保留，生产 fail-closed |

## 验收矩阵

| ID | 条件 | Evidence |
|---|---|---|
| `WI-DRC-001` | 两个 Logical Device 共享一个物理连接，断线后 Epoch 同步增长 | Runtime / Fault Test |
| `WI-DRC-002` | 四类队列与 Logical Device 公平，Production 不被 Observation 饿死 | Scheduler Load Test |
| `WI-DRC-003` | 三种 ReadMode 行为可区分，sync/async 使用同一错误模型 | Contract / Runtime Test |
| `WI-DRC-004` | Active Runtime Graph 单对象原子替换，不出现混合 Revision | Activation Concurrency Test |
| `WI-DRC-005` | 已知/未知 PLC ErrorCode 均保留原始值，未知值 fail-closed | Mapping Contract Test |
| `WI-DRC-006` | OPC UA、Modbus TCP、Custom TCP 与 Fault Matrix 全部通过 | Full Evidence |
