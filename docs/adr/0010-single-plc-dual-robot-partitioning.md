---
documentId: ADR-0010
title: 单物理PLC承载双码垛机械手架构决策与正交分区
version: 1.0.0
status: Accepted
canonical: true
documentType: architecture-decision
---

# ADR-0010：单物理PLC承载双码垛机械手架构决策与正交分区

## 决策摘要图

```mermaid
flowchart TD
    subgraph 物理硬件层 [物理硬件层 (Shopfloor Hardware)]
        PLC["西门子 S7-1500 PLC (192.168.105.20:4840)<br/>双区总控程序 (全量 494 测点)"]
    end

    subgraph 通信连接层 [通信连接层 (Connection Runtime)]
        Conn["ConnectionRuntime (OPC UA Client Session)<br/>共享单物理会话与故障域"]
    end

    subgraph 逻辑设备层 [逻辑设备层 (Logical Devices)]
        R1["ROBOT-01 (二层 A区码垛机械手)<br/>主状态机 / 1Hz心跳维持 / A区手动调试"]
        R2["ROBOT-02 (一层 B区码垛机械手)<br/>从状态机 / 被动订阅 / B区手动调试"]
    end

    subgraph 点位正交映射 [点位正交划分 (Point Partitioning)]
        P_A["A区专属测点 (238点)<br/>Task.A.*, IO.A.*, Motion.X1/Y1/Z1/R1.*, Manual.A.*"]
        P_B["B区专属测点 (238点)<br/>Task.B.*, IO.B.*, Motion.X2/Y2/Z2/R2.*, Manual.B.*"]
        P_Pub["公共共享测点 (18点)<br/>Watchdog.*, PalletStation.*, Status.*"]
    end

    PLC <==>|OPC UA 协议交互| Conn
    Conn -->|事件派发 / 读取更新| R1
    Conn -->|事件派发 / 读取更新| R2

    R1 -.->|绑定专属| P_A
    R1 -.->|主动写脉冲+订阅| P_Pub
    R2 -.->|绑定专属| P_B
    R2 -.->|被动订阅| P_Pub
```

| 中文概念 | Code / API 映射 | 含义 |
|---|---|---|
| 物理 PLC 主控 | Physical Siemens S7-1500 PLC | 现场单台硬件主控，提供统一 OPC UA Server 端口（`192.168.105.20:4840`） |
| 通信连接运行时 | `ConnectionRuntime` / `OpcUaConnection` | 共享单物理 Session，节约 PLC 会话资源，避免重复握手开销 |
| 逻辑设备抽象 | `LogicalDevice` (`ROBOT-01` / `ROBOT-02`) | 软件层独立建模，独立生命周期、独立状态机与独立操作员控制舱 |
| 正交点位划分 | Orthogonal Area Partitioning | A 区与 B 区专属轴、气缸、吸盘及握手信号严格正交，互不干扰 |
| 绑定编译器豁免 | `BindingValidator` Area-Exclusive Exemption | 豁免单区机器人因缺失对方区域点位而产生的完整性校验阻断 |
| 在线看门狗仲裁 | Single Pulse Writer / Passive Subscriber | `ROBOT-01` 负责 1Hz 主动写入心跳脉冲，`ROBOT-02` 被动订阅，杜绝双写竞态 |

---

## 决策背景

1. **现场物理布局与生产实际**：
   车间分为二层 A 区与一层 B 区两条码垛流水线。在工控电气实施中，业主与电控方采用 1 台高规格西门子 S7-1500 PLC（IP: `192.168.105.20`，端口 `4840`）集中控制 A/B 两个工区的机械手运动轴、气缸电磁阀与安全门禁，并在 PLC 内部统一开辟全量 494 个测点的数据块（DB）。
2. **原系统痛点（单体视角局限）**：
   - 早期 DPS 系统仅配置单一设备 `ROBOT-01`（包含 A/B 两个区域全部测点），造成 HMI 无法独立呈现 1 号与 2 号机械手的运行状态；
   - 当 A 区处于维保或急停时，整个码垛模块被判定为异常，导致 B 区正常码垛被连带阻断；
   - 操作员在手动控制台调试 2 号机械手时，必须在 1 号机械手界面下操作，职责不清，存在安全交错误操作风险。
3. **架构挑战**：
   - 若将两者作为独立逻辑设备注册，DPS 的设备通讯架构默认要求设备与连接为 1:1 关系；若盲目建立 2 个独立 OPC UA Session 连接同一台 PLC，将造成工控 PLC Session 资源紧绷（西门子 OPC UA 服务器会话数有限）且加剧心跳看门狗写入冲突；
   - DPS 具备整图激活（All-or-Nothing）门禁，若直接将单台设备点位拆半，原点位绑定编译器（`BindingValidator`）因找不到另一半关键点位（如 Task/Motion 轴信号）而判定“点位集不完整”，导致台账激活失败。

---

## 架构决策

### 1. 物理连接复用与共享故障域

- **连接复用**：`ROBOT-01` 与 `ROBOT-02` 共享同一个底层 `ConnectionRuntime`（以及对应的 `OpcUaConnection` Client Session），指向统一 Endpoint `opc.tcp://192.168.105.20:4840`（本地仿真为 `127.0.0.1:4840`）。
- **故障域语义**：物理连接故障（如网线脱落、PLC 宕机）被判定为系统级物理故障，两个逻辑设备同步收到 `CommunicationState.Faulted` 事件；但单个机器人的逻辑错误（如 A 区伺服报警）仅作用于自身逻辑设备状态机，不扩散至另一工区。

### 2. 逻辑设备解耦与独立状态机

- 系统将两台机械手在软件运行时解耦为独立实体：
  - `ROBOT-01`：二层 A 区码垛机械手，绑定 A 区点位与公共点位；
  - `ROBOT-02`：一层 B 区码垛机械手，绑定 B 区点位与公共点位。
- 两个设备具备完全独立的生命周期、状态投影、告警解析规则与 HMI 手动调试舱。

### 3. 点位三分类与正交绑定规则

全量 494 个 OPC UA 测点（西门子现场一致的 `ns=3;s="..."` 规范命名）被划分为三大正交集合：

```mermaid
pie title 全量 494 测点归属分布
    "ROBOT-01 专属 (A区)" : 238
    "ROBOT-02 专属 (B区)" : 238
    "公共共享 (垛台矩阵/状态/看门狗)" : 18
```

1. **A 区专属点位（238 个）**：
   - 包含：`Task.A.*`（任务交互 44点）、`IO.A.*`（现场数字量 IO 128点）、`Param.X1/Y1/Z1/R1.*`（运动轴参数 36点）、`Manual.A.*` / `Manual.X1/Y1/Z1/R1.*`（手动调试指令 24点）、`Alarm.A.*`（报警与弹窗 5点）以及 `Status.A.CurrentBoxCode`（1点）；
   - 归属：严格仅绑定至 `ROBOT-01`。
2. **B 区专属点位（238 个）**：
   - 包含：`Task.B.*`（任务交互 44点）、`IO.B.*`（现场数字量 IO 128点）、`Param.X2/Y2/Z2/R2.*`（运动轴参数 36点）、`Manual.B.*` / `Manual.X2/Y2/Z2/R2.*`（手动调试指令 24点）、`Alarm.B.*`（报警与弹窗 5点）以及 `Status.B.CurrentBoxCode`（1点）；
   - 归属：严格仅绑定至 `ROBOT-02`。
3. **公共共享点位（18 个）**：
   - 包含：`Watchdog.Heartbeat`（上位机在线状态）、`PalletStation.*`（6 个 1~20 垛台矩阵数组点位）、`Status.Online` / `Status.RunState`、`Position.ActualX/Y/Z/R` 以及 `Pallet.Current*` 等共 18 个点位；
   - 归属：两台逻辑设备均包含该部分点位（各绑定 238 + 18 = 256 点），实现全局状态同步。其中 `PalletStation.Statuses` 是 PLC 维护的整组垛状态数组（长度 21，下标 1～20 对应工位），DPS 只读且不得覆盖写入。

### 4. 绑定编译器正交专属豁免（Area-Exclusive Exemption）

在 `BindingValidator` 编译期规则中引入区域感知豁免逻辑：
- 当校验 `ROBOT-01` 时，自动豁免其对 `*.B.*` 及 `X2/Y2/Z2/R2` 测点的绑定要求；
- 当校验 `ROBOT-02` 时，自动豁免其对 `*.A.*` 及 `X1/Y1/Z1/R1` 测点的绑定要求；
- 确保两台设备在点位正交划分后均能独立通过静态编译，保障系统的 All-or-Nothing 整图原子上线。

### 5. 在线状态看门狗单向脉冲仲裁

上位机与 PLC 间的健康度依赖看门狗点位 `ns=3;s="上位机读写变量"."上位机在线状态"`：
- **单向写入**：由主控角色 `ROBOT-01` 的心跳调度器以 1Hz（1000ms）周期向 PLC 写入交替脉冲（True/False）；
- **从机被动订阅**：`ROBOT-02` 仅以只读订阅（Subscription）方式监听该点位值变化以确认通讯存活，禁止向该点位发起写操作，彻底杜绝双设备并发写入导致的心跳闪烁或 PLC 判定超时。

---

## 后果与权衡

| 维度 | 积极影响 (Positive) | 代价与风险 (Trade-offs & Mitigations) |
|---|---|---|
| **生产独立性** | A 区与 B 区工位解耦，单区故障或维保不连带影响另一区，提升整线综合设备效率（OEE） | **物理故障域共享**：PLC 网线断开或 PLC 重启会导致双机器人同时通信离线；此为物理硬件客观事实，系统通过明确的“通信断开”告警如实呈现。 |
| **HMI 交互与安全** | 操作员可在独立 Tab 分舱下清晰监视与手动调试指定机械手，彻底杜绝误操作 | **点位管理复杂度**：点位台账扩充为两个设备的独立绑定，必须依赖数据库迁移脚本与验证工具防止点位遗漏；已通过自动化绑定测试与 EdgeLink 仿真覆盖。 |
| **PLC 通信负载** | 共享单个 OPC UA 客户端会话，降低 S7-1500 的连接资源与内存开销 | **看门狗仲裁职责**：必须严格保障单写者规则，防止双向写竞态；已在运行时代码中将 `ROBOT-02` 看门狗写通道封印。 |
| **合规与规范性** | 彻底清除历史 `ns=2` 遗留，契约全量对齐现场真实 S7-1500 与 EdgeLink 仿真规范 | **仿真器同步要求**：本地仿真（EdgeLink 4840）必须维护与生产完全同构的 494+ 节点画像；已完成画像融合与 100% 命中验证。 |

---

## 关联文档与实现证据

- **架构不变量**：[`AGENTS.md`](../../AGENTS.md) 规则第 14 条
- **通讯架构设计**：[`docs/architecture/device-communication.md`](../architecture/device-communication.md)
- **权威测点字典**：[`docs/architecture/palletizer-signal-table-v1.2.md`](../architecture/palletizer-signal-table-v1.2.md)
- **Work Item 变更契约**：[`docs/work-items/split-robot-device-points/spec.md`](../work-items/split-robot-device-points/spec.md)
