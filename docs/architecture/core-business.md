---
documentId: DPS-ARCH-CORE-BUSINESS
title: DPS 核心业务架构
version: 2.1.1
status: Active
canonical: true
documentType: domain-architecture
---

# DPS 核心业务架构

## 一页业务上下文

```mermaid
flowchart LR
    入线[容器入线] --> 读码[S1 二维码相机工位]
    读码 --> 称重[S1 称重工位]
    称重 -->|合格| 分流[S2 分流工位]
    称重 -->|不合格| NG[NG 处理]
    分流 --> 上层[上层抓取点<br/>Robot1 / A区]
    分流 --> 下层[下层抓取点<br/>Robot2 / B区]
    分流 -->|满垛/无物料| 人工[人工码垛区域<br/>Manual 旁路防死锁]
    上层 --> 取料[取料任务]
    下层 --> 取料
    取料 --> 持物[机械手持物 HeldByRobot]
    持物 --> 重规划[放料前重规划: 坐标与吸盘]
    重规划 --> 码放[放料任务]
    码放 --> 托盘[托盘工位与托盘周期]
```

| 中文业务概念 | Code / API 映射 | 唯一含义 |
|---|---|---|
| 容器流程标识 | `ContainerFlowId` / `ContainerCode` (`Barcode`) | 同一只容器（当前为纸箱，抽象支持周转箱/料箱）在全流程中的唯一业务身份 |
| 二维码载荷解析 | `QrCodePayloadParser` | CAM-01 采集文本自适应提取条码、物理标称毛重与净重 |
| 通用 MES 富化 | `IMesIntegrationClient` | 根据条码查询物料与配方；MES 离线时本地自治放行（Pending 状态） |
| 二维码相机工位 | `QrStation` | S1 中采集容器条码身份的独立物理工位 |
| 称重工位 | `ScaleStation` | S1 中采集重量并判定 NG 的独立物理工位；优先以二维码自带毛重为判定基准 |
| 分流层级与旁路 | `UPPER` / `LOWER` / `MANUAL` | S2 路由选择；满托/无物料时强制导向 MANUAL 人工码垛区防死锁 |
| 取料任务 | `PickTask` | 从抓取点拿起容器的独立任务，ID 绑定 `PICK:{ContainerCode}` |
| 机械手持物 | `HeldByRobot` | 取料成功、放料尚未完成的一等状态，PLC 寄存器锁定记录该容器号 |
| 放料任务 | `PlaceTask` | 将已持有容器放入目标托盘位置的独立任务，ID 绑定 `PLACE:{ContainerCode}` |
| 托盘工位 | `PalletStationId` | PLC 与 DPS 共同使用的固定工位编号（A101~A110，B101~B110 共 20 工位） |
| 托盘周期 | `PalletCycleId` | DPS 内部追踪一块物理托盘的周期身份，不发送给 PLC |

## 物理拓扑与责任边界

```mermaid
flowchart TB
    PLC[PLC<br/>到位、互锁、执行握手、安全防呆] --> DPS[DPS<br/>身份、规划、坐标计算、吸盘决策、追溯与恢复]
    CAM1[CAM-01] --> DPS
    SCALE[SCALE-01] --> DPS
    CAM2[CAM-02] --> DPS
    DPS --> PLC
    PLC --> R1[Robot1 / A区<br/>四轴 X1/Y1/Z1/R1 + 3吸盘]
    PLC --> R2[Robot2 / B区<br/>四轴 X2/Y2/Z2/R2 + 3吸盘]
    Safety[Safety PLC / 硬接线] --> R1
    Safety --> R2
```

| 参与方 | 负责 | 不负责 |
|---|---|---|
| PLC | 容器到位、输送与分流执行、互锁、四轴伺服运动、气动真空发生、硬防呆拦截 | 配方选择、业务身份、托盘目标选择、空间坐标与吸盘决策 |
| DPS | 容器身份、重量/路由规则、三组空间坐标（取料/预放/目标位 XYZR）计算、吸盘组合决策、20工位基线同步、任务生命周期、追溯与断电恢复 | Safety、硬实时伺服脉冲/插补控制、PLC 内部缓存实现 |
| 相机与称重 | 返回采集结果及设备质量 | 决定生产业务状态 |
| Robot1 / A区 | 覆盖上层抓取点与 A101~A110 托盘工区 | 跨到 B区 / 下层区域 |
| Robot2 / B区 | 覆盖下层抓取点与 B101~B110 托盘工区 | 跨到 A区 / 上层区域 |
| HMI | 提交命令、展示 2D/3D 遥测与报警弹窗响应 | 直接写 PLC 硬件点位或生产数据库 |

S1 是二维码相机工位与称重工位两个独立物理工位。跨工位身份交接只规定“上游 DPS 返回 Barcode、下游 PLC 在到位事件中提供 Barcode”，不规定 PLC 内部如何缓存或关联。

## 核心业务对象关系

```mermaid
erDiagram
    RECIPE ||--o{ BATCH : 启动
    BATCH ||--o{ BOX_FLOW : 包含
    BOX_FLOW ||--o| WEIGHT_RESULT : 产生
    BOX_FLOW ||--o| ROUTING_DECISION : 产生
    BOX_FLOW ||--o| PICK_TASK : 创建
    BOX_FLOW ||--o| PLACE_TASK : 创建
    PALLET_STATION ||--o{ PALLET_CYCLE : 承载
    PALLET_CYCLE ||--o{ PLACE_TASK : 接收
    PALLET_CYCLE ||--o{ PALLET_PLACEMENT : 形成
```

| 对象 | 主身份 | 关键不变量 |
|---|---|---|
| 配方 | `RecipeId + Version` | 托盘周期绑定不可变发布版本 |
| 单箱流程 | `BoxFlowId = Barcode` | 不生成第二套单箱业务编号 |
| 取箱任务 | `PickTaskId` | 与放箱任务独立握手、独立恢复 |
| 放箱任务 | `PlaceTaskId` | 创建前重新确认托盘目标 |
| 托盘工位 | `PalletStationId` | 是 PLC 可见的固定物理身份 |
| 托盘周期 | `PalletCycleId` | 只用于 DPS 内部追溯，不发送给 PLC |

Barcode 由字母与数字组成。格式、长度和字符集属于现场 Contract；未冻结时不得在 Production 配置中猜测。

## 端到端主流程

```mermaid
sequenceDiagram
    participant P as PLC
    participant D as DPS
    participant Q as CAM-01
    participant S as SCALE-01
    participant C as CAM-02
    participant R as 机械手单元
    P->>D: 二维码工位到位
    D->>Q: 触发读码
    Q-->>D: ContainerCode + Quality
    D-->>P: ContainerCode / 拒绝原因
    P->>D: 称重工位到位 + ContainerCode
    D->>S: 读取重量
    S-->>D: Weight + Quality
    D-->>P: 合格或 NG
    P->>D: S2 到位 + ContainerCode
    D->>C: 二次读码
    C-->>D: ContainerCode + Quality
    D-->>P: UPPER / LOWER + ContainerCode
    P->>D: 抓取点数据发送 (3028/3032 DataReady)
    D->>D: 落库本轮到料数据 (箱号/尺寸/重量)
    D-->>P: 数据接收完成 (DataAck)
    P->>D: 取料请求 (同工位 PickRequest)
    D->>D: 与同周期数据汇合 (缺数据/箱号不符则停在派发前)
    D-->>P: PickTask (取料位XYZR, 容器号, 吸盘数 1~3)
    P-->>D: Pick Accepted (镜像参数回读校验)
    P-->>D: Pick Done (状态10) + 锁存机械手当前箱号
    D-->>P: 输送线取料完成 (QualityFlag → PickDone, 持箱事实提交后)
    D->>D: HeldByRobot + 放料重规划 (计算预放位/目标位XYZR, 层行列, 吸盘数)
    D-->>P: PlaceTask (垛编号, 预放位XYZR, 目标位XYZR, 目标层行列, 吸盘数)
    P-->>D: Place Accepted (镜像参数回读校验)
    P-->>D: Place Done (状态20) + 清空机械手当前箱号
    D->>D: 原子事务提交: 推进托盘层行列与计数
```

| 阶段 | 输入 | DPS 决策 | 提交点 |
|---|---|---|---|
| 读码 | PLC 到位、CAM-01 结果 | 校验 ContainerCode、创建容器流程 | 身份被持久化后响应 PLC |
| 抓取位到料 | `3028`/`3032` DataReady | 落库本轮箱号、尺寸与重量；A/B 区由输送线点位确定 | 本轮数据落库后才写 DataAck |
| 取料请求 | 同工位 PickRequest | 与同周期数据汇合；数据缺失、箱号不符或周期残留则停在派发前 | 取料任务建立前完成汇合校验 |
| 称重 | ContainerCode、重量与质量 | 合格、超差或设备异常 | 重量结果与判定同事务提交 |
| 分流 | PLC ContainerCode、CAM-02 条码 | 身份一致性与 UPPER/LOWER 路由 | 路由决定持久化后响应 PLC |
| 取料 | 抓取点 ContainerCode | 匹配单箱与固定工区；计算取料位 XYZR 坐标与吸盘开启数（1~3） | Pick Accepted/Done 分别记录 |
| 放料 | HeldByRobot、当前托盘事实 | 重新选择工位；计算预放位 XYZR、目标位 XYZR、目标层/行/列与吸盘数 | Place Done 后原子事务提交码放计数 |

## 单箱生命周期

```mermaid
stateDiagram-v2
    [*] --> 已识别
    已识别 --> 已称重: 重量有效
    已识别 --> 待恢复: 读码或身份冲突
    已称重 --> NG: 重量不合格
    已称重 --> 已分流: 路由完成
    已分流 --> 待取箱: 抓取点到位
    待取箱 --> 机械手持箱: Pick Done
    机械手持箱 --> 已码放: Place Done
    机械手持箱 --> 待恢复: Place Unknown / Failed
    待恢复 --> 待取箱: 对账确认仍在抓取点
    待恢复 --> 机械手持箱: 对账确认机器人持箱
    待恢复 --> 已码放: 对账确认已放置
    NG --> [*]
    已码放 --> [*]
```

| 状态 | 事实证据 | 禁止推断 |
|---|---|---|
| 已识别 | Barcode 已写入生产数据库 | 相机通信成功即代表身份有效 |
| 已称重 | 重量、单位、质量与规则版本齐全 | 单一数值无质量信息即可生产 |
| 已分流 | S2 身份一致且路由已提交 | 仅根据 PLC 区域位猜测 |
| 机械手持箱 | Pick Done 已对账 | Pick Accepted 即已取走 |
| 已码放 | Place Done 与托盘提交成功 | 协议写成功即已放置 |
| 待恢复 | 现场事实不足或冲突 | 自动重复 Pick/Place |

## 取箱与放箱任务

```mermaid
stateDiagram-v2
    [*] --> Created
    Created --> Submitted
    Submitted --> Accepted
    Accepted --> Executing
    Executing --> Done
    Submitted --> Rejected
    Accepted --> Failed
    Executing --> Unknown
    Failed --> Reconciling
    Unknown --> Reconciling
    Reconciling --> Done
    Reconciling --> Cancelled
```

| 规则 | 取箱 | 放箱 |
|---|---|---|
| 创建时机 | 对应抓取点 Barcode 到位 | Pick Done 后重新规划 |
| PLC 目标 | 固定机器人区域与抓取点 | `PalletStationId`、位置与动作参数 |
| Accepted 后 | DPS 本地进入 Executing | DPS 本地进入 Executing |
| 完成证据 | PLC Pick Done | PLC Place Done |
| 失败恢复 | 判断纸箱仍在输送线还是已被持有 | 判断纸箱仍被持有还是已落位 |

PickTask 与 PlaceTask 不得合并为一个长任务。HeldByRobot 期间禁止释放单箱身份；Place 前必须基于最新托盘占用、配方与工位可用性重新规划。

## 托盘工位与托盘周期

```mermaid
stateDiagram-v2
    [*] --> Empty
    Empty --> Active: 开始首箱
    Active --> Full: 达到配方容量
    Active --> Clearing: 强制清托或换托
    Full --> Clearing: 确认清托
    Clearing --> Empty: 清托完成并开始新周期
    Active --> Reconciling: 重启或计数冲突
    Reconciling --> Active: 对账一致
    Reconciling --> Blocked: 无法确认物理托盘
```

| 操作 | 前置条件 | 结果 |
|---|---|---|
| 正常码放 | 工位可用、配方匹配、目标位置为空、工位在线 | Place Done 后增加已码放计数 |
| 满托 | 达到发布配方容量 | 工位停止接收新 PlaceTask，工位红灯点亮 |
| 垛申请离线 | 操作员现场按键或 HMI 申请换托/暂停 | 触发离线安全握手，暂停向该工位派发放料任务 |
| 垛允许离线 | 机械手脱离该工位且无在途动作 | 上位机置位 `垛允许离线`，工位绿灯/按钮绿灯提示允许叉车介入 |
| 换托确认 | 叉车完成换托，操作员按下工位确认按钮 | 复位离线信号，清空托盘层行列，恢复工位在线 |
| 强制清托 | 权限、模式、无不可中断动作 | 结束当前 `PalletCycleId` 并等待物理确认 |
| 换托 | 清托完成、传感器与 PLC 状态一致 | 创建新 `PalletCycleId` |
| 反向操作 | 专用模式、权限、互锁与审计 | 不得静默改写既有追溯 |

### 20 工位基线同步与安全离线交互

工位拓扑首次从业务库加载。工位登记和配置事务提交后使拓扑缓存失效，后续读取加载新的排序和 PLC 绑定。矩阵基线读取有绑定的工位当前状态，再核对物理设备契约。

`SITE-023` 涉及 A/B 区许可握手和机械手避让条件。该项签署与联锁验收完成前，清线申请停止向目标工位派箱，自动工位的离位确认须从对应“垛状态”元素取得合格且新鲜的离位读数。现场进场仍需依据已确认的安全流程。

```mermaid
sequenceDiagram
    participant OP as 现场操作员/叉车
    participant PLC as PLC
    participant DPS as 生产 Runtime
    Note over PLC,DPS: DPS 输出垛编号、层箱计数等五组数组；PLC 维护垛状态[1..20]，DPS 只读
    OP->>PLC: 触发工位申请离线 (%I1.5 清托 / 现场按钮)
    PLC->>DPS: 置位对应工位【垛申请离线】
    DPS->>DPS: 标记工位离线，放料重规划排除该工位
    DPS-->>PLC: 确认机械手离开安全干涉区，置位【垛允许离线】
    PLC-->>OP: 允许进叉指示灯点亮
    OP->>PLC: 叉车移走满托盘，放入新托盘，按下【工位确认按钮】(%I1.4)
    PLC->>DPS: 垛状态[对应下标] 按物理托盘在位变化，供 DPS 读取
    DPS->>DPS: 归零该工位当前层行列，创建新 PalletCycle
    DPS-->>PLC: 同步层箱计数基线并复位【垛允许离线】
```

PLC 维护 20 工位数组（A101~A110 为 1~10，B101~B110 为 11~20），并在下发放料时进行防呆拦截（错误码 150: 垛编号错误，170~190: 层行列错误，200: 目标垛离线）。其中“垛状态”是 PLC 提供的只读托盘在位事实；DPS 不再覆盖该位，只在空盘且可服务时通过工位命令更新已确认的开工资格，并周期及在状态突变时同步其余五组基线数组。

## 取消、重置与恢复

| 场景 | 允许动作 | 恢复原则 |
|---|---|---|
| 未提交任务 | 取消 | 不产生设备副作用 |
| 已提交未 Accepted | 请求取消并读取 PLC 状态 | 不把本地取消当作远端撤销 |
| Accepted/Executing | 禁止普通取消；进入受控恢复 | 先确认机械与 PLC 事实 |
| Failed | 修复根因后重试或终止 | 仅在幂等与相关容器号可证明时重试 |
| Unknown | Reconcile | 不自动认定成功或失败 |
| 重启（断电对账） | 读取 PLC `A/B区机械手当前箱号` 状态变量 | 若非空且与 DB 未终结 ContainerFlow 匹配，直接对账确认恢复为 `HeldByRobot`；若为空确认仍在抓取点或已落位 |
| 任务重置 | 专用权限、原因与 Audit | 不删除原任务与 Evidence |

故障复位只清除已确认消失的故障条件，不得重写生产历史。恢复操作必须形成新事件并关联原任务。

## 业务验收

| 验收域 | 可测试结果 |
|---|---|
| 身份 | 全流程以 `BoxFlowId = Barcode` 关联，身份冲突 fail-closed |
| S1 | 二维码与称重按两个物理工位独立处理 |
| S2 | PLC Barcode 与二次读码不一致时不允许路由 |
| 机器人区域 | Robot1 只服务上层/第 2 层，Robot2 只服务下层/第 1 层 |
| 任务 | Pick/Place 独立生命周期，Accepted 不等于 Done |
| 持箱 | HeldByRobot 可持久化、可重启恢复、可对账 |
| 托盘 | PLC 仅见 `PalletStationId`，内部周期可完整追溯 |
| 数据 | Place Done 的单箱、位置与托盘计数原子一致 |
| 恢复 | Unknown 不自动重试副作用，重启先对账后恢复生产 |
| 安全 | DPS 不绕过 PLC/Safety/Robot 互锁 |

## Code/API Mapping

| 中文概念 | Code / API | 事实源 |
|---|---|---|
| 产品需求 | `DPS-PRD` | [产品需求](../product/prd.md) |
| 系统架构 | `DPS-SAD` | [系统架构](sad.md) |
| 配方能力 | `DPS-PRD-RECIPE` | [配方需求](../product/features/recipe.md) |
| 设备握手 | `RequestSeq / AcceptedSeq / DoneSeq` | [设备通讯架构](device-communication.md) |
| 现场待确认事实 | `SITE-* / SEC-RISK-001` | [TBC Register](../../contracts/tbc-register.json) |
| 需求映射 | `requirementId` | [Traceability](../../contracts/traceability.json) |

真实 NodeId、数据类型、序列回绕、PLC ErrorCode、超时与机械坐标必须由机器 Contract 和现场 Evidence 冻结；本文只定义稳定业务语义。
