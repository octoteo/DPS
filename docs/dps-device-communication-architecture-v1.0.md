# DPS 统一多协议设备通讯架构设计文档

**Domec Palletizing System · Unified Industrial Device Communication Architecture**

| 项目         | 内容                                                        |
| ------------ | ----------------------------------------------------------- |
| 文档版本     | v1.0                                                        |
| 文档状态     | 架构重设计评审基线                                          |
| 产品         | DPS · Domec Palletizing System                              |
| 服务端技术栈 | ASP.NET Core · .NET 10                                      |
| 前端技术栈   | Vue 3 Industrial HMI · Edge Kiosk                           |
| 数据存储     | SQLite WAL                                                  |
| 首期协议     | OPC UA、Modbus TCP、Custom TCP                              |
| 适用范围     | DPS.Server 设备接入、运行时、协议驱动、设备台账、诊断与恢复 |
| 编制日期     | 2026-08-10                                                  |

> 本文档基于当前 DPS 最新技术路线重新设计。旧 DWF/WPF 文档中的 WPF、DWF 平台、多产品等技术边界不再作为当前实现约束；但其中已经形成的设备独立故障隔离、LogicalPoint/PointBinding 分离、质量模型、Session Epoch、受控恢复等生产级要求仍被本设计继承。fileciteturn0file0 fileciteturn0file1  
>
> 旧 DPS PRD 已要求设备台账、协议抽象以及 LogicalPoint 与现场地址分离，本设计在此基础上进一步升级为 **Device Profile + Binding Profile + Protocol Driver** 模型，并将协议范围调整为 OPC UA、Modbus TCP、Custom TCP。fileciteturn0file2

---

# 1. 架构摘要

DPS 不是一个单纯的 OPC UA 客户端，也不是一个 Modbus 网关。

DPS.Server 需要同时连接：

- 龙门码垛机械手；
- 输送线；
- 二维码相机；
- 称重设备；
- 后续其他工业设备。

不同设备可能使用：

```text
OPC UA
Modbus TCP
Custom TCP
```

并且**设备类型与通信协议不能绑定**。

例如：

```text
龙门机器人   → OPC UA
输送线       → Modbus TCP

二维码相机   → OPC UA / Modbus TCP / Custom TCP 均可能
称重设备     → OPC UA / Modbus TCP / Custom TCP 均可能
```

因此 DPS 通讯架构的核心目标不是：

```text
RobotOpcUaClient
CameraTcpClient
ScaleModbusClient
...
```

而是：

> **业务设备模型稳定，协议实现可替换；设备台账决定当前设备使用何种协议，DPS Application 不感知协议变化。**

最终核心架构：

```mermaid
flowchart TB
    APP["DPS Application<br/>生产业务"]

    MODEL["Logical Device Model<br/>Device Profile"]

    BIND["Binding Layer<br/>Binding Profile"]

    CORE["Device I/O Runtime<br/>统一访问与运行时"]

    DRIVER["Protocol Drivers<br/>OPC UA · Modbus TCP · Custom TCP"]

    DEVICE["Physical Device<br/>机器人 · 输送线 · 相机 · 秤"]

    APP --> MODEL
    MODEL --> BIND
    BIND --> CORE
    CORE --> DRIVER
    DRIVER --> DEVICE
```

Apache PLC4X 采用类似的核心思想：应用通过统一 API 访问不同工业协议，Driver 负责协议差异，同时把 Protocol 和 Transport 分离，并允许连接和协议地址由外部配置决定。PLC4X 同时明确指出，不同协议的设备地址本身高度依赖具体协议，因此地址不应强行抽象成同一种格式。citeturn319760search1

DPS 在此思想上增加一层：

> **Logical Device Model + Binding Profile**

从而使 DPS Application 连 OPC UA NodeId、Modbus Register 地址、厂商 TCP 命令都不需要知道。

---

# 2. 架构目标

## 2.1 核心目标

### A. 协议可替换

假设 `CAM-01` 今天使用：

```text
Custom TCP
```

以后更换型号，改成：

```text
OPC UA
```

只要对应 Binding Profile 已存在：

```text
不修改 DPS Application
不修改生产流程
不修改 REST API
不修改 Vue 页面
不重新实现相机业务逻辑
```

只改变：

```text
设备台账
Connection Profile
Binding Profile
```

---

### B. 设备类型与协议正交

```mermaid
flowchart LR
    subgraph DEVICE["Device Profile"]
        R["GantryRobot"]
        C["Conveyor"]
        CR["CodeReader"]
        S["Scale"]
    end

    subgraph PROTOCOL["Protocol"]
        UA["OPC UA"]
        MB["Modbus TCP"]
        TCP["Custom TCP"]
    end

    R -.-> UA
    R -.-> MB
    R -.-> TCP

    C -.-> UA
    C -.-> MB
    C -.-> TCP

    CR -.-> UA
    CR -.-> MB
    CR -.-> TCP

    S -.-> UA
    S -.-> MB
    S -.-> TCP
```

虚线表示“架构允许”，不代表首版必须实现所有组合。

---

### C. 单设备故障隔离

每一个设备实例拥有：

```text
独立运行时
独立连接
独立状态
独立重连
独立请求队列
独立健康指标
独立 Connection Epoch
```

某个二维码相机掉线：

```text
CAM-01 = Reconnecting
```

不得导致：

```text
Robot-01 OPC UA Session 重建
Robot-02 OPC UA Session 重建
Conveyor Modbus TCP 重连
DPS.Server 整体重启
```

---

### D. 长连接复用

固定工业设备不采用普通 Web/数据库意义上的连接池。

默认模型：

```text
一个 DeviceRuntime
→ 一个长期 ProtocolConnection
```

PLC4X 的 Connection Cache 设计同样指出，PLC 连接数量通常有限，而且创建连接可能成本较高，因此不适合每次读写重新连接。citeturn319760search11

DPS 的设备数量固定，因此可以比通用 PLC4X Cache 更简单：

> **DeviceRuntime 在其生命周期内直接持有活动连接。**

---

### E. 通信实时路径不依赖 Web 请求

```text
错误：

PLC
→ HTTP Controller
→ Vue
→ HTTP
→ Application
```

正确：

```text
Device
→ Device Runtime
→ Application
→ SQLite / Workflow

                    ↓
                 SignalR
                    ↓
                   Vue
```

ASP.NET Core 支持通过 Hosted Service 承载与进程同生命周期的后台任务，因此设备 Runtime 应作为 DPS.Server 的长期后台基础设施存在，而不是挂在 HTTP 请求生命周期上。citeturn724429search0

---

# 3. 系统上下文

```mermaid
flowchart LR
    USER["操作员 / 工程师 / 管理员"]

    subgraph IPC["Windows 工控一体机"]
        UI["Vue 3 Industrial HMI<br/>Edge Kiosk"]

        subgraph SERVER["DPS.Server · ASP.NET Core · .NET 10"]
            API["REST / SignalR"]
            APP["Application"]
            DEV["Device Communication"]
            STATE["Runtime State"]
            DATA["Persistence"]
        end

        DB[("SQLite WAL")]
        UPDATE["Updater / Watchdog"]
    end

    R1["Gantry Robot 1"]
    R2["Gantry Robot 2"]
    LINE["Conveyor"]
    CAM1["CAM-01"]
    SCALE["SCALE-01"]
    CAM2["CAM-02"]

    USER --> UI
    UI <-->|"localhost"| API

    API --> APP
    APP --> DEV
    DEV --> STATE
    APP --> DATA
    DATA --> DB

    DEV <-->|OPC UA| R1
    DEV <-->|OPC UA| R2
    DEV <-->|Modbus TCP / 待确认| LINE

    DEV <-->|OPC UA / Modbus TCP / Custom TCP| CAM1
    DEV <-->|OPC UA / Modbus TCP / Custom TCP| SCALE
    DEV <-->|OPC UA / Modbus TCP / Custom TCP| CAM2

    UPDATE -.-> SERVER
```

---

# 4. 五层通讯架构

整个通讯系统冻结为五层。

```text
L1  Logical Device Layer
L2  Binding Layer
L3  Device Runtime Layer
L4  Protocol Driver Layer
L5  Transport / SDK Layer
```

```mermaid
flowchart TB
    subgraph L1["L1 · Logical Device Layer"]
        PROFILE["DeviceProfile"]
        POINT["LogicalPoint"]
        OP["LogicalOperation"]
    end

    subgraph L2["L2 · Binding Layer"]
        BP["BindingProfile"]
        PB["PointBinding"]
        OB["OperationBinding"]
    end

    subgraph L3["L3 · Device Runtime Layer"]
        IO["DeviceIoService"]
        RT["DeviceRuntime"]
        STORE["DeviceStateStore"]
        REGISTRY["ProtocolDriverRegistry"]
    end

    subgraph L4["L4 · Protocol Driver Layer"]
        OPC["OpcUaDriver"]
        MB["ModbusTcpDriver"]
        CUSTOM["CustomTcpDriver"]
    end

    subgraph L5["L5 · Transport / SDK"]
        OPCSDK["OPC Foundation SDK"]
        TCP["TCP Session"]
        CODEC["Custom TCP Codec"]
    end

    L1 --> L2
    L2 --> L3
    L3 --> L4

    OPC --> OPCSDK
    MB --> TCP
    CUSTOM --> TCP
    CUSTOM --> CODEC
```

五层分别回答：

| 层             | 核心问题                       |
| -------------- | ------------------------------ |
| Logical Device | 设备在 DPS 看来“是什么”        |
| Binding        | 这些逻辑能力如何映射到当前协议 |
| Runtime        | 一台设备怎样长期、稳定地运行   |
| Protocol       | OPC UA/Modbus/TCP 具体怎样通信 |
| Transport/SDK  | Socket、OPC SDK 等底层技术机制 |

---

# 5. Logical Device Layer

这是协议无关性的核心。

## 5.1 Device Profile

Device Profile 描述：

> **某一类设备向 DPS 提供哪些稳定能力。**

例如：

```text
GantryRobot.V1
```

可以定义：

```text
Status.Ready
Status.Running
Status.Fault
Status.AutoMode

Request.Seq
Response.AcceptedSeq
Response.RejectedSeq
Execution.DoneSeq

Position.X
Position.Y
Position.Z
Position.R

Command.Reset
```

这里完全不存在：

```text
NodeId
Register
IP
TCP命令
OPC UA
Modbus
```

---

## 5.2 CodeReader Profile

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

---

## 5.3 Scale Profile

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
Operation.ClearTare
```

---

# 6. Logical Point 与 Logical Operation

Device Profile 内部不应该只有 Point。

需要区分：

### Logical Point

表达：

```text
状态
数值
设置值
```

例如：

```text
Status.Ready
Data.Weight
Position.X
```

### Logical Operation

表达：

```text
Trigger
Reset
Zero
Tare
Start
Stop
```

---

## 6.1 强类型模型

建议避免大量裸字符串。

概念代码：

```csharp
public readonly record struct DeviceId(string Value);

public sealed record DevicePoint<T>(
    string Key,
    DeviceAccess Access);

public sealed record DeviceOperation<TRequest, TResponse>(
    string Key);
```

例如：

```csharp
public static class GantryRobotProfile
{
    public static readonly DevicePoint<bool> Ready =
        new("Status.Ready", DeviceAccess.ReadObserve);

    public static readonly DevicePoint<uint> RequestSeq =
        new("Request.Seq", DeviceAccess.ReadWrite);

    public static readonly DevicePoint<uint> DoneSeq =
        new("Execution.DoneSeq", DeviceAccess.ReadObserve);
}
```

Application 访问：

```csharp
var ready = await deviceIo.ReadAsync(
    Robot1,
    GantryRobotProfile.Ready,
    cancellationToken);
```

而不是：

```csharp
ReadAsync("ns=3;s=Robot.Ready");
```

也不是：

```csharp
ReadHoldingRegister(100);
```

---

# 7. Device Ledger：设备台账

设备台账描述的是：

> **当前现场到底安装了什么设备，以及这个设备当前通过什么协议连接。**

建议核心字段：

```text
DeviceId
Name
DeviceType
DeviceProfile
Protocol
ConnectionProfile
BindingProfile
Enabled
Criticality
TimingProfile
Revision
```

例如：

```json
{
  "deviceId": "ROBOT-01",
  "name": "1号龙门码垛机械手",
  "deviceType": "GantryRobot",
  "deviceProfile": "GantryRobot.V1",
  "protocol": "OpcUa",
  "connectionProfile": "Robot01.OpcUa",
  "bindingProfile": "GantryRobot.V1.OpcUa",
  "criticality": "Critical",
  "enabled": true
}
```

Robot 2：

```json
{
  "deviceId": "ROBOT-02",
  "deviceType": "GantryRobot",
  "deviceProfile": "GantryRobot.V1",
  "protocol": "OpcUa",
  "connectionProfile": "Robot02.OpcUa",
  "bindingProfile": "GantryRobot.V1.OpcUa",
  "criticality": "Critical"
}
```

输送线：

```json
{
  "deviceId": "CONVEYOR-01",
  "deviceType": "Conveyor",
  "deviceProfile": "Conveyor.V1",
  "protocol": "ModbusTcp",
  "connectionProfile": "Conveyor01.ModbusTcp",
  "bindingProfile": "Conveyor.V1.ModbusTcp"
}
```

---

# 8. Binding Profile

Binding Profile 是整个架构最关键的解耦层之一。

它完成：

```text
Logical Point / Operation
              ↓
      Protocol Binding
```

---

## 8.1 OPC UA Binding

逻辑：

```text
Status.Ready
```

映射：

```text
NodeId = ns=3;s=Robot.Status.Ready
```

例如：

```json
{
  "profile": "GantryRobot.V1.OpcUa",
  "protocol": "OpcUa",
  "bindings": {
    "Status.Ready": {
      "kind": "Point",
      "nodeId": "ns=3;s=Robot.Status.Ready"
    },
    "Status.Fault": {
      "kind": "Point",
      "nodeId": "ns=3;s=Robot.Status.Fault"
    },
    "Request.Seq": {
      "kind": "Point",
      "nodeId": "ns=3;s=Robot.Request.Seq"
    },
    "Execution.DoneSeq": {
      "kind": "Point",
      "nodeId": "ns=3;s=Robot.Execution.DoneSeq"
    }
  }
}
```

OPC UA 原生具有 Session、Read、Write、Subscription 和 MonitoredItem 等机制。MonitoredItem 用于监视节点变化，并通过 Subscription 向客户端发布通知。citeturn319760search0turn319760search3

---

# 9. Modbus TCP Binding

同一个 Device Profile 可以存在另一个 Binding Profile：

```json
{
  "profile": "GantryRobot.V1.ModbusTcp",
  "protocol": "ModbusTcp",
  "bindings": {
    "Status.Ready": {
      "area": "DiscreteInput",
      "address": 100
    },
    "Status.Fault": {
      "area": "DiscreteInput",
      "address": 101
    },
    "Request.Seq": {
      "area": "HoldingRegister",
      "address": 200,
      "dataType": "UInt32",
      "wordOrder": "HighLow"
    },
    "Execution.DoneSeq": {
      "area": "HoldingRegister",
      "address": 202,
      "dataType": "UInt32",
      "wordOrder": "HighLow"
    }
  }
}
```

Modbus TCP 的具体访问继续保持 Function Code、Coil、Discrete Input、Input/Holding Register 等原生概念，DPS 不尝试把它们伪装成 OPC UA Node。Modbus 官方规范本身以 Client/Server 和消息事务模型描述 TCP 通信。citeturn319760search16

---

# 10. Custom TCP Binding

Custom TCP 特殊一些。

TCP 自身只解决：

```text
建立字节流连接
发送 bytes
接收 bytes
```

.NET 的 `TcpClient`/`NetworkStream` 提供 TCP 建连和字节流收发能力。citeturn724429search3

它不知道：

```text
Trigger 是什么
Zero 是什么
重量在哪个字段
报文边界在哪里
CRC 怎么计算
```

因此 Custom TCP 还需要：

```text
Codec
```

例如：

```json
{
  "profile": "CodeReader.V1.CognexDmcc",
  "protocol": "CustomTcp",
  "codec": "Cognex.Dmcc",
  "bindings": {
    "Operation.Trigger": {
      "command": "Trigger"
    },
    "Operation.Reset": {
      "command": "Reset"
    },
    "Data.LastCode": {
      "source": "ReadResult"
    }
  }
}
```

所以 Custom TCP 的结构是：

```mermaid
flowchart LR
    PROFILE["Logical Operation"]

    BIND["TCP Binding"]

    CODEC["Vendor Codec"]

    SESSION["TcpSession"]

    DEVICE["Vendor Device"]

    PROFILE --> BIND
    BIND --> CODEC
    CODEC --> SESSION
    SESSION --> DEVICE
```

---

# 11. 统一 Device I/O API

DPS Application 最终只面对一个统一设备 I/O 服务。

建议四个基础语义：

```text
Read
Write
Observe
Invoke
```

---

## 11.1 接口模型

```csharp
public interface IDeviceIo
{
    ValueTask<DeviceValue<T>> ReadAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceWriteResult> WriteAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<DeviceChange> ObserveAsync(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        CancellationToken cancellationToken = default);
}
```

Application 不知道：

```text
OPC UA
Modbus
Socket
NodeId
Register
Codec
```

---

# 12. 四种统一操作如何映射到三种协议

| 统一语义 | OPC UA                    | Modbus TCP          | Custom TCP        |
| -------- | ------------------------- | ------------------- | ----------------- |
| Read     | Read Service              | Read Coil/Register  | Request/Response  |
| Write    | Write Service             | Write Coil/Register | Encode + Send     |
| Observe  | Subscription              | 周期 Read           | Push 或周期 Query |
| Invoke   | Method / Binding Strategy | Write Sequence      | Vendor Command    |

这里特别要强调：

> **统一的是语义，不是协议实现。**

OPC UA Observe 是原生 Subscription。OPC UA 标准允许客户端定义 Sampling Interval、Subscription Publishing Interval 等参数，服务端也可能根据自身能力修订请求值。citeturn319760search3turn319760search6

Modbus 没有对应的 OPC UA Subscription，因此：

```text
Observe
```

在 Modbus Driver 中实现为：

```text
受控周期 Read
```

并且只读取 Binding Profile / Timing Profile 明确声明需要观察的数据。

不是框架无条件轮询所有寄存器。

---

# 13. Protocol Driver

Protocol Driver 是协议扩展的唯一核心入口。

```csharp
internal interface IProtocolDriver
{
    string ProtocolId { get; }

    ProtocolCapabilities Capabilities { get; }

    CompiledBinding Compile(
        ProtocolBinding binding);

    ValueTask<IProtocolConnection> ConnectAsync(
        ProtocolConnectionOptions options,
        CancellationToken cancellationToken);
}
```

目前注册：

```text
OpcUaDriver
ModbusTcpDriver
CustomTcpDriver
```

---

# 14. Protocol Driver Registry

不允许业务代码：

```csharp
if (protocol == "OpcUa")
{
}
else if (protocol == "ModbusTcp")
{
}
```

统一：

```text
ProtocolDriverRegistry
```

概念：

```csharp
internal sealed class ProtocolDriverRegistry
{
    private readonly IReadOnlyDictionary<string, IProtocolDriver> _drivers;

    public IProtocolDriver Resolve(string protocolId);
}
```

启动时：

```text
OpcUa       → OpcUaDriver
ModbusTcp   → ModbusTcpDriver
CustomTcp   → CustomTcpDriver
```

该模型与 PLC4X 通过 Driver/Connection 抽象不同协议的思想一致，但 DPS 不直接采用 PLC4X 的 Java 类型体系，而是针对 DPS 的固定设备规模和 .NET 运行方式构建更轻的实现。citeturn319760search1

---

# 15. ProtocolCapabilities

协议能力必须显式声明。

例如：

```csharp
[Flags]
public enum ProtocolCapabilities
{
    Read              = 1,
    Write             = 2,
    Observe           = 4,
    Invoke            = 8,

    SourceTimestamp   = 16,
    Quality           = 32,

    NativeSubscription = 64,
    NativeMethod       = 128
}
```

例如：

```text
OPC UA

Read               ✓
Write              ✓
Observe            ✓
Invoke             ✓
NativeSubscription ✓
Quality            ✓
SourceTimestamp    ✓
```

Modbus：

```text
Read               ✓
Write              ✓
Observe            ✓（Runtime 实现）
Invoke             ✓（Binding Strategy）
NativeSubscription ×
```

Custom TCP 则取决于 Codec。

---

# 16. Binding Compiler

生产运行时不应该每次调用都：

```text
解析 JSON
→ 根据字符串判断协议
→ 解析 NodeId
→ 解析寄存器
→ reflection
→ 类型转换
```

因此启动时进行：

```text
Binding Compilation
```

```mermaid
flowchart LR
    LEDGER["Device Ledger"]

    PROFILE["Device Profile"]

    BINDING["Binding Profile"]

    REGISTRY["Driver Registry"]

    COMPILER["Binding Compiler"]

    COMPILED["Compiled Device Runtime"]

    LEDGER --> COMPILER
    PROFILE --> COMPILER
    BINDING --> COMPILER
    REGISTRY --> COMPILER

    COMPILER --> COMPILED
```

例如：

```text
ROBOT-01
+
Status.Ready
```

在启动后成为：

```text
CompiledBinding#23
Protocol = OPCUA
ParsedNodeId = ...
Converter = Boolean
ObservePolicy = ...
```

后续热路径直接访问编译结果。

---

# 17. Binding 编译校验

启动时必须拒绝以下错误：

### Profile 不完整

```text
GantryRobot.V1 要求 Execution.DoneSeq

但
GantryRobot.V1.ModbusTcp
没有该 Binding
```

→ 配置不可激活。

### 类型不兼容

```text
Logical Point = UInt32

Modbus Binding
RegisterCount = 1
```

→ 不可激活。

### 协议能力不支持

例如 Profile 要求：

```text
Operation.ChangeJob
```

但当前协议没有任何 Binding Strategy 能实现。

→ 不可激活。

### Codec 不存在

```text
Protocol = CustomTcp
Codec = VendorX.V2
```

但 DPS 没有该 Codec。

→ 不可激活。

---

# 18. 设备台账切换协议

这是整个架构的核心验收场景。

假设：

```text
CAM-01
```

当前：

```text
Protocol = CustomTcp
BindingProfile = CodeReader.V1.CognexDmcc
```

现在现场改用 OPC UA：

```text
Protocol = OpcUa
BindingProfile = CodeReader.V1.OpcUa
```

Application 仍然执行：

```csharp
await deviceIo.InvokeAsync(
    Camera1,
    CodeReaderProfile.Trigger,
    triggerRequest,
    context,
    cancellationToken);
```

没有任何代码变化。

---

# 19. 协议切换安全流程

协议不能在生产过程中随意热切换。

建议：

```mermaid
flowchart TD
    EDIT["工程师修改设备台账"]

    VALIDATE["Schema / Profile / Binding 校验"]

    MODE{"设备允许维护切换?"}

    COMPILE["Binding Compile"]

    TEST["建立 Candidate Connection"]

    PROBE["连接探针 / 必需数据验证"]

    OK{"验证成功?"}

    ACTIVATE["原子激活新 Device Revision"]

    OLD["停止旧 Runtime"]

    RUN["新 Runtime Ready"]

    ROLLBACK["保留旧 Revision<br/>拒绝变更"]

    EDIT --> VALIDATE
    VALIDATE --> MODE

    MODE -->|否| ROLLBACK
    MODE -->|是| COMPILE

    COMPILE --> TEST
    TEST --> PROBE
    PROBE --> OK

    OK -->|否| ROLLBACK
    OK -->|是| ACTIVATE

    ACTIVATE --> OLD
    OLD --> RUN
```

要求：

```text
无活动危险命令
当前设备允许维护
新配置全量校验通过
目标端可连接
必需 Logical Point 可读取
协议能力匹配
Binding 完整
```

失败时：

> 旧的 Active Revision 保持不变。

---

# 20. “配置切协议无需代码改动”的准确边界

可以保证：

### 已支持协议之间切换

```text
OPC UA
↔ Modbus TCP
↔ 已存在 Codec 的 Custom TCP
```

无需修改：

```text
DPS Application
Vue
REST API
业务状态机
SQLite 业务实体
生产流程
```

但必须满足：

1. 物理设备确实支持目标协议；
2. 目标 Binding Profile 已存在；
3. 所有 Required Logical Point/Operation 都有映射；
4. 数据语义一致；
5. Driver 能满足所需能力；
6. Custom TCP 对应 Codec 已实现。

---

## 20.1 无法“凭空配置”的情况

出现一个全新的厂商 TCP 私有协议：

```text
Protocol = CustomTcp
```

还不足够。

如果它有一个全新的二进制协议：

```text
特殊帧头
特殊 CRC
特殊转义
特殊命令字
```

必须增加：

```text
VendorXCodec
```

但是：

```text
DeviceIo Core
Protocol Registry
Application
REST
Vue
Device Runtime
```

全部不用修改。

---

# 21. Device Runtime

每一个设备台账实例对应：

```text
DeviceRuntime
```

例如：

```text
ROBOT-01 Runtime
ROBOT-02 Runtime
CONVEYOR-01 Runtime
CAM-01 Runtime
CAM-02 Runtime
SCALE-01 Runtime
```

---

## 21.1 Runtime 内部

```mermaid
flowchart TB
    RT["DeviceRuntime"]

    CONN["ProtocolConnection"]

    QUEUE["Command Queue"]

    OBSERVE["Observation Plan"]

    STORE["Device State"]

    HEALTH["Health / Metrics"]

    RT --> CONN
    RT --> QUEUE
    RT --> OBSERVE
    RT --> STORE
    RT --> HEALTH
```

职责：

```text
生命周期
连接
重连
请求调度
超时
Cancellation
Connection Epoch
监控计划
状态更新
健康统计
```

---

# 22. Device Runtime 状态机

```mermaid
stateDiagram-v2
    [*] --> Disabled

    Disabled --> Stopped: Enable
    Stopped --> Connecting: Start

    Connecting --> Synchronizing: Connected
    Synchronizing --> Ready: Required State Loaded

    Ready --> Degraded: Partial Quality Failure
    Degraded --> Ready: Quality Restored

    Connecting --> Reconnecting: Failure
    Synchronizing --> Reconnecting: Failure
    Ready --> Reconnecting: Connection Lost
    Degraded --> Reconnecting: Connection Lost

    Reconnecting --> Connecting: Retry

    Reconnecting --> Faulted: Retry Threshold / Contract Error

    Faulted --> Connecting: Authorized Retry

    Ready --> Stopping: Stop
    Degraded --> Stopping: Stop
    Reconnecting --> Stopping: Stop
    Faulted --> Stopping: Stop

    Stopping --> Stopped
    Stopped --> Disabled: Disable
```

---

# 23. Connection Epoch

每次重建连接：

```text
Epoch + 1
```

例如：

```text
ROBOT-01

Session #1 → Epoch 17

网络断开

Session #2 → Epoch 18
```

晚到的：

```text
Epoch 17 Notification
```

不得覆盖：

```text
Epoch 18 State
```

旧 DWF 架构中已经要求设备重建 Session 后产生新的 Session Epoch，并防止旧会话反馈污染新状态；这一可靠性要求应继续保留到 DPS.Server。fileciteturn0file0

---

# 24. OPC UA Driver

建议内部结构：

```text
OpcUaDriver
└─ OpcUaConnection
   ├─ Application Configuration
   ├─ Certificate
   ├─ Session
   ├─ Subscriptions
   ├─ MonitoredItems
   ├─ Read
   ├─ Write
   ├─ Method Call
   ├─ KeepAlive
   └─ Reconnect
```

OPC UA Session 管理 Client 与 Server 的通信关系，Subscription 将多个 MonitoredItem 组织起来并向客户端发布通知。citeturn319760search0

OPC UA 标准还提供通知序列号、KeepAlive 以及丢失消息检测/恢复相关机制，Driver 应尽量使用 SDK 的原生能力，而不是在 DPS 上层重新实现 OPC UA 协议行为。citeturn319760search8

---

# 25. Modbus TCP Driver

内部：

```text
ModbusTcpDriver
└─ ModbusTcpConnection
   ├─ Persistent TCP
   ├─ Request Scheduler
   ├─ Coil
   ├─ Discrete Input
   ├─ Input Register
   ├─ Holding Register
   ├─ Value Codec
   └─ Observation Plan
```

---

## 25.1 Modbus Observe

只有配置：

```text
Observe = true
```

的 Logical Point 才进入 Observation Plan。

例如：

```text
Conveyor.Status.Running  20ms
Conveyor.Status.Fault    20ms
Conveyor.Speed           100ms
```

Driver 可以根据：

```text
UnitId
Area
Polling Interval
连续地址
```

合并读取。

例如：

```text
Holding Register
100
101
102
103
```

可以形成一次连续读取，而不是四个请求。

这是 Driver 内部优化，Application 不感知。

---

# 26. Custom TCP Driver

结构：

```text
CustomTcpDriver
└─ CustomTcpConnection
   ├─ TcpSession
   ├─ Receive Loop
   ├─ Request Correlation
   ├─ Frame Buffer
   ├─ Codec
   ├─ Timeout
   └─ Reconnect
```

---

## 26.1 TcpSession

负责：

```text
Connect
Disconnect
Send
Receive
Timeout
Cancellation
KeepAlive
Reconnect
Socket Health
```

不负责：

```text
二维码解析
重量解析
Trigger
Zero
Tare
```

---

## 26.2 Codec

```csharp
internal interface ICustomTcpCodec
{
    string CodecId { get; }

    EncodedFrame Encode(
        CompiledOperationBinding operation,
        object? request);

    DecodeResult Decode(
        ReadOnlySequence<byte> buffer);
}
```

Codec 可以实现：

```text
Cognex.Dmcc
VendorX.CodeReader.V1
VendorY.Scale.V2
```

---

# 27. 长连接策略

当前基线：

| 协议       | 默认连接模型                  |
| ---------- | ----------------------------- |
| OPC UA     | 一设备一个长期 Session        |
| Modbus TCP | 一设备一条长期 TCP Connection |
| Custom TCP | 一设备一条长期 TCP Session    |

不采用：

```text
每次 Read → Connect → Read → Close
```

也不采用：

```text
通用随机 TCP Connection Pool
```

PLC4X 的连接缓存机制同样是为了避免频繁建立昂贵连接以及过多占用 PLC 允许的连接资源。citeturn319760search11

---

# 28. Device State Store

协议变化最终统一成：

```text
DeviceValue
```

例如：

```csharp
public sealed record DeviceValue<T>(
    T? Value,
    DeviceQuality Quality,
    DateTimeOffset? SourceTimestamp,
    DateTimeOffset ReceivedTimestamp,
    long ConnectionEpoch,
    long Version);
```

---

## 28.1 Quality

统一：

```text
Good
Uncertain
Bad
Stale
Unknown
```

同时必须保留：

```text
ProtocolStatus
```

例如：

```text
OPC UA BadNodeIdUnknown
Modbus Exception Code
TCP DecodeError
```

不能因为统一模型而丢掉原始诊断信息。

---

# 29. SourceTimestamp

不是每个协议都有设备源时间。

因此：

```text
SourceTimestamp
```

必须允许为空。

OPC UA 可以提供协议层时间信息；PLC4X 的通用抽象同样区分协议提供的 timestamp 和接收 packet 时的 receive timestamp。citeturn319760search1

统一模型：

```text
SourceTimestamp   可空
ReceivedTimestamp 必有
```

---

# 30. Device State 与业务事实必须分开

```text
DeviceStateStore
= 当前外部设备快照

SQLite
= DPS 业务事实
```

例如：

```text
Robot1.Ready
```

属于 State Store。

而：

```text
RobotTask Completed
Pallet Box Count +1
TraceRecord
done_seq 已消费
```

必须进入 SQLite 业务事务。

不能因为：

```text
Robot1.Done = true
```

就在通信回调线程直接：

```text
数据库 +1
```

---

# 31. 设备到业务的数据路径

```mermaid
flowchart LR
    DEVICE["Physical Device"]

    DRIVER["Protocol Driver"]

    STATE["DeviceStateStore"]

    APP["Application Workflow"]

    DB[("SQLite WAL")]

    SIGNALR["SignalR Projection"]

    UI["Vue HMI"]

    DEVICE --> DRIVER
    DRIVER --> STATE
    STATE --> APP
    APP --> DB

    APP --> SIGNALR
    SIGNALR --> UI
```

自动生产流程完全不需要 Vue 在线。

---

# 32. UI 操作路径

```mermaid
sequenceDiagram
    participant Vue
    participant API as REST API
    participant App as DPS Application
    participant IO as DeviceIo
    participant Runtime as DeviceRuntime
    participant Device

    Vue->>API: POST manual/reset
    API->>App: ResetRobot()
    App->>App: 权限 / 模式 / 状态校验
    App->>IO: Invoke(ROBOT-01, Reset)
    IO->>Runtime: Resolve CompiledBinding
    Runtime->>Device: Protocol Operation
    Device-->>Runtime: Protocol Result
    Runtime-->>IO: IoResult
    IO-->>App: IoResult
    App-->>API: Application Result
    API-->>Vue: Result
```

---

# 33. 写成功不等于动作完成

继续保留 DPS 最重要的设计原则：

> **Write Success Is Not Motion Complete。**

旧 DPS PRD 已明确要求协议写入成功不得直接解释成设备动作完成，并使用 `req_seq / done_seq` 进行业务对账。fileciteturn0file2

例如：

```text
OPC UA Write Succeeded
```

只说明：

```text
服务器接受了 Write
```

不代表：

```text
机器人已经完成码放
```

同样：

```text
Modbus Write Multiple Registers 正常响应
```

也不代表机械动作已经完成。

---

# 34. 命令状态建议

通信层：

```text
Queued
Sending
ProtocolSucceeded
ProtocolRejected
TimedOut
ConnectionLost
Unknown
```

Application 再管理：

```text
Requested
Accepted
Executing
Completed
Rejected
TimedOut
Unknown
```

两者不能混为一个状态机。

---

# 35. 并发与调度模型

通信层不能和 ASP.NET HTTP 工作负载形成无界竞争。

建议：

```mermaid
flowchart TB
    subgraph PROCESS["DPS.Server"]
        WEB["Web Lane<br/>REST / SignalR"]
        APP["Application Lane"]
        DEV["Device I/O Lane"]
        DB["Persistence Lane"]
    end

    DEV --> APP
    APP --> DB
    APP --> WEB
```

设备长期任务通过 Hosted Service 与 Server 生命周期绑定。citeturn724429search0

---

# 36. 每设备有界队列

对于写命令和 Invoke：

```text
Bounded Queue
```

防止：

```text
设备掉线
↓
命令继续无限入队
↓
内存不断增长
```

.NET 提供有界 `Channel<T>` 作为生产者/消费者队列基础设施。citeturn724429search6

建议优先级：

```text
P0 Emergency/System
P1 Control Command
P2 Confirmation Read
P3 Observation
P4 Diagnostic
```

注意：

> Emergency Stop 不通过这个软件队列实现安全功能。

急停、安全门、安全停止必须继续属于安全 PLC / 安全回路边界。旧产品和平台需求对此已有明确约束。fileciteturn0file0 fileciteturn0file2

---

# 37. Modbus 请求顺序

第一版生产策略：

```text
一个 Modbus Connection
+
一个请求执行器
+
默认单在途事务
```

这样更容易保证：

```text
请求顺序
超时语义
写命令优先级
异常恢复
设备兼容性
```

需要并发事务时，应由具体 PLC 的 HIL 性能验证后再开启。

---

# 38. OPC UA 数据路径

```mermaid
flowchart LR
    PLC["OPC UA Server"]

    ITEM["MonitoredItem"]

    SUB["Subscription"]

    DRIVER["OpcUaDriver"]

    STORE["DeviceStateStore"]

    APP["DPS Application"]

    PLC --> ITEM
    ITEM --> SUB
    SUB --> DRIVER
    DRIVER --> STORE
    STORE --> APP
```

OPC UA Client Server 模型中，每个 Client 创建自己的 Session、Subscription 和 MonitoredItem，Subscription 负责向其所属 Client 发布通知。citeturn319760search0

---

# 39. 通信周期与实时性

DPS.Server 属于：

```text
工业软实时协调层
```

不是：

```text
硬实时 PLC
运动控制器
Safety Controller
```

因此不承诺：

```text
1ms 严格确定性执行
```

而应该建立：

```text
P50
P95
P99
Max
Deadline Miss
Data Age
Queue Delay
Round Trip Time
```

---

# 40. Timing Profile

采集周期不直接硬编码进协议 Driver。

设备台账引用：

```text
TimingProfile
```

例如：

```json
{
  "id": "Production.Fast",
  "observations": {
    "Request.Seq": {
      "desiredIntervalMs": 20,
      "maxDataAgeMs": 100,
      "priority": "Critical"
    },
    "Execution.DoneSeq": {
      "desiredIntervalMs": 20,
      "maxDataAgeMs": 100,
      "priority": "Critical"
    },
    "Position.X": {
      "desiredIntervalMs": 50,
      "maxDataAgeMs": 200,
      "priority": "Normal"
    }
  }
}
```

OPC UA Driver 将它转换成 Subscription / MonitoredItem 参数；Modbus Driver 将它转换成 Read Schedule。

---

# 41. UI 更新频率与设备采集频率分离

```text
Device Acquisition
≠ Application Evaluation
≠ SignalR Push
≠ Vue Render
```

例如：

```text
req_seq       20ms
Robot Ready   20ms
Position      50ms

业务快照      20~50ms

SignalR       50~100ms

Vue Rendering 50~100ms
```

具体值最终必须由 HIL/FAT 性能数据确认，而不是在架构阶段固定。

---

# 42. Device Runtime Host

DPS.Server 启动：

```mermaid
sequenceDiagram
    participant Host as ASP.NET Core Host
    participant Ledger as Device Catalog
    participant Compiler as Binding Compiler
    participant Runtime as DeviceRuntimeHost
    participant Driver as Protocol Drivers

    Host->>Ledger: Load active device revision
    Ledger->>Compiler: Profiles + Bindings

    Compiler->>Compiler: Validate / Compile

    Compiler-->>Runtime: Compiled Devices

    Runtime->>Driver: Resolve driver

    Runtime->>Driver: Connect devices

    Driver-->>Runtime: Connected

    Runtime->>Runtime: Synchronize required state

    Runtime-->>Host: Device Runtime Started
```

---

# 43. Device Catalog

建议 Device Ledger 加载后形成：

```text
DeviceCatalog
```

它包含不可变运行定义：

```text
DeviceId
DeviceProfile
CompiledBindings
ConnectionOptions
TimingProfile
Criticality
Revision
```

运行过程中禁止任意修改这些对象。

配置变更必须形成：

```text
Revision N+1
```

再经过验证和激活。

---

# 44. 配置版本治理

建议保存：

```text
DeviceLedgerRevision
DeviceProfileVersion
BindingProfileVersion
TimingProfileVersion
ProtocolDriverVersion
CodecVersion
ConfigurationHash
```

诊断页面可以明确显示：

```text
CAM-01

DeviceProfile    CodeReader.V1
Protocol         CustomTcp
Binding          CodeReader.Cognex.V3
Codec            Cognex.Dmcc 1.2.1
IP               192.168.20.31
Runtime Epoch    17
```

---

# 45. 配置数据建议

建议：

### SQLite

保存：

```text
设备台账
当前激活 Revision
设备启停
工程配置
变更审计
```

### Versioned Configuration Assets

保存：

```text
DeviceProfile
BindingProfile
TimingProfile
Codec 配置
```

激活时：

```text
计算 Hash
↓
校验
↓
形成不可变 Snapshot
↓
启动 Runtime
```

---

# 46. 安全设计

## OPC UA

生产环境：

```text
禁止自动信任未知证书
固定允许 Endpoint
校验证书
校验 Security Policy
保护客户端私钥
记录证书异常
```

---

## Modbus TCP / Custom TCP

由于其安全能力取决于具体设备和网络，应依赖：

```text
工业网络隔离
IP Allowlist
Windows Firewall
最小网络权限
设备台账限制目标地址
```

Custom TCP 不允许设备台账随意输入任意互联网地址后直接连接。

---

# 47. 写操作审计

每次受控写入至少记录：

```text
DeviceId
LogicalKey
Value / Parameter Summary
Protocol
CorrelationId
CommandId
User
Timestamp
Result
Duration
```

但避免把：

```text
密码
证书私钥
敏感凭证
```

写入日志。

---

# 48. 可观测性

每个 DeviceRuntime 至少暴露：

```text
State
Protocol
Endpoint
ConnectionEpoch
ConnectedSince

LastReceiveTime
LastSendTime
LastSuccessTime

RoundTrip P50
RoundTrip P95
RoundTrip P99

QueueDepth
TimeoutCount
ReconnectCount

GoodPointCount
BadPointCount
StalePointCount

LastError
```

---

# 49. OPC UA 专项指标

```text
Session State
Subscription Count
MonitoredItem Count
Publishing Interval
Revised Publishing Interval
KeepAlive
LastNotification
Sequence Gap
Reconnect Count
```

---

# 50. Modbus TCP 专项指标

```text
TCP State
Request Rate
Response Rate
Timeout Count
Exception Count
Polling Deadline Miss
Average Scan Duration
Max Scan Duration
Batch Read Count
```

---

# 51. Custom TCP 专项指标

```text
Socket State
RX Bytes
TX Bytes
Frame Count
Decode Error
Framing Error
Request Timeout
Unexpected Response
Codec Version
```

---

# 52. 故障分类

统一错误模型：

```text
ConfigurationError
ConnectionFailed
AuthenticationFailed
Timeout
ProtocolError
BadQuality
Stale
DecodeError
RemoteRejected
Disconnected
Cancelled
Unknown
```

同时保留：

```text
RawProtocolError
```

例如：

```text
OPC UA StatusCode
Modbus ExceptionCode
TCP Codec ErrorCode
```

---

# 53. Unknown 必须是一等状态

典型情况：

```text
发送 Command
↓
设备实际收到
↓
网络中断
↓
DPS 没收到 Response
```

此时不能直接：

```text
Failed
```

也不能：

```text
Succeeded
```

必须：

```text
Unknown
```

然后由 Application：

```text
读取设备实况
↓
req_seq / done_seq
↓
对账
```

这一原则与现有 DPS 的异常恢复基线一致。fileciteturn0file2

---

# 54. Runtime 故障隔离

```mermaid
flowchart TB
    HOST["DeviceRuntimeHost"]

    R1["ROBOT-01<br/>Ready"]
    R2["ROBOT-02<br/>Ready"]
    CONV["CONVEYOR<br/>Reconnecting"]
    CAM1["CAM-01<br/>Ready"]
    SCALE["SCALE<br/>Faulted"]
    CAM2["CAM-02<br/>Ready"]

    HOST --> R1
    HOST --> R2
    HOST --> CONV
    HOST --> CAM1
    HOST --> SCALE
    HOST --> CAM2
```

DPS Application 再根据设备 Criticality 判断：

```text
是否允许生产
是否 Degraded
是否 Blocked
是否需要人工恢复
```

设备层不擅自决定整个生产系统状态。

---

# 55. 当前设备基线

按照目前已经确认的信息：

| DeviceId      | 设备             | 当前协议判断        | 架构支持                         |
| ------------- | ---------------- | ------------------- | -------------------------------- |
| `ROBOT-01`    | 龙门码垛机械手 1 | OPC UA              | OPC UA                           |
| `ROBOT-02`    | 龙门码垛机械手 2 | OPC UA              | OPC UA                           |
| `CONVEYOR-01` | 输送线           | Modbus TCP 可能性高 | OPC UA / Modbus TCP / Custom TCP |
| `CAM-01`      | 二维码相机       | 待选型              | OPC UA / Modbus TCP / Custom TCP |
| `SCALE-01`    | 称重设备         | 待选型              | OPC UA / Modbus TCP / Custom TCP |
| `CAM-02`      | 二维码相机       | 待选型              | OPC UA / Modbus TCP / Custom TCP |

架构不能因为当前 Robot 使用 OPC UA，就把：

```text
GantryRobot = OPC UA
```

写死。

---

# 56. Server 内部目录建议

第一版不需要为每一个模块建立 DLL。

可以先保持一个 DPS.Server 工程，使用明确目录边界：

```text
DPS.Server/
│
├─ Api/
│  ├─ Controllers/
│  ├─ Hubs/
│  └─ Dtos/
│
├─ Application/
│  ├─ Production/
│  ├─ Palletizing/
│  ├─ Recipe/
│  ├─ Calibration/
│  ├─ Alarm/
│  └─ Recovery/
│
├─ Devices/
│  │
│  ├─ Profiles/
│  │  ├─ DeviceProfile.cs
│  │  ├─ LogicalPoint.cs
│  │  ├─ LogicalOperation.cs
│  │  ├─ GantryRobotProfile.cs
│  │  ├─ ConveyorProfile.cs
│  │  ├─ CodeReaderProfile.cs
│  │  └─ ScaleProfile.cs
│  │
│  ├─ Catalog/
│  │  ├─ DeviceLedger.cs
│  │  ├─ DeviceCatalog.cs
│  │  ├─ DeviceDefinition.cs
│  │  └─ DeviceRevision.cs
│  │
│  ├─ Bindings/
│  │  ├─ BindingProfile.cs
│  │  ├─ BindingCompiler.cs
│  │  ├─ CompiledBinding.cs
│  │  └─ BindingValidator.cs
│  │
│  ├─ Runtime/
│  │  ├─ IDeviceIo.cs
│  │  ├─ DeviceRuntimeHost.cs
│  │  ├─ DeviceRuntime.cs
│  │  ├─ DeviceStateStore.cs
│  │  ├─ DeviceHealth.cs
│  │  └─ DeviceMetrics.cs
│  │
│  ├─ Protocols/
│  │  ├─ IProtocolDriver.cs
│  │  ├─ IProtocolConnection.cs
│  │  ├─ ProtocolDriverRegistry.cs
│  │  ├─ ProtocolCapabilities.cs
│  │  │
│  │  ├─ OpcUa/
│  │  │  ├─ OpcUaDriver.cs
│  │  │  ├─ OpcUaConnection.cs
│  │  │  ├─ OpcUaBinding.cs
│  │  │  └─ OpcUaValueConverter.cs
│  │  │
│  │  ├─ ModbusTcp/
│  │  │  ├─ ModbusTcpDriver.cs
│  │  │  ├─ ModbusTcpConnection.cs
│  │  │  ├─ ModbusBinding.cs
│  │  │  ├─ ModbusReadPlanner.cs
│  │  │  └─ ModbusValueCodec.cs
│  │  │
│  │  └─ CustomTcp/
│  │     ├─ CustomTcpDriver.cs
│  │     ├─ CustomTcpConnection.cs
│  │     ├─ TcpSession.cs
│  │     ├─ ICustomTcpCodec.cs
│  │     └─ Codecs/
│  │
│  └─ Diagnostics/
│     ├─ DeviceDiagnostics.cs
│     └─ ProtocolDiagnostics.cs
│
├─ Persistence/
│  ├─ Database/
│  ├─ DeviceConfiguration/
│  ├─ Repositories/
│  └─ Migrations/
│
├─ Operations/
│  ├─ Health/
│  ├─ Logging/
│  └─ Diagnostics/
│
└─ Program.cs
```

---

# 57. 项目依赖方向

```mermaid
flowchart TB
    API["Api"]

    APP["Application"]

    PROFILE["Devices Profiles"]

    IO["Devices Runtime"]

    BIND["Bindings"]

    PROTOCOL["Protocols"]

    DATA["Persistence"]

    API --> APP

    APP --> PROFILE
    APP --> IO
    APP --> DATA

    IO --> PROFILE
    IO --> BIND
    IO --> PROTOCOL

    BIND --> PROFILE

    PROTOCOL -.禁止依赖.-> APP
```

核心限制：

```text
Protocols 不引用 Application
Protocols 不知道机器人调度
Protocols 不知道托盘
Protocols 不知道配方
Protocols 不知道 Vue
```

---

# 58. 测试架构

## 58.1 Unit Tests

覆盖：

```text
Binding Compiler
类型转换
Modbus Codec
TCP Frame Codec
Quality Mapping
StateStore
Protocol Registry
Timing Plan
```

---

## 58.2 Protocol Integration Tests

### OPC UA

```text
连接
证书拒绝
Subscription
Read
Write
Reconnect
Subscription 恢复
Bad Quality
Session 重建
```

### Modbus

```text
Read
Write
连续寄存器
字节序
异常码
超时
断线
重连
扫描计划
写入优先级
```

### Custom TCP

```text
粘包
拆包
半包
连续帧
非法帧
超时
断线
异常 Response
Codec Error
```

---

# 59. Protocol Switching Test

必须成为 P0 集成测试。

例如：

```text
CAM-01

Custom TCP
↓
运行
↓
停机进入维护
↓
切换设备台账
↓
OPC UA
↓
重新连接
↓
Application 不修改
↓
同一 Trigger 用例通过
```

验收：

```text
Application 二进制无需变化
REST API 无变化
Vue 无变化
业务状态机无变化
```

---

# 60. 故障注入

至少覆盖：

```text
拔网线
交换机重启
设备断电
PLC重启
OPC UA Session丢失
OPC UA Bad Quality
Modbus Timeout
Modbus Exception
TCP半连接
TCP粘包
错误CRC
错误帧头
设备响应延迟
设备重复响应
设备迟到响应
DPS进程强杀
```

---

# 61. 性能测试

至少记录：

```text
点位数量
设备数量
采样周期

CPU
Memory
GC

Read RTT P50/P95/P99
Write RTT P50/P95/P99

Observe DataAge P50/P95/P99

QueueDelay P50/P95/P99
DeadlineMiss

Reconnect Duration
```

不能仅写：

```text
“通讯实时”
```

必须用可测指标定义。

---

# 62. 72 小时长稳

需要持续验证：

```text
连接不持续泄漏
Subscription 数量不增长
Socket 数量不增长
队列不持续增长
内存不持续增长
日志容量可控
状态更新继续正常
重连正常
```

旧架构文档已将设备独立会话监督、重连、质量、故障隔离与长稳作为生产要求；这些要求在新 DPS.Server 架构中仍然有效。fileciteturn0file1

---

# 63. 关键 ADR

| ADR           | 决策                                                         |
| ------------- | ------------------------------------------------------------ |
| `COM-ADR-001` | DPS 设备通信采用 Logical Device Model + Binding Profile + Protocol Driver |
| `COM-ADR-002` | 设备类型与协议完全正交                                       |
| `COM-ADR-003` | 首期内置 OPC UA、Modbus TCP、Custom TCP                      |
| `COM-ADR-004` | DPS Application 不允许依赖 NodeId、Modbus Address 或 TCP Command |
| `COM-ADR-005` | Device Ledger 决定设备实例当前 Protocol 和 Binding Profile   |
| `COM-ADR-006` | 内置协议之间切换必须能够纯配置完成                           |
| `COM-ADR-007` | Custom TCP 使用 TcpSession + Vendor Codec                    |
| `COM-ADR-008` | 新的未知私有 TCP 协议允许增加 Codec，但不得修改核心 Runtime  |
| `COM-ADR-009` | 每台设备拥有独立 DeviceRuntime 和独立故障边界                |
| `COM-ADR-010` | 固定设备默认使用长期连接，不使用普通通用连接池               |
| `COM-ADR-011` | OPC UA Observe 使用 Subscription                             |
| `COM-ADR-012` | Modbus Observe 通过配置驱动的周期 Read 实现                  |
| `COM-ADR-013` | 所有 Binding 在 Runtime 启动前完成验证和编译                 |
| `COM-ADR-014` | DeviceStateStore 只表示当前设备状态，不作为生产事实数据库    |
| `COM-ADR-015` | 协议成功不等于业务动作完成                                   |
| `COM-ADR-016` | Unknown 为正式状态，禁止猜测设备动作结果                     |
| `COM-ADR-017` | 自动生产业务路径不得依赖 Vue/SignalR                         |
| `COM-ADR-018` | DPS.Server 使用长期 Hosted Service 承载 Device Runtime       |
| `COM-ADR-019` | 通讯层不承担安全 PLC 和硬实时运动控制职责                    |
| `COM-ADR-020` | 协议扩展不得要求修改 Application 或现有 Protocol Driver      |

---

# 64. 最终核心架构

最终可以将整套架构浓缩为：

```mermaid
flowchart TB
    APP["DPS Application"]

    subgraph DEVICES["Device Abstraction"]
        PROFILE["Device Profile<br/>设备逻辑能力"]
        LEDGER["Device Ledger<br/>现场设备台账"]
        BIND["Binding Profile<br/>协议映射"]
    end

    subgraph RUNTIME["Device I/O Runtime"]
        IO["IDeviceIo"]
        HOST["DeviceRuntimeHost"]
        RT["DeviceRuntime × N"]
        STATE["DeviceStateStore"]
        DRIVERS["ProtocolDriverRegistry"]
    end

    subgraph PROTOCOLS["Protocol Drivers"]
        UA["OPC UA"]
        MB["Modbus TCP"]
        TCP["Custom TCP"]
    end

    subgraph PHYSICAL["Physical Devices"]
        ROBOT["Gantry Robots"]
        CONVEYOR["Conveyor"]
        CAM["Code Readers"]
        SCALE["Scale"]
    end

    APP --> PROFILE
    APP --> IO

    LEDGER --> HOST
    PROFILE --> BIND
    BIND --> HOST

    IO --> HOST
    HOST --> RT
    RT --> STATE
    RT --> DRIVERS

    DRIVERS --> UA
    DRIVERS --> MB
    DRIVERS --> TCP

    UA --> PHYSICAL
    MB --> PHYSICAL
    TCP --> PHYSICAL
```

最终依赖方向只有一句话：

```text
Application
    ↓
Logical Device
    ↓
Binding
    ↓
Device Runtime
    ↓
Protocol Driver
    ↓
Physical Device
```

而现场协议变化的方向是：

```text
Device Ledger
       ↓
选择 Protocol
       ↓
选择 Binding Profile
       ↓
ProtocolDriverRegistry
       ↓
创建对应 Runtime
```

---

# 65. 架构验收的核心标准

这套设计是否真正实现“高扩展”，最终不要通过类图判断，而通过以下几个测试判断：

| 场景                        | 预期                                             |
| --------------------------- | ------------------------------------------------ |
| ROBOT-01 IP 修改            | 只修改台账/Connection Profile                    |
| OPC UA NodeId 修改          | 只修改 Binding Profile                           |
| Modbus Register 修改        | 只修改 Binding Profile                           |
| CAM-01 Custom TCP → OPC UA  | 只修改设备台账和 Binding Profile                 |
| SCALE-01 Modbus → OPC UA    | 只修改设备台账和 Binding Profile                 |
| 新增 CAM-03，同型号同协议   | 只新增台账记录                                   |
| 新增同类型设备的新 Binding  | 不修改 Application                               |
| 新增第四种工业协议          | 新增 Protocol Driver，Runtime/Application 不修改 |
| 新增未知 TCP 私有协议       | 新增 Codec，Runtime/Application 不修改           |
| 一个设备断线                | 不影响其他 DeviceRuntime                         |
| 协议 Write 成功但设备未完成 | Application 不得计业务完成                       |
| Server 重启                 | 所有设备重新建立实况，业务根据持久状态对账       |

其中最重要的目标可以正式写入架构原则：

> **DPS Application 依赖的是稳定的 Logical Device Model，而不是任何工业协议。对于 DPS 已内置的协议与 Codec，设备实例切换协议属于配置变更而非软件变更；只有引入全新的协议语义或未知厂商私有报文时才需要新增 Driver/Codec，并且不得修改 Device I/O Core 与既有业务逻辑。**

---

# 66. 外部架构参考

本设计借鉴 Apache PLC4X 的几个成熟思想，但并不直接照搬其实现：

- Protocol 与 Transport 分离；
- Driver 负责协议差异；
- 应用使用统一连接和读写能力；
- 协议地址允许保留协议自身的格式；
- 连接配置和地址可以外部化；
- PLC 连接应复用而不是每次操作重新建立。citeturn319760search1turn319760search11

OPC UA 部分遵循其原生 Client/Server、Session、Subscription、MonitoredItem、Read/Write 服务模型，而不人为重新实现一套“统一协议”。citeturn319760search0turn319760search3

ASP.NET Core 只作为 DPS.Server 的 Host、REST 和 SignalR 宿主；真正的设备连接和持续通信由与进程同生命周期的后台 Runtime 承载。citeturn724429search0

---

**本版本建议作为 DPS 通讯架构重设计的第一版冻结候选：`Device Profile + Device Ledger + Binding Profile + Device Runtime + Protocol Driver` 五个概念作为后续详细设计、数据库 Schema、接口定义和 Coding Agent 实现的统一基线。**