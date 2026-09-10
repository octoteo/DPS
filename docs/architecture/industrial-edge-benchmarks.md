---
documentId: DPS-ARCH-BENCHMARK
title: 工业上位机与工业边缘系统架构参考与对标
version: 1.0.0
status: Active
canonical: true
documentType: architecture-reference
---

# 工业上位机与工业边缘系统架构参考与对标

## 一页全景：工业边缘控制与企业管理系统的架构分野

```mermaid
flowchart TB
    subgraph EnterpriseMIS["企业管理系统流派 (如 Admin.NET / Furion / 若依)"]
        direction TB
        E_UI["Web / H5 管理前端"] --> E_API["动态 Web API / Controller"]
        E_API --> E_Service["业务 Service (直查直写)"]
        E_Service --> E_ORM["SqlSugar / EF Core (ActiveRecord)"]
        E_ORM --> E_DB[(集中式 MySQL / PG / SQLServer)]
    end

    subgraph IndustrialEdge["工业上位机与边缘控制流派 (如 Azure IoT Edge / EdgeX / DPS)"]
        direction TB
        I_UI["工业触摸屏 / HMI (只读投影)"] --> I_Cmd["HTTP 202 命令意图通道"]
        I_Cmd --> I_Writer["Single Writer / Actor (串行仲裁)"]
        I_Writer --> I_LocalDB[(嵌入式 WAL SQLite / 本地持久化)]
        I_Writer --> I_Outbox["Outbox 可靠派发"]
        I_Outbox --> I_Comm["DeviceRuntime 设备通讯层"]
        I_Comm --> I_Field["PLC / 机器人 / 相机 / 称重传感器"]
        I_Field -. 物理电平握手与镜像回读 .-> I_Comm
        I_Comm -. 物理证据闭环 .-> I_Writer
        I_Writer -. 增量事件流 (streamSeq/Epoch) .-> I_RT["SignalR 实时通道"]
        I_RT -. 投影状态机自愈 .-> I_UI
    end
```

| 核心维度 | 企业管理系统 (Admin CRUD) | 工业上位机与边缘系统 (Industrial Edge) |
|---|---|---|
| **核心矛盾** | 开发速度 vs 复杂业务表维护 | 不可逆物理副作用 vs 现场弱网断电容灾 |
| **主要目标** | 快速建表、动态接口、代码生成、报表、多租户 | 机械不撞机、PLC通讯不拖死系统、本地数据库不锁死 |
| **持久化引擎** | 集中式外部数据库（支持高并发行级锁） | 单机嵌入式 SQLite WAL（文件级锁，严禁多线程并发写） |
| **外界交互** | 数据库落库即代表成功（页面弹窗提示错误即可） | 下发指令只算受理，下位机电平握手+回读防呆确认才算成功 |
| **前端角色** | 状态所有者（Optimistic 本地修改并提交） | 只读业务投影（Projection，断线自动全量快照重建） |

---

## 核心架构概念与行业专名映射

| 中文概念 | 业界通用术语 (Code / API) | 架构含义与工业不变量 |
|---|---|---|
| **断网自治** | `Offline Edge Autonomy` | 现场工控机脱离上位网络时仍可闭环调度生产 |
| **单一写入者** | `Single Writer / Disruptor` | 串行推进单机持久化事实，根除 SQLite 锁冲突 |
| **南向设备服务** | `Southbound Device Services` | 将 PLC、Modbus、OPC UA 寄存器映射为统一设备语义 |
| **发件箱模式** | `Transactional Outbox` | 将业务提交与物理网络 I/O 异步解耦，防线程池击穿 |
| **数字孪生对账** | `Device Twin Reconciliation` | 对比期望状态与下位机真实可观察状态，排查未知悬决 |
| **控制租约** | `Exclusive Control Lease` | 现场多终端下对关键运动部件的排他性人工控制锁 |
| **死人开关** | `Dead-man Mechanism` | 持续点动操作必须伴随高频心跳，丢包立即安全收敛 |

---

## 业界成熟开源工业上位机与边缘系统全景

### 1. 微软开源：Azure IoT Edge
* **开源仓库**：`https://github.com/Azure/iotedge`
* **工程语言**：C# / Rust
* **核心架构模式**：
  * **Edge Hub 消息路由总线**：模块与模块之间（如通信模块与核心业务模块）不采用强耦合内存直接调用，而是通过本地路由管道解耦；
  * **离线本地持久化**：采用本地键值与嵌入式轻量存储，在断网时具备确定性本地重试与存储转发（Store and Forward）能力；
  * **Device Twin 对账机制**：严格区分 `Desired Properties`（期望状态，上位机下发）与 `Reported Properties`（报告状态，现场设备回读），杜绝把“已下发指令”臆测为“已执行完毕”。

### 2. Linux 基金会：EdgeX Foundry
* **开源仓库**：`https://github.com/edgexfoundry/edgex-go`
* **工程语言**：Go / C
* **核心架构模式**：
  * **分层微内核架构**：明确划分“南向设备层（Device Services）”、“核心服务层（Core Services）”与“北向应用导出层（Application Services）”；
  * **南向驱动适配器（Device Services）**：针对 OPC UA、Modbus、REST、MQTT 分别构建独立适配器进程，底层寄存器地址变化完全对上层透明；
  * **命令与数据双通道隔离**：遥测数据采集（Data Pipeline）走只读高吞吐管道，控制指令（Core Command）走严格状态机与审计通道。

### 3. 经典工业 SCADA / HMI：Scada-LTS
* **开源仓库**：`https://github.com/SCADA-LTS/Scada-LTS`
* **工程语言**：Java / JavaScript
* **核心架构模式**：
  * **点位引擎（Tag & Data Point Engine）**：工控监控的经典模式，通过周期扫描调度与死区过滤（Deadband Filtering）降低无效状态刷新；
  * **画面与数据解耦**：上位机画面（View）作为数据点位状态的观察者（Observer），不承担业务流程仲裁。

### 4. 工业通信与并发排队：HslCommunication 与 IoTClient
* **开源项目**：`IoTClient` (`https://github.com/zhaopeiym/IoTClient`) 及工控通讯标杆 `HslCommunication`
* **工控通信底层规律**：
  * **半双工报文与通信锁**：工控协议（如西门子 S7、三菱 MC、Modbus TCP/RTU）底层通信链路受物理通道限制，严禁多线程无序写入同一个连接，必须在上层构建严格的线程安全排队锁；
  * **通信防抖与超时仲裁**：工业现场由于电磁干扰，报文超时和重试极其普遍，驱动层必须封装明确的“未响应”、“校验失败”、“电平拒绝”错误码，防止上层误判。

### 5. 高可靠事件驱动：LMAX Disruptor 与 Actor 架构
* **参考实现**：`Disruptor-net` (`https://github.com/LMAX-Exchange/disruptor`)、`Akka.NET`、`Microsoft Orleans`
* **核心哲学**：
  * **单写者（Single Writer Pattern）**：为了在无传统分布式大数据库的单机/边缘环境中取得极高可靠性，通过内存有界队列 + 单线程消费，消除了任何锁争用，确保单点事务绝对串行；
  * **自动化立体仓储与机台应用**：现代工业自动化调度系统（WCS/上位机）普遍将单个物理工位、单台机器人抽象为独立状态机实体，通过有序事件驱动，杜绝并发竞态。

---

## 工业上位机 vs 企业管理后台（Admin.NET/Furion）深度辨析

如果将面向通用企业 CRUD 的架构（如 Admin.NET）直接搬到工控包装码垛上位机中，将面临以下工程风险：

```mermaid
flowchart LR
    subgraph AdminPattern["企业 CRUD 模式直接应用工控机"]
        A1["前端点动/控制指令"] --> A2["Controller 同步调用 PLC 写入"]
        A2 -->|现场通信抖动 1s| A3["Kestrel 线程挂起"]
        A3 --> A4["前端超时重发"]
        A4 --> A5["PLC 重复收指令 -> 机械撞机"]
        A6["多端/后台并发写入"] --> A7["SqlSugar 并发写入 SQLite"]
        A7 --> A8["Database is locked 崩溃"]
    end

    subgraph DpsPattern["DPS 工业边缘架构模式"]
        D1["前端下发意图"] --> D2["HTTP 202 受理 + 写入 Channel 队列"]
        D2 --> D3["Single Writer 串行提交本地 WAL 事实"]
        D3 --> D4["Outbox 异步派发 PLC 操作"]
        D4 --> D5["通信超时标记 Unknown -> 启动看门狗对账"]
        D5 --> D6["机械臂零误动安全收敛"]
    end
```

### 1. 为什么不能在工控场景直接用 Service 裸写 SQLite？
* **集中式数据库（MySQL/PG）** 具备行锁和多版本并发控制，Admin.NET 在不同 Service 里并发写入是安全的；
* **工控单机 SQLite** 采用轻量级文件锁。多线程同时写入会导致高频抛出 `database is locked`。DPS 采用 `Single Writer`（基于 `System.Threading.Channels`）串行写，是单机 SQLite 保持零锁死的第一性原理选择。

### 2. 为什么工业控制必须引入“已接收未派发”与“Unknown 对账”？
* 传统网页增删改查：接口失败弹个红框，用户重试即可；
* 工控物理控制：气缸已伸出、机器人已移动、箱体已放行。这些**物理动作无法回滚**。若在同步接口中直连设备，一旦网络延迟触发前端重发，极易导致**二次推箱、机械臂运动干涉与重大设备碰撞事故**。

### 3. 为什么工控前端必须是“只读投影（Projection）”？
* 管理后台可以做前端乐观更新（Optimistic Update）；
* 工控界面操作工的一举一动涉及人身与设备安全。界面上“绿灯已码垛”必须是下位机光电到位传感器确认、事实落库后的绝对真实写照。DPS 的 `RealtimeCoordinator` 具备严格的 `streamSeq` 连续递增断言与 `serverEpoch` 世代重置机制，断网立即降级为重对齐，杜绝操作工被虚假界面误导。

---

## DPS 架构与工业成熟模式的对照矩阵

| DPS 架构模块 | 源码实现位置 | 对标工业成熟模式 | 解决的核心物理场景 |
|---|---|---|---|
| **生产事实引擎** | `Domec.DPS.Runtime/Commands/ProductionCoordinator.cs` | LMAX Disruptor / Single Writer | 消除单机 SQLite 并发写锁死，保障状态单调递增 |
| **设备通讯解耦** | `Domec.DPS.Communication.Abstractions` / `Runtime` | EdgeX Foundry Southbound Device Services | 将 Modbus/OPC UA/TCP 协议与业务决策解耦，协议地址可热插拔 |
| **副作用可靠派发** | `Domec.DPS.Runtime/Commands/DeviceSideEffectDispatchWorker.cs` | Transactional Outbox | 隔绝工业网络抖动，防止通信阻塞拖垮 Web 宿主线程池 |
| **实时投影恢复** | `frontend/src/realtime/realtime-coordinator.ts` | Reactive Streams & Snapshot Reconciliation | 现场网络闪断时，丢弃前端假定，自动拉取全量快照原子对齐 |
| **排他控制安全** | `Domec.DPS.Domain/Production/ControlLease.cs` | SCADA Exclusive Control Lease & Dead-man | 现场工业一体机与多台远程受管平板之间的排他防抢占控制 |
| **系统韧性验证** | `system-tests/crash-point/` (`FT-003 ~ FT-008`) | Chaos Engineering (故障注入容灾) | 验证工控机意外断电、硬杀重启后的未完成指令对账与自愈能力 |

---

## 结论与建议演进路线

1. **坚持工业控制核心不动摇**：
   生产事实流、设备通信调度、Single Writer、两阶段握手与容灾对账是 DPS 适配工业一体机物理规律的基石，坚决不降级为无并发控制的普通企业 Web CRUD。
2. **吸收企业中后台优秀交互体验**：
   在通用管理子系统（如用户登录、密码修改、审计日志分页查询等独立身份管理）中，可以借鉴 Admin.NET 扁平、高效的表单与组件交互模式；
3. **持续组件化优化前端表现层**：
   已完成的 `RecipesView` 与 `OverviewView` 大型页面拆分证明：在保持底层工业通信与投影契约绝对不变的前提下，通过标准的 Vue 3 单向数据流拆分展示型子组件，能够同时兼顾工业可靠性与现代化前端工程的可维护性。
