---
documentId: DPS-ARCH-DEVICE-COMMUNICATION
title: DPS 统一设备通讯架构
version: 1.3.0
status: Active
canonical: true
documentType: integration-architecture
---

# DPS 统一设备通讯架构

## 一页通讯全景

```mermaid
flowchart LR
    应用[Application<br/>稳定设备能力] --> 设备[DeviceRuntime]
    设备 --> 绑定[Compiled Binding]
    设备 --> 调度[Scheduler / Backpressure]
    调度 --> 连接[ConnectionRuntime]
    连接 --> OPC[OPC UA Driver]
    连接 --> Modbus[Modbus TCP Driver]
    连接 --> TCP[Custom TCP Driver]
    OPC --> PLC[PLC]
    Modbus --> Device[工业设备]
    TCP --> Camera[相机 / 称重]
    连接 --> 状态[Device State Store]
```

| 中文业务概念 | Code / API 映射 | 通讯含义 |
|---|---|---|
| 逻辑设备 | `LogicalDevice` / `DeviceProfile` | Application 使用的稳定设备身份与能力 |
| 绑定配置 | `BindingProfile` | 把设备能力映射到 NodeId、Register 或厂商命令 |
| 设备运行时 | `DeviceRuntime` | Read、Write、Observe、Invoke 的统一入口 |
| 连接运行时 | `ConnectionRuntime` | Session/Socket、重连、调度与公共故障域 |
| 激活运行图 | `ActiveRuntimeGraphSnapshot` | 一次原子激活的不可变配置集合 |
| 连接世代 | `ConnectionEpoch` | 隔离重连前后的响应与观察数据 |
| 未知结果 | `Unknown` | 副作用是否在远端发生无法安全判断 |
| 对账 | `Reconcile` | 读取现场事实后恢复唯一业务结论 |

通讯层把稳定业务能力映射到 OPC UA、Modbus TCP 与 Custom TCP。它不负责 Barcode、重量合格、路由、取放或托盘选择等业务决策。

**DEVICE-LOG-001** 设备交互日志只记录已由有效到位请求建立追踪周期的交互。`CorrelationId` 仅表示工位周期追踪号，纸箱条码独立保存为 `Barcode`；读取日志另以 `RawData` 保留逻辑点位、值、质量、新鲜度、时间戳和协议状态。没有可解析追踪周期时仅抑制日志，不得阻断或改变设备读写。

## 分层与依赖边界

```mermaid
flowchart TB
    Application[Application] --> Port[IDeviceIo]
    Port --> DeviceRuntime[DeviceRuntime]
    DeviceRuntime --> Compiler[Binding Compiler]
    DeviceRuntime --> Scheduler[Priority Scheduler]
    DeviceRuntime --> StateStore[Device State Store]
    Scheduler --> ConnectionRuntime[ConnectionRuntime]
    ConnectionRuntime --> Driver[Protocol Driver]
    Driver --> Transport[OPC UA / TCP Transport]
    Ledger[Device Ledger] --> Compiler
    Compiler --> Snapshot[ActiveRuntimeGraphSnapshot]
    Snapshot --> DeviceRuntime
```

| 层 | 输入 | 输出 | 禁止 |
|---|---|---|---|
| Application | 业务设备能力 | 业务命令与观察请求 | 依赖 NodeId、Register、TCP 命令 |
| `IDeviceIo` | Logical Device、Operation、Options | 统一结果与 Error Model | 协议特定异常泄漏 |
| `DeviceRuntime` | 已编译 Binding | 调度请求与设备状态 | 自行决定业务完成 |
| `ConnectionRuntime` | 协议工作项 | 有 Epoch 的协议响应 | 绕过公平调度 |
| Driver | 编译后的协议绑定 | Transport I/O | 包含配方或任务业务逻辑 |
| State Store | 观察数据与质量 | 外部实况快照 | 成为生产事实数据库 |

设备类型与协议解耦。一个逻辑设备可以在兼容的协议 Binding 间切换；多个逻辑设备可以共享一个连接，但同时共享该连接的故障域和资源预算。

## 配置编译与原子激活

```mermaid
flowchart LR
    Draft[配置 Revision] --> Validate[Schema / Capability 校验]
    Validate --> Compile[Binding Compile]
    Compile --> Probe[ParallelProbe 或 ColdSwitch]
    Probe --> Ready[候选 Runtime Graph]
    Ready --> Activate[原子激活]
    Activate --> Active[ActiveRuntimeGraphSnapshot]
    Validate -->|失败| Reject[拒绝激活]
    Compile -->|失败| Reject
    Probe -->|失败| Reject
```

| 校验项 | 必须证明 | 失败语义 |
|---|---|---|
| Schema | 字段、类型、范围与引用完整 | 配置不可激活 |
| Capability | Driver 支持要求的 Read/Write/Observe/Invoke | `CAPABILITY_MISMATCH` |
| Binding | 地址、Codec、数据类型与 Operation 语义可编译 | `BINDING_INVALID` |
| Interface Version | PLC 与 DPS Contract 兼容 | `OperationalReady=false` |
| Resource Budget | 共享连接队列、订阅与超时预算有效 | `RESOURCE_BUDGET_INVALID` |
| Probe | 候选连接可验证且不污染当前生产状态 | 保留旧 Active Snapshot |

运行中的请求只能看到同一个 `ActiveRuntimeGraphSnapshot`。激活必须原子替换整个图，禁止 Driver、Binding 与 Error Mapping 混合 Revision 运行。

配置 Revision、Hash、Driver/Codec 版本、Contract Version 与激活结果必须可审计并可回滚。凭证只保存引用，不进入 Git 或明文 Evidence。

## 连接与设备 Runtime 状态

```mermaid
stateDiagram-v2
    [*] --> Unconfigured
    Unconfigured --> Connecting: 激活有效配置
    Connecting --> Operational: 连接与合同通过
    Connecting --> Faulted: 连接或合同失败
    Operational --> Degraded: 部分能力或质量下降
    Operational --> Reconnecting: Session / Socket 断开
    Degraded --> Operational: 质量恢复
    Degraded --> Reconnecting: 连接失效
    Reconnecting --> Operational: 新 ConnectionEpoch 就绪
    Reconnecting --> Faulted: 重试预算耗尽
    Faulted --> Connecting: 配置或环境修复
```

| 状态 | 可接受请求 | 质量与失败语义 |
|---|---|---|
| `Unconfigured` | 诊断与配置查询 | 不允许生产 I/O |
| `Connecting` | 只允许连接健康探测 | 业务请求 fail-fast |
| `Operational` | Contract 声明的全部能力 | 仍需按每次结果判断业务完成 |
| `Degraded` | 仅明确允许的读与恢复请求 | 返回质量、根因与影响范围 |
| `Reconnecting` | 可排队的幂等读或恢复请求 | 旧 Epoch 数据全部丢弃 |
| `Faulted` | 诊断 | 不允许静默自动恢复副作用 |

`DeviceRuntime` 与 `ConnectionRuntime` 状态分离。共享连接故障可影响多个逻辑设备，但每个设备仍必须报告自身 Capability 与 OperationalReadiness。

每次物理建连尝试只生成一次失败通知。进入 backoff 后必须先重新武装连接 signal；新的 Logical Device `Acquire` 等待下一次尝试，不得重复消费上一尝试的失败并提前耗尽重试预算。每轮 Device Session 结束时必须释放 logical lease，但不得由 lease 关闭共享物理连接。

## 统一设备 I/O 语义

| 操作 | 目标 | 关键 Options | 完成语义 |
|---|---|---|---|
| Read | 获取当前值 | `ReadMode`、Deadline、MinimumQuality | 返回值、质量与时间戳 |
| Write | 写入目标值 | Idempotency、Correlation、Deadline | 仅表示协议写结果 |
| Observe | 订阅或轮询变化 | Sampling、Queue、Coalesce、Quality | 持续推送外部实况 |
| Invoke | 执行版本化设备操作 | OperationBinding、ExecutionSemantics | 由操作合同定义 |

`ReadMode` 必须显式区分 `CacheOnly`、`PreferCache` 与 `RequireFresh`。调用者不得把缓存值包装成新鲜设备读取。

同步与异步 API 共用 Runtime、Binding、Scheduler 与 Error Model，并保持 `DeviceIoOptions` 对齐。同步入口不得绕过调度，也不得在 Runtime 执行线程无限阻塞。

| 时间或质量字段 | 含义 |
|---|---|
| `SourceTimestamp` | 设备或协议源时间 |
| `ReceivedTimestamp` | DPS 接收时间 |
| `Quality` | `Good / Uncertain / Bad / Stale / Unknown` |
| `ProtocolStatus` | 原始协议诊断，不替代稳定 ErrorCode |
| `ConnectionEpoch` | 产生该值的连接世代 |
| `Version` | 同一 Epoch 内的更新顺序 |

Timeout 与 Deadline 使用单调时钟计算。墙钟只用于显示、审计和跨系统时间戳，不用于判定请求剩余时长。

## 调度、背压与观察

```mermaid
flowchart LR
    P0[SystemCritical / Recovery] --> Queue[有界公平调度]
    P1[Production Command] --> Queue
    P2[Fresh Read] --> Queue
    P3[Observation] --> Queue
    Queue --> Conn[ConnectionRuntime]
    Conn --> Result[Result / Observation]
    Result --> Fanout[去重与 Fan-out]
```

| 请求类别 | 队列策略 | 背压行为 |
|---|---|---|
| SystemCritical / Recovery | 有界高优先级 | 不承担 Safety 急停；满队列显式失败 |
| Production Command | 不得静默丢弃 | 保持顺序、相关 ID 与 Deadline |
| Fresh Read | 可按 Deadline 拒绝 | 不得返回旧缓存冒充 Fresh |
| Observation | 允许兼容订阅合并与 Coalesce | 必须报告丢弃、延迟或质量下降 |

共享连接必须防止高频 Observation 饿死 Production Command，也不得让单一逻辑设备耗尽全部连接预算。

协议接收线程只做最小解码与入队。用户回调、同步 Observe 回调及业务处理与接收线程隔离；兼容订阅在共享连接上去重后 Fan-out。

## 协议 Driver 约束

| Driver | 连接模型 | 关键能力 | 关键诊断 |
|---|---|---|---|
| OPC UA | 长期 Session；当前 PLC 默认单 Endpoint | Read/Write/Subscription/Method | Session、Subscription、MonitoredItem、StatusCode |
| Modbus TCP | 长期 TCP 连接与受控轮询 | Coil/Register Read/Write | UnitId、Function、RTT、异常码 |
| Custom TCP | `TcpSession` + Versioned Vendor Codec | Frame、Request/Response、Push | Frame 长度、Codec 版本、Decode/Timeout |

Driver Registry 只负责协议驱动发现与版本匹配。新增协议通过 Capability Contract 与 Binding Compiler 扩展，不允许在 Application 中增加协议 if/else。

Custom TCP 必须处理粘包、拆包、最大帧长、编码、Checksum、相关序列、迟到响应和连接关闭。厂商命令及真实地址未冻结时保持未配置。

## PLC 任务握手与驱动适配

### 1. 握手协议模型与现场适配

根据现场权威输入《码垛机信号交互V1.1》，PLC 码垛机单元采用**命令号电平握手 + 参数镜像回读校验**模型，业务主键直接使用 `ContainerCode`（现场点位“箱号 STRING[40]”），不依赖额外的面向 PLC 的 Task Seq。DPS 的 `DeviceRuntime` 适配层负责封装该现场握手时序，向 Application 暴露标准的 `Accepted / Executing / Done / Failed / Unknown` 状态。

```mermaid
sequenceDiagram
    participant App as Application
    participant DR as DeviceRuntime (驱动适配)
    participant PLC as PLC (码垛机单元)
    App->>DR: Invoke(Pick/Place, ContainerCode, Payload)
    Note over DR,PLC: 1. 参数写入与命令请求
    DR->>PLC: 写入三组XYZR坐标、容器号、垛编号、目标层行列、吸盘数(1~3)
    DR->>PLC: 写入 PC发送命令号 (5:取料 / 15:放料) 并置位 PC发送命令请求 = true
    Note over DR,PLC: 2. PLC 校验与参数镜像回读
    PLC-->>DR: 置位 PLC回复命令请求 = true
    PLC-->>DR: 回写 PLC回复命令号 (5/15:允许, 25:错误) + 镜像参数回读
    alt 参数回读一致且允许
        DR->>App: Accepted (进入 Executing)
    else 校验失败或 PLC反馈错误 (100~1000)
        DR->>App: Rejected / Failed (携带稳定错误码)
    end
    Note over DR,PLC: 3. 动作执行与完成通知
    PLC-->>DR: 写入 PLC回复任务状态 (10:取料完成 / 20:放料完成)
    DR->>App: Done (触发上层单箱/托盘原子事务提交)
    Note over DR,PLC: 4. 握手信号复位周期
    DR->>PLC: 复位 PC发送命令请求 = false, 命令号 = 0
    PLC-->>DR: 复位 PLC回复命令请求 = false, 任务状态 = 0
```

### 2. PLC 错误码到 DPS 稳定错误域映射

依据《码垛机信号交互V1.1》任务交互表，PLC 暴露的 15 种原始错误码通过下表映射为 DPS 系统的稳定错误域：

| PLC 原始错误码 | 现场定义说明 | DPS 稳定错误码 | 业务处理策略 |
|---|---|---|---|
| `0` | 空 / 正常 | `SUCCESS` | 正常继续推进 |
| `100` | 已取料，需放料 | `ROBOT_STATE_CONFLICT` | 阻断取料，引导进行放料或人工对账 |
| `110` | 已放料，需取料 | `ROBOT_STATE_CONFLICT` | 阻断放料，引导进行取料或人工对账 |
| `120` | 取料位坐标错误 | `PICK_COORDINATE_INVALID` | 报警并阻断，检查取料工位配置与机械原点 |
| `130` | 预放位坐标错误 | `PRE_PLACE_COORDINATE_INVALID` | 报警并阻断，检查避障与过渡路径参数 |
| `140` | 目标位坐标错误 | `TARGET_COORDINATE_INVALID` | 报警并阻断，检查配方层型展开坐标与软限位 |
| `150` | 垛编号错误 | `PALLET_STATION_INVALID` | 阻断，检查目标工位是否在 1~20 范围内 |
| `160` | 箱号与目标垛不符 | `CONTAINER_PALLET_MISMATCH` | 防呆拦截，检查配方 FinishedMaterial 与托盘绑定 |
| `170` | 目标层数错误 | `LAYER_INDEX_OUT_OF_RANGE` | 阻断，校验配方总层数与当前层 |
| `180` | 目标行数错误 | `ROW_INDEX_OUT_OF_RANGE` | 阻断，校验层型矩阵行界限 |
| `190` | 目标列错误 | `COLUMN_INDEX_OUT_OF_RANGE` | 阻断，校验层型矩阵列界限 |
| `200` | 目标垛离线 | `PALLET_STATION_OFFLINE` | 阻断，工位处于换托离线保护中，等待恢复在线 |
| `210` | 取料指令重复 | `DUPLICATE_PICK_COMMAND` | 幂等忽略或拒绝重复派发 |
| `220` | 放料指令重复 | `DUPLICATE_PLACE_COMMAND` | 幂等忽略或拒绝重复派发 |
| `230` | 吸盘数量错误 | `SUCTION_CUP_COUNT_INVALID` | 阻断，校验配方吸盘配置 (仅限 1~3) |
| `1000` | 指令号错误 | `COMMAND_CODE_INVALID` | 严重协议错误，仅支持 5 与 15 |

### 3. 上位机心跳看门狗与 PLC 报警弹窗闭环

- **心跳看门狗**：DPS `DeviceRuntime` 后台服务每秒向 PLC `上位机在线状态` 变量写入数值 `1`（1Hz 周期脉冲），证明上位机在线；PLC 内部看门狗计时器若检测到超时未收到心跳，将自动触发全线安全减速停机，防止上位机失联造成失控。
- **PLC 模态报警弹窗闭环**：当 PLC 检测到严重故障需人工干预时，置位对应工区的 `A/B区报警弹窗` (BOOL)；HMI 接收到实时遥测后立即弹出不可遮挡的模态确认框；操作员点击后，HMI 通过 Command 经由 `DeviceRuntime` 向 PLC 回传 `报警弹窗是按钮` 或 `报警弹窗否按钮` 的脉冲信号，形成人机双向闭环。

### 4. 单物理 PLC 双机械手正交分区与连接复用机制

现场生产车间配置 1 台物理西门子 S7-1500 PLC 主控（生产 Endpoint: `opc.tcp://192.168.105.20:4840`，本地仿真为 `opc.tcp://127.0.0.1:4840`），集中控制二层 A 区与一层 B 区两台码垛机械手。

系统采用“底层连接复用 + 上层逻辑解耦”架构（参见 [ADR-0010](../adr/0010-single-plc-dual-robot-partitioning.md) 与 [AGENTS.md 不变量第14条](../../AGENTS.md)）：

```mermaid
flowchart TD
    PLC["物理主控 S7-1500 PLC<br/>(192.168.105.20:4840 / 494 测点)"]
    Conn["共享 ConnectionRuntime (单 Session)"]
    R1["ROBOT-01 (二层 A区)<br/>绑定 A区专属(238) + 公共(18)"]
    R2["ROBOT-02 (一层 B区)<br/>绑定 B区专属(238) + 公共(18)"]

    PLC <==>|OPC UA 协议交互| Conn
    Conn -->|事件分发 / 读写调度| R1
    Conn -->|事件分发 / 读写调度| R2
```

1. **连接与故障域模型**：
   - `ROBOT-01` 与 `ROBOT-02` 共享同一个底层 `ConnectionRuntime`（OPC UA 客户端会话），节约工控 PLC 连接与内存开销；
   - 物理断线为公共故障，两台设备同步转为 `Faulted/Reconnecting`；各区专属运动故障与状态机转换严格相互隔离。
2. **符号点位正交三分类**：
   - 全量 494 测点统一采用西门子同态符号地址 `ns=3;s="..."` 规范；
   - **A 区专属（238 点）**：`Task.A.*`、`IO.A.*`、`Param.X1/Y1/Z1/R1.*`、`Manual.A.*` 等，仅绑定至 `ROBOT-01`；
   - **B 区专属（238 点）**：`Task.B.*`、`IO.B.*`、`Param.X2/Y2/Z2/R2.*`、`Manual.B.*` 等，仅绑定至 `ROBOT-02`；
   - **公共共享（18 点）**：`Watchdog.*`、`PalletStation.*`、`Status.*` 等，两台设备共享绑定。其中 `PalletStation.Statuses` 整组数组由 PLC 维护，DPS 只读并按 1～20 下标取值，不覆盖写入；现场不提供 `[n]` 元素节点。
3. **绑定编译器正交专属豁免**：
   - `BindingValidator` 规则识别工区标识，针对单区机器人豁免对方专属点位绑定校验，放行单区绑定，保障系统原子整图就绪（All-or-Nothing）。
4. **单写者看门狗仲裁**：
   - 在线看门狗点位 `ns=3;s="上位机读写变量"."上位机在线状态"` 由 `ROBOT-01` 维持 1Hz 脉冲写入；
   - `ROBOT-02` 仅以被动订阅监听存活，杜绝双写竞态导致的看门狗闪烁断连。

## 取消、超时与重试

```mermaid
stateDiagram-v2
    [*] --> Queued
    Queued --> Cancelled: Dispatch 前取消
    Queued --> Dispatched
    Dispatched --> Completed: 明确终态
    Dispatched --> Unknown: Timeout / Cancel / Disconnect
    Unknown --> Reconciling
    Reconciling --> Completed: 现场事实明确
    Reconciling --> Blocked: 仍无法判定
```

| 场景 | 结果 | 是否可重试 |
|---|---|---|
| Dispatch 前取消 | `Cancelled` | 可由业务重新提交新命令 |
| 幂等读超时 | `Timeout` | 在总 Deadline 内按策略重试 |
| 副作用 Dispatch 后取消 | `Unknown` | 对账前禁止自动重发 |
| 连接断开且无 Correlation | `Unknown` | 禁止猜测 |
| 明确 Rejected | `Rejected` | 仅修复可重试根因后重新提交 |
| 明确 Failed | `Failed` | 由业务恢复策略决定 |

`DeviceCommandNotDispatchedException` 只能在设备命令进入 Runtime 队列前产生；未知设备、未绑定点位/操作、停止态拒绝与队列容量拒绝都属于可证明的 `NotDispatched`。

对一个多步写回，若已有前序写入获得非 `Queued` 传输结果，则后续 I/O 即使在入队前失败，整个副作用仍必须归类为 `DispatchedButUnknown` 并进入对账，不得自动重放。无效 JSON/payload 在首次设备 I/O 前 fail-closed 为 `NotDispatched`。

`RetryPolicy` 必须有次数和总 Deadline 上限，并受 Idempotency、Correlation 与 TimeoutOutcome 约束。重连不等于重放所有未完成请求。

## 状态存储与诊断

| 数据 | 保存位置 | 用途 |
|---|---|---|
| 当前设备值 | `DeviceStateStore` | 查询外部实况与质量 |
| 活跃配置 | `ActiveRuntimeGraphSnapshot` | 还原运行时使用的 Revision |
| 请求生命周期 | Runtime Journal / Audit | 追踪排队、Dispatch、响应与 Unknown |
| 生产业务事实 | Production Persistence | 单箱、任务、托盘与批次 |

`DeviceStateStore` 可重建，不得代替生产数据库。状态更新以 `(ConnectionEpoch, Version)` 排序；旧 Epoch 或旧 Version 不得覆盖当前值。

| 指标族 | 示例 |
|---|---|
| 连接 | reconnect、epoch、uptime、handshake latency |
| 队列 | depth、wait、reject、coalesce、fairness |
| I/O | latency、timeout、cancel-after-dispatch、unknown |
| 质量 | Good/Uncertain/Bad/Stale/Unknown 数量与持续时间 |
| 协议 | OPC UA Session、Modbus RTT、TCP decode/frame error |
| 配置 | snapshot id、revision、hash、contract version |

根因故障与派生设备故障必须可关联，避免一个共享连接断开产生不可控报警风暴。

## 安全与生产隔离

| 控制面 | 强制措施 |
|---|---|
| 写入能力 | Operation allowlist、类型与范围校验、Authorization |
| 配置 | Revision、Hash、原子激活、Audit、Rollback |
| 凭证 | 外部秘密存储或受保护配置，仅保存引用 |
| 网络 | 明确 Endpoint allowlist、受信网络与最小端口 |
| 诊断 | 敏感字段 redaction，不记录密码、Token 或证书私钥 |
| Production | 不装载 Simulator、演示配置或任意协议写工具 |

通讯层不承担 Safety 或 Hard Real-time。任何 HMI 设备操作都必须通过 Command Runtime 与正式 Operation Contract，不提供任意 Node/Register 写入入口。

## 失效模式与验证

| 失效模式 | 预期行为 | 验证方式 |
|---|---|---|
| OPC UA Session 重建 | 增加 Epoch、重建兼容订阅、丢弃旧回调 | Simulator / Integration Test |
| TCP 粘包与拆包 | Codec 正确组帧并限制最大长度 | Protocol Test |
| 共享连接过载 | 公平调度、显式背压、无命令静默丢失 | Load Test |
| 配置半切换 | 旧 Snapshot 保持，候选整体失败 | Activation Test |
| PLC Contract 不兼容 | 设备不可生产就绪 | Contract Test |
| Sequence 回绕 | 按 ICD 匹配新旧请求 | Simulator / HIL |
| Dispatch 后取消 | 返回 Unknown 并要求 Reconcile | Fault Injection |
| 未知 PLC ErrorCode | 保留原值并报警 | Mapping Test |
| 重启时有未完成副作用 | 恢复 Journal 并先对账 | Recovery Test |
| 真实 Endpoint 未提供 | Production 返回 `BLOCKED_TBC` | TBC Gate |

软件测试只能证明实现语义。真实 PLC、相机、称重、网络、负载与长稳结论必须来自 HIL/FAT/SAT Evidence，不得由 Simulator 结果冒充。

## 架构决策目录

| 决策 ID | 决策 |
|---|---|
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
| COM-ADR-041 | 只有入队前的显式拒绝证据可标记 NotDispatched；多步写回已发生任一前序派发后不得降级为 NotDispatched |
| COM-ADR-042 | 物理单 PLC 承载 ROBOT-01 与 ROBOT-02，共享底层 ConnectionRuntime，点位正交分区且由 ROBOT-01 单向写入看门狗 |

## Code/API Mapping

| 中文概念 | Code / API | 事实源 |
|---|---|---|
| 设备 I/O 端口 | `IDeviceIo` | Application Port 与 Contract Test |
| PLC 共享连接 | `PLC-01.OPCUA` | Active Runtime Graph |
| 读取新鲜度 | `ReadMode` | Device I/O Contract |
| 设备结果质量 | `Quality` | Device State Contract |
| 配置激活 | `ActiveRuntimeGraphSnapshot` | Configuration Schema |
| PLC 错误映射 | `PlcErrorMappingCatalog` | Versioned Contract |
| 未决现场事实 | `SITE-008 / SITE-009 / SITE-017` | [TBC Register](../../contracts/tbc-register.json) |
| 业务任务语义 | `PickTask / PlaceTask` | [核心业务架构](core-business.md) |
| 系统 Runtime | `DPS-SAD` | [系统架构](sad.md) |

真实地址、数据类型、Codec、证书、ErrorCode 数值、序列位宽和超时必须由 Contract 与现场 Evidence 冻结。没有现场事实时，Production 保持 fail-closed。

### S2 现场复扫握手

输送线 PLC 置位 3022 扫码请求，并保持到本轮扫码完成。DPS 收到请求后直接触发 CAM-02，用本轮实扫条码匹配标签。3022 条码是 DPS 写给 PLC 的结果字段。DPS 依次写入复扫条码、已知箱规、3032 不良品标识和 3026 目的地，然后置位 3022 扫码完成。

```mermaid
flowchart LR
    A["PLC 3022 扫码请求"] --> B["CAM-02 复扫"]
    B --> C["条码标签 → 成品物料"]
    C --> D["生效 BOM → 包装物料"]
    D --> E["物料管理 → 长宽高"]
    E --> F["DPS 写条码、箱规、不良品标识、目的地"]
    F --> G["DPS 最后置位扫码完成"]
```

| 分流结果 | 3026 目的地 | 3032 不良品标识 |
| --- | --- | --- |
| 下层自动码垛 | 1 | 1 |
| 上层自动码垛 | 2 | 1 |
| 人工码垛或异常放行 | 1 | 2 |

现场 Modbus 读码相机由 S1 与 S2 共用海康双通道驱动，各相机使用独立会话。驱动清零水印，通过专用 TCP 通道软触发，再从 Modbus 读回本轮结果。

箱规来自包装物料主数据，单位为毫米。缺少生效 BOM 或任一尺寸时转人工并跳过整组尺寸写入。BOM 包装物料或尺寸与标签绑定配方不一致时转人工，仍回写 BOM 的完整箱规。PLC 撤销本轮请求后，DPS 复位完成位。
