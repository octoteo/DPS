---
documentId: DPS-ARCH-DEVICE-COMMUNICATION
title: DPS 统一多协议设备通讯架构
version: 1.2.0
status: Active
canonical: true
---

# DPS 统一多协议设备通讯架构

**Domec Palletizing System · Unified Industrial Device Communication Architecture**

| 项目 | 内容 |
| --- | --- |
| 文档版本 | **v1.2.0** |
| 文档状态 | **正式发布版 · 评审通过** |
| 产品 | DPS · Domec Palletizing System · 多麦智能码垛系统 |
| 业务基线 | `docs/architecture/core-business.md` |
| 服务端技术栈 | ASP.NET Core · .NET 10 · Windows Service |
| 前端技术栈 | Vue 3 · TypeScript · Edge Kiosk |
| 数据存储 | SQLite WAL |
| 当前现场通信 | PLC ↔ DPS：OPC UA；CAM-01 / CAM-02 / SCALE-01 ↔ DPS：TCP |
| 通讯框架首期能力 | OPC UA、Modbus TCP、Custom TCP |
| 适用范围 | DPS.Server 设备接入、连接运行时、协议驱动、绑定、设备状态、诊断、恢复与配置治理 |
| 编制日期 | 2026-08-16 |
| 编制单位 | Domec / 多麦智能制造 |
| 批准状态 | 开发团队与项目领导评审通过 |

> **文档定位**：本文档定义 DPS 生产级设备通讯底座。它不负责二维码、称重判定、UPPER/LOWER、取箱、放箱、托盘选择等业务决策；它负责以可配置、可诊断、可恢复、可扩展的方式，把稳定的业务设备语义映射到 OPC UA、Modbus TCP、Custom TCP 等具体工业协议。
>
> **核心边界**：DPS Application 依赖稳定的 Logical Device Model，不依赖 NodeId、Modbus Address、TCP 厂商命令。协议写成功不等于业务动作完成；通信层状态不等于生产事实；Unknown 必须是一等状态。

---

# 文档控制与修订记录

## 修订记录

| 版本 | 日期 | 状态 | 主要变化 |
| --- | --- | --- | --- |
| v1.0 | 2026-08-10 | 架构重设计评审基线 | 建立 Device Profile、Binding Profile、DeviceRuntime、Protocol Driver、Device Ledger、统一 Read/Write/Observe/Invoke、Connection Epoch、质量模型和协议切换基线。 |
| v1.1.0 | 2026-08-15 | 生产级架构评审稿 | 增加 ConnectionRuntime、连接共享、公共故障域、Capability Contract、Operation ExecutionSemantics、ActivationStrategy、分级背压和当前 DPS 现场映射。 |
| v1.2.0-DRAFT | 2026-08-15 | 评审稿 | 保留并完善同步/异步双 I/O API；增加 PLC 任务错误码合同与版本化错误码映射；补充任务拒绝与执行失败的错误阶段语义；对文档结构进行有记录的合并和精简，不删除生产语义。 |
| **v1.2.0** | **2026-08-16** | **正式发布版** | 开发团队与项目领导评审通过；经多角色对抗审查，补充 PLC-DPS 接口版本兼容门禁、显式 Read 新鲜度语义、同步/异步 Options 对齐、取消后的远端不确定性、序列号回绕规则、单调时钟 Deadline、Observe 回调隔离与共享订阅去重、ActiveRuntimeGraphSnapshot 原子激活及错误映射动作字段治理；核心分层与协议解耦方案保持不变。 |

## 文档结构合并与精简记录

本版允许对重复章节、重复示例和强相关主题进行合并，但必须满足：**生产语义、约束、失败路径、测试门禁和配置治理要求不得因为文档精简而丢失。**

| 原独立内容 | v1.2.0 处理 | 合并/精简理由 | 语义保留情况 |
| --- | --- | --- | --- |
| Protocol Driver、Driver Registry、ProtocolCapabilities | 合并为“Protocol Driver 架构”与“Protocol Capability Contract”两个主章节 | Registry 属于 Driver 发现机制，Capabilities 属于驱动合同，减少重复解释 | Driver 注册、能力发现、禁止业务 if/else、扩展协议原则全部保留 |
| Device State Store、SourceTimestamp、Quality | 合并为“Device State Store 与质量模型” | 三者共同描述设备当前实况及其可信度 | Good/Uncertain/Bad/Stale/Unknown、SourceTimestamp、ReceivedTimestamp、ProtocolStatus 全部保留 |
| OPC UA / Modbus / Custom TCP 专项指标 | 合并到“审计与可观测性”中的协议专项小节 | 指标属于统一 Observability 体系 | 各协议 Session、RTT、Timeout、Decode、Polling、Subscription 指标全部保留 |
| Protocol Switching Test、故障注入、性能测试 | 合并到“测试架构”与“HIL / FAT / 故障注入” | 均属于验证体系 | 协议切换、断网、迟到响应、错误帧、重启、性能与长稳门禁全部保留 |
| Device Catalog、配置版本治理、配置数据建议 | 分布到 Device Ledger、配置治理、持久化章节 | 避免“同一配置模型”在多个章节重复定义 | Revision、Hash、Active Snapshot、Rollback、不可变运行定义全部保留 |
| 长连接策略与 Runtime Host | 分别并入 ConnectionRuntime、启动/停止章节 | Connection 生命周期已有统一模型 | 长连接、重连、启动顺序、优雅退出全部保留 |
| 外部架构参考 | 移至附录 E | 不阻断正文主线 | 与 PLC4X / EdgeX / Kura / Milo 的设计对照保留 |
| 重复 JSON / C# 示例 | 保留代表性示例，删除仅字段名不同的重复块 | 降低阅读负担 | Schema 约束和关键字段不删减 |

> **结构治理规则**：未来版本如继续合并章节，必须在修订记录或本表登记；如某项合并导致接口语义、错误处理、恢复逻辑或验收条件难以独立审查，应恢复为独立章节。

## 正式发布前多角色对抗审查记录

正式发布前按 PLC/ICD、协议驱动、.NET Runtime、并发可靠性、安全、运维诊断、测试质量和长期维护八个视角进行对抗审查。结论为：**未发现需要推翻核心架构的缺陷；核心架构可正式冻结。** 审查中发现的生产级加固项已合入本正式版。

| 审查视角 | 主要攻击面 | 结论与已纳入优化 |
| --- | --- | --- |
| PLC / ICD | 请求重复、序列号回绕、PLC 程序升级、错误码错配 | 增加序列号回绕/重启语义要求与 PLC-DPS Interface Contract Version 启动门禁 |
| 协议驱动 | Session/Socket 重连、共享连接、迟到数据、重复订阅 | 保留 ConnectionEpoch；增加共享 OPC UA Observation 去重与连接级 Fan-out 原则 |
| .NET Runtime | 同步阻塞、Async 语义漂移、Cancellation 误解 | 同步/异步 Options 完全对齐；定义同步桥接限制与取消阶段语义 |
| 并发可靠性 | Cache/真实设备读混淆、配置半切换、旧事件覆盖新状态 | 增加显式 ReadMode、ActiveRuntimeGraphSnapshot 原子激活和 `(Epoch, Version)` 更新顺序 |
| 安全 | 动态配置驱动错误动作、任意写、证书/凭证 | Error Mapping 中可驱动动作的字段按生产配置治理；继续禁止 HMI 任意协议写入 |
| 运维诊断 | 根因报警风暴、时间跳变、无法还原运行配置 | 增加 RuntimeGraphSnapshotId、ContractVersion、单调 Deadline 与补充指标 |
| 测试质量 | 仅测正常路径、未覆盖取消/回绕/版本不兼容 | 增加 Cancellation-after-dispatch、Seq rollover、Contract mismatch、Graph activation 等 P0 测试 |
| 长期维护 | 驱动/Codec 升级导致配置不兼容 | Binding Compiler 增加 Driver/Codec 兼容性检查与不可变 Active Snapshot 约束 |

---

# 文档导航

1. 架构摘要  
2. 设计背景与业务约束  
3. 架构目标与非目标  
4. 核心设计原则  
5. 系统上下文与当前现场拓扑  
6. 总体分层架构  
7. 核心概念模型  
8. Logical Device 与 Device Profile  
9. Logical Point 与 Logical Operation  
10. Device Ledger 与配置模型  
11. Connection Profile 与连接共享  
12. Binding Profile  
13. Protocol Capability Contract  
14. Operation Binding 执行语义  
15. Binding Compiler  
16. 统一 Device I/O API（同步 / 异步）  
17. Device Runtime  
18. Connection Runtime  
19. Runtime 与 Connection 状态机  
20. Connection Epoch 与数据时序  
21. Protocol Driver 架构  
22. OPC UA Driver  
23. Modbus TCP Driver  
24. Custom TCP Driver  
25. 采集、Observe 与 Timing Profile  
26. 队列、并发与背压  
27. Device State Store 与质量模型  
28. 通信状态与生产事实边界  
29. DPS 任务握手与 PLC 错误码合同  
30. Unknown、Timeout 与对账  
31. 配置版本治理与安全激活  
32. 协议切换与 Activation Strategy  
33. 启动、停止与优雅退出  
34. 故障隔离与公共故障域  
35. 安全设计  
36. 审计与可观测性  
37. 性能与容量  
38. 数据与配置持久化  
39. Server 工程目录与依赖方向  
40. 测试架构  
41. HIL / FAT / 故障注入  
42. 72 小时长稳与生产门禁  
43. 当前 DPS 设备映射基线  
44. 关键 ADR  
45. 架构验收标准  
46. 实施阶段详细设计与 ICD 冻结项  
附录 A：核心接口建议  
附录 B：配置 Schema 示例  
附录 C：错误模型与指标字典  
附录 D：术语表  
附录 E：外部架构设计对照

---

# 1. 架构摘要

DPS 需要同时面对：

- PLC；
- 二维码相机；
- 称重设备；
- 后续可能增加的工业设备；
- 不同厂商、不同型号、不同协议实现。

当前现场基线是：

```text
PLC       → OPC UA
CAM-01    → TCP
SCALE-01  → TCP
CAM-02    → TCP
```

但架构不能写成：

```text
PlcOpcUaClient
Camera01TcpClient
Camera02TcpClient
ScaleTcpClient
```

否则设备型号或协议变化会直接污染业务代码。

DPS 通讯架构采用：

```text
Application
    ↓
Logical Device Model
    ↓
Binding Profile
    ↓
Device Runtime
    ↓
Connection Runtime
    ↓
Protocol Driver
    ↓
Transport / SDK
    ↓
Physical Endpoint
```

其中最关键的设计是：

1. **Logical Device 与协议解耦**；
2. **Binding Profile 单独承担逻辑语义到协议地址的映射**；
3. **DeviceRuntime 与 Physical Connection 解耦**；
4. **多个逻辑设备允许共享一个实际 PLC Session**；
5. **Binding 在激活前编译和校验**；
6. **设备当前状态与生产业务事实严格分离**；
7. **所有连接重建都有 Connection Epoch**；
8. **Unknown 不得被简化成 Failed**；
9. **协议切换必须经过版本化、探针、激活和回滚流程**；
10. **业务永远不直接操作 NodeId / Register / Socket Command**。

---

# 2. 设计背景与业务约束

## 2.1 DPS 不是通用 IoT 网关

DPS 是码垛 WCS/HMI，设备通讯必须服务于确定的生产业务闭环。

因此通讯架构优先级为：

```text
确定性
> 可恢复性
> 可诊断性
> 配置治理
> 扩展性
> 通用性
```

不为了“支持无限设备类型”牺牲生产一致性。

## 2.2 与业务正式基线的关系

`docs/architecture/core-business.md` 已定义：

- `BoxFlowId = Barcode`；
- PLC 通过 OPC UA 与 DPS 交互；
- CAM-01 / CAM-02 / SCALE-01 当前通过 TCP 接入 DPS；
- 取箱任务与放箱任务分别握手；
- PLC 返回“任务已接收”后，DPS 本地将任务置为执行中；
- PLC 最终返回任务完成或失败；
- 1号机械手服务上层输送线、上层抓取点和第2层区域托盘；
- 2号机械手服务下层输送线、下层抓取点和第1层区域托盘；
- 对 PLC 使用托盘工位编号作为唯一目标托盘标识。

通讯架构不得改变这些业务语义。

## 2.3 通讯层不负责

通讯层不负责：

```text
二维码业务解释
重量合格判定
UPPER / LOWER 决策
托盘选择
层 / 箱位计算
XYZR 业务计算
PickTask / PlaceTask 业务状态机
托盘数量推进
强制清托业务规则
```

这些属于 Application / Domain。

---

# 3. 架构目标与非目标

## 3.1 架构目标

### A. 协议无关业务

Application 只依赖：

```text
DeviceId
DevicePoint<T>
DeviceOperation<TRequest,TResponse>
```

禁止依赖：

```text
OPC UA NodeId
Modbus Register
TCP IP/Port
厂商命令字
CRC
报文边界
```

### B. 设备类型与协议架构解耦

不是“设备类型与协议完全等价可替换”，而是：

> **设备类型与协议在架构依赖层解耦；具体 Device Profile 能否绑定某协议，由 ProtocolCapabilities、Binding 完整性、ExecutionSemantics 和物理设备真实能力共同决定。**

### C. 连接故障隔离

独立物理 Endpoint 之间必须故障隔离。

```text
CAM-01 TCP 断线
≠ PLC OPC UA Session 重建
≠ SCALE-01 TCP 重连
```

如果多个逻辑设备共享同一 PLC Session，则它们属于同一个公共连接故障域，必须显示同一 Root Cause，而不是伪装成互相独立。

### D. 运行时配置治理

配置不是随手修改的 JSON。

必须：

```text
Revision
→ Validate
→ Compile
→ Probe
→ Activate
→ Audit
```

### E. 可恢复

通信异常后不得根据内存猜状态。

必须提供：

```text
Connection Epoch
Current State
Protocol Status
Last Seq
Timing / DataAge
```

给 Application 完成业务对账。

## 3.2 非目标

- 不实现 Safety PLC；
- 不承诺 1 ms 硬实时；
- 不取代机器人运动控制器；
- 不让 Vue 直接访问工业协议；
- 不建设云端 IoT Broker；
- 不引入 Kafka/RabbitMQ 作为现场设备通讯必需依赖；
- 不通过通用动态脚本绕过类型安全和 Binding 校验；
- 不允许生产页面提供任意 NodeId / Register 写入功能。

---

# 4. 核心设计原则

1. **Logical First**：业务依赖逻辑设备能力，不依赖协议地址。
2. **Binding Is Contract**：Binding 是正式配置合同，不是临时映射。
3. **Connection Is Not Device**：逻辑设备和实际物理连接不是同一概念。
4. **Shared Endpoint, Shared Fault Domain**：共享物理 Endpoint 的逻辑设备共享连接故障域。
5. **Compile Before Run**：所有 Binding 在激活前完成解析、类型、能力和完整性验证。
6. **Long-Lived Connection**：固定工业设备默认使用长期连接。
7. **State Is Not Fact**：DeviceStateStore 是外部实况，SQLite 是业务事实。
8. **Write Success Is Not Completion**：协议写成功不代表 PLC 已接收业务任务，更不代表动作完成。
9. **Unknown Is First-Class**：结果无法证明时进入 Unknown。
10. **No Silent Drop**：控制命令不得因队列满而静默丢弃。
11. **Observation Can Coalesce**：高频状态允许最新值合并，但必须有丢弃/延迟指标。
12. **Configuration Is Versioned**：生产配置必须版本化、可回滚、可审计。
13. **No Safety Through Software Queue**：急停等安全功能绝不依赖 DPS 软件命令队列。
14. **Protocol Native Where Useful**：OPC UA Subscription 等原生能力应优先使用。
15. **Business Flow Survives HMI Failure**：浏览器退出不影响设备通讯和自动生产。
16. **Explicit Read Semantics**：缓存读取与真实设备 Fresh Read 必须显式区分，不允许同一个 `Read` 在不同实现中隐式改变一致性语义。
17. **Monotonic Deadline**：Timeout / Deadline 使用单调时间计算，系统墙钟只用于审计和业务时间戳，不参与超时先后判断。
18. **Cancellation Is Not Remote Undo**：本地取消等待不等于远端动作已取消；副作用命令一旦发出，无法证明远端未执行时必须进入 Unknown / Reconcile 语义。
19. **Contract Version Gate**：PLC-DPS 接口版本不兼容时，关键 PLC Logical Device 不得进入 Ready，生产不得继续。
20. **Atomic Runtime Graph**：Device / Connection / Binding / Timing / Error Mapping 等运行配置必须以不可变 Runtime Graph Snapshot 原子激活，禁止生产运行处于混合版本。

---

# 5. 系统上下文与当前现场拓扑

```mermaid
flowchart LR
    USER["操作员 / 工程师"]

    subgraph IPC["Windows 工控一体机"]
        UI["Vue 3 工业 HMI<br/>Edge Kiosk"]

        subgraph SERVER["DPS.Server · ASP.NET Core · .NET 10"]
            API["REST / SignalR"]
            APP["Application / Domain"]
            DEV["Device Communication Runtime"]
            STATE["Device State Store"]
            DATA["Persistence"]
        end

        DB[("SQLite WAL")]
    end

    PLC["PLC<br/>OPC UA Server"]
    CAM1["CAM-01<br/>TCP"]
    SCALE["SCALE-01<br/>TCP"]
    CAM2["CAM-02<br/>TCP"]

    USER --> UI
    UI <-->|localhost| API
    API --> APP
    APP --> DEV
    DEV --> STATE
    APP --> DATA
    DATA --> DB

    DEV <-->|OPC UA| PLC
    DEV <-->|TCP| CAM1
    DEV <-->|TCP| SCALE
    DEV <-->|TCP| CAM2
```

当前生产实现中，机器人、输送线、抓取点和托盘控制主要由 PLC 执行。DPS 不需要因为 PLC 内部有多个业务域，就对同一 PLC 建立多个 OPC UA Session。

---

# 6. 总体分层架构

通讯系统保持五个职责层，但 Runtime 层内部拆分为 DeviceRuntime 与 ConnectionRuntime。

```text
L1  Logical Device Layer
L2  Binding Layer
L3  Runtime Layer
    ├─ Device Runtime
    └─ Connection Runtime
L4  Protocol Driver Layer
L5  Transport / SDK Layer
```

```mermaid
flowchart TB
    subgraph L1["L1 · 逻辑设备层"]
        PROFILE["DeviceProfile"]
        POINT["LogicalPoint"]
        OP["LogicalOperation"]
    end

    subgraph L2["L2 · 绑定层"]
        BP["BindingProfile"]
        PB["PointBinding"]
        OB["OperationBinding"]
        COMP["BindingCompiler"]
    end

    subgraph L3["L3 · 运行时层"]
        IO["IDeviceIo"]
        DRT["DeviceRuntime × N"]
        CRT["ConnectionRuntime × M"]
        STORE["DeviceStateStore"]
    end

    subgraph L4["L4 · 协议驱动层"]
        REG["ProtocolDriverRegistry"]
        UA["OpcUaDriver"]
        MB["ModbusTcpDriver"]
        TCP["CustomTcpDriver"]
    end

    subgraph L5["L5 · Transport / SDK"]
        OPCSDK["OPC UA SDK"]
        SOCKET["TCP Socket / NetworkStream"]
        CODEC["Vendor Codec"]
    end

    L1 --> L2
    L2 --> L3
    IO --> DRT
    DRT --> CRT
    DRT --> STORE
    CRT --> REG
    REG --> UA
    REG --> MB
    REG --> TCP
    UA --> OPCSDK
    MB --> SOCKET
    TCP --> SOCKET
    TCP --> CODEC
```

---

# 7. 核心概念模型

```mermaid
classDiagram
    class DeviceProfile {
      +ProfileId
      +Version
      +RequiredPoints
      +Operations
    }

    class DeviceDefinition {
      +DeviceId
      +ProfileId
      +BindingProfileId
      +ConnectionProfileId
      +TimingProfileId
      +Criticality
    }

    class ConnectionProfile {
      +ConnectionProfileId
      +ProtocolId
      +Endpoint
      +SharingPolicy
      +ActivationStrategy
    }

    class BindingProfile {
      +BindingProfileId
      +ProtocolId
      +PointBindings
      +OperationBindings
    }

    class DeviceRuntime {
      +DeviceId
      +State
      +CompiledBindings
    }

    class ConnectionRuntime {
      +ConnectionProfileId
      +ConnectionEpoch
      +State
    }

    class ProtocolDriver {
      +ProtocolId
      +Capabilities
    }

    DeviceDefinition --> DeviceProfile
    DeviceDefinition --> ConnectionProfile
    DeviceDefinition --> BindingProfile
    DeviceRuntime --> DeviceDefinition
    DeviceRuntime --> ConnectionRuntime
    ConnectionRuntime --> ProtocolDriver
```

必须区分：

```text
DeviceDefinition
= 一个逻辑设备实例

ConnectionProfile
= 一个实际通信 Endpoint

DeviceRuntime
= 一个逻辑设备的运行时

ConnectionRuntime
= 一个实际长期连接的运行时
```

---

# 8. Logical Device 与 Device Profile

## 8.1 Device Profile 定义

Device Profile 表达：

> **某一类逻辑设备对 DPS 暴露的稳定能力。**

Profile 不包含 IP、Port、NodeId、Register、厂商命令。

例如：

```text
CodeReader.V1

Status.Ready
Status.Fault
Data.LastCode
Data.LastReadTime

Operation.Trigger
Operation.Reset
Operation.ChangeJob
```

```text
Scale.V1

Status.Ready
Status.Stable
Status.Fault
Data.Weight
Data.Unit

Operation.Read
Operation.ReadStable
Operation.Zero
Operation.Tare
```

## 8.2 PLC 可以拆成多个逻辑设备

当前 PLC 是一个物理 OPC UA Endpoint，但可以在 Logical Device 层拆成多个业务域：

```text
PLC.QrStation.V1
PLC.ScaleStation.V1
PLC.RouteStation.V1
PLC.Robot1.V1
PLC.Robot2.V1
PLC.PalletControl.V1
```

这些 Logical Device 可以共享：

```text
ConnectionProfile = PLC-01.OPCUA
```

因此业务边界清晰，同时不会创建多个重复 OPC UA Session。

---

# 9. Logical Point 与 Logical Operation

## 9.1 Logical Point

表达：

```text
状态
值
设定值
业务握手字段
```

例：

```text
Status.Ready
Task.Pick.AcceptedSeq
Task.Place.DoneSeq
Pallet.P01.Present
Data.Weight
```

## 9.2 Logical Operation

表达带行为语义的能力：

```text
Trigger
Reset
ReadStable
Zero
Tare
```

强类型建议：

```csharp
public readonly record struct DeviceId(string Value);

public sealed record DevicePoint<T>(
    string Key,
    DeviceAccess Access);

public sealed record DeviceOperation<TRequest, TResponse>(
    string Key);
```

Application 不允许：

```csharp
ReadAsync("ns=3;s=xxx");
WriteRegister(100, 1);
SendTcp("TRIGGER\r\n");
```

---

# 10. Device Ledger 与配置模型

Device Ledger 描述现场当前安装的**逻辑设备实例**。

核心字段：

```text
DeviceId
Name
DeviceType
DeviceProfileId
BindingProfileId
ConnectionProfileId
TimingProfileId
Criticality
Enabled
Revision
```

示例：

```json
{
  "deviceId": "QR-PLC",
  "name": "二维码工位PLC逻辑域",
  "deviceType": "QrStationGateway",
  "deviceProfileId": "PLC.QrStation.V1",
  "bindingProfileId": "PLC.QrStation.V1.OpcUa",
  "connectionProfileId": "PLC-01.OPCUA",
  "timingProfileId": "Production.Critical",
  "criticality": "Critical",
  "enabled": true
}
```

```json
{
  "deviceId": "CAM-01",
  "name": "二维码相机1",
  "deviceType": "CodeReader",
  "deviceProfileId": "CodeReader.V1",
  "bindingProfileId": "CodeReader.V1.VendorTcp",
  "connectionProfileId": "CAM-01.TCP",
  "timingProfileId": "OnDemand.Fast",
  "criticality": "Critical",
  "enabled": true
}
```

---

# 11. Connection Profile 与连接共享

这是 v1.1.0 最重要的架构升级之一。

## 11.1 ConnectionProfile

描述一个真实通信 Endpoint。

建议字段：

```text
ConnectionProfileId
ProtocolId
Endpoint
SecurityProfile
ConnectTimeout
RequestTimeout
ReconnectPolicy
SharingPolicy
ActivationStrategy
ConcurrencyProfile
Revision
```

## 11.2 ConnectionSharingPolicy

首版支持：

### Exclusive

一台逻辑设备独占连接。

适用于：

```text
CAM-01 TCP
CAM-02 TCP
SCALE-01 TCP
```

### ShareByEndpoint

多个 DeviceRuntime 共享一个 ConnectionRuntime。

适用于：

```text
QR-PLC
SCALE-PLC
S2-PLC
ROBOT1-PLC
ROBOT2-PLC
PALLET-PLC
       ↓
PLC-01.OPCUA
       ↓
一个 OPC UA Session
```

## 11.3 禁止的错误模式

```text
同一个 PLC
→ 每个业务域建立一个 OPC UA Session
```

除非真实 PLC 能力、隔离需求和性能验证明确要求 Dedicated Session。

## 11.4 公共故障域

共享连接必须暴露：

```text
ConnectionFaultDomainId
```

当 `PLC-01.OPCUA` 断线时：

```text
QR-PLC      = Unavailable(ConnectionLost)
SCALE-PLC   = Unavailable(ConnectionLost)
S2-PLC      = Unavailable(ConnectionLost)
ROBOT1-PLC  = Unavailable(ConnectionLost)
ROBOT2-PLC  = Unavailable(ConnectionLost)
PALLET-PLC  = Unavailable(ConnectionLost)
```

诊断必须显示：

> Root Cause = PLC-01.OPCUA ConnectionLost

而不是制造六个无关报警。

---

# 12. Binding Profile

Binding Profile 完成：

```text
Logical Point / Operation
           ↓
Protocol Native Binding
```

## 12.1 OPC UA Binding

建议不要只持久化数字 NamespaceIndex。

优先保存：

```text
NamespaceUri
IdentifierType
Identifier
```

运行时解析为当前 Session NodeId。

示例：

```json
{
  "key": "Task.Pick.AcceptedSeq",
  "kind": "Point",
  "namespaceUri": "urn:domec:plc:dps",
  "identifierType": "String",
  "identifier": "Pick.AcceptedSeq",
  "dataType": "UInt32"
}
```

## 12.2 Modbus Binding

必须显式记录：

```text
UnitId
Area
Address
AddressBase
DataType
RegisterCount
ByteOrder
WordOrder
Scale
```

禁止依赖“默认是 0-based 还是 1-based”这种隐含约定。

## 12.3 Custom TCP Binding

必须绑定：

```text
CodecId
CodecVersion
Command / Response Mapping
CorrelationMode
FramingProfile
```

---

# 13. Protocol Capability Contract

协议能力显式声明：

```csharp
[Flags]
public enum ProtocolCapabilities
{
    Read = 1,
    Write = 2,
    Observe = 4,
    Invoke = 8,
    SourceTimestamp = 16,
    Quality = 32,
    NativeSubscription = 64,
    NativeMethod = 128,
    RequestCorrelation = 256,
    BatchRead = 512,
    BatchWrite = 1024
}
```

Device Profile 不直接声明“必须 OPC UA”。

而是声明：

```text
Required Capability
Required Logical Semantics
```

Binding Compiler 决定当前协议和 Binding 能否满足。

---

# 14. Operation Binding 执行语义

统一 `Invoke` 不能掩盖协议的真实行为差异。

因此 OperationBinding 必须包含：

```text
ExecutionSemantics
CorrelationMode
IdempotencyMode
RetryPolicy
CompletionEvidence
TimeoutOutcome
```

## 14.1 ExecutionSemantics

### NativeAtomic

协议原生单次操作。

例如 OPC UA Method。

### CompositeSequence

由多个底层读写组成：

```text
写参数A
→ 写参数B
→ 最后写 CommitSeq
```

### RequestResponse

发送请求帧，等待匹配响应。

### FireAndObserve

写入/触发后，通过状态点观察最终结果。

## 14.2 IdempotencyMode

```text
Idempotent
RetryWithSameCorrelation
AtMostOnceRequired
NonRetryable
```

## 14.3 CompletionEvidence

```text
ProtocolAck
AcceptedSeq
DoneSeq
ResponsePayload
ObservedCondition
```

## 14.4 TimeoutOutcome

```text
DefiniteFailure
UnknownNeedsReconcile
```

生产业务关键命令默认不能把超时直接等价为失败。

## 14.5 RetryPolicy 的生产约束

`RetryPolicy` 必须显式包含：

```text
MaxAttempts
OverallDeadline
BackoffPolicy
RetryablePhases
RequiresSameCorrelation
```

规则：

- 禁止无限重试；
- 非幂等副作用操作在已经 Dispatch 后，不得因为网络超时自动生成新 Correlation/Seq 重试；
- `RetryWithSameCorrelation` 必须保持原 RequestSeq / TransactionId；
- 是否允许重试同时受 `IdempotencyMode`、`ExecutionSemantics` 和 `TimeoutOutcome` 约束；
- PLC 返回明确 `Rejected/Failed` 后是否重试由 Application 结合 Error Mapping 决定，Protocol Driver 不自行重试业务命令。

---

# 15. Binding Compiler

生产运行时禁止每次操作都解析动态配置。

启动/激活阶段执行：

```mermaid
flowchart LR
    LEDGER["Device Ledger"]
    PROFILE["Device Profile"]
    BINDING["Binding Profile"]
    CONN["Connection Profile"]
    TIMING["Timing Profile"]
    DRIVER["Driver Registry"]
    COMP["Binding Compiler"]
    OUT["Compiled Device Definition"]

    LEDGER --> COMP
    PROFILE --> COMP
    BINDING --> COMP
    CONN --> COMP
    TIMING --> COMP
    DRIVER --> COMP
    COMP --> OUT
```

## 15.1 必检项目

- Required Point 是否全部绑定；
- Logical 类型与协议类型是否兼容；
- 写权限是否与 Logical Access 匹配；
- ProtocolCapabilities 是否满足；
- Invoke ExecutionSemantics 是否可实现；
- CorrelationMode 是否满足业务要求；
- Modbus 寄存器长度/字节序是否完整；
- OPC UA Namespace / Identifier 是否可解析；
- Custom TCP Codec 是否存在；
- Driver / Codec 版本是否满足当前 Binding/Profile 的兼容约束；
- TimingProfile 是否超过连接能力；
- ReadMode / Freshness 要求是否能由当前协议与 StateStore 满足；
- PLC Error Mapping 中可驱动动作的字段是否通过 Schema、Command、Phase 与版本一致性校验；
- 同一 ConnectionRuntime 的配置是否冲突；
- 共享连接资源预算是否超限；
- 同一 ActiveRuntimeGraphSnapshot 内引用的 Revision 是否完整且无混合版本。

任何 P0 校验失败：

> 配置不可激活。

---

# 16. 统一 Device I/O API（同步 / 异步）

DPS 必须同时保留**同步**和**异步**设备 I/O 能力。二者是同一业务语义的两种调用方式，不允许形成两套独立通信实现。

统一能力仍然只有四类：

```text
Read
Write
Observe
Invoke
```

对应同步 / 异步入口：

```text
Read       / ReadAsync
Write      / WriteAsync
Observe    / ObserveAsync
Invoke     / InvokeAsync
```

## 16.1 统一接口建议

```csharp
public interface IDeviceIo
{
    // -------- Sync --------

    DeviceValue<T> Read<T>(
        DeviceId device,
        DevicePoint<T> point,
        DeviceIoOptions? options = null);

    DeviceWriteResult Write<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        DeviceIoOptions? options = null);

    IDeviceSubscription Observe(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        Action<DeviceChange> onChange,
        DeviceObserveOptions? options = null);

    DeviceInvokeResult<TResponse> Invoke<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DeviceIoOptions? options = null);

    // -------- Async --------

    ValueTask<DeviceValue<T>> ReadAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceWriteResult> WriteAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<DeviceChange> ObserveAsync(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        DeviceObserveOptions? options = null,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default);
}
```

## 16.2 同步与异步必须共享同一 Runtime

正确结构：

```mermaid
flowchart TB
    SYNC["同步 API"]
    ASYNC["异步 API"]
    ADMISSION["统一 Admission / Deadline / Audit"]
    RT["DeviceRuntime"]
    SCHED["统一 I/O Scheduler"]
    CONN["ConnectionRuntime"]
    DRIVER["Protocol Driver"]

    SYNC --> ADMISSION
    ASYNC --> ADMISSION
    ADMISSION --> RT
    RT --> SCHED
    SCHED --> CONN
    CONN --> DRIVER
```

禁止：

```text
Sync Driver
Async Driver
两套队列
两套重试
两套超时
两套审计
```

同步和异步调用必须使用：

```text
同一个 CompiledBinding
同一个 ConnectionRuntime
同一个 ConnectionEpoch
同一个 Backpressure Policy
同一个 Timeout / Deadline 语义
同一个 Error Model
同一个 Audit / Metrics
```

## 16.3 同步 API 的生产约束

保留同步方法不代表允许任意线程长时间阻塞。

同步调用必须满足：

1. 先向统一 Runtime Scheduler 提交请求，再等待该请求完成；
2. 同步调用不得绕过 DeviceRuntime 直接访问 Socket / Session；
3. 必须有明确 Deadline / Timeout；
4. 不允许无限等待；
5. 不得在 `DeviceRuntime` / `ConnectionRuntime` 自身事件循环或调度线程上同步等待；
6. 不得持有生产事实事务锁、状态机锁或 Connection 锁后再同步等待设备 I/O；
7. ASP.NET Controller 与自动生产主 Workflow 默认优先使用异步 API；
8. 工程诊断、调试工具、受控维护动作、测试程序和确有同步调用需求的内部组件可以使用同步 API。

推荐增加运行时保护：

```text
SyncCallContextGuard
```

当同步 API 从不允许的 Runtime 执行上下文进入时，直接拒绝：

```text
InvalidExecutionContext
```

避免死锁和线程池饥饿。

## 16.4 同步实现原则

若底层 SDK 原生提供同步和异步 API，可以各自适配，但二者仍必须汇聚到相同的 Admission、Binding、状态和错误模型。

若底层协议实现以异步 I/O 为主，则同步入口允许作为**受控同步桥接**：

```text
Caller Thread
↓
提交 DeviceIoRequest
↓
Runtime 异步执行
↓
Completion Signal
↓
Caller 在 Deadline 内返回
```

不得使用无超时的：

```csharp
.Wait();
.Result;
```

也不得让同步调用占用 Runtime 自己完成该请求所需要的线程。

## 16.5 DeviceIoContext

`DeviceIoContext` 至少包含：

```text
CorrelationId
CommandId
User / Actor
Priority
Deadline
ExpectedEpoch?
BusinessContextSummary
```

`DeviceIoOptions` 正式包含以下语义维度：

```text
Timeout / Deadline
ReadMode
RequiredQuality
MaxDataAge
ExpectedEpoch
BackpressureBehavior
```

通信层不得依赖具体业务实体类。

## 16.6 Read 一致性与新鲜度语义

`Read` / `ReadAsync` 必须显式声明读取语义，避免调用方无法判断返回值来自设备还是缓存。

建议首版冻结以下 `ReadMode`：

```text
CacheOnly
PreferCache
RequireFresh
```

- `CacheOnly`：只读取 `DeviceStateStore`；若质量、Epoch 或 `MaxDataAge` 不满足要求则明确失败，不触发协议 I/O；
- `PreferCache`：缓存满足质量和新鲜度要求时直接返回，否则执行一次协议 Fresh Read；
- `RequireFresh`：必须执行协议 Read，成功后更新 `DeviceStateStore` 再返回。

生产关键判断不得依赖未声明新鲜度的读取。`AllowStaleRead` 不作为模糊布尔开关继续使用，统一由 `ReadMode + RequiredQuality + MaxDataAge` 表达。

## 16.7 Cancellation 语义

Cancellation 必须按请求所处阶段解释：

```text
Admission 前取消              → Cancelled，确认未发送
已入队但尚未 Dispatch         → Cancelled，确认未发送
Read / Observe 已发送后取消   → 停止本地等待/订阅，允许正常取消
有副作用的 Write/Invoke 已发出 → 本地取消不等于远端取消
```

对于最后一种情况，除非协议存在**经过证据确认的远端 Cancel 机制**，否则 Runtime 必须向 Application 暴露：

```text
CancelledLocally + RemoteOutcomeUnknown
```

并按 `TimeoutOutcome = UnknownNeedsReconcile` 进入对账语义。禁止把 `CancellationToken` 取消直接解释成 PLC/设备动作失败或已撤销。

## 16.8 Deadline 与单调时钟

Timeout、Deadline、QueueDelay、Reconnect Backoff 等运行时计时必须使用单调时钟来源；Windows 系统时间、NTP 校时、人工改时不得导致请求提前超时、无限延长或事件顺序倒退。

墙钟时间只用于：

```text
审计时间
日志显示
SourceTimestamp / ReceivedTimestamp
业务追溯时间
```

运行时先后顺序使用 `ConnectionEpoch + Version/Sequence + MonotonicElapsed` 判断，不使用墙钟时间比较替代协议序列。

## 16.9 Observe 同步回调隔离

同步 `Observe(..., Action<DeviceChange>)` 的用户回调不得直接运行在：

```text
Socket ReceiveLoop
OPC UA SDK Notification Thread
ConnectionRuntime Scheduler
DeviceRuntime 核心状态线程
```

Runtime 必须通过受控 Delivery Dispatcher 投递回调；慢回调、异常回调不得阻塞协议收包或连接 KeepAlive。回调积压继续受 Observation Lane 的 Coalesce / DropOldest / 指标规则约束。

## 16.10 Sync / Async 一致性验收

同一个 Logical Point / Operation，在相同设备状态和相同输入下：

```text
Read == ReadAsync
Write == WriteAsync
Invoke == InvokeAsync
```

必须具有一致的：

```text
协议访问结果
质量码
错误域
错误码
TimeoutOutcome
ConnectionEpoch
审计字段
```

同步与异步不得因为实现路径不同而出现业务语义差异。

# 17. Device Runtime

DeviceRuntime 代表一个**逻辑设备实例**。

职责：

```text
Compiled Binding
逻辑设备状态
Point Quality
Stale 判定
Operation Admission
每设备指标
对 ConnectionRuntime 的依赖
向 DeviceStateStore 更新逻辑状态
```

不负责：

```text
直接创建 Socket
直接管理 OPC UA Session
直接重连物理 Endpoint
```

这些属于 ConnectionRuntime。

---

# 18. Connection Runtime

ConnectionRuntime 代表一个真实长期通信连接。

职责：

```text
Connect / Disconnect
Session / Socket 生命周期
Reconnect
Connection Epoch
共享 Scheduler
协议请求执行
物理连接健康
连接级指标
连接级限流
```

```mermaid
flowchart TB
    D1["DeviceRuntime · QR-PLC"]
    D2["DeviceRuntime · S2-PLC"]
    D3["DeviceRuntime · ROBOT1-PLC"]
    C["ConnectionRuntime · PLC-01.OPCUA"]
    P["OpcUaDriver"]
    PLC["PLC OPC UA Server"]

    D1 --> C
    D2 --> C
    D3 --> C
    C --> P
    P --> PLC
```

对于 Exclusive TCP：

```text
CAM-01 DeviceRuntime
        ↓
CAM-01 ConnectionRuntime
        ↓
CustomTcpDriver
        ↓
CAM-01
```

---

# 19. Runtime 与 Connection 状态机

## 19.1 ConnectionRuntime 状态机

```mermaid
stateDiagram-v2
    [*] --> Stopped
    Stopped --> Connecting: Start
    Connecting --> Connected: Connect成功
    Connecting --> Reconnecting: 失败
    Connected --> Reconnecting: 连接丢失
    Reconnecting --> Connecting: 重试窗口到达
    Reconnecting --> Faulted: 达到故障阈值或配置错误
    Faulted --> Connecting: 授权重试
    Connected --> Stopping: Stop
    Reconnecting --> Stopping: Stop
    Faulted --> Stopping: Stop
    Stopping --> Stopped
```

## 19.2 DeviceRuntime 状态机

```mermaid
stateDiagram-v2
    [*] --> Disabled
    Disabled --> Synchronizing: Enable且Connection可用
    Synchronizing --> Ready: RequiredState完成
    Ready --> Degraded: 部分质量下降
    Degraded --> Ready: 质量恢复
    Ready --> Unavailable: Connection不可用
    Degraded --> Unavailable: Connection不可用
    Unavailable --> Synchronizing: Connection恢复
    Synchronizing --> Faulted: Binding/契约失败
    Faulted --> Synchronizing: 授权恢复
    Ready --> Disabled: Disable
    Degraded --> Disabled: Disable
    Unavailable --> Disabled: Disable
```

---

# 20. Connection Epoch 与数据时序

每次创建新的有效物理连接会话：

```text
ConnectionEpoch + 1
```

例如：

```text
PLC-01.OPCUA Session A → Epoch 21
断线
PLC-01.OPCUA Session B → Epoch 22
```

任何 Epoch 21 的迟到事件不得覆盖 Epoch 22 状态。

`DeviceValue` 必须保存 Epoch。

若同一 PLC Session 被多个 DeviceRuntime 共享，它们使用同一个 ConnectionEpoch。

## 20.1 状态更新顺序规则

`DeviceStateStore` 不以墙钟时间判断“新数据覆盖旧数据”。正式顺序规则为：

1. 更高 `ConnectionEpoch` 永远优先；
2. 同一 Epoch 内，只有更高的 Point/Observation `Version` 或协议序列可以推进状态；
3. 旧 Epoch、重复 Version、迟到回调不得覆盖当前值；
4. 被丢弃的迟到数据必须计入 `LateEpochDiscardedCount / OutOfOrderDiscardedCount`；
5. `SourceTimestamp` 只用于数据来源解释，不作为唯一覆盖依据。

因此状态新旧的最小判定键为：

```text
(ConnectionEpoch, LogicalVersion/ProtocolSequence)
```

---

# 21. Protocol Driver 架构

```csharp
internal interface IProtocolDriver
{
    string ProtocolId { get; }

    ProtocolCapabilities Capabilities { get; }

    CompiledProtocolBinding Compile(
        ProtocolBinding binding);

    ValueTask<IProtocolConnection> ConnectAsync(
        ProtocolConnectionOptions options,
        CancellationToken cancellationToken);
}
```

驱动注册：

```text
OpcUa      → OpcUaDriver
ModbusTcp  → ModbusTcpDriver
CustomTcp  → CustomTcpDriver
```

禁止：

```csharp
if (protocol == "OpcUa") ...
else if (protocol == "Modbus") ...
```

出现在 Application 中。

---

# 22. OPC UA Driver

## 22.1 结构

```text
OpcUaDriver
└─ OpcUaConnection
   ├─ ApplicationConfiguration
   ├─ Certificate / Trust
   ├─ Session
   ├─ Subscription Planner
   ├─ MonitoredItems
   ├─ Read / Write
   ├─ Method Call
   ├─ KeepAlive
   ├─ Reconnect
   └─ Namespace Resolver
```

## 22.2 Session 策略

当前 PLC 默认：

```text
一个 PLC Endpoint
→ 一个长期 OPC UA Session
→ 多个逻辑 DeviceRuntime 共享
```

只有以下情况才考虑多个 Session：

- PLC 官方限制/建议；
- 安全身份必须隔离；
- 不同网络 Endpoint；
- 大规模 Subscription 明确需要隔离；
- HIL/FAT 证明单 Session 无法满足性能。

## 22.3 Subscription 策略

按以下维度分组：

```text
Publishing Interval
Criticality
Deadband
Queue Size
Discard Policy
```

不是“一点一个 Subscription”。

同一 `ConnectionRuntime` 下，如果多个 Logical Device 绑定到相同 Node，并具有兼容的采样/Deadband/Queue 要求，`Subscription Planner` 应合并为共享 MonitoredItem，再向多个 Logical Binding Fan-out，避免重复占用 PLC MonitoredItem 和网络资源。若参数不兼容，则按严格需求拆分，不得为追求去重破坏数据质量合同。

## 22.4 断线恢复

重建 Session 后：

1. ConnectionEpoch +1；
2. 重建/恢复 Subscription；
3. 必需 LogicalPoint 重新同步；
4. 未同步完成前 DeviceRuntime 不得直接进入 Ready；
5. Application 根据生产状态执行业务对账。

## 22.5 安全

生产环境：

- 禁止自动信任未知证书；
- Endpoint 必须白名单；
- 校验证书链、ApplicationUri 和有效期；
- 使用 PLC 支持并经项目确认的安全端点；
- 私钥受 Windows ACL / 证书存储保护；
- 安全策略最终在 PLC-DPS ICD 冻结。

---

# 23. Modbus TCP Driver

Modbus 作为框架首期能力，不代表当前项目必须使用。

结构：

```text
ModbusTcpConnection
├─ Persistent TCP
├─ Request Executor
├─ Read Planner
├─ Coil / Discrete Input
├─ Input / Holding Register
├─ Value Codec
├─ Observation Scheduler
└─ Metrics
```

## 23.1 默认并发模型

```text
一个连接
+ 默认一个在途 Modbus Transaction
```

只有 HIL 明确证明设备稳定支持多在途请求后才放开。

## 23.2 Polling 合并

根据：

```text
UnitId
Area
Interval
连续地址
```

合并批量读取。

## 23.3 控制优先

Observation Polling 不得阻塞关键控制请求。

共享 Scheduler 必须支持：

```text
SystemCritical / Recovery
Control
Confirmation
Observation
Diagnostic
```

---

# 24. Custom TCP Driver

## 24.1 分层

```text
CustomTcpDriver
└─ CustomTcpConnection
   ├─ TcpSession
   ├─ ReceiveLoop
   ├─ FrameBuffer
   ├─ RequestCorrelation
   ├─ Codec
   ├─ Timeout
   └─ Reconnect
```

## 24.2 TcpSession 职责

只负责：

```text
Connect
Send bytes
Receive bytes
Timeout
Cancellation
Socket health
Reconnect
```

不负责：

```text
二维码解析
称重业务规则
Trigger业务含义
Zero/Tare业务权限
```

## 24.3 Codec 职责

Codec 负责：

```text
帧边界
长度字段
分隔符
转义
CRC/校验
命令编码
响应解析
厂商错误码
```

## 24.4 必测异常

```text
半包
粘包
多帧连续到达
非法长度
错误CRC
未知命令
迟到响应
重复响应
非预期Push帧
连接关闭但未收到完整帧
```

## 24.5 请求相关性

如果设备协议没有 RequestId：

- 默认限制为单在途请求；
- 禁止通过时间猜测多个并发响应；
- 若协议支持厂商 TransactionId，则映射到 CorrelationMode。

---

# 25. 采集、Observe 与 Timing Profile

统一语义。下表描述 `ReadMode=RequireFresh` 或缓存未满足要求而下沉到 Driver 时的协议映射；`CacheOnly / PreferCache` 可以先由 `DeviceStateStore` 满足：

| IDeviceIo | OPC UA | Modbus TCP | Custom TCP |
| --- | --- | --- | --- |
| Read | Read | Read Register/Coil | Request/Response |
| Write | Write | Write Register/Coil | Encode + Send |
| Observe | Subscription | 周期 Read | Push 或周期 Query |
| Invoke | Method / Composite | Composite / Write Sequence | Vendor Command |

TimingProfile 示例：

```json
{
  "id": "Production.Critical",
  "observations": {
    "Task.Pick.AcceptedSeq": {
      "desiredIntervalMs": 20,
      "maxDataAgeMs": 100,
      "priority": "Critical"
    },
    "Task.Place.DoneSeq": {
      "desiredIntervalMs": 20,
      "maxDataAgeMs": 100,
      "priority": "Critical"
    }
  }
}
```

实际周期最终以 PLC、设备能力和 HIL 数据为准。

---

# 26. 队列、并发与背压

仅有 `Bounded Queue` 不足以达到生产级，必须定义满载行为。

## 26.1 三类 Lane

### Control Lane

用于：

```text
Pick / Place 相关写入
ClearPallet
Cancel
Reset
设备控制命令
```

策略：

```text
不静默丢弃
Wait / RejectProducer
明确返回 Overloaded
保留容量
```

### Observation Lane

用于高频状态更新。

策略：

```text
按 LogicalPoint 合并最新值
允许 DropOldest / Coalesce
必须增加 Dropped / Coalesced 指标
```

### Diagnostic Lane

允许：

```text
采样
DropOldest
限频
```

## 26.2 优先级

建议：

```text
P0 SystemCritical / Recovery
P1 Control Command
P2 Confirmation Read
P3 Observation
P4 Diagnostic
```

禁止使用 `Emergency` 命名，避免与安全急停混淆。

## 26.3 公平调度

共享 ConnectionRuntime 时，必须防止一个逻辑设备的异常请求量饿死其他设备。

建议：

```text
Per-Device Quota
Weighted Fair Scheduling
Critical Reserved Capacity
```

---

# 27. Device State Store 与质量模型

统一值模型：

```csharp
public sealed record DeviceValue<T>(
    T? Value,
    DeviceQuality Quality,
    DateTimeOffset? SourceTimestamp,
    DateTimeOffset ReceivedTimestamp,
    long ConnectionEpoch,
    long Version,
    string? ProtocolStatus);
```

Quality：

```text
Good
Uncertain
Bad
Stale
Unknown
```

其中：

- `SourceTimestamp` 可空；
- `ReceivedTimestamp` 必须有；
- `Stale` 由 TimingProfile 的 MaxDataAge 计算；
- 原始协议状态不得丢失。

例如：

```text
OPC UA StatusCode
Modbus ExceptionCode
TCP DecodeError
```

---

# 28. 通信状态与生产事实边界

```text
DeviceStateStore
= 外部设备当前实况

SQLite
= DPS 已提交业务事实
```

例如：

```text
Task.Place.DoneSeq = 123
```

只是外部实况。

不能在 Driver 回调中直接：

```text
P01.CurrentCount++
```

正确路径：

```mermaid
flowchart LR
    DEVICE["设备 / PLC"]
    DRIVER["Protocol Driver"]
    STATE["DeviceStateStore"]
    APP["Application Workflow"]
    DB[("SQLite WAL")]
    UI["SignalR / Vue"]

    DEVICE --> DRIVER
    DRIVER --> STATE
    STATE --> APP
    APP --> DB
    APP --> UI
```

---

# 29. DPS 任务握手与 PLC 错误码合同

通讯层提供可靠的 Logical Point / Operation 访问，不拥有 PickTask / PlaceTask / ClearPallet / Cancel / Reset 等业务状态机，但必须完整承载这些业务状态机与 PLC 之间的**请求、接收确认、最终结果和错误码**。

业务正式模型：

```text
DPS 下发任务
↓
PLC 返回 AcceptedSeq + AcceptResult + AcceptErrorCode
↓
若接受成功：Application 将任务状态更新为 Executing
↓
PLC 返回 DoneSeq + CompletionResult + DoneErrorCode
↓
Application 根据结果提交业务事务 / 进入重规划 / 进入人工处理
```

PLC **不需要额外提供 `Executing` 信号**给 DPS。

## 29.1 Snapshot + Commit

对于多个 OPC UA 字段组成的任务：

```text
先写完整 Payload
最后写 RequestSeq / CommitSeq
```

PLC 仅在看到新的提交序列后读取完整快照。

OperationBinding 可以把这种模式定义成：

```text
ExecutionSemantics = CompositeSequence
CorrelationMode = RequestSeq
CompletionEvidence = AcceptedSeq + DoneSeq
IdempotencyMode = RetryWithSameCorrelation
TimeoutOutcome = UnknownNeedsReconcile
```

## 29.2 接收阶段与执行完成阶段必须分开

### 接收阶段

PLC 判断：

```text
请求格式是否有效
当前模式是否允许
设备是否 Ready
请求是否重复
当前是否存在互斥任务
目标资源是否满足前置条件
```

返回：

```text
AcceptedSeq
AcceptResult = Accepted / Rejected
AcceptErrorCode
```

若 `AcceptResult = Rejected`：

- 任务未进入执行；
- DPS 不得把任务状态更新为 Executing；
- 必须根据错误码映射决定提示、重试、重新规划或人工处理。

### 执行完成阶段

只有已经 Accepted 的任务，PLC 才返回：

```text
DoneSeq
CompletionResult = Succeeded / Failed
DoneErrorCode
```

`Failed` 表示 PLC 已经接受任务，但执行过程中没有完成预期动作。

因此：

> **Rejected ≠ Failed。**

二者必须分别建模、分别记录和分别统计。

## 29.3 推荐 Logical Point 结构

以下仅表示逻辑合同，不冻结真实 NodeId：

```text
Task.<Command>.RequestSeq
Task.<Command>.Payload.*

Task.<Command>.AcceptedSeq
Task.<Command>.AcceptResult
Task.<Command>.AcceptErrorCode

Task.<Command>.DoneSeq
Task.<Command>.CompletionResult
Task.<Command>.DoneErrorCode
```

`<Command>` 可包括：

```text
Pick
Place
ClearPallet
CancelTask
ResetTask
ResetFault
其他经 ICD 冻结的 PLC 控制命令
```

## 29.4 PLC 返回错误码的设计结论

PLC 返回**稳定数值错误码**，DPS 维护**版本化错误码映射表**，是本架构推荐的正式方案。

PLC 不需要向 DPS 返回长中文字符串作为主要错误合同。

推荐：

```text
PLC
  → ErrorCode
  → Result / Phase

DPS
  → Error Mapping Catalog
  → 中文说明
  → 严重度
  → 是否允许重试
  → 是否需要重新规划
  → 是否需要人工处理
  → 建议操作
```

这样可以同时满足：

```text
PLC 程序合同稳定
网络数据量小
HMI 中文可解释
错误处理可配置
历史追溯可还原
PLC / DPS 联调方便
```

## 29.5 三类错误域必须隔离

统一错误模型至少区分：

### A. Communication / Protocol Error

例如：

```text
OPC UA BadSessionClosed
OPC UA Timeout
TCP Disconnect
DecodeError
Modbus Exception
```

这些表示**没有获得可证明的正常 PLC 业务结果**。

### B. PLC Remote Error

例如：

```text
PLC 已正常响应
AcceptResult = Rejected
AcceptErrorCode = xxxx
```

或者：

```text
CompletionResult = Failed
DoneErrorCode = yyyy
```

这里通信本身是成功的，失败来自 PLC 工艺/执行逻辑。

### C. DPS Business Error

例如：

```text
Barcode 无法解析
无可用托盘工位
配方不可用
业务状态冲突
Recovery 对账失败
```

这些不能伪装成 PLC 错误码。

统一建议：

```text
ErrorDomain
NormalizedErrorCode
RawErrorCode
ErrorName
MessageKey
MappingVersion?
```

其中：

```text
ErrorDomain = Communication | Protocol | PLC | DPS | Device
```

## 29.6 PLC Error Mapping Catalog

错误码映射表建议作为**版本化配置资产**管理，而不是硬编码在页面或大量 `switch` 中。

建议字段：

| 字段 | 说明 |
| --- | --- |
| `ErrorCode` | PLC 与 DPS 联合定义的原始错误码 |
| `ErrorName` | 稳定机器标识，例如 `TargetPalletUnavailable` |
| `DisplayMessageZhCN` | 简体中文显示内容 |
| `Category` | Pick / Place / Pallet / Robot / Conveyor / System 等 |
| `ApplicableCommand` | 适用的命令类型 |
| `Phase` | Accept / Completion / Both |
| `Severity` | Info / Warning / Error / Critical |
| `Retryable` | 是否允许自动或人工重试 |
| `RequiresReplan` | 是否要求 DPS 重新计算码垛计划 |
| `RequiresOperator` | 是否要求人工干预 |
| `RecommendedAction` | HMI 建议操作 |
| `Owner` | PLC / DPS / Mechanical / Electrical / Joint |
| `MappingVersion` | 错误码映射版本 |
| `Deprecated` | 是否废弃 |
| `Remark` | 工程说明 |

特别保留：

```text
RequiresReplan
```

其中 `Retryable`、`RequiresReplan`、`RequiresOperator` 不只是显示元数据，而是可能改变 Application 行为的**可执行集成策略字段**。因此它们必须：

- 与 ErrorCode、ApplicableCommand、Phase 一起进行 Schema/合同校验；
- 仅存在于受控版本化配置中，普通 HMI 不可在线编辑；
- 变更必须走与 Binding/Connection 配置同等级的审批、激活和审计；
- 运行时解析必须同时匹配 `ErrorCode + Command + Phase + MappingVersion`；
- 任何不匹配默认不得自动重试或自动重规划，而应产生合同异常。

用于支持例如：

```text
PLC 返回目标托盘状态变化相关错误码
↓
DPS 查映射表
RequiresReplan = true
↓
当前 Place 计划失效
↓
重新读取托盘工位状态
↓
重新计算托盘 / 层 / 序号 / XYZR
↓
生成新的 PlaceTask
```

## 29.7 错误码映射版本治理

错误码表采用：

```text
Draft
↓
Validated
↓
Active
↓
Superseded
```

生产运行使用不可变 Active Snapshot。

每条任务追溯至少保存：

```text
RawPlcErrorCode
ErrorPhase
ErrorMappingVersion
NormalizedErrorName
ResolvedAction
```

这样未来错误描述、建议动作或分类发生变化时，仍能还原历史生产当时使用的映射语义。

## 29.8 未知 PLC 错误码处理

若 PLC 返回一个 Active Mapping Catalog 中不存在的错误码：

```text
通信结果 = Valid Remote Response
PLC结果 = Failed / Rejected
错误码 = UnknownRemoteCode
```

DPS 必须：

1. 保留原始 ErrorCode；
2. 显示“未定义 PLC 错误码 + 原始值”；
3. 产生接口合同告警；
4. 不猜测错误含义；
5. 不自动把未知码归类成可重试或可重新规划；
6. 默认进入受控人工处理或 Recovery，由具体命令策略决定。

禁止：

```text
unknown code → success
unknown code → generic retry forever
```

## 29.9 错误码范围仅由 ICD 冻结

通讯架构可以约定“错误码必须可分域、可版本化、可追溯”，但**不在本文件擅自冻结现场具体数字**。

可在 PLC-DPS ICD 中进一步规划：

```text
通用请求校验
Pick
Place
Pallet / Clear
Cancel / Reset
Conveyor / Routing
Robot
PLC Internal
```

具体数值范围、数据类型、默认成功值、保留区间和废弃策略由 PLC 工程师与 DPS 开发共同评审后冻结。

## 29.10 通讯层与错误映射层的责任边界

Protocol Driver 只负责：

```text
读到 ErrorCode
保证类型正确
保留 RawProtocolStatus
输出 Remote Result Snapshot
```

Protocol Driver **不负责**：

```text
“3204 等于托盘不可用”
“2307 要重新规划”
```

错误码业务语义由：

```text
PLC Error Mapping Catalog
+ Integration Contract Resolver
```

解释。

因此：

```text
Driver
↓
Raw Remote Code
↓
Application Integration Boundary
↓
Versioned Error Mapping
↓
业务处理 / HMI
```

避免协议层被 PLC 工艺错误语义污染。

## 29.11 RequestSeq / AcceptedSeq / DoneSeq 回绕与重启语义

序列号是幂等与对账的核心，不能只约定“递增”而忽略有限整数回绕、PLC 重启和保留区。PLC-DPS ICD 必须冻结：

```text
Sequence 数据类型 / 位宽
初始值与 0 的语义
递增规则
最大值后的回绕/维护复位策略
重复窗口
PLC 冷启动/热启动后序列保持规则
DPS 重启后的最近已消费序列恢复规则
```

如果采用有限无符号整数，比较逻辑不得简单使用 `newSeq > oldSeq` 作为永久规则；必须采用经双方测试的回绕比较算法，或者规定只允许在受控维护状态下协调复位。

遇到无法证明新旧关系的序列组合：

```text
SequenceAmbiguous
→ 禁止生成新的业务动作
→ 进入 Reconcile / 人工确认
```

## 29.12 PLC-DPS Interface Contract Version 门禁

仅有 NodeId 和数据类型匹配不足以证明 PLC 程序语义兼容。PLC 逻辑接口必须提供至少一个稳定的接口版本点：

```text
Interface.ContractVersion
```

可选增加：

```text
Interface.ContractHash
Interface.PlcProgramVersion   // 诊断用途，不替代 ContractVersion
```

DPS Active Runtime Graph 保存期望的 `ExpectedContractVersion / CompatibilityRule`。启动或 PLC 重连同步阶段必须读取并验证：

```text
匹配/兼容 → 继续 Required State Synchronization
不兼容     → 关键 PLC DeviceRuntime = Faulted/Unavailable
             OperationalReady = false
             产生 ContractVersionMismatch 告警
```

禁止在 PLC 程序接口版本不兼容时仅因为 OPC UA Session 已 Connected 就允许自动生产。

# 30. Unknown、Timeout 与对账

典型情况：

```text
DPS 写 PlaceTask
PLC 实际已收到
网络断开
DPS 没收到 AcceptedSeq
```

此时不能：

```text
直接判 Failed
生成新任务Seq
```

必须：

```text
Unknown
↓
连接恢复
↓
读取 AcceptedSeq / DoneSeq / 相关状态
↓
Application 对账
```

通信层提供：

```text
CurrentEpoch
LastSuccessfulSend
LastReceive
LastAcceptedSeq快照
LastDoneSeq快照
RawProtocolStatus
```

Application 决定业务恢复。

---

# 31. 配置版本治理与安全激活

配置生命周期建议：

```text
Draft
→ Validated
→ Staged
→ Active
→ Superseded
```

失败可进入：

```text
Rejected
RolledBack
```

必须保存：

```text
DeviceLedgerRevision
ConnectionProfileVersion
DeviceProfileVersion
BindingProfileVersion
TimingProfileVersion
DriverVersion
CodecVersion
PlcErrorMappingVersion
RuntimeGraphSnapshotId
ConfigurationHash
ChangedBy
ChangeReason
ActivatedAt
```

## 31.1 ActiveRuntimeGraphSnapshot 原子激活

生产运行时不允许出现：

```text
DeviceDefinition = Revision N+1
BindingProfile   = Revision N
ErrorMapping     = Revision N+1
ConnectionProfile = Revision N
```

这种“部分已切换”的混合版本。

激活单元必须是不可变的 `ActiveRuntimeGraphSnapshot`，至少包含：

```text
Device Ledger
Device Profile
Connection Profile
Binding Profile
Timing Profile
Security Profile
Driver / Codec Compatibility
PLC Error Mapping Catalog
Expected Interface Contract Version
```

完整图先 Validate + Compile + Probe，全部通过后一次性切换 `RuntimeGraphSnapshotId`；失败则旧 Snapshot 继续保持 Active。共享 `ConnectionRuntime` 的相关 DeviceRuntime 必须在同一图变更中完成影响分析，不允许各自独立半切换。

每条关键审计、诊断快照和业务命令至少应能够关联当前 `RuntimeGraphSnapshotId`，便于现场还原“当时实际运行的是哪一组通信配置”。

---

# 32. 协议切换与 Activation Strategy

不同设备并不都允许同时建立新旧连接。

因此 ConnectionProfile 必须声明：

```text
ActivationStrategy
```

## 32.1 ParallelProbe

适用于支持多客户端的设备：

```text
旧连接继续运行
↓
建立 Candidate Connection
↓
Probe
↓
验证成功
↓
原子切换 DeviceRuntime 依赖
↓
关闭旧连接
```

## 32.2 ColdSwitch

适用于只允许单连接的设备：

```text
保存旧 Active Revision
↓
进入维护 / Drain
↓
关闭旧连接
↓
建立 Candidate
↓
Probe
↓
成功 → 激活
失败 → 恢复旧 Revision
```

## 32.3 激活前置条件

至少：

- 无活动危险命令；
- 当前业务允许维护；
- 对共享连接完成影响分析；
- Binding Compile 通过；
- Endpoint 可达；
- Required Point/Operation 验证通过；
- Security Profile 验证通过；
- 回滚资产存在。

---

# 33. 启动、停止与优雅退出

## 33.1 启动顺序

```mermaid
sequenceDiagram
    participant HOST as DPS.Server Host
    participant CFG as Config Repository
    participant COMP as Binding Compiler
    participant CONN as ConnectionRuntimeHost
    participant DEV as DeviceRuntimeHost

    HOST->>CFG: 加载 ActiveRuntimeGraphSnapshot
    CFG-->>HOST: Device / Connection / Binding / Timing / Security / ErrorMapping / Contract
    HOST->>COMP: 全量编译与校验
    COMP-->>HOST: Compiled Runtime Graph + SnapshotId
    HOST->>CONN: 启动 ConnectionRuntime
    CONN-->>HOST: Connected / Faulted
    HOST->>DEV: 启动 DeviceRuntime
    DEV->>DEV: Validate Interface Contract + Synchronize Required State
    DEV-->>HOST: Ready / Degraded / Unavailable / Faulted
```

## 33.2 生产 Ready 条件

Server 启动成功不等于 OperationalReady。

Application 需要根据关键 DeviceRuntime、SQLite、`RuntimeGraphSnapshotId`、PLC-DPS Interface Contract Version、配置和恢复状态综合判断。任何关键接口版本不兼容、Required State 未同步或 Recovery 未完成时，`OperationalReady` 必须保持 `false`。

## 33.3 优雅退出

停止时：

1. 停止接收新的非必要控制请求，并关闭新的 Control Admission；
2. Application 进入受控停止；
3. 停止产生新的 Observation / Diagnostic 请求，但保持底层连接可用；
4. 对已经 Dispatch 的有副作用 I/O，在 `ShutdownDrainTimeout` 内等待可证明结果；仍无法证明时向 Application 报告 Unknown/需对账，不伪造 Failed，也不生成新 Seq；
5. Cancel 尚未 Dispatch 且可安全取消的 I/O；
6. 停止 Observation Delivery；
7. 停止 DeviceRuntime；
8. 停止 ConnectionRuntime；
9. Flush 日志/指标；
10. 退出 Windows Service。

---

# 34. 故障隔离与公共故障域

## 34.1 独立 Endpoint 故障

```text
CAM-01 TCP断线
→ CAM-01 ConnectionRuntime Reconnecting
→ 只影响依赖 CAM-01 的业务
```

## 34.2 共享 PLC 故障

```text
PLC-01.OPCUA断线
→ 所有共享PLC逻辑设备 Unavailable
→ Application 统一进入相应生产降级/阻断
```

这不是故障隔离失败，而是正确反映共同物理故障。

## 34.3 故障归因

报警分两层：

```text
Connection Alarm
Device Logical Impact
```

避免重复根因报警风暴。

---

# 35. 安全设计

## 35.1 OPC UA

- 禁止自动接受未知证书；
- 固定 Endpoint Allowlist；
- 证书有效期监控；
- 私钥最小权限；
- 生产禁用匿名/不安全端点，除非项目明确风险接受；
- SecurityPolicy / UserToken 在 ICD 冻结。

## 35.2 Modbus / Custom TCP

依赖：

```text
工业网络隔离
Windows Firewall
IP Allowlist
固定目标端口
最小出站权限
```

设备台账禁止配置任意互联网目标。

## 35.3 HMI 权限

Vue/HMI 不允许：

```text
任意NodeId写入
任意Register写入
任意TCP字节发送
```

只能调用 Application 暴露的受控业务/维护命令。

## 35.4 功能安全

急停、安全门、光栅、安全停止属于 PLC / Safety PLC / 硬件安全回路。

DPS 队列优先级不包含安全急停语义。

---

# 36. 审计与可观测性

## 36.1 DeviceRuntime 指标

```text
State
DeviceId
ProfileVersion
BindingVersion
ConnectionProfileId
QualitySummary
StalePointCount
LastLogicalUpdate
LastError
```

## 36.2 ConnectionRuntime 指标

```text
State
Protocol
Endpoint
ConnectionEpoch
ConnectedSince
LastReceiveTime
LastSendTime
ReconnectCount
QueueDepth
QueueDelay P50/P95/P99
RTT P50/P95/P99
TimeoutCount
RejectedByBackpressure
RuntimeGraphSnapshotId
LateEpochDiscardedCount
OutOfOrderDiscardedCount
ContractVersionMismatchCount
```

## 36.3 OPC UA 专项

```text
Session State
Subscription Count
MonitoredItem Count
Publishing Interval
Revised Interval
KeepAlive
LastNotification
Sequence Gap
Reconnect Duration
```

## 36.4 Modbus 专项

```text
Request Rate
Response Rate
Timeout
ExceptionCode Count
Scan Duration
Polling Deadline Miss
Batch Read Count
```

## 36.5 Custom TCP 专项

```text
RX/TX Bytes
Frame Count
Decode Error
Framing Error
Unexpected Response
Request Timeout
Codec Version
```

## 36.6 写操作审计

受控写至少记录：

```text
DeviceId
LogicalKey / Operation
CommandId
CorrelationId
Actor
Protocol
ParameterSummary
Timestamp
Duration
ProtocolResult
FinalCommunicationState
ConnectionEpoch
RuntimeGraphSnapshotId
InterfaceContractVersion?
```

禁止记录密码、私钥等敏感信息。

---

# 37. 性能与容量

DPS 是工业软实时协调层，不承诺硬实时。

必须测量：

```text
P50
P95
P99
Max
DeadlineMiss
DataAge
QueueDelay
ProtocolRTT
ReconnectDuration
```

## 37.1 性能原则

- 控制命令优先于 Observation；
- UI 更新频率与设备采集频率分离；
- ConnectionRuntime 不在 HTTP Request Thread 上执行长期循环；
- 热路径禁止重复 JSON 解析和 Reflection；
- Binding Compiler 结果应不可变并可直接访问；
- 共享连接的 Subscription / Polling 必须做资源预算；
- 相同 Node 的兼容 Observation 应在 ConnectionRuntime 层去重，避免重复 MonitoredItem；
- `ReadMode=RequireFresh` 必须计入协议请求预算，禁止诊断页面无界 Fresh Read 冲击生产连接；
- Deadline/Timeout 使用单调时钟，墙钟调整不得影响运行时限时。

---

# 38. 数据与配置持久化

建议配置与运行数据至少分为：

```text
Device Ledger / Device Revision
Connection Profile
Binding Profile
Timing Profile
Security Profile
Vendor Codec Configuration
PLC Error Mapping Catalog
Active Configuration Snapshot
Audit / Change History
```

其中 `PLC Error Mapping Catalog` 与 Binding 一样采用版本化、校验后激活，不允许生产运行直接读取可变草稿。


## 38.1 SQLite 保存

```text
Device Ledger
Connection Profile Revision
Active Revision
配置激活历史
工程变更审计
必要的运行诊断摘要
```

## 38.2 Versioned Asset

可保存为数据库 JSON / 受控配置资产：

```text
DeviceProfile
BindingProfile
TimingProfile
CodecProfile
SecurityProfile
```

## 38.3 不持久化

```text
Socket实例
OPC UA Session对象
Channel对象
Runtime Queue
CancellationToken
```

## 38.4 敏感信息

密码、证书私钥不得明文保存于普通配置 JSON。

优先使用：

```text
Windows Certificate Store
受 ACL 保护文件
Windows 受保护凭证机制
```

---

# 39. Server 工程目录与依赖方向

首版可保持一个 `DPS.Server` 工程，但目录边界必须清晰。

```text
DPS.Server/
│
├─ Api/
├─ Application/
├─ Domain/
│
├─ Devices/
│  ├─ Profiles/
│  ├─ Catalog/
│  ├─ Bindings/
│  ├─ Runtime/
│  │  ├─ DeviceRuntime.cs
│  │  ├─ DeviceRuntimeHost.cs
│  │  ├─ DeviceStateStore.cs
│  │  └─ DeviceHealth.cs
│  │
│  ├─ Connections/
│  │  ├─ ConnectionRuntime.cs
│  │  ├─ ConnectionRuntimeHost.cs
│  │  ├─ ConnectionScheduler.cs
│  │  ├─ BackpressurePolicy.cs
│  │  └─ ConnectionEpoch.cs
│  │
│  ├─ Protocols/
│  │  ├─ IProtocolDriver.cs
│  │  ├─ ProtocolDriverRegistry.cs
│  │  ├─ OpcUa/
│  │  ├─ ModbusTcp/
│  │  └─ CustomTcp/
│  │
│  └─ Diagnostics/
│
├─ Persistence/
├─ Operations/
└─ Program.cs
```

依赖方向：

```mermaid
flowchart TB
    API["Api"] --> APP["Application"]
    APP --> PROFILE["Device Profiles / IDeviceIo"]
    APP --> DATA["Persistence Contracts"]
    IO["Device Runtime"] --> PROFILE
    IO --> BIND["Bindings"]
    IO --> CONN["Connection Runtime"]
    CONN --> PROTO["Protocol Drivers"]
    BIND --> PROFILE

    PROTO -.禁止依赖.-> APP
```

---

# 40. 测试架构

本版新增两类 P0 合同测试：

```text
Sync / Async Semantic Equivalence
PLC Error Code Contract / Mapping Version
```

### Sync / Async Semantic Equivalence

同一模拟设备、同一 CompiledBinding、同一输入下验证：

```text
Read == ReadAsync
Write == WriteAsync
Invoke == InvokeAsync
```

并验证同步调用：

```text
超时可控
Runtime线程调用被保护
不会绕过队列
不会绕过审计
不会形成第二套连接
Async 与 Sync 的 DeviceIoOptions 语义完全一致
```

同时必须覆盖：

```text
CacheOnly / PreferCache / RequireFresh
MaxDataAge / RequiredQuality
Cancellation before dispatch
Cancellation after side-effect dispatch → RemoteOutcomeUnknown
单调 Deadline 在系统时间跳变下不失效
慢 Observe 回调不阻塞协议收包
```

### PLC Error Code Contract

至少覆盖：

```text
Accept 阶段成功
Accept 阶段拒绝 + 已知错误码
Completion 阶段成功
Completion 阶段失败 + 已知错误码
RequiresReplan = true
RequiresOperator = true
未知 PLC ErrorCode
错误码映射版本升级
历史任务仍能还原旧 MappingVersion
```


## 40.1 Unit Test

覆盖：

```text
Binding Compiler
Type Converter
Capability Contract
OperationExecutionSemantics
BackpressurePolicy
Timing Planner
StateStore
Quality/Stale
ConnectionEpoch
Modbus Codec
TCP Codec
```

## 40.2 Contract Test

每个 Device Profile / Binding Profile 必须有自动合同测试：

```text
Required Binding完整
类型正确
访问权限正确
Operation语义正确
错误码映射正确
```

## 40.3 Protocol Integration Test

### OPC UA

```text
证书
连接
Read / Write
Subscription
Session重建
Namespace解析
BadQuality
Sequence Gap
Reconnect
共享Session多逻辑设备
共享 Node Observation 去重 / Fan-out
Interface Contract Version 匹配 / 不匹配
```

### Modbus

```text
0/1-based地址
字节序
字序
批量读
异常码
断线
Timeout
重连
控制优先
轮询DeadlineMiss
```

### Custom TCP

```text
粘包
拆包
半包
多帧
错误帧
重复帧
迟到帧
RequestCorrelation
单在途限制
断线重连
```

---

# 41. HIL / FAT / 故障注入

HIL / FAT 除协议故障外，还必须验证 PLC 业务错误合同：

```text
PLC Rejected + AcceptErrorCode
PLC Accepted 后执行失败 + DoneErrorCode
错误码与 RequestSeq / DoneSeq 对应关系
未知错误码不得被误判成功
RequiresReplan 错误触发重新规划而不是重复原任务
错误码映射表版本不一致告警
RequestSeq / AcceptedSeq / DoneSeq 重复与回绕
PLC重启后的序列保持/复位语义
PLC-DPS Interface Contract Version 不兼容必须阻断生产
Cancellation-after-dispatch 不得误判远端动作已取消
ActiveRuntimeGraphSnapshot 激活必须原子成功或整体回滚
```


至少覆盖：

```text
拔网线
交换机重启
PLC重启
OPC UA Session丢失
Subscription中断
PLC证书变化
BadQuality
TCP设备断电
TCP半连接
设备延迟响应
设备迟到响应
重复响应
DPS强杀
Windows重启
配置切换失败
ColdSwitch回滚
共享PLC连接故障
队列打满
Observation洪峰
```

业务联合验证必须证明：

```text
Write成功 ≠ Accepted
Accepted ≠ Done
Timeout ≠ 自动失败
Done只被业务消费一次
```

---

# 42. 72 小时长稳与生产门禁

72h 至少验证：

```text
Session/Socket数量不增长
Subscription数量不增长
MonitoredItem数量不异常增长
内存无持续爬升
Queue无持续积压
GC稳定
日志容量受控
重连可恢复
ConnectionEpoch工作正常
Stale判定正确
Backpressure无静默丢控制命令
SQLite与Runtime持续正常
```

## 42.1 生产门禁

以下任一项未通过不得宣称通讯层生产就绪：

- 当前 PLC OPC UA 合同测试；
- CAM-01 / CAM-02 / SCALE-01 TCP 厂家协议集成测试；
- 断线 / 重连 / 迟到响应测试；
- Shared Connection 故障测试；
- Pick / Place / Clear / Cancel / Reset 任务握手故障注入；
- Unknown / Reconciliation 验证；
- 72h 长稳；
- 配置激活与回滚验证；
- 证书 / 网络安全验证；
- PLC-DPS Interface Contract Version 兼容门禁；
- Seq 回绕、PLC/DPS 重启后的序列对账验证；
- Cancellation-after-dispatch 与 Unknown 语义验证；
- ActiveRuntimeGraphSnapshot 原子激活/回滚验证；
- ReadMode 新鲜度语义与慢 Observe 回调隔离验证。

---

# 43. 当前 DPS 设备映射基线

| Logical Device | 物理对象 | 当前协议 | ConnectionProfile | SharingPolicy |
| --- | --- | --- | --- | --- |
| `QR-PLC` | PLC 二维码工位逻辑域 | OPC UA | `PLC-01.OPCUA` | ShareByEndpoint |
| `SCALE-PLC` | PLC 称重工位逻辑域 | OPC UA | `PLC-01.OPCUA` | ShareByEndpoint |
| `S2-PLC` | PLC 分层工位逻辑域 | OPC UA | `PLC-01.OPCUA` | ShareByEndpoint |
| `ROBOT1-PLC` | 1号机械手相关 PLC 逻辑域 | OPC UA | `PLC-01.OPCUA` | ShareByEndpoint |
| `ROBOT2-PLC` | 2号机械手相关 PLC 逻辑域 | OPC UA | `PLC-01.OPCUA` | ShareByEndpoint |
| `PALLET-PLC` | 托盘/清托/复位逻辑域 | OPC UA | `PLC-01.OPCUA` | ShareByEndpoint |
| `CAM-01` | 二维码相机1 | TCP | `CAM-01.TCP` | Exclusive |
| `SCALE-01` | 称重设备 | TCP | `SCALE-01.TCP` | Exclusive |
| `CAM-02` | 二维码相机2 | TCP | `CAM-02.TCP` | Exclusive |

说明：

- 当前业务只要求 PLC 使用 OPC UA；
- 当前 CAM/SCALE 使用 TCP，具体厂商 Codec/命令在设备 ICD 冻结；
- Modbus TCP 作为底层框架能力保留，不代表当前现场已启用；
- 机器人控制器本身不要求 DPS 直接建立独立通信，实际运动执行仍由 PLC / 机器人控制侧负责。

---

# 44. 关键 ADR

| ADR | 决策 |
| --- | --- |
| COM-ADR-001 | 采用 Device Profile + Binding Profile + DeviceRuntime + ConnectionRuntime + Protocol Driver |
| COM-ADR-002 | Device Type 与 Protocol 架构解耦，实际可绑定能力由 Capability Contract 决定 |
| COM-ADR-003 | Application 不依赖 NodeId / Register / TCP Command |
| COM-ADR-004 | Logical Device 与 Physical Connection 分离 |
| COM-ADR-005 | 多个 Logical Device 可共享一个 ConnectionRuntime |
| COM-ADR-006 | 共享 Endpoint 同时定义公共连接故障域 |
| COM-ADR-007 | 固定工业设备默认使用长期连接 |
| COM-ADR-008 | OPC UA 当前 PLC 默认一个 Endpoint 一个长期 Session |
| COM-ADR-009 | 首期 Driver：OPC UA / Modbus TCP / Custom TCP |
| COM-ADR-010 | Custom TCP 使用 TcpSession + Versioned Vendor Codec |
| COM-ADR-011 | Binding 在激活前完成 Compile / Validate |
| COM-ADR-012 | OperationBinding 必须声明 ExecutionSemantics |
| COM-ADR-013 | 控制命令不得静默丢弃；Observation 允许 Coalesce |
| COM-ADR-014 | 队列 P0 命名为 SystemCritical / Recovery，不承担安全急停 |
| COM-ADR-015 | DeviceStateStore 只表示外部实况，不是业务事实数据库 |
| COM-ADR-016 | ConnectionEpoch 防止旧会话数据污染新会话 |
| COM-ADR-017 | Write Success 不等于业务完成 |
| COM-ADR-018 | Unknown 为正式状态 |
| COM-ADR-019 | HMI 不直接访问工业协议 |
| COM-ADR-020 | 配置必须 Revision 化并支持回滚 |
| COM-ADR-021 | 协议切换支持 ParallelProbe 与 ColdSwitch |
| COM-ADR-022 | 共享连接必须有公平调度与资源预算 |
| COM-ADR-023 | 自动生产路径不依赖 Vue / SignalR |
| COM-ADR-024 | 通讯层不承担 Safety / Hard Real-time |
| COM-ADR-025 | 当前 PLC 业务域共享 `PLC-01.OPCUA` ConnectionRuntime |
| COM-ADR-026 | `IDeviceIo` 同时保留同步与异步 API，二者共享同一 Runtime / Binding / Error Model |
| COM-ADR-027 | 同步 API 不得绕过 Scheduler，不得在 Runtime 执行线程无界阻塞 |
| COM-ADR-028 | PLC 业务失败使用稳定 ErrorCode，DPS 通过版本化 PLC Error Mapping Catalog 解释 |
| COM-ADR-029 | PLC Rejected 与执行阶段 Failed 分开建模并允许各自返回错误码 |
| COM-ADR-030 | 未知 PLC ErrorCode 保留原值并触发合同异常，不允许猜测含义 |
| COM-ADR-031 | `Read/ReadAsync` 必须通过 ReadMode 显式区分 CacheOnly / PreferCache / RequireFresh |
| COM-ADR-032 | Sync / Async API 的 `DeviceIoOptions` 必须语义对齐，不允许异步入口缺少关键一致性选项 |
| COM-ADR-033 | Cancellation 在副作用 I/O Dispatch 后不代表远端撤销，结果未知时进入 Reconcile |
| COM-ADR-034 | Timeout / Deadline 使用单调时钟，墙钟只用于时间戳与审计 |
| COM-ADR-035 | RequestSeq / AcceptedSeq / DoneSeq 的位宽、回绕、复位和重启语义必须在 ICD 冻结 |
| COM-ADR-036 | PLC 必须提供 Interface Contract Version，版本不兼容时 OperationalReady=false |
| COM-ADR-037 | 生产配置以不可变 ActiveRuntimeGraphSnapshot 原子激活，禁止混合 Revision 运行 |
| COM-ADR-038 | 同步 Observe 回调与协议接收线程隔离；兼容 Observation 在共享 ConnectionRuntime 上去重/Fan-out |
| COM-ADR-039 | Error Mapping 中可驱动动作的字段属于受控集成策略，必须版本化审批和合同校验 |
| COM-ADR-040 | RetryPolicy 必须有次数/总 Deadline 上限，并受 Idempotency/Correlation/TimeoutOutcome 约束 |

---

# 45. 架构验收标准

| 场景 | 预期 |
| --- | --- |
| PLC IP 修改 | 只修改 Connection Profile |
| OPC UA Node 标识修改 | 只修改 Binding Profile |
| CAM-01 厂商 TCP 命令变化但 Codec 兼容 | 只调整 Codec/Binding 配置 |
| CAM-01 TCP → OPC UA | Device Ledger + Connection/Binding 变更；Application 不改 |
| 新增 CAM-03 同型号 | 新增 Device Ledger + Connection Profile |
| 新增第四种工业协议 | 新增 Protocol Driver；Application / DeviceIo Core 不改 |
| 新增未知私有 TCP 协议 | 新增 Codec；Application / DeviceRuntime Core 不改 |
| PLC 一个物理 Session 对应多个逻辑域 | 共享一个 ConnectionRuntime |
| PLC 断线 | 所有依赖逻辑域统一显示公共 Root Cause |
| CAM-01 断线 | 不触发 PLC / SCALE 重连 |
| Control Queue 满 | 明确拒绝/等待，不静默 Drop |
| Observation 过载 | 可 Coalesce，指标可见 |
| Write 成功但 PLC 未完成 | 业务不记完成 |
| Timeout 后结果不确定 | 返回 Unknown 并等待对账 |
| Server 重启 | 重建连接实况，业务从 SQLite + PLC 对账 |
| 配置切换失败 | 旧 Active Revision 可回滚 |
| Sync / Async 同一操作 | 结果、质量、错误域、Epoch 与审计语义一致 |
| PLC Accept 阶段拒绝 | DPS 不进入 Executing，按 AcceptErrorCode 映射处理 |
| PLC 执行阶段失败 | 保留 DoneErrorCode，按 MappingVersion 决定重规划/人工处理 |
| PLC 返回未知 ErrorCode | 显示原始码并产生合同告警，不猜测、不中性化为成功 |
| Error Mapping 升级 | 新版本激活不篡改历史任务的旧 MappingVersion |

---

# 46. 实施阶段详细设计与 ICD 冻结项

以下属于实施阶段详细设计或设备 ICD 的项目级参数。其取值尚需根据 PLC/设备实物、厂家协议和现场测试冻结，但**不影响本 v1.2.0 总体通讯架构已经正式批准**。本文件不虚构这些现场值：

## PLC OPC UA

```text
Endpoint
SecurityPolicy
证书交换流程
NamespaceUri
全部 LogicalPoint → Node 映射
数据类型
Array/String长度
RequestSeq / AcceptedSeq / DoneSeq 精确字段
Sequence 数据类型/位宽/初始值/回绕/维护复位/PLC重启保持规则
Interface.ContractVersion / 可选 ContractHash / 兼容策略
AcceptResult / CompletionResult 精确数据类型
AcceptErrorCode / DoneErrorCode 数据类型与默认值
PLC Error Mapping Catalog 首版内容与 MappingVersion
Error Mapping 中 Retryable / RequiresReplan / RequiresOperator 的联合审批规则
错误码分段、保留区间、废弃规则
超时
Subscription参数
PLC对多字段快照的读取规则
```

## CAM-01 / CAM-02

```text
厂家协议
IP / Port
帧边界
触发命令
返回格式
二维码最大长度
字符集
KeepAlive
超时
重试
错误码
```

## SCALE-01

```text
厂家协议
Read / ReadStable语义
稳定状态
重量精度
单位
超时
Zero / Tare能力
错误码
```

## 性能

```text
PLC目标PublishingInterval
TCP响应时间
Queue容量
Connection并发上限
重连退避参数
HIL通过后的P95/P99指标
```

---

# 附录 A：核心接口建议

## A.1 统一 Device I/O（同步 + 异步）

```csharp
public interface IDeviceIo
{
    DeviceValue<T> Read<T>(
        DeviceId device,
        DevicePoint<T> point,
        DeviceIoOptions? options = null);

    ValueTask<DeviceValue<T>> ReadAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default);

    DeviceWriteResult Write<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        DeviceIoOptions? options = null);

    ValueTask<DeviceWriteResult> WriteAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default);

    IDeviceSubscription Observe(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        Action<DeviceChange> onChange,
        DeviceObserveOptions? options = null);

    IAsyncEnumerable<DeviceChange> ObserveAsync(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        DeviceObserveOptions? options = null,
        CancellationToken cancellationToken = default);

    DeviceInvokeResult<TResponse> Invoke<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DeviceIoOptions? options = null);

    ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default);
}
```

建议正式类型：

```csharp
public enum DeviceReadMode
{
    CacheOnly,
    PreferCache,
    RequireFresh
}

public sealed record DeviceIoOptions(
    TimeSpan? Timeout,
    DeviceReadMode ReadMode,
    DeviceQuality? RequiredQuality,
    TimeSpan? MaxDataAge,
    long? ExpectedEpoch,
    BackpressureBehavior? BackpressureBehavior);
```

异步入口与同步入口使用同一 `DeviceIoOptions`；CancellationToken 只额外表达调用方取消信号，不改变既定的 ReadMode、Timeout、质量和 Epoch 合同。

## A.2 Connection Runtime

```csharp
internal interface IConnectionRuntime
{
    string ConnectionProfileId { get; }
    ConnectionRuntimeState State { get; }
    long ConnectionEpoch { get; }

    ValueTask StartAsync(CancellationToken cancellationToken);
    ValueTask StopAsync(CancellationToken cancellationToken);

    ValueTask<ProtocolIoResult> ExecuteAsync(
        CompiledProtocolOperation operation,
        DeviceIoContext context,
        CancellationToken cancellationToken);
}
```

## A.3 Device Runtime

```csharp
internal interface IDeviceRuntime
{
    DeviceId DeviceId { get; }
    DeviceRuntimeState State { get; }

    ValueTask<DeviceIoResult> ExecuteAsync(
        DeviceIoRequest request,
        CancellationToken cancellationToken);
}
```

同步入口不要求 DeviceRuntime 再实现一套同步 Driver；同步调用提交 `DeviceIoRequest` 后，在允许的调用线程上等待同一个 Runtime 请求完成。

## A.4 Operation Binding

```csharp
public enum OperationExecutionSemantics
{
    NativeAtomic,
    CompositeSequence,
    RequestResponse,
    FireAndObserve
}

public enum TimeoutOutcome
{
    DefiniteFailure,
    UnknownNeedsReconcile
}
```

## A.5 远端错误快照

```csharp
public enum ErrorDomain
{
    None,
    Communication,
    Protocol,
    Plc,
    Device,
    Dps
}

public sealed record RemoteOperationResult(
    bool TransportSucceeded,
    string Phase,
    string Result,
    long? CorrelationSequence,
    long? RawErrorCode,
    string? RawProtocolError,
    long ConnectionEpoch);
```

# 附录 B：配置 Schema 示例

## B.1 PLC Shared Connection

```json
{
  "connectionProfileId": "PLC-01.OPCUA",
  "protocolId": "OpcUa",
  "endpoint": "opc.tcp://<PLC-ENDPOINT>",
  "sharingPolicy": "ShareByEndpoint",
  "activationStrategy": "ColdSwitch",
  "securityProfile": "PLC.Production",
  "reconnectPolicy": "Industrial.Default",
  "revision": 3
}
```

## B.2 CAM Exclusive TCP

```json
{
  "connectionProfileId": "CAM-01.TCP",
  "protocolId": "CustomTcp",
  "endpoint": "<CAM-IP>:<PORT>",
  "sharingPolicy": "Exclusive",
  "activationStrategy": "ColdSwitch",
  "codecId": "Vendor.CodeReader.V1",
  "revision": 2
}
```

## B.3 Operation Binding

```json
{
  "logicalOperation": "Task.Place.Submit",
  "executionSemantics": "CompositeSequence",
  "correlationMode": "RequestSeq",
  "idempotencyMode": "RetryWithSameCorrelation",
  "completionEvidence": [
    "AcceptedSeq",
    "DoneSeq"
  ],
  "timeoutOutcome": "UnknownNeedsReconcile"
}
```

---

# 附录 C：错误模型、PLC 错误映射与指标字典

## C.1 通用错误域

```text
Communication
Protocol
PLC
Device
DPS
```

## C.2 通讯层通用错误

```text
ConfigurationError
BindingError
CapabilityMismatch
ConnectionFailed
AuthenticationFailed
Timeout
ProtocolError
BadQuality
Stale
DecodeError
RemoteRejected
Disconnected
BackpressureRejected
InvalidExecutionContext
ReadFreshnessUnsatisfied
ContractVersionMismatch
SequenceAmbiguous
Cancelled
CancelledAfterDispatchUnknown
Unknown
```

同时保留：

```text
RawProtocolError
RawRemoteErrorCode
```

## C.3 PLC Error Mapping 示例 Schema

```json
{
  "mappingVersion": "PLC-DPS-ERR-1.0",
  "entries": [
    {
      "errorCode": "<ICD_CODE>",
      "errorName": "TargetPalletUnavailable",
      "displayMessageZhCN": "目标托盘工位当前不可执行任务",
      "category": "Pallet",
      "applicableCommand": "Place",
      "phase": "Completion",
      "severity": "Error",
      "retryable": false,
      "requiresReplan": true,
      "requiresOperator": false,
      "recommendedAction": "重新读取托盘工位状态并重新规划",
      "owner": "Joint",
      "deprecated": false
    }
  ]
}
```

`<ICD_CODE>` 表示真实数值必须在 PLC-DPS ICD 中冻结，本架构文档不预设现场错误码。

## C.4 PLC 错误码运行时解析结果

建议统一为：

```text
RawPlcErrorCode
ErrorName
DisplayMessageZhCN
Category
Phase
Severity
Retryable
RequiresReplan
RequiresOperator
RecommendedAction
MappingVersion
```

## C.5 Queue 指标

```text
ControlQueueDepth
ObservationQueueDepth
DiagnosticQueueDepth
ControlRejectedCount
ObservationCoalescedCount
ObservationDroppedCount
QueueDelayP95
QueueDelayP99
```

## C.6 Connection 指标

```text
ConnectionEpoch
ReconnectCount
ReconnectDuration
LastSend
LastReceive
ProtocolRTT
TimeoutCount
```

## C.7 Sync / Async 指标

```text
SyncCallCount
SyncCallTimeoutCount
SyncInvalidContextCount
SyncWaitP95
SyncWaitP99
AsyncCallCount
ReadCacheHitCount
FreshReadCount
ObserveCallbackErrorCount
ObserveDeliveryLagP95
```

## C.8 PLC 错误合同指标

```text
PlcRejectedCount
PlcExecutionFailedCount
UnknownPlcErrorCodeCount
PlcErrorMappingVersionMismatchCount
PlcContractVersionMismatchCount
SequenceAmbiguousCount
ReplanTriggeredByPlcErrorCount
```

# 附录 D：术语表

| 术语 | 定义 |
| --- | --- |
| Logical Device | DPS 业务看到的稳定设备能力对象 |
| Device Profile | 一类 Logical Device 的 Point / Operation 能力合同 |
| Device Ledger | 当前现场 Logical Device 实例台账 |
| Binding Profile | Logical Point / Operation 到协议原生地址/命令的映射 |
| Connection Profile | 一个真实物理/逻辑通信 Endpoint 的连接配置 |
| DeviceRuntime | 一个 Logical Device 的运行时实例 |
| ConnectionRuntime | 一个长期 Protocol Connection / Session 的运行时实例 |
| Connection Epoch | 每次新连接会话的单调递增代号 |
| Protocol Driver | OPC UA / Modbus / Custom TCP 的协议实现层 |
| Codec | 私有 TCP 报文编解码实现 |
| Capability Contract | 当前协议是否能满足 Device Profile 所需能力的合同 |
| ExecutionSemantics | 一个 Logical Operation 在底层协议中的执行方式 |
| DeviceStateStore | 当前设备外部实况缓存，不是业务事实数据库 |
| Unknown | 命令最终结果无法证明的正式状态 |
| Coalesce | 高频 Observation 只保留最新值的背压策略 |
| Shared Fault Domain | 多个逻辑设备共享同一物理连接时共同承受的连接故障域 |
| Sync Device I/O | 同步 Read/Write/Observe/Invoke 入口，与异步入口共享同一 Runtime |
| PLC Error Mapping Catalog | PLC 原始错误码到可解释语义、严重度和处理策略的版本化映射资产 |
| Accept Error | PLC 在接收任务阶段拒绝请求时返回的错误 |
| Completion Error | PLC 已接收任务但执行失败时返回的错误 |
| ReadMode | 设备读取一致性策略：CacheOnly / PreferCache / RequireFresh |
| ActiveRuntimeGraphSnapshot | 一组已经完整校验并原子激活的 Device/Connection/Binding/Timing/Security/ErrorMapping 运行配置快照 |
| Interface Contract Version | PLC 与 DPS 约定的接口语义版本；不兼容时禁止关键 PLC Logical Device 进入 Ready |
| SequenceAmbiguous | 无法可靠判断请求序列新旧/归属时的受控对账状态 |

---


# 附录 E：外部架构设计对照

本架构的设计思想与成熟工业开源项目保持同一主流方向，但针对 DPS 的确定性生产控制场景进行了收敛和加强。

| 对照对象 | 可借鉴思想 | DPS 的对应设计 |
| --- | --- | --- |
| Apache PLC4X | Protocol / Transport / Connection 分离；统一读写订阅；协议地址保留原生语义 | Protocol Driver、ConnectionRuntime、Read/Write/Observe/Invoke、Binding Profile |
| EdgeX Foundry Device Service | Device Profile、设备资源、Protocol Driver、设备元数据 | Device Profile + Device Ledger；DPS 进一步将协议地址拆到独立 Binding Profile |
| Eclipse Kura | 边缘设备 Runtime、模块化服务、连接共享与生命周期 | DeviceRuntime / ConnectionRuntime / Runtime Host / 配置激活 |
| Eclipse Milo / OPC UA SDK | Session、Subscription、MonitoredItem、Read/Write/Method、Reconnect | OpcUaDriver 使用原生 SDK 能力，不在上层重造 OPC UA 协议 |

DPS 的增强重点不是追求协议数量，而是：

```text
Binding Compile Before Run
DeviceState != BusinessFact
Connection Epoch
Unknown / Reconcile
Control Backpressure
Versioned Error Mapping
Sync / Async Same Semantics
```

这些约束用于保证固定工业生产系统中的可证明状态、恢复能力和现场可维护性。

---

# 最终架构结论

DPS 通讯底座正式采用：

```text
Device Profile
+ Device Ledger
+ Connection Profile
+ Binding Profile
+ Binding Compiler
+ Device Runtime
+ Connection Runtime
+ Protocol Driver
+ Device State Store
```

最终依赖关系：

```text
DPS Application
      ↓
Logical Device Contract
      ↓
Binding Profile
      ↓
Device Runtime
      ↓
Connection Runtime
      ↓
Protocol Driver
      ↓
Transport / SDK
      ↓
Physical Device / Endpoint
```

当前 DPS 生产拓扑：

```text
多个 PLC 逻辑业务域
      ↓
共享 PLC-01.OPCUA ConnectionRuntime
      ↓
PLC OPC UA Server

CAM-01 DeviceRuntime
      ↓
CAM-01.TCP ConnectionRuntime
      ↓
Custom TCP

SCALE-01 DeviceRuntime
      ↓
SCALE-01.TCP ConnectionRuntime
      ↓
Custom TCP

CAM-02 DeviceRuntime
      ↓
CAM-02.TCP ConnectionRuntime
      ↓
Custom TCP
```

该架构的生产级核心不是“支持多少协议”，而是：

> **协议变化不会污染业务；连接故障边界真实可解释；配置错误在激活前被发现；控制命令不静默丢失；网络不确定性不会被误判为业务失败；设备实况与业务事实严格分离；系统能够在断线、重启、迟到反馈和协议切换后恢复到可证明状态。**


---

## v1.2.0 正式发布结论

`v1.2.0` 已完成开发团队、项目领导评审及正式发布前多角色对抗审查。核心架构正式冻结为：

```text
Device Profile
+ Device Ledger
+ Connection Profile
+ Binding Profile
+ Binding Compiler
+ Device Runtime
+ Connection Runtime
+ Protocol Driver
+ Device State Store
```

正式发布后，实施阶段可以继续冻结真实 NodeId、错误码、厂家 TCP 命令、Seq 位宽、超时和性能参数，但不得绕过本文件已经冻结的以下原则：

```text
Application 与协议地址解耦
DeviceRuntime 与 ConnectionRuntime 分离
共享 Endpoint 正确建模公共故障域
Sync / Async 同语义
Read 新鲜度显式
控制命令不静默丢弃
Write != Accepted != Done
Unknown / Reconcile 为正式语义
Connection Epoch 防旧会话污染
PLC Error Mapping 版本化
PLC-DPS Interface Contract Version 门禁
ActiveRuntimeGraphSnapshot 原子激活
生产事实不由 Driver/DeviceStateStore 直接修改
```

后续详细设计、编码、PLC-DPS ICD、设备 ICD、HIL、FAT 和 72 小时长稳均以本正式版作为通讯架构基线。
