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
    入线[纸箱入线] --> 读码[S1 二维码相机工位]
    读码 --> 称重[S1 称重工位]
    称重 -->|合格| 分流[S2 分流工位]
    称重 -->|不合格| NG[NG 处理]
    分流 --> 上层[上层抓取点<br/>Robot1]
    分流 --> 下层[下层抓取点<br/>Robot2]
    上层 --> 取箱[取箱任务]
    下层 --> 取箱
    取箱 --> 持箱[机械手持箱]
    持箱 --> 重规划[放箱前重新规划]
    重规划 --> 码放[放箱任务]
    码放 --> 托盘[托盘工位与托盘周期]
```

| 中文业务概念 | Code / API 映射 | 唯一含义 |
|---|---|---|
| 单箱流程标识 | `BoxFlowId` / `Barcode` | 同一只纸箱在全流程中的业务身份，二者相等 |
| 二维码相机工位 | `QrStation` | S1 中采集纸箱身份的独立物理工位 |
| 称重工位 | `ScaleStation` | S1 中采集重量并判定 NG 的独立物理工位 |
| 分流层级 | `UPPER` / `LOWER` | S2 为纸箱选择的固定机器人区域 |
| 取箱任务 | `PickTask` | 从抓取点拿起纸箱的独立任务 |
| 机械手持箱 | `HeldByRobot` | 取箱成功、放箱尚未完成的一等状态 |
| 放箱任务 | `PlaceTask` | 将已持有纸箱放入目标托盘位置的独立任务 |
| 托盘工位 | `PalletStationId` | PLC 与 DPS 共同使用的固定工位编号 |
| 托盘周期 | `PalletCycleId` | DPS 内部追踪一块物理托盘的周期身份 |

## 物理拓扑与责任边界

```mermaid
flowchart TB
    PLC[PLC<br/>到位、互锁、执行握手] --> DPS[DPS<br/>身份、规则、任务与追溯]
    CAM1[CAM-01] --> DPS
    SCALE[SCALE-01] --> DPS
    CAM2[CAM-02] --> DPS
    DPS --> PLC
    PLC --> R1[Robot1<br/>上层 / 第 2 层]
    PLC --> R2[Robot2<br/>下层 / 第 1 层]
    Safety[Safety PLC / 硬接线] --> R1
    Safety --> R2
```

| 参与方 | 负责 | 不负责 |
|---|---|---|
| PLC | 纸箱到位、输送与分流执行、互锁、握手序列、机器人动作代理 | 配方选择、业务身份、码垛位置决策 |
| DPS | Barcode 身份、重量/路由规则、任务生命周期、托盘目标、追溯与恢复 | Safety、硬实时运动控制、PLC 内部缓存实现 |
| 相机与称重 | 返回采集结果及设备质量 | 决定生产业务状态 |
| Robot1 | 固定上层/第 2 层区域取放 | 跨到下层区域 |
| Robot2 | 固定下层/第 1 层区域取放 | 跨到上层区域 |
| HMI | 提交命令、展示状态与恢复入口 | 直接写设备或生产数据库 |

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
| 配方 | `RecipeId + Version` | 生产批次绑定不可变发布版本 |
| 批次 | `BatchId` | 绑定一份配方快照并形成生产边界 |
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
    participant R as Robot
    P->>D: 二维码工位到位
    D->>Q: 触发读码
    Q-->>D: Barcode + Quality
    D-->>P: Barcode / 拒绝原因
    P->>D: 称重工位到位 + Barcode
    D->>S: 读取重量
    S-->>D: Weight + Quality
    D-->>P: 合格或 NG
    P->>D: S2 到位 + Barcode
    D->>C: 二次读码
    C-->>D: Barcode + Quality
    D-->>P: UPPER / LOWER + Barcode
    P->>D: 抓取点到位 + Barcode
    D-->>P: PickTask
    P-->>D: Pick Accepted / Done
    D->>D: HeldByRobot + 重新规划
    D-->>P: PlaceTask + PalletStationId
    P-->>D: Place Accepted / Done
```

| 阶段 | 输入 | DPS 决策 | 提交点 |
|---|---|---|---|
| 读码 | PLC 到位、CAM-01 结果 | 校验 Barcode、创建单箱流程 | 身份被持久化后响应 PLC |
| 称重 | Barcode、重量与质量 | 合格、超差或设备异常 | 重量结果与判定同事务提交 |
| 分流 | PLC Barcode、CAM-02 Barcode | 身份一致性与 UPPER/LOWER | 路由决定持久化后响应 PLC |
| 取箱 | 抓取点 Barcode | 匹配单箱与固定机器人区域 | PickTask Accepted/Done 分别记录 |
| 放箱 | HeldByRobot、当前托盘事实 | 重新选择工位与坐标 | Place Done 后提交码放计数 |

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
| 正常码放 | 工位可用、配方匹配、目标位置为空 | Place Done 后增加已码放计数 |
| 满托 | 达到发布配方容量 | 工位停止接收新 PlaceTask |
| 强制清托 | 权限、模式、无不可中断动作 | 结束当前 `PalletCycleId` 并等待物理确认 |
| 换托 | 清托完成、传感器与 PLC 状态一致 | 创建新 `PalletCycleId` |
| 反向操作 | 专用模式、权限、互锁与审计 | 不得静默改写既有追溯 |

PLC 只接收 `PalletStationId`。数据库中 Place Done 与托盘计数、位置占用、单箱完成必须在一个可恢复提交边界内更新。

## 取消、重置与恢复

| 场景 | 允许动作 | 恢复原则 |
|---|---|---|
| 未提交任务 | 取消 | 不产生设备副作用 |
| 已提交未 Accepted | 请求取消并读取 PLC 状态 | 不把本地取消当作远端撤销 |
| Accepted/Executing | 禁止普通取消；进入受控恢复 | 先确认机械与 PLC 事实 |
| Failed | 修复根因后重试或终止 | 仅在幂等与相关序列可证明时重试 |
| Unknown | Reconcile | 不自动认定成功或失败 |
| 重启 | 读取未终结任务、设备状态与托盘事实 | 恢复前阻断新冲突命令 |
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
| 配方能力 | `DPS-FEATURE-RECIPE` | [配方需求](../product/features/recipe.md) |
| 设备握手 | `RequestSeq / AcceptedSeq / DoneSeq` | [设备通讯架构](device-communication.md) |
| 现场待确认事实 | `SITE-* / SEC-RISK-001` | [TBC Register](../../contracts/tbc-register.json) |
| 需求映射 | `requirementId` | [Traceability](../../contracts/traceability.json) |

真实 NodeId、数据类型、序列回绕、PLC ErrorCode、超时与机械坐标必须由机器 Contract 和现场 Evidence 冻结；本文只定义稳定业务语义。
