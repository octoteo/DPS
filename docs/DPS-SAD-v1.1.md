# DPS 系统架构设计文档（SAD）

**Domec Palletizing System · 多麦智能码垛系统架构**

- 文档版本：v1.1
- 文档状态：内部研发与客户技术评审基线
- 适用对象：内部架构、研发、测试、交付、售后及客户技术评审
- 编制日期：2026-08-04
- 编制单位：Domec / 多麦智能制造

> 本文档定义系统架构、关键机制、边界、接口和质量属性。架构设计完成不等于 Windows 构建、目标硬件、真实 PLC 合同或 FAT/SAT 已通过。

---

# 文档控制

| 项目 | 内容 | 项目 | 内容 |
| --- | --- | --- | --- |
| 系统/平台 | DPS | 文档版本 | v1.1 |
| 文档状态 | 内部研发与客户技术评审基线 | 架构基线 | DWF 2.0.0-ga.1 + DPS 源码工程与冻结需求基线 |
| 主要读者 | 架构、研发、测试、交付、售后、客户技术团队 | 责任角色 | 系统架构师、DPS 研发负责人、PLC 工程师、码垛工艺、机械与测试负责人 |
| 适用阶段 | 架构评审、详细设计、研发实施、测试验收、交付运维 | 保密等级 | 内部与授权客户评审 |

## 修订记录

| 版本 | 日期 | 状态 | 修订说明 |
| --- | --- | --- | --- |
| v0.1 | 2026-08-04 | 草案 | 基于源码工程基线、冻结决策和专家团审查形成结构。 |
| v1.0 | 2026-08-04 | 评审基线 | 形成首版系统、业务、握手、调度、坐标、恢复与安全视图。 |
| v1.1 | 2026-08-04 | 修订评审基线 | 完成全部图表对抗审查；重构 OPC UA 握手时序/状态机，拆分垛位运行状态与托盘周期，并修正依赖、坐标和安全边界。 |

## 架构视图与标记

- 逻辑视图说明模块职责与依赖方向；运行视图说明进程、线程、状态机和时序。
- 数据视图说明事务边界、事实来源、Schema 与恢复；部署视图说明现场目录、网络和信任边界。
- “Must”表示生产发布前必须满足；设计中的性能指标必须在目标硬件上验证。
- 所有图以 Mermaid 为语义主源，随包提供 Mermaid、辅助 DOT、SVG 与高分辨率 PNG；正式文档仅引用经过审查的渲染结果。

# 目录

| 章节 | 章节 |
| --- | --- |
| 1. 架构摘要 | 11. 持久化与事务 |
| 2. 架构驱动与约束 | 12. 恢复与对账 |
| 3. 系统上下文与物理拓扑 | 13. HMI 架构 |
| 4. 逻辑组件架构 | 14. 安全与权限边界 |
| 5. 主业务流程 | 15. 部署与网络 |
| 6. 领域模型与配方结构 | 16. 性能与容量 |
| 7. PLC OPC UA 握手 | 17. 测试、FAT 与 SAT |
| 8. 双机器人调度与避让 | 18. 风险与待冻结接口 |
| 9. 坐标与位姿 | 19. 需求追踪 |
| 10. 垛位与托盘生命周期 | 20. 附录 |

# 1. 架构摘要

DPS 是基于 DWF 和 .NET 10 WPF 的多麦智能码垛系统。系统在单台 Windows 一体机中集成原 PLC HMI、产品与配方、垛型、20+ 垛位、双机器人调度、目标 XYZR、OPC UA 握手、任务恢复、报警、维护、权限和升级。

> **系统边界：** DPS 计算纸箱目标位姿并进行任务级提前避让；PLC/机器人控制器负责轨迹和实时互锁；安全 PLC 与经认证安全功能负责急停、安全门、光栅、人员保护和安全额定停止；普通工艺防撞与运动互锁由 PLC/机器人控制器承担。

```mermaid
flowchart TB
  S[扫码器<br/>仅产品型号] --> PLC[西门子 PLC<br/>OPC UA Server / 输送 / 工艺互锁]
  DPS[DPS WPF 一体化 HMI<br/>配方 / 调度 / XYZR / 恢复] <-->|OPC UA：请求 / 响应 / 状态 / 命令| PLC
  PLC --> LINE[输送线 / 抓取工位 A、B / 普通 I/O]
  PLC --> G[共享龙门机构<br/>两套机器人不可互相越过]
  G --> RA[机器人 A<br/>固定服务第 1–5 列]
  G --> RB[机器人 B<br/>固定服务第 6–10 列]
  RA --> ZA[A 区垛位<br/>列 1–5]
  RB --> ZB[B 区垛位<br/>列 6–10]
  RA -.列5任务可能占用.-> B[第 5/6 列边界包络资源]
  RB -.列6任务可能占用.-> B
  SAFE[安全 PLC / 安全回路<br/>急停 / 安全门 / 光栅 / 安全停止] --> PLC
  SAFE -->|安全停止| G
```

*图 1  DPS 现场系统拓扑与安全边界*

| 关键特征 | 设计 |
| --- | --- |
| 机器人区域 | A 固定负责第 1–5 列，B 固定负责第 6–10 列，不能越过。 |
| 并发约束 | 每台机器人最多一个活动任务；A/B 可独立并行。 |
| 垛位 | 每列默认两个，共 20 个，可配置扩展；同一托盘周期不混垛。 |
| 任务合同 | PLC 发起 Requested，DPS 响应，RequestId 幂等，Completed 后才推进箱位。 |
| 坐标 | DPS 下发纸箱底面中心 X/Y、底面高度 Z、绕 Z 轴 R。 |
| 恢复 | SQLite 业务事实与 PLC 当前状态对账；冲突进入 Recovery。 |

# 2. 架构驱动与约束

- 至少保存 500 款产品和多个版本化配方；托盘为 1400×1200 mm，最大有效码垛高度 2400 mm。
- 扫码器连接 PLC，当前只返回产品型号，不提供唯一纸箱条码；RequestId 必须由 PLC 单独生成。
- 同一龙门两套机器人不能越过；第 5/6 列边界是否可并行由机械包络配置。
- 系统运行于约 2000 元级 Windows 一体机，采用纯 WPF 2D，不使用 3D、WebView2 或 Web 前端。
- 一体机需要同时作为整线 HMI，不只是码垛任务看板。

## 2.1 质量属性场景

| 场景 | 架构响应 | 验收 |
| --- | --- | --- |
| PLC 重复发送同一 RequestId | 返回相同业务结果，不新建任务、不推进第二个箱位。 | Simulator 与真实 PLC 合同测试。 |
| Completed 已落库但 ACK 写失败 | 重启或后续周期只重试 ACK，不重复加箱。 | 故障注入与数据库断言。 |
| 机器人故障占用相邻列 | 锁定占用列和边界资源，另一机器人只在安全区域继续。 | 机械包络 + PLC 状态 + FAT。 |
| DPS 断线 | PLC 不接受新任务或进入经评估的安全保持；安全功能不依赖 WPF。 | PLC 联锁和 SAT。 |
| 强制换板 | 停止向垛位派新任务，安全收尾后结束托盘周期。 | 流程和审计测试。 |

# 3. 系统上下文与物理拓扑

扫码器把产品型号交给 PLC。PLC 控制输送、抓取位、机器人和普通 I/O，并通过 OPC UA 与 DPS 交换请求、响应、状态、报警和控制命令。安全 PLC/回路独立于 DPS。

| 外部对象 | 接口/职责 |
| --- | --- |
| 西门子 PLC | OPC UA Server；发起任务请求，执行普通设备控制和状态保持。 |
| 机器人 A/B 控制器 | 接收 PLC 运动命令，执行轨迹、抓取和放置。 |
| 扫码器 | 向 PLC 返回产品型号；当前无唯一箱码去重。 |
| 安全系统 | 急停、安全门、光栅、人员保护、驱动安全和经风险评估的安全额定停止。 |
| 操作员/维护/工程师 | 生产、换板、报警、手动、配方、标定、诊断和升级。 |

# 4. 逻辑组件架构

```mermaid
flowchart TB
  HOST[DPS.App<br/>WPF 宿主 / DWF 组合根] --> UI[DPS.Presentation.Wpf]
  HOST --> APP[DPS.Application]
  HOST --> INF[DPS.Infrastructure]
  HOST --> DWF[DWF Platform]
  UI -->|命令 / 查询| APP
  APP --> DOM[DPS.Domain]
  APP --> C[DPS.Application Contracts]
  INF -.实现.-> C
  UI --> DWF
  APP --> DWF
  INF --> DWF
  INF <-->|OPC UA| PLC[Siemens PLC OPC UA Server]
  INF <-->|事务 / 查询| DB[(SQLite / 文件资产)]
  PLC <-->|运动与状态| RC[机器人控制器<br/>不与 DPS 直接握手]
```

*图 2  DPS 逻辑组件、DWF 依赖和外部基础设施*

| 项目 | 职责 |
| --- | --- |
| DPS.Domain | 产品、配方、层型、箱位、垛位、任务、机器人、互斥资源、坐标和状态机。 |
| DPS.Application | 任务请求处理、垛位选择、规划、权限、事务、恢复和命令查询。 |
| DPS.Infrastructure | SQLite 仓储与迁移、OPC UA Gateway、Simulator、报警/I/O 映射。 |
| DPS.Presentation.Wpf | 生产总览、设备控制、垛位、配方、手动、报警和诊断。 |
| DPS.App | WPF 宿主、DWF 组合根、配置、启动与生命周期。 |

# 5. 主业务流程

```mermaid
flowchart TB
  R[PLC Requested<br/>RequestId + ProductCode] --> I{幂等 / 字段 / 状态合同校验}
  I -->|首次有效请求| P[读取已发布配方<br/>选择垛位与下一箱位<br/>校验几何 / 高度 / 产品一致性]
  I -->|同 RequestId 已规划| RESP[重发相同响应]
  I -->|参数冲突 / 非法状态| REC[Recovery]
  P -->|业务条件不满足| BR[业务拒绝<br/>明确 ResultCode，不进入 Recovery]
  P --> RS[机器人区域与任务级避让<br/>原子预占目标列 / 邻列 / 抓取位 / 边界]
  RS -->|资源不可用| BR
  RS --> X[计算纸箱目标世界位姿 X/Y/Z/R]
  X --> TXA[事务 A<br/>Inbox + Task + Journal + Checkpoint + Response Outbox]
  TXA --> RESP[先写 RequestId + 参数<br/>最后写 ResponseReady]
  RESP --> EX[PLC Accepted → Executing<br/>机器人完成放置 → PLC Completed]
  EX --> TXB[事务 B<br/>Task Completed + 推进箱位/托盘 + Ack Outbox]
  TXB --> ACK[DPS CompletionAck<br/>PLC 清理信号并回 Idle]
```

*图 3  自动码垛主业务流程与异常分支*

## 5.1 正常路径

1. PLC 在对应抓取工位生成唯一 RequestId 和产品型号。
2. DPS 幂等接收，读取已发布配方并选择该产品的活动垛位或空垛位。
3. 系统获取下一层/箱位，校验产品一致性、托盘边界、累计高度和站点状态。
4. 根据固定机器人区域、活动任务、抓取位、故障占列和 5/6 边界互斥做资源许可。
5. 计算最终纸箱目标 XYZR；事务 A 同时提交 Inbox、任务快照、Journal、Checkpoint 和响应 Outbox。
6. Outbox 先写 ResponseRequestId 与全部参数，最后写 ResponseReady 提交状态。
7. PLC 校验匹配响应，依次进入 Accepted、Executing；机器人控制器向 PLC 报告动作完成后，PLC 发布 Completed。
8. DPS 在事务 B 中一次性提交任务完成、箱位/托盘推进、Journal 和 Ack Outbox；事务成功后才写 CompletionAck，PLC 清理信号并回 Idle。

## 5.2 强制换板

强制换板由有权限用户发起并二次确认。DPS 立即阻止该垛位新任务，等待已接受任务完成或按 PLC 工艺安全收尾，结束当前托盘周期，提示换板；新托盘到位后创建新周期，旧任务不得计入新托盘。

# 6. 领域模型与配方结构

```mermaid
flowchart TB
  P[Product<br/>1 个产品可有多个配方版本] -->|1:N| R[PalletizingRecipeVersion<br/>Draft → Reviewed → Published → Retired]
  R -->|1:1 或 N 个候选方案| S[StackPattern]
  S -->|1:N，有序| LI[LayerInstance<br/>层号 + LayerPattern 引用 + 层间旋转/偏移]
  LI -->|N:1 引用| L[LayerPattern<br/>可复用的一层布局]
  L -->|1:M| SL[PlacementSlot<br/>局部 OffsetX/Y/Z/R + 放置顺序]
  R -.发布后不可原地修改，只能新建版本.-> B[生产任务绑定 Published RecipeVersion]
```

*图 4  产品、配方、垛型、层型与箱位层级*

| 聚合/实体 | 关键字段与规则 |
| --- | --- |
| Product | 编码、名称、纸箱长宽高、单重、启用状态。 |
| PalletizingRecipeVersion | 托盘、边距、间隙、最大层数/高度、允许旋转、版本和发布状态。 |
| StackPattern | 从第一层到最后一层的层型序列。 |
| LayerPattern | 一层内纸箱布局、支撑和交替关系。 |
| PlacementSlot | Layer、Slot、OffsetX/Y/Z、R、放置顺序。 |
| PalletStation | 列、机器人、世界坐标、标定、产品、托盘周期、状态。 |
| PalletizingTask | RequestId、机器人、产品、配方版本、垛位、层箱位、目标 XYZR、状态。 |

## 6.1 几何规则

- 纸箱不得越过 1400×1200 mm 托盘有效边界，层内矩形不得重叠。
- 累计高度不得超过 2400 mm；Z=0 推荐为托盘承载上表面。
- 允许 0°、90°、-90°、180° 等离散方向，R 标准化为 [-180°,180°)。
- 候选算法可生成多种布局，但必须由工程师审核和发布；生产运行不临时重新求解整垛。

# 7. PLC OPC UA 握手

```mermaid
sequenceDiagram
  autonumber
  participant PLC as PLC / OPC UA Server
  participant DPS
  participant DB as SQLite
  participant RC as 机器人控制器
  Note over PLC: 初始状态 Idle
  PLC->>DPS: Requested(RequestId, ProductCode)
  DPS->>DB: 事务 A：Inbox + Task + Journal + Checkpoint + Response Outbox
  DB-->>DPS: COMMIT OK
  DPS->>DPS: 配方 / 垛位 / 资源许可 / XYZR
  DPS->>PLC: 写 ResponseRequestId + X/Y/Z/R + ResultCode
  DPS->>PLC: 最后写 ResponseReady = true
  PLC-->>DPS: Accepted(RequestId)
  PLC->>RC: 下发普通运动执行
  PLC-->>DPS: Executing(RequestId)
  RC-->>PLC: 运动与放置完成
  PLC-->>DPS: Completed(RequestId)
  DPS->>DB: 事务 B：完成任务 + 推进箱位/托盘 + Ack Outbox
  DB-->>DPS: COMMIT OK
  DPS->>PLC: CompletionAckRequestId + CompletionAck = true
  PLC-->>DPS: 清理任务信号，State = Idle
```

*图 5  单机器人 PLC-DPS-数据库-控制器握手时序与两次事务边界*

```mermaid
stateDiagram-v2
  Idle --> Requested: PLC 写 RequestId + ProductCode
  Requested --> ResponseReady: 首次有效请求，事务 A Commit 后提交参数
  ResponseReady --> Accepted: PLC 校验 RequestId / ResultCode
  Accepted --> Executing: 开始动作
  Executing --> Completed: 运动与放置完成
  Completed --> CompletionAcknowledged: 事务 B Commit 后 ACK
  CompletionAcknowledged --> Idle: PLC 清理信号
  Requested --> Requested: 重复 RequestId，返回相同响应
  Completed --> Completed: ACK 失败，只重试 ACK
  Requested --> Recovery: 参数冲突
  ResponseReady --> Recovery: RequestId 不匹配
  Executing --> Recovery: 非法状态 / 倒退
  Completed --> Recovery: 本地事实冲突
  Recovery --> Idle: Recovery Authority 对账完成，双方清理
```

*图 6  单机器人握手状态机、幂等重试与 Recovery 出口*

## 7.1 每机器人独立接口域

| 域 | 最少字段 |
| --- | --- |
| Request | State、RequestId、ProductCode、PickStation、Timestamp/Sequence。 |
| Response | State、RequestId、Accepted、ResultCode、Station、Layer、Slot、X、Y、Z、R。 |
| Execution | RequestId、Accepted、Executing、Completed、FaultCode。 |
| Acknowledgement | CompletionAckRequestId/State。 |
| Robot Status | Mode、Ready、Busy、Faulted、Parked、OccupiedColumns、Position/Envelope。 |

## 7.2 提交与幂等规则

- 同一 RequestId 只能产生一个规划结果；产品型号不能作为唯一键。
- DPS 先写所有参数节点，最后写 Response.State；PLC 只在提交状态到达后读取快照。
- PLC 未收到匹配 RequestId 的响应不得执行；DPS 未收到 Completed 不得推进数量。
- Completed 已提交后 ACK 失败，只重试 ACK，不再次修改业务状态。
- NodeId、数据类型、字节序、单位、质量码、超时、错误码和证书必须形成冻结合同。

# 8. 双机器人调度与避让

```mermaid
flowchart TB
  subgraph A[Robot A 固定区域]
    PA[抓取工位 A] --> RA[Robot A<br/>最多 1 个活动任务]
    RA --> A1[列 1]
    RA --> A2[列 2]
    RA --> A3[列 3]
    RA --> A4[列 4]
    RA --> A5[列 5]
  end
  B[第 5/6 列边界包络资源<br/>列5与列6任务按机械包络互斥]
  subgraph C[Robot B 固定区域]
    PB[抓取工位 B] --> RB[Robot B<br/>最多 1 个活动任务]
    RB --> B6[列 6]
    RB --> B7[列 7]
    RB --> B8[列 8]
    RB --> B9[列 9]
    RB --> B10[列 10]
  end
  A5 -.可能预占.-> B
  B6 -.可能预占.-> B
```

*图 7  A/B 固定区域、抓取位和第 5/6 列边界包络资源*

| 资源/约束 | 规则 |
| --- | --- |
| Robot A | 只规划第 1–5 列；最多一个活动任务。 |
| Robot B | 只规划第 6–10 列；最多一个活动任务。 |
| 抓取工位 | A/B 各自独立，位置和可用状态可配置。 |
| 目标垛位 | 任务期间预占；同一垛位不并发。 |
| 安全邻列 | 按机械包络预占相邻列；不能仅检查目标列。 |
| 边界资源 | A 去第 5 列、B 去第 6 列按配置互斥。 |
| 故障占列 | PLC 返回占用列；故障机器人可占一列或相邻两列。 |
| 跨区接管 | 默认禁止，除非机械可达性、标定和安全验证完成。 |

## 8.1 资源许可顺序

```text
检查 Runtime/模式 → 机器人空闲 → 抓取工位可用
→ 垛位可用且产品一致 → 目标列与安全邻列可用
→ 边界互斥资源可用 → 原子预占 → 规划与响应
```

# 9. 坐标与位姿

```mermaid
flowchart TB
  R[已发布配方版本] --> S[当前 Layer / Slot<br/>局部位姿 T_slot（相对托盘）]
  ST[垛位世界基准 T_station<br/>托盘承载面为局部 Z=0] --> W[纸箱目标世界位姿 T_world_box<br/>底面中心 X/Y、底面高度 Z、R]
  CAL[垛位世界标定修正 T_station_cal<br/>不等同机器人本地偏移] --> W
  S --> W
  W --> PLC[PLC / 机器人控制器<br/>T_robot_world⁻¹ × T_world_box]
  PLC --> TCP[机器人本地目标 / 抓手 TCP<br/>接近、释放补偿与轨迹]
  O[机器人专用标定覆盖<br/>仅在 PLC 不统一转换时启用] -.-> PLC
```

*图 8  层型局部箱位到纸箱世界位姿，再由 PLC/控制器转换到机器人坐标*

| 参数 | 定义 |
| --- | --- |
| X/Y | 纸箱最终放置位置的底面中心。 |
| Z | 纸箱底面目标高度；托盘上表面为局部 Z=0。 |
| R | 绕垂直 Z 轴平面旋转，标准化到 [-180°,180°)。 |
| 世界坐标 | 所有垛位和抓取位在统一设备地图中表达。 |
| 标定修正 | DPS 只使用垛位世界基准及其世界标定修正；机器人本地标定不直接叠加到纸箱世界位姿。 |
| PLC/控制器职责 | 世界到机器人本地转换、抓手 TCP、接近/释放补偿和轨迹。 |

```text
T_world_box = T_world_station ⊕ T_station_calibration ⊕ T_slot_local
R_world_box = NormalizeTo[-180°,180°)(StationR + StationCalibrationR + SlotLocalR)
T_robot_box / T_robot_tcp 由 PLC 或机器人控制器使用机器人标定与工具参数换算
```

# 10. 垛位运行状态与托盘周期

```mermaid
stateDiagram-v2
  Disabled --> Available: 启用 + 配置有效
  Available --> Disabled: 禁用
  Available --> Reserved: 原子预占
  Reserved --> Available: 任务完成 / 取消并释放
  Available --> Locked: 授权锁定
  Reserved --> Locked: 停止新任务并等待收尾
  Available --> Faulted: 异常条件
  Reserved --> Faulted: 运行异常
  Available --> Blocked: 占列 / 边界冲突
  Reserved --> Blocked: 运行期间外部阻断
  Locked --> Available: 授权解锁 + 重新校验
  Faulted --> Available: 维修完成 + 对账 / 标定通过
  Blocked --> Available: PLC 清除占用 + 重新评估
```

*图 9  垛位运行状态机：配置、预占、维护、故障与边界阻断*

垛位运行状态只描述“该物理垛位当前是否可以接受或持有任务”，不得用来表达产品绑定、箱数和换板进度。

```mermaid
stateDiagram-v2
  NoPallet --> Ready: 托盘到位 + 传感 / 人工确认
  Ready --> Bound: 绑定 Product + Published RecipeVersion
  Bound --> Active: 首个任务可分配
  Active --> Active: Completed 后推进箱位
  Active --> Full: 达到目标箱数 / 层数
  Active --> Draining: 授权强制换板，停止新任务
  Full --> AwaitingPalletChange: 满垛
  Draining --> AwaitingPalletChange: 已接受任务完成 / 安全取消
  AwaitingPalletChange --> ChangingPallet: 确认开始换板
  ChangingPallet --> NoPallet: 旧托盘移走
  ChangingPallet --> Ready: 新托盘到位并创建新 CycleId
```

*图 10  托盘周期状态机：产品/配方绑定、箱位推进、满垛与强制换板*

- **垛位运行状态**与**托盘周期状态**是两个独立但有关联的状态机：前者控制资源可用性，后者记录产品、配方、箱位和换板进度。
- 同一活动托盘周期只允许一种产品和一个已发布配方版本；Locked、Faulted 或 Blocked 不得自动清空产品绑定、完成数量或 CycleId。
- 满垛或强制换板使托盘周期进入等待换板流程；维护锁定和设备故障只改变垛位运行许可，托盘周期保留以供恢复对账。
- 换板前必须处理已接受任务；新托盘到位后创建新的 CycleId，旧任务不得计入新周期。

# 11. 持久化与事务

| 事务场景 | 同一事务内容 |
| --- | --- |
| 接收 PLC 请求 | Inbox、Task、选定垛位/箱位快照、Journal、Response Outbox。 |
| PLC Completed | Task 完成、垛位计数/下一箱位、托盘状态、Journal、Ack Outbox。 |
| 强制换板 | 站点门禁、托盘周期结束、审计、PLC 命令 Outbox。 |
| 恢复处理 | 对账结果、Checkpoint、重试/人工恢复状态和审计。 |

Channel 只用于唤醒任务 Worker。任务事实由 SQLite 和 PLC 当前状态共同决定；ViewModel 不持有 DbContext，不直接写任务状态。

# 12. 恢复与对账

```mermaid
flowchart TB
  S[DPS 启动 / 检测异常退出] --> L[加载每机器人未完成 Task / Inbox / Outbox / Checkpoint]
  L --> P[读取 PLC A/B<br/>RequestId + State + Response/Ack 标志]
  P --> M{按 RobotId + RequestId + 状态矩阵对账}
  M -->|Local=None, PLC=Idle| I[正常]
  M -->|本地已提交响应, PLC=Requested| R[重发同一 Response]
  M -->|本地 Active, PLC=Accepted/Executing| W[保持任务并等待]
  M -->|本地 Completed, PLC=Completed| A[只重试 CompletionAck]
  M -->|本地 Active, PLC=Completed 且一致| F[执行事务 B 后 ACK]
  M -->|RequestId 不同 / 非法倒退 / 数据缺失| REC[进入 Recovery，禁止新任务]
  REC --> AUTH[授权人工对账<br/>保留证据 / 选择可信事实 / 双方清理]
  I --> E[重新评估全部条件<br/>Ready 或 Degraded]
  R --> E
  W --> E
  A --> E
  F --> E
  AUTH --> E
```

*图 11  异常启动后的本地任务与 PLC 状态对账矩阵流程*

| 对账情形 | 处理 |
| --- | --- |
| 本地无任务，PLC Idle | 正常，无需处理。 |
| 本地任务已响应，PLC 仍 Requested | 安全重发相同响应。 |
| 本地执行中，PLC Accepted/Executing | 保持任务，等待状态进展。 |
| 本地已完成，PLC Completed 未收到 ACK | 只重试 CompletionAck。 |
| 本地与 PLC RequestId 不同 | 进入 Recovery，禁止新任务，要求人工确认。 |
| PLC 状态倒退或非法 | 记录合同故障，进入 Recovery/Faulted。 |

## 12.1 恢复原则

- 不能根据内存事件猜测状态；重启必须读取 SQLite 和 PLC。
- 高严重度 Recovery 条件不能被设备恢复或普通健康探针覆盖。
- 任何人工恢复动作都需要权限、原因、前后状态和操作者审计。

# 13. HMI 架构

| 页面/区域 | 核心内容 |
| --- | --- |
| 生产总览 | 10 列二维布局、20+ 垛位、A/B 机器人、抓取位、输送设备、当前任务和报警。 |
| 设备控制 | 整线自动启动、暂停、停止、复位、模式和普通设备命令。 |
| 垛位监控 | 产品绑定、层/箱位、数量、满垛、强制换板、锁定和标定。 |
| 配方工程 | 产品、纸箱、托盘、层型、垛型、几何校验、预览、版本和发布。 |
| 手动维护 | 机器人回零/停车、抓手/真空、输送点动、I/O；权限与 KeepAlive。 |
| 报警诊断 | PLC 报警、确认/复位、历史、OPC UA、Node 质量、数据库和恢复状态。 |
| 系统管理 | 用户、角色、审计、配置、备份、证书和更新。 |

## 13.1 交互规则

- 1920×1080 触摸优先，不使用整体 Viewbox 缩放；重要触摸目标约 44–48 px。
- 危险操作显示影响对象、当前状态和结果，要求二次确认；关键手动动作再认证。
- 点动采用按下开始、周期 KeepAlive、松开停止；PLC 在 KeepAlive 丢失后自动停止。
- 全局状态栏持续显示 PLC、机器人、数据库、报警、运行模式和版本。

# 14. 安全与权限边界

```mermaid
flowchart TB
  subgraph DPS[DPS / DWF：上层业务与可恢复控制（非安全系统）]
    P[配方 / 垛位 / 调度 / 纸箱目标 XYZR]
    R[任务级资源预占<br/>目标列 / 邻列 / 抓取位 / 5-6 边界]
    H[HMI / 权限 / 审计 / 诊断]
  end
  subgraph PLC[PLC / 机器人控制器：实时工艺控制]
    M[运动执行 / 世界到本地 / TCP / 轨迹]
    I[普通工艺互锁<br/>位置包络 / 通信超时 / 顺序控制]
  end
  subgraph SAFE[安全 PLC / 安全回路：功能安全]
    E[急停 / 安全门 / 光栅 / 人员进入保护]
    S[安全停止 / STO / SS1 等<br/>按风险评估和安全等级实现]
    C[安全等级防碰撞（如适用）<br/>仅在经过认证设计时声明]
  end
  P -->|目标位姿 / 普通命令| M
  R -->|上层许可与资源约束| I
  H -->|普通操作命令| I
  I --> M
  E --> S
  C -.项目具备时.-> S
  S -->|硬件 / 安全总线强制| M
  R -.不能替代.-> E
  H -.不能替代.-> S
```

*图 12  DPS 上层许可、PLC 工艺互锁与安全额定功能的责任分界*

| 角色 | 关键权限示例 |
| --- | --- |
| Operator | Production.Start/Pause、Alarm.Acknowledge、Pallet.Change。 |
| LineLeader | Station.Manage、Task.Resolve、Production.Report。 |
| Maintenance | Device.ManualControl、Robot.Home/Park、Alarm.Reset。 |
| Engineer | Recipe.Edit/Publish、Station.Calibrate、Interface.Configure。 |
| Administrator | User.Manage、System.Configure/Update、Backup.Restore。 |
| Auditor | Audit.Read、Diagnostics.Export，只读。 |

UI 按钮隐藏不等于授权。Application Handler 必须 Demand 权限；手动、复位、配方发布、标定、升级和人工恢复均需完整审计。

# 15. 部署与网络

| 项目 | 要求 |
| --- | --- |
| 终端 | Windows 10/11 x64，N100/N95 或同级四核，8 GB RAM，128/256 GB SSD，千兆网口。 |
| 应用 | DWF Launcher + 不可变 DPS Release + Updater；数据位于受 ACL 保护的 ProgramData。 |
| 网络 | 控制网络优先有线；上位机与 PLC 路由、VLAN、交换机和广播策略由现场网络设计。 |
| OPC UA | 安全端点、证书互信、固定 ApplicationUri、生产禁用自动信任。 |
| 时间 | PLC 与 Windows 时间同步策略明确；RequestId 不依赖仅本地时间唯一。 |
| 电源 | 推荐 UPS；突然断电与自动启动需要现场验证。 |

# 16. 性能与容量

| 指标 | 目标 | 说明 |
| --- | --- | --- |
| 产品容量 | ≥ 500 | 支持多版本配方与查询。 |
| 垛位 | ≥ 20，可扩展 | 默认每列两个。 |
| 最近/最远码垛节拍 | ≤10 s / ≤30 s 每箱 | 整机综合，软件规划不得成为瓶颈。 |
| 任务规划响应 | 目标 P95 ≤100 ms（不含 PLC/机械执行） | 目标硬件与真实数据验证。 |
| 2D 刷新 | 100–250 ms | 采用状态合并与节流。 |
| 异常恢复 | ≤30 s 进入明确状态 | 不保证机械任务在 30 s 内结束。 |
| 连续运行 | ≥72 h | 无崩溃、无持续内存或日志失控。 |

# 17. 测试、FAT 与 SAT

| 阶段 | 必测内容 |
| --- | --- |
| 软件 CI | Windows Restore/Build/Test/Publish、Warning 0、NuGet Audit、签名和 WPF Smoke。 |
| 合同测试 | A/B NodeId、类型、状态机、参数提交顺序、超时、错误码、质量码和证书。 |
| 故障注入 | 断网、PLC 重启、订阅丢失、强杀、Windows 重启、磁盘满、SQLite busy、ACK 失败。 |
| FAT | 500 产品、20 垛位、A/B 并行、边界互斥、故障占列、换板、配方、报警和升级回滚。 |
| SAT | 真实布局、坐标标定、机械包络、节拍、UPS、网络、安全联锁、培训和交付资料。 |

> **安全验收：** 急停、安全门、光栅、人员保护、驱动安全和安全额定防护、停止功能及必要的防碰撞措施必须按机械风险评估和安全功能设计独立验收；不得以 DPS 页面测试替代。

# 18. 风险与待冻结接口

| 待确认/风险 | 责任方 | 关闭条件 |
| --- | --- | --- |
| 真实 PLC CPU、OPC UA Server 能力和证书策略 | PLC/客户 IT | 接口合同和证书互信测试完成。 |
| 全部 NodeId、类型、单位、质量码和写权限 | PLC + DPS | 合同表签署，Simulator 与 PLC 一致。 |
| 5/6 列及相邻列机械包络 | 机械 + PLC | 包络表、占用列状态和联锁 FAT。 |
| 世界坐标到机器人本地转换责任 | PLC/机器人 + DPS | 标定方案、单位、原点和旋转方向冻结。 |
| 抓取位、停车位和故障占列 | 机械 + PLC | 现场坐标和状态信号冻结。 |
| 产品 A–L 实际可行层型 | 工艺 + 机械 | 真实纸箱、抓手和托盘试码确认。 |
| 一体机工业环境适应性 | 采购 + 客户 | 温度、粉尘、电磁、电源和长稳通过。 |

# 19. 需求追踪

| PRD 能力域 | 架构章节 | 主要测试 |
| --- | --- | --- |
| 产品/配方/垛型 | 第 6、9 章 | 几何、版本、发布和真实试码。 |
| 垛位/托盘周期 | 第 5、10、11 章 | 状态机、换板和事务测试。 |
| PLC 任务握手 | 第 7、11、12 章 | 合同、幂等、ACK 和恢复测试。 |
| 双机器人避让 | 第 8 章 | 资源预占、边界、故障占列和 FAT。 |
| 集成 HMI | 第 13、14 章 | 触摸、权限、点动 KeepAlive 和操作员任务。 |
| 升级/运维 | DWF SAD 第 14–16 章 | 签名、回滚、诊断和现场恢复。 |

# 20. 附录

## 20.1 包装数据基线

| 型号 | 长 | 宽 | 高 | 层数 | 每层 | 总数 | 单重 kg |
| --- | --- | --- | --- | --- | --- | --- | --- |
| A | 550 | 410 | 380 | 5 | 6 | 30 | 21.39 |
| B | 420 | 285 | 330 | 6 | 9 | 54 | 17.5 |
| C | 523 | 275 | 315 | 6 | 10 | 60 | 29 |
| D | 540 | 360 | 465 | 4 | 7 | 28 | 19.825 |
| E | 540 | 360 | 425 | 5 | 7 | 35 | 21.96 |
| F | 693 | 455 | 525 | 4 | 5 | 20 | 26.57 |
| G | 693 | 455 | 425 | 5 | 5 | 25 | 13.375 |
| H | 500 | 240 | 210 | 10 | 12 | 120 | 23 |
| I | 615 | 375 | 520 | 4 | 6 | 24 | 15.175 |
| J | 450 | 370 | 455 | 4 | 9 | 36 | 12.11 |
| K | 693 | 455 | 455 | 4 | 5 | 20 | 19.27 |
| L | 693 | 455 | 500 | 4 | 5 | 20 | 18.334 |

上述每层数量必须通过 1400×1200 mm 托盘、间隙、边距、抓手可达性、支撑和实际放置顺序验证。

## 20.2 架构交付物

- 本 SAD 的 Markdown 与 Word 版本。
- 所有图的 Mermaid、Graphviz DOT 和高分辨率 PNG。
- DPS PRD、DWF SAD、DWF PRD 及跨文档追踪矩阵。
- 后续需要补充正式 OPC UA 接口控制文档（ICD）和 FAT/SAT 记录。
