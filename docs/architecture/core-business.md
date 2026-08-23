---
documentId: DPS-ARCH-CORE-BUSINESS
title: DPS 核心业务流程与系统架构
version: 2.1.1
status: Active
canonical: true
---

# DPS 核心业务流程与系统架构

**文档版本：** v2.1.1  
**文档状态：** 正式发布版 · 评审通过  
**适用对象：** 项目/公司领导、PLC 工程师、DPS 软件研发、机械/机器人/电气相关人员、测试与交付人员  
**正式技术路线：** Windows · .NET 10 · ASP.NET Core Windows Service · Vue 3 · TypeScript · Vite · SQLite WAL · SignalR · Edge Kiosk  
**现场通信：** PLC ↔ DPS：OPC UA；CAM-01 / CAM-02 / SCALE-01 ↔ DPS：TCP  
**编制日期：** 2026-08-15  
**责任组织：** Domec Industrial / 多麦智能制造  

> **文档定位**：本文档已经开发团队和项目领导评审通过，作为 DPS 核心业务流程、PLC/DPS 责任边界、取箱/放箱握手、托盘工位模型、整体系统架构及后续接口详细设计的正式基线。正式身份规则采用 `BoxFlowId = Barcode`，二维码由字母和数字组成，DPS 不额外生成第二套单箱业务编号。
>
> **正式基线范围**：完整定义 DPS 二维码采集、称重/NG、S2 分层、抓取点取箱任务、码垛放箱任务、托盘工位、强制清托盘、任务取消/重置、故障恢复、重启对账以及 PLC ↔ DPS 握手协议；同时定义与上述业务流程匹配的整体软件架构、数据模型、通信、持久化、HMI、安全边界和验证要求。

---

# 文档控制

| 项目 | 内容 |
| --- | --- |
| 产品 | DPS · Domec Palletizing System · 多麦智能码垛系统 |
| 文档用途 | 核心业务流程与系统架构正式基线、PLC-DPS ICD 设计输入、详细设计、开发实施、FAT/SAT 验证输入 |
| 当前状态 | 开发团队与项目领导评审通过，作为正式实施与接口详细设计基线 |
| 主要来源 | DPS PRD v2.0.1、DPS SAD v2.0.1、当前原型及本轮现场流程确认 |
| 语言 | 简体中文；仅保留必要的技术专有名词和字段英文名 |
| 安全边界 | DPS 不替代 PLC、安全 PLC、机器人控制器及硬接线安全回路 |
| 现场参数 | NodeId、数据类型、Barcode 长度、错误码、超时、机械包络、安全参数等未签字项均保持 TBC |

## 修订记录

| 版本 | 日期 | 状态 | 主要变化 |
| --- | --- | --- | --- |
| v2.0.1 | 2026-08-13 | PRD/SAD 增量修订 | S1 修正为二维码相机工位和称重工位两个独立物理工位。 |
| v2.0.2 | 2026-08-14 | 方案初审稿 | 调整为跨部门初审语气，取消“已确认/已冻结”等不准确表述。 |
| v2.0.3 | 2026-08-14 | 方案初审稿 | 扩充 DPS 全业务流程，但最终码垛仍需进一步拆分。 |
| v2.1.0-DRAFT | 2026-08-14 | 方案初审稿 | 最终码垛重构为“抓取点取箱任务 + 码垛放箱任务”两阶段；两阶段分别握手；S2 二维码回传 PLC 并在抓取点再次提供给 DPS；Robot1 固定上层/第2层区域，Robot2 固定下层/第1层区域；统一托盘工位编号；补充强制清托、取消、重置、反向操作、核心业务字段和恢复矩阵。 |
| **v2.1.1** | **2026-08-15** | **正式发布版** | 开发团队与项目领导评审通过；正式采用二维码作为 `BoxFlowId`：`BoxFlowId = Barcode`；二维码由字母和数字组成；不再额外生成独立的单箱内部 ID，并将本文件确立为核心业务流程与整体架构正式基线。 |

## 文档标记

- **【正式基线】**：已经评审通过并纳入本版本实施范围的业务规则、架构原则和核心接口语义。
- **【实现建议】**：不改变正式业务语义的工程实现建议，可在详细设计阶段优化。
- **【ICD 待冻结】**：业务语义已经确定，但真实 NodeId、数据类型、序列类型、错误码、超时或结构体形式需在 PLC-DPS ICD 中冻结。
- **【机械/机器人参数待冻结】**：业务责任已明确，但坐标、包络、动作参数等依赖机械或机器人详细设计。
- **【TBC】**：尚未取得的现场具体参数，禁止软件团队自行虚构；必须通过对应专业接口文件或签字参数表关闭。

---

# 目录

1. 执行摘要  
2. 系统目标、边界与核心原则  
3. 整线物理拓扑与责任边界  
4. DPS 整体业务域与核心数据对象  
5. 自动生产端到端核心业务流程  
6. 二维码相机工位详细流程  
7. 称重工位与 NG 分流详细流程  
8. S2 二维码识别与上下层分流详细流程  
9. 最终抓取点与取箱任务详细流程  
10. 码垛目标计算与放箱任务详细流程  
11. 托盘工位、清托、换托与托盘周期  
12. 任务取消、任务重置、故障复位与反向操作  
13. PLC ↔ DPS 任务握手与核心业务数据合同  
14. 物料、包装能力与码垛配方业务流程  
15. 系统启动、模式、权限与生产前置检查  
16. 报警、异常、Recovery 与重启对账  
17. 追溯、审计、统计、备份与升级  
18. 整体软件架构  
19. Runtime、并发、SQLite 与 Inbox/Outbox 设计  
20. OPC UA / TCP 通信架构  
21. HMI 信息架构与 PLC 操作入口  
22. 核心状态机  
23. 安全、权限与责任边界  
24. 性能、可靠性与非功能要求  
25. FAT/SAT 与故障注入建议  
26. 后续实施冻结事项与正式评审结论  
附录 A：核心术语  
附录 B：OPC UA 逻辑接口基线  
附录 C：核心业务字段字典  

---

# 1. 执行摘要

DPS 是部署在 Windows 工业一体机上的码垛 WCS/HMI。正式技术路线采用长期运行的 ASP.NET Core Windows Service 承担生产 Runtime、设备通信、业务状态机、持久化、恢复与审计；Vue 3 + Edge Kiosk 只承担本地工业 HMI 显示和用户操作入口。

DPS 的完整生产主线不是单一“扫码后直接码垛”，而是由多个相互独立、可握手、可追溯、可恢复的阶段组成：

```mermaid
flowchart LR
    A[包装/前处理] --> B[二维码相机工位]
    B --> C[称重工位]
    C -->|NG| NG[NG 支路]
    C -->|正常放行| D[S2 二维码识别/上下层分流]
    D -->|上层| U[上层输送线]
    D -->|下层| L[下层输送线]
    U --> P1[上层抓取点]
    L --> P2[下层抓取点]
    P1 --> R1[1号机械手取箱]
    P2 --> R2[2号机械手取箱]
    R1 --> Z2[第2层区域托盘码放]
    R2 --> Z1[第1层区域托盘码放]
```

> **重要拓扑事实**：1号机械手固定负责上层输送线、上层抓取点以及第2层区域托盘；2号机械手固定负责下层输送线、下层抓取点以及第1层区域托盘。这里“第1层区域/第2层区域”表示现场物理区域层级，不等同于配方中的“码垛第1层、第2层”。

最终码垛必须拆成两个业务任务：

1. **抓取点取箱任务**：DPS 在纸箱到达输送线抓取点后向 PLC 下发取箱任务；PLC 返回“任务已接收”；DPS 随即把本地任务状态更新为“执行中”；PLC 最终返回取箱完成、失败或需要重新规划的异常结果。
2. **码垛放箱任务**：DPS 在取箱完成后重新确认目标托盘工位状态，必要时重新计算托盘、层、序号与 XYZR，再向 PLC 下发包含完整码垛业务数据的放箱任务；PLC 返回“任务已接收”，DPS 将任务置为“执行中”；PLC 最终返回放箱完成或失败。只有放箱完成经过 DPS 持久化提交后，托盘工位的码垛进度才允许推进。

S2 工位二维码具有后续身份关联作用：CAM-02 读到的二维码不仅用于 UPPER/LOWER 分层，DPS 还应把二维码连同分层结果返回 PLC；纸箱到达上层/下层抓取点时，PLC 再把当前纸箱二维码提供给 DPS，DPS 根据该二维码恢复本箱业务上下文，然后进入取箱任务。

托盘对外统一使用 **托盘工位编号**（例如 P01、P02）。是否可用于生产由托盘工位状态决定，不再要求 PLC 同时理解“运行托盘编号”。DPS 数据库内部可维护 `PalletCycleId`（托盘周期编号）用于区分同一个工位的多次上托/清托历史，但该内部编号不作为正常 PLC 放箱接口的目标托盘号。

---

# 2. 系统目标、边界与核心原则

## 2.1 目标

1. 建立从二维码采集、称重判定、上下层分流到最终取箱/放箱码垛的完整闭环。
2. 所有 PLC 任务和 HMI 控制命令均具备明确请求、接收确认、完成/失败结果和幂等序列。
3. 任意浏览器刷新、服务重启、网络断开、重复消息和完成回执丢失均不得造成重复抓取、重复码放或重复计数。
4. 所有生产事实均可按二维码、任务序列、托盘工位、机械手、配方版本和时间完整追溯。
5. PLC 保持物理执行权威，DPS 保持业务决策与业务事实权威；双方通过正式接口合同对齐。
6. HMI 同时作为 PLC 无独立 HMI 场景下的主要操作入口，但所有现场动作仍由 PLC 内部流程执行。

## 2.2 非目标

- DPS 不实现急停、安全门、光栅、STO/SS1 等功能安全逻辑。
- DPS 不直接控制伺服插补、机器人运动轨迹或抓手 TCP 接近/退出轨迹。
- Vue 页面不直接连接 PLC、相机、秤或 SQLite。
- 本文档不虚构 NodeId、PLC 数据块地址、厂家 TCP 指令、错误码、机械包络或安全参数。
- 本文档不把“写入成功”解释为“PLC 已接收”，也不把“PLC 已接收”解释为“任务已完成”。

## 2.3 核心原则

1. **PLC 到位驱动业务采集**：CAM-01、CAM-02、SCALE-01 自动业务调用均以 PLC 工位到位事件为前提。
2. **二维码是单箱身份主线**：初期直接采用 `BoxFlowId = Barcode`；二维码由字母和数字组成。各关键工位以该二维码和任务序列建立同箱关联，禁止使用“最近一箱”或时间窗口猜测。
3. **取箱与放箱分离**：最终码垛由两个独立任务组成，两者分别握手、分别完成。
4. **接收确认即进入执行中**：PLC 不需要向 DPS 再返回单独的“执行中”信号；DPS 收到“任务已接收”后自行更新为执行中。
5. **放箱前必须重新确认目标**：取箱期间若托盘被清托、锁定、故障或状态变化，原码垛计划必须作废并重新计算。
6. **托盘工位是外部唯一目标对象**：对 PLC 和 HMI 使用 P01/P02 等工位编号；托盘周期仅为 DPS 内部追溯对象。
7. **反向操作是正式业务流程**：强制清托、取消、重置、故障复位、人工对账均不是“临时按钮”，而是有状态、有权限、有握手、有审计的正式流程。
8. **写成功不等于动作完成**：OPC UA Write 成功只代表通信层写入成功。
9. **Unknown / Recovery 是一等状态**：无法证明最终状态时不猜测，进入恢复对账。
10. **HMI 不是 Runtime**：关闭 Edge/Vue 不得导致生产状态丢失。

---

# 3. 整线物理拓扑与责任边界

## 3.1 当前物理业务拓扑

```mermaid
flowchart TB
    IN[包装/前处理]
    QR1[二维码相机工位<br/>CAM-01]
    SCALE[称重工位<br/>SCALE-01]
    NG[NG 回收/剔除支路]
    S2[S2 分层二维码工位<br/>CAM-02]
    U[上层输送线]
    L[下层输送线]
    P1[上层抓取点]
    P2[下层抓取点]
    R1[1号机械手]
    R2[2号机械手]
    Z2[第2层区域托盘工位]
    Z1[第1层区域托盘工位]

    IN --> QR1 --> SCALE
    SCALE -->|NG| NG
    SCALE -->|正常放行| S2
    S2 -->|UPPER| U --> P1 --> R1 --> Z2
    S2 -->|LOWER| L --> P2 --> R2 --> Z1
```

## 3.2 PLC / DPS / 设备责任矩阵

| 业务对象 | DPS | PLC / 机器人 / 设备 |
| --- | --- | --- |
| 工位到位 | 接收、幂等处理、创建/推进业务事务 | PLC 根据传感器/现场逻辑判断到位并上报 |
| CAM-01 | 到位后 TCP 触发、解析、持久化二维码 | 相机返回原始二维码数据 |
| 称重 | 称重到位后 TCP 读取，校验稳定/质量并判定 | 秤提供重量；PLC 执行正常/NG 物理动作 |
| CAM-02 | S2 到位后触发读码、解析、计算 UPPER/LOWER | PLC 执行上下层分流 |
| S2 二维码交接 | 把 CAM-02 二维码和路由结果返回 PLC | PLC 保存对应纸箱二维码，并在抓取点再次提供给 DPS |
| 抓取点取箱 | 生成取箱任务、记录状态、处理重规划条件 | PLC 接收任务并控制机械手从输送线抓取纸箱 |
| 放箱 | 选择托盘工位、计算层/序号/XYZR、下发完整业务快照 | PLC 接收放箱任务并驱动机器人完成物理码放 |
| 托盘状态 | 业务状态、配方绑定、进度和内部托盘周期 | 在位、清托、换托、现场动作与传感器状态 |
| 强制清托 | HMI 命令入口、权限、审计、业务收尾 | PLC 执行清托内部流程并反馈结果 |
| 取消/重置/复位 | HMI 命令入口、业务门禁、审计 | PLC 执行相应现场状态机 |
| 安全 | 只显示、阻止明显非法业务命令 | PLC/安全 PLC/机器人控制器为最终安全权威 |

## 3.3 事实权威顺序

```mermaid
flowchart TB
    P[物理位置、动作完成、安全状态<br/>PLC / 机器人 / 安全系统权威]
    B[DPS 已提交业务事实<br/>SQLite]
    D[设备测量事实<br/>CAM / SCALE 原始结果]
    H[Vue HMI 显示状态]

    P --> B
    D --> B
    B --> H
```

Vue 页面显示从来不能反向成为生产事实源。

---

# 4. DPS 整体业务域与核心数据对象

## 4.1 业务域

```mermaid
flowchart LR
    M[物料主数据] --> R[码垛配方]
    C[包装能力] --> R
    R --> P[托盘工位运行]
    B[单箱流程] --> Q[二维码/称重/S2]
    Q --> T[取箱任务]
    T --> L[放箱任务]
    P --> L
    L --> TR[追溯/统计]
    A[报警/恢复/审计] --> B
    A --> T
    A --> L
```

## 4.2 核心对象

| 对象 | 作用 | 对 PLC 是否可见 |
| --- | --- | --- |
| Material | 成品物料、包装物料主数据 | 以业务编码作为任务字段可见 |
| RecipeVersion | 已发布码垛配方版本 | 建议在放箱任务中提供版本标识 |
| PalletStation | P01/P02 等固定托盘工位及其当前运行状态 | **是，作为唯一托盘目标编号** |
| PalletCycle | 同一托盘工位一次“上托→生产→清托”的内部周期 | 否，DPS 内部追溯 |
| BoxFlow | 一箱从前端到码放完成的业务链；初期正式规则 `BoxFlowId = Barcode` | PLC 继续通过 Barcode/Seq 参与关联，不额外传输独立 BoxFlowId |
| InspectionTransaction | 二维码/称重/NG 事务 | 部分字段可见 |
| RoutingTransaction | S2 分层事务 | 部分字段可见 |
| PickTask | 抓取点取箱任务 | **是** |
| PlaceTask | 码垛放箱任务 | **是** |
| ControlCommand | 强制清托/取消/重置/复位等控制命令 | **是** |
| TraceRecord | 不可变追溯快照 | 否 |

## 4.3 单箱核心身份

【正式基线】DPS 不额外生成独立的 `BoxFlowId`。**直接使用纸箱二维码作为 `BoxFlowId`，即 `BoxFlowId = Barcode`。** 当前现场二维码由**字母 + 数字**组成，DPS 按字符串原值保存和传递，不对二维码自动做大小写转换或格式重写。

```text
BoxFlowId = Barcode

例如：
Barcode   = AB12CD3456
BoxFlowId = AB12CD3456

同一个纸箱在各阶段均使用同一个 BoxFlowId：
  ├─ CAM-01 读取 Barcode → 建立/更新 BoxFlow
  ├─ 称重工位 PLC 提供 Barcode → 按 BoxFlowId 关联
  ├─ CAM-02 读取 Barcode → 按 BoxFlowId 校验/关联
  ├─ 抓取点 PLC 提供 Barcode → 按 BoxFlowId 恢复业务上下文
  ├─ PickTask 关联 BoxFlowId
  └─ PlaceTask 关联 BoxFlowId
```

`RequestSeq`、`PickTaskSeq`、`PlaceTaskSeq` 等序列继续用于**某一次请求/任务的幂等握手**，不替代单箱身份。PLC 接口仍以 `Barcode` 字段传递二维码即可，**不需要为了 BoxFlowId 再增加一套重复字段**。

当前初期方案以“二维码能够标识当前单箱业务”为前提。同一业务链路中若发现二维码不一致，不允许静默覆盖，应进入身份异常或 Recovery。

---

# 5. 自动生产端到端核心业务流程

> 本章是跨部门评审的主线。各小节步骤从 1 重新编号，不采用全篇连续流水号。

## 5.1 自动生产前置条件

1. DPS Server 已启动并完成数据库、配置、设备连接和未完成事务对账。
2. PLC OPC UA 会话正常，所需逻辑点质量满足要求。
3. CAM-01、CAM-02、SCALE-01 达到当前生产要求的可用状态。
4. 系统处于自动模式，且没有阻断新任务的 Recovery/Faulted 状态。
5. 当前生产使用的物料、包装物料、配方版本、能力参数均有效。
6. 至少存在符合当前机器人服务域的可用托盘工位，或业务策略允许等待托盘工位变为可用。
7. 任何高严重度安全/设备故障均由 PLC 或安全系统阻断现场动作；DPS 不绕过。

## 5.2 二维码相机工位

1. 纸箱到达二维码相机工位。
2. PLC 根据现场传感器确认纸箱到位。
3. PLC 通过 OPC UA 向 DPS 提交二维码工位到位请求及该阶段请求序列。
4. DPS 幂等校验后创建/推进当前箱业务事务。
5. DPS 通过 TCP 触发 CAM-01。
6. CAM-01 返回二维码原始数据和设备结果。
7. DPS 解析二维码、保存原始载荷和业务字段。
8. DPS 将二维码工位结果返回 PLC。
9. PLC 对结果的接收/消费证据如何表达，由 PLC ICD 评审确定。
10. 纸箱继续由输送线进入称重工位。

## 5.3 称重与 NG

1. 纸箱到达称重工位。
2. PLC 确认称重工位到位并向 DPS 提交称重请求。
3. PLC 在称重请求中提供当前待称重纸箱对应的二维码；PLC 内部如何保存、排队和关联二维码由 PLC 方案决定，本文档不规定其内部实现。
4. DPS 校验该二维码与当前业务上下文是否一致。
5. 通过身份校验后，DPS 才通过 TCP 调用 SCALE-01。
6. SCALE-01 返回重量、稳定状态和质量信息。
7. DPS 根据配方/业务规则计算 CONTINUE 或 NG。
8. DPS 将判定结果、原因码和结果序列返回 PLC。
9. PLC 执行正常输送或 NG 物理动作。
10. PLC 返回物理动作完成/失败结果。
11. DPS 提交本阶段最终业务事实并推进单箱流程。

## 5.4 S2 二维码识别与上下层分流

1. 正常放行纸箱到达 S2 工位。
2. PLC 确认到位并向 DPS 提交 S2 请求序列。
3. DPS 触发 CAM-02 读取二维码。
4. CAM-02 返回二维码。
5. DPS 解析物料/业务身份，并计算 UPPER 或 LOWER。
6. DPS 将 **二维码 + UPPER/LOWER 分流结果 + 结果序列 + 原因码** 返回 PLC。
7. PLC 保存该纸箱二维码，并执行上层/下层物理分流。
8. PLC 返回分流动作完成/失败结果。
9. UPPER 纸箱进入上层输送线；LOWER 纸箱进入下层输送线。

## 5.5 上下层输送与机械手固定映射

1. UPPER 纸箱进入上层输送线。
2. 上层输送线把纸箱送到上层抓取点。
3. 上层抓取点只进入 1号机械手业务域。
4. 1号机械手只负责向 **第2层区域托盘工位** 码放。
5. LOWER 纸箱进入下层输送线。
6. 下层输送线把纸箱送到下层抓取点。
7. 下层抓取点只进入 2号机械手业务域。
8. 2号机械手只负责向 **第1层区域托盘工位** 码放。

## 5.6 抓取点到位与身份恢复

1. 纸箱到达对应抓取点。
2. PLC 通过 OPC UA 向 DPS 提交抓取点到位请求。
3. PLC 在请求中再次提供当前纸箱二维码。
4. DPS 根据二维码和抓取点域恢复该箱 `BoxFlow` 上下文。
5. DPS 校验二维码与 S2 阶段保存值一致。
6. DPS 根据抓取点确定机械手：上层抓取点 → 1号机械手；下层抓取点 → 2号机械手。
7. DPS 可在取箱前形成一个候选码垛计划快照，但该计划在真正放箱前必须重新确认，不得假定取箱期间托盘状态不变。

## 5.7 抓取点取箱任务

1. DPS 生成新的取箱任务序列 `PickTaskSeq`。
2. DPS 将取箱任务完整参数写入 PLC，并以提交字段/请求序列作为本次请求生效标志。
3. PLC 校验任务参数和当前现场条件。
4. PLC 返回“任务已接收”或“任务拒绝”。
5. DPS 收到“任务已接收”后，将本地取箱任务状态更新为 **执行中**。
6. PLC 不需要再返回单独的“执行中”信号。
7. PLC 控制对应机械手从 **输送线抓取点** 抓取当前纸箱。
8. PLC 最终返回取箱完成、取箱失败或特殊业务结果。
9. 若 PLC 返回托盘清托、目标托盘状态变化或其他需要重新规划的结果，DPS 将已有候选码垛计划标记为失效。
10. 取箱完成后进入放箱前重新确认与计算。

## 5.8 码垛目标重新确认与计算

1. DPS 读取当前机械手对应区域全部托盘工位的最新状态。
2. 过滤不可用托盘工位：无托盘、禁用、故障、锁定、正在清托、满托、状态未知、物料/配方不匹配等。
3. 根据确定性调度策略选择目标托盘工位。
4. 读取该工位当前绑定的已发布配方版本及码垛进度。
5. 计算当前层号。
6. 根据 LayerRule 选择当前层型。
7. 计算当前层本次码垛序号和整托累计序号。
8. 计算目标托盘工位、目标箱位以及最终 X/Y/Z/R。
9. 形成不可变的“放箱任务业务快照”。
10. 在发送放箱任务前再次校验目标工位状态版本；若状态已变化，则重新执行本小节。

## 5.9 码垛放箱任务

1. DPS 生成新的放箱任务序列 `PlaceTaskSeq`。
2. DPS 将完整放箱业务字段写入 PLC。
3. PLC 校验任务参数、目标托盘工位、机器人/现场条件。
4. PLC 返回“任务已接收”或“任务拒绝”。
5. DPS 收到“任务已接收”后，将本地放箱任务状态更新为 **执行中**。
6. PLC 不需要再返回单独的“执行中”信号。
7. PLC/机器人执行实际码放。
8. PLC 最终返回放箱完成或失败及原因码。
9. 只有收到有效“放箱完成”结果后，DPS 才允许提交本箱码垛完成事实。
10. DPS 在同一数据库事务中更新放箱任务、托盘工位进度、当前层/序号、单箱追溯和必要的完成消费状态。
11. 如 PLC 接口需要独立的“DPS 已消费完成结果”确认，建议使用 Ack 序列，但是否需要及具体形式在 PLC-DPS ICD 中冻结。

## 5.10 满托与下一箱

1. DPS 在放箱完成事务中重新计算当前托盘工位是否达到目标总数/层数。
2. 未满托：工位继续处于可生产状态，等待下一箱。
3. 已满托：工位进入满托/等待清托状态，不再作为新放箱目标。
4. 清托和新托盘到位完成后，DPS 创建新的内部 `PalletCycleId`，但对 PLC 仍使用相同的托盘工位编号。
5. 新周期重新绑定物料/配方/批次等生产上下文。

## 5.11 自动生产主线总图

```mermaid
flowchart TB
    A[二维码工位到位] --> B[CAM-01 读码]
    B --> C[二维码结果返回 PLC]
    C --> D[称重工位到位<br/>PLC 提供当前箱二维码]
    D --> E[SCALE-01 读取]
    E --> F{重量判定}
    F -->|NG| G[PLC 执行 NG]
    F -->|正常| H[S2 到位]
    H --> I[CAM-02 读码]
    I --> J[DPS 返回二维码 + UPPER/LOWER]
    J --> K{分层}
    K -->|上层| U[上层抓取点<br/>1号机械手]
    K -->|下层| L[下层抓取点<br/>2号机械手]
    U --> P[PLC 提供抓取点二维码]
    L --> P
    P --> Q[DPS 下发取箱任务]
    Q --> R[PLC 任务已接收]
    R --> S[DPS 标记取箱执行中]
    S --> T{PLC 取箱结果}
    T -->|失败| X[失败/恢复]
    T -->|需重规划| V[作废旧计划]
    T -->|完成| W[重新确认托盘工位]
    V --> W
    W --> Y[计算层/序号/XYZR]
    Y --> Z[DPS 下发放箱任务]
    Z --> AA[PLC 任务已接收]
    AA --> AB[DPS 标记放箱执行中]
    AB --> AC{PLC 放箱结果}
    AC -->|失败| X
    AC -->|完成| AD[事务提交码垛完成与托盘进度]
    AD --> AE{满托?}
    AE -->|否| AF[等待下一箱]
    AE -->|是| AG[满托/清托流程]
```

---

# 6. 二维码相机工位详细流程

## 6.1 正常流程

1. PLC 判断二维码工位到位。
2. PLC 提供 `QrReqSeq` 或等价请求序列。
3. DPS 对序列进行幂等检查。
4. 首次有效请求创建当前箱 Inspection/BoxFlow 阶段。
5. DPS 生成 CAM-01 读取意图并交给 TCP Worker。
6. CAM-01 返回二维码原始载荷。
7. DPS 校验设备结果、空值、格式和业务解析结果。
8. DPS 持久化原始二维码和解析字段。
9. DPS 返回 PLC：请求关联序列、Barcode、结果序列、成功/失败和原因码。
10. 重复相同请求时返回相同已提交结果，不重复制造第二个箱体事实。

## 6.2 失败流程

1. 相机超时：返回读码超时，不允许使用上一箱 Barcode。
2. 空码/非法码：返回明确失败，不进入正常称重身份链。
3. TCP 断线：事务保持可恢复状态，按策略重试或等待人工处理。
4. 同一 `QrReqSeq` 但请求参数变化：视为合同冲突，进入 Recovery/Faulted。
5. DPS 已获得二维码但 PLC 是否已消费未知：不得盲目重新触发相机；应重发同一已持久化结果或按接口 Ack 对账。

## 6.3 建议状态

```mermaid
stateDiagram-v2
    [*] --> 等待二维码工位到位
    等待二维码工位到位 --> 正在读取二维码: 收到有效到位请求
    正在读取二维码 --> 二维码已获取: CAM-01 成功
    正在读取二维码 --> 二维码读取失败: 超时/设备失败/解析失败
    二维码已获取 --> 等待PLC接收结果: 结果已持久化
    等待PLC接收结果 --> 等待称重工位: 接收证据满足合同
    二维码读取失败 --> 等待人工处理
    等待人工处理 --> 等待二维码工位到位: 复位/重新开始
```

---

# 7. 称重工位与 NG 分流详细流程

## 7.1 正常流程

1. PLC 判断纸箱到达称重工位。
2. PLC 发送 `ScaleReqSeq` 或等价序列，并提供当前待称重纸箱二维码。
3. DPS 依据二维码与前序业务事实做身份匹配。
4. 身份通过后，DPS 生成 SCALE-01 读取意图。
5. SCALE-01 返回实际重量、稳定状态和质量信息。
6. DPS 校验数据新鲜度，禁止使用历史缓存。
7. DPS 根据当前有效重量规则和配方参考重量计算偏差。
8. 得到 CONTINUE 或 NG，并记录规则版本、参考值、实际值和原因码。
9. DPS 把判定返回 PLC。
10. PLC 执行物理正常输送或 NG 剔除。
11. PLC 返回动作完成/失败。
12. DPS 完成本阶段提交。

## 7.2 PLC 内部二维码关联边界

DPS 的接口要求仅是：

> 当称重工位到位时，PLC 应能向 DPS 提供“当前待称重纸箱对应的二维码”。

PLC 内部使用 FIFO、队列、工位缓存、传输序列、状态机或其他机制完成这一关联，由 PLC 工程师设计并在 ICD 中冻结；DPS 文档不使用“二维码与物理纸箱同行”等容易误解的表述，也不替 PLC 规定内部实现。

## 7.3 重量规则

建议至少包含：

- `ReferenceWeightSource`：参考重量来源；
- `ReferenceWeight`：参考重量；
- `ToleranceMode`：绝对值/百分比/上下限；
- `ToleranceUpper` / `ToleranceLower`；
- `ActualWeight`；
- `Stable`；
- `Quality`；
- `RuleVersion`；
- `Decision`：CONTINUE/NG；
- `ReasonCode`。

## 7.4 异常规则

- 二维码不一致 → `BoxIdentityMismatch`，不得正常判定。
- 称重超时 → 明确失败/等待，不默认放行。
- 非稳定 → 不作为有效重量。
- BadQuality / Stale → 不参与判定。
- 找不到唯一重量参考 → `WeightReferenceAmbiguous`。
- PLC 物理动作结果未知 → 进入 Unknown/Recovery，不假设已经 NG 或正常放行。

---

# 8. S2 二维码识别与上下层分流详细流程

## 8.1 S2 业务职责

S2 只决定纸箱进入上层还是下层，不选择最终托盘工位，也不计算最终码垛层、序号或 XYZR。

## 8.2 正常流程

1. PLC 确认 S2 到位并提交 `S2ReqSeq`。
2. DPS 幂等处理请求。
3. DPS 触发 CAM-02。
4. CAM-02 返回二维码。
5. DPS 校验二维码与当前箱业务身份。
6. DPS 根据路由策略计算 UPPER/LOWER。
7. DPS 向 PLC 返回：`Barcode + Route + ResultSeq + ReasonCode`。
8. PLC 保存该二维码并执行物理分层。
9. PLC 返回物理分层完成/失败。
10. DPS 完成 RoutingTransaction。

## 8.3 抓取点二维码回传要求

由于 CAM-02 的二维码需要继续用于抓取点身份确认，因此：

```mermaid
sequenceDiagram
    participant PLC as PLC
    participant DPS as DPS
    participant CAM2 as CAM-02

    PLC->>DPS: S2 到位 + 请求序列
    DPS->>CAM2: 触发读码
    CAM2-->>DPS: 二维码
    DPS->>PLC: 二维码 + UPPER/LOWER + 结果序列
    Note over PLC: PLC 保存该纸箱二维码
    Note over PLC: PLC 执行上层/下层输送
    PLC->>DPS: 抓取点到位 + 当前纸箱二维码
    Note over DPS: 恢复 BoxFlow 并进入取箱任务
```

## 8.4 固定机械手映射

| Route | 输送线 | 抓取点 | 机械手 | 目标托盘区域 |
| --- | --- | --- | --- | --- |
| UPPER | 上层输送线 | 上层抓取点 | **1号机械手** | **第2层区域托盘** |
| LOWER | 下层输送线 | 下层抓取点 | **2号机械手** | **第1层区域托盘** |

该映射在本轮业务讨论中作为明确现场事实使用，后续 PRD/SAD 中不得再沿用“1号负责左侧1～5列、2号负责右侧6～10列”等旧模型。

---

# 9. 最终抓取点与取箱任务详细流程

## 9.1 “取箱”的准确定义

本方案中的“取箱”是：

> 机械手从 **输送线最终抓取点** 抓取纸箱。

不是从托盘取箱，也不是清托盘动作。

## 9.2 抓取点到位

1. 上层或下层抓取点检测到纸箱。
2. PLC 发送抓取点到位请求。
3. PLC 同时提供当前纸箱二维码。
4. DPS 校验抓取点与路由域：上层只能进入 Robot1，下层只能进入 Robot2。
5. DPS 校验二维码与 S2 返回给 PLC 的二维码一致。
6. DPS 恢复物料、配方候选、历史检测结果和 BoxFlow。

## 9.3 取箱任务核心字段

【正式基线】PLC 取箱任务核心字段如下：

| 字段 | 必需性 | 说明 |
| --- | --- | --- |
| `PickTaskSeq` | 必须 | 取箱任务唯一序列/请求号，幂等主键 |
| `CommandType` | 必须 | 固定为 PICK |
| `RobotId` | 必须 | ROBOT-01 / ROBOT-02 或现场等价编号 |
| `PickPointId` | 必须 | 上层抓取点 / 下层抓取点 |
| `Barcode` | 必须 | 当前纸箱二维码 |
| `FinishedMaterialCode` | 必须 | 成品物料型号 |
| `PackagingMaterialCode` | 必须 | 码垛包装物料型号 |
| `RouteDomain` | 建议 | UPPER / LOWER，便于 PLC 校验 |
| `TaskRevision` | 建议 | 任务版本；重新下发时用于诊断 |
| `RequestTimestamp` | 建议 | 追溯字段，不作为唯一键 |

DPS 内部保存 `BoxFlowId`、CorrelationId、配方候选、候选托盘计划等。其中初期 `BoxFlowId` **直接等于当前纸箱 Barcode**，不再额外生成独立 ID；PLC 仍只需按接口传递 Barcode，无需增加重复的 BoxFlowId 字段。

## 9.4 取箱握手

```mermaid
sequenceDiagram
    participant DPS as DPS
    participant PLC as PLC
    participant ROBOT as 对应机械手

    DPS->>PLC: 下发取箱任务参数
    DPS->>PLC: 提交 PickTaskSeq / Request
    PLC-->>DPS: 任务已接收 或 拒绝
    Note over DPS: 收到“已接收”后<br/>DPS 本地状态 = 执行中
    PLC->>ROBOT: 执行抓取点取箱
    ROBOT-->>PLC: 抓取动作结果
    PLC-->>DPS: 取箱完成 / 失败 / 需重新规划
```

## 9.5 不使用 PLC“执行中”信号

DPS 状态转换：

```text
待下发
  ↓
等待 PLC 接收
  ↓  PLC 返回“任务已接收”
执行中
  ↓
已完成 / 失败 / 需重新规划 / 状态未知
```

PLC 不需要额外维护 `Executing` 节点来满足 DPS 的内部状态机。

## 9.6 取箱期间的清托/状态变化

取箱任务执行期间，可能出现目标托盘已经清托、托盘状态变化、目标失效或 PLC 返回其他需要重新规划的结果。

处理原则：

1. PLC 返回明确结果码，例如“目标托盘已清托/目标状态失效/需重新规划”等等；具体编码 TBC。
2. DPS 不把这类结果简单当作“抓取失败”。
3. DPS 将此前形成的候选放箱计划标记失效。
4. 若纸箱已经被机械手成功抓住，则进入“持箱待重新规划”业务状态。
5. DPS 重新读取当前可用托盘工位并计算新目标。
6. 重新生成新的 PlaceTask，不复用旧放箱任务序列。
7. 如果无法找到可用托盘工位，进入受控等待/异常处理，禁止随意放置。

## 9.7 取箱结果候选枚举

建议至少区分：

- `PickCompleted`：抓取成功；
- `PickRejected`：PLC 未接受任务；
- `PickFailed`：抓取执行失败；
- `ReplanRequired`：抓取过程或现场状态导致原码垛计划失效；
- `Cancelled`：任务被有效取消；
- `Unknown`：无法证明最终状态，需要 Recovery。

---

# 10. 码垛目标计算与放箱任务详细流程

## 10.1 放箱前必须重新确认

即使取箱前已经计算过候选托盘，放箱任务生成前仍必须重新校验：

1. 目标托盘工位是否仍有托盘；
2. 是否仍处于可码垛状态；
3. 是否未进入清托/换托；
4. 是否未满托；
5. 是否未锁定/故障；
6. 当前物料/配方是否仍匹配；
7. 当前进度是否发生变化；
8. 该工位是否仍属于当前机械手服务区域。

任一关键条件改变时重新计算，不允许使用过期 XYZR。

## 10.2 托盘工位候选规则

### 1号机械手

仅从 **第2层区域托盘工位** 中选择。

### 2号机械手

仅从 **第1层区域托盘工位** 中选择。

### 通用筛选

- Enabled = true；
- PalletPresent = true；
- State = Ready/Running 等可生产状态；
- 非 Full；
- 非 Clearing；
- 非 Locked；
- 非 Faulted；
- 非 Unknown；
- 物料/配方一致或允许新周期绑定；
- 当前配方版本有效。

## 10.3 码垛计算

```mermaid
flowchart TB
    A[机械手服务区域] --> B[筛选可用托盘工位]
    B --> C[确定目标托盘工位]
    C --> D[读取当前配方版本]
    D --> E[读取当前已完成进度]
    E --> F[计算当前层号]
    F --> G[按层规则选择当前层型]
    G --> H[取得本层下一个箱位]
    H --> I[计算当前层码垛序号]
    I --> J[计算整托累计序号]
    J --> K[计算最终 X/Y/Z/R]
    K --> L[生成放箱业务快照]
```

## 10.4 放箱任务核心字段

下表为正式放箱业务数据合同的核心字段。字段名为逻辑名，真实 PLC Node 名、数据类型和结构形式由 PLC-DPS ICD 冻结。

| 字段 | 必需性 | 说明 |
| --- | --- | --- |
| `PlaceTaskSeq` | 必须 | 放箱任务唯一序列，幂等主键 |
| `CommandType` | 必须 | 固定为 PLACE |
| `RobotId` | 必须 | 1号/2号机械手 |
| `Barcode` | 必须 | 当前纸箱二维码 |
| `FinishedMaterialCode` | 必须 | 成品物料型号 |
| `PackagingMaterialCode` | 必须 | 码垛包装物料型号 |
| `RecipeCode` | 建议 | 当前码垛配方编码 |
| `RecipeVersion` | 必须 | 当前不可变配方版本，用于追溯与双方校验 |
| `PalletStationId` | **必须** | 目标托盘工位编号，例如 P01；不再另发“运行托盘编号” |
| `PalletRegion` | 建议 | 第1层区域 / 第2层区域，便于接口自检 |
| `LayerNo` | 必须 | 当前码垛第几层；是配方层号，不是物理区域层级 |
| `BoxesPerLayer` | **必须** | 当前层计划码垛数量 |
| `TotalBoxes` | **必须** | 当前整托计划码垛总数 |
| `CurrentLayerSequence` | **必须** | 当前箱是本层第几箱 |
| `CurrentPalletSequence` | 建议 | 当前箱是整托第几箱，便于 PLC/HMI 校验 |
| `PlacementId` / `SlotNo` | 建议 | 配方箱位编号，便于追溯 |
| `TargetX` | **必须** | 目标 X |
| `TargetY` | **必须** | 目标 Y |
| `TargetZ` | **必须** | 目标 Z |
| `TargetR` | **必须** | 目标旋转角 R |
| `TaskRevision` | 必须 | 本次放箱计划版本；发生重规划时递增/变化 |
| `RequestTimestamp` | 建议 | 追溯，不作为唯一键 |

### 可能需要、但PLC/机器人详细设计阶段按需冻结的扩展字段

- 包装长/宽/高；
- 箱体重量或重量判定结果；
- 抓取姿态/放置方向枚举；
- 标签方向；
- 坐标系版本/标定版本；
- 机器人动作策略编号；
- 抓手类型/工装编号；
- 质量结果/NG 已确认标志。

这些字段是否真的需要发给 PLC，必须由 PLC/机器人控制逻辑的实际消费需求决定，不能为了“信息多”而重复发送。

## 10.5 放箱握手

```mermaid
sequenceDiagram
    participant DPS as DPS
    participant DB as SQLite
    participant PLC as PLC
    participant ROBOT as 对应机械手

    DPS->>DB: 保存放箱任务意图和完整业务快照
    DB-->>DPS: 提交成功
    DPS->>PLC: 写入放箱业务字段
    DPS->>PLC: 最后提交 PlaceTaskSeq / Request
    PLC-->>DPS: 任务已接收 或 拒绝
    Note over DPS: 已接收后<br/>DPS 本地状态 = 执行中
    PLC->>ROBOT: 执行码放
    ROBOT-->>PLC: 动作结果
    PLC-->>DPS: 放箱完成 / 失败 + 结果码
    DPS->>DB: 原子提交任务完成 + 托盘工位进度 + 追溯
```

## 10.6 放箱完成事务

放箱完成时必须在同一短事务中至少提交：

- PlaceTask = Completed；
- PalletStation 当前层/本层序号/累计数量更新；
- PalletCycle 历史进度；
- BoxFlow = Palletized；
- TraceRecord；
- 若满托则工位状态切换为 Full/WaitingClear；
- 若设计 CompletionAck，则生成 Ack Outbox。

任意一项失败时不得只更新一半。

## 10.7 放箱失败

- PLC 拒绝任务：DPS 仍未进入执行中，可修正/重新规划后生成新请求。
- 已接收后执行失败：不得推进托盘计数；根据现场状态决定重试、重新规划、人工处理或 Recovery。
- 结果未知：不得假设已放置，进入 Recovery。
- 目标托盘已被清托：旧 PlaceTask 失效，重新规划新托盘工位和新序列。

---

# 11. 托盘工位、清托、换托与托盘周期

## 11.1 对外统一对象：托盘工位

PLC、HMI 和放箱任务只需要统一识别：

```text
P01 / P02 / P03 ...
```

“当前是否运行”由托盘工位状态决定，不再要求外部再维护一套“运行托盘编号”。

## 11.2 DPS 内部托盘周期

为保证历史追溯，DPS 内部建议保留 `PalletCycleId`：

```text
P01
  ├─ PalletCycle-001：上托 → 码垛 → 清托
  ├─ PalletCycle-002：上托 → 码垛 → 强制清托
  └─ PalletCycle-003：上托 → 码垛 → 满托 → 清托
```

PLC 不需要理解该 ID。

## 11.3 托盘工位建议状态

```mermaid
stateDiagram-v2
    [*] --> 无托盘
    无托盘 --> 可用: 新托盘到位
    可用 --> 运行中: 首箱任务绑定配方/物料
    运行中 --> 满托: 达到目标数量
    运行中 --> 清托中: 强制清托
    满托 --> 清托中: 正常清托
    清托中 --> 无托盘: 旧托盘离位
    无托盘 --> 可用: 新托盘到位
    可用 --> 锁定: 人工锁定
    运行中 --> 故障: 现场故障
    故障 --> 可用: 故障恢复且对账完成
    锁定 --> 可用: 解锁且状态校验通过
```

实际状态名称可由 PLC/DPS 联合调整。

## 11.4 强制清托盘定义

**强制清托盘**：当前托盘尚未达到正常满托条件时，由授权用户主动结束当前托盘周期，并通过 PLC 执行现场清托流程。

它不同于：

- 任务取消；
- 单箱抓取失败；
- 满托自动清托；
- 仅在数据库中把数量清零。

## 11.5 强制清托盘流程

1. 用户在 DPS HMI 选择目标托盘工位。
2. DPS 显示当前物料、配方、完成数量、活动任务和影响范围。
3. 用户输入/选择清托原因并二次确认。
4. Application 层检查权限、模式、活动取箱/放箱任务和当前工位状态。
5. 若不满足清托条件，明确拒绝并提示原因。
6. 满足条件后生成 `ClearPalletCommandSeq`。
7. DPS 通过 OPC UA 下发“强制清托盘 + 托盘工位编号 + 命令序列”。
8. PLC 返回“命令已接收”或拒绝。
9. DPS 收到“已接收”后，将清托命令状态置为执行中，工位进入 Clearing。
10. PLC 执行内部清托流程。
11. PLC 返回清托完成/失败。
12. 清托完成后 DPS 结束当前 `PalletCycleId`，记录实际完成数量、原因和操作者。
13. 工位进入无托盘/等待新托盘状态。
14. 新托盘到位后创建新的内部 PalletCycle，并重新开始生产绑定。

```mermaid
sequenceDiagram
    participant UI as DPS HMI
    participant DPS as DPS Server
    participant PLC as PLC
    participant DB as SQLite

    UI->>DPS: 强制清托 P01 + 原因
    DPS->>DB: 审计 + 清托命令意图
    DPS->>PLC: ClearPallet(P01, CommandSeq)
    PLC-->>DPS: 命令已接收
    Note over DPS: 清托命令 = 执行中
    PLC-->>DPS: 清托完成 / 失败
    DPS->>DB: 结束 PalletCycle + 保存最终数量/原因
```

## 11.6 清托与正在执行任务的关系

必须在 PLC-DPS ICD 中冻结以下接口实现规则：

- 正在等待 PLC 接收的取箱/放箱任务是否允许清托；
- PLC 已接收取箱但尚未完成时是否允许清托；
- 机械手已经持箱时的清托处理；
- PLC 已接收放箱但尚未完成时是否允许清托；
- 哪一方拥有“任务取消后再清托”的顺序控制；
- 清托导致原 PlacePlan 失效时使用何种结果码通知 DPS。

正式规则：**存在已被 PLC 接收且无法安全撤销的放箱任务时，强制清托必须被拒绝，或等待该任务达到 PLC 明确的安全终态后再执行。**

---

# 12. 任务取消、任务重置、故障复位与反向操作

## 12.1 总体原则

由于 PLC 没有独立 HMI，生产操作人员将在 DPS HMI 上完成相应操作。DPS 不是直接修改 PLC 内部变量，而是通过受控 OPC UA 命令触发 PLC 内部正式流程。

```mermaid
flowchart LR
    U[用户点击操作] --> H[Vue HMI]
    H --> A[DPS Application<br/>权限/模式/状态校验]
    A --> C[生成 CommandSeq]
    C --> O[OPC UA 命令]
    O --> P[PLC 内部流程]
    P --> R[PLC 接收确认/最终结果]
    R --> D[DPS 更新业务事实]
    D --> H
```

## 12.2 任务取消

### 适用目标

- 尚未被 PLC 接收的 PickTask；
- 尚未被 PLC 接收的 PlaceTask；
- 已接收任务是否允许取消，由 PLC 能力和当前动作阶段决定。

### 流程

1. 用户选择任务并点击取消。
2. DPS 显示任务类型、二维码、机械手、当前状态。
3. 权限与状态校验。
4. DPS 生成 `CancelCommandSeq`。
5. OPC UA 下发取消目标任务序列。
6. PLC 返回取消命令已接收/拒绝。
7. PLC 执行内部取消逻辑。
8. PLC 返回取消完成/失败。
9. DPS 根据最终结果更新原任务。
10. 取消 PlaceTask 不得推进托盘数量。
11. 若机械手已经持箱，取消后必须进入明确的“持箱待处理”状态，不能简单回到空闲。

## 12.3 任务重置

“重置”用于清理一个已经失败、拒绝、状态不一致或需要重新开始的任务上下文，不等同于取消正在安全执行的动作。

建议：

1. DPS 先检查 PLC 任务确实不再执行或已进入可重置状态。
2. 用户二次确认。
3. 下发 `ResetTaskCommand`。
4. PLC 返回已接收。
5. PLC 清理其任务状态机/信号。
6. PLC 返回重置完成。
7. DPS 清理可清理的本地临时状态，但保留历史追溯和原任务记录。
8. 如需重新执行，生成新的任务序列，不复用原序列冒充“第一次”。

## 12.4 故障复位

DPS HMI 可以作为 PLC 故障复位入口，但：

- 只能触发普通工艺故障复位；
- 安全故障是否允许软件复位由安全设计决定；
- 必须先显示当前故障源和 PLC 是否允许复位；
- 命令必须有 CommandSeq、接收确认、最终结果和审计。

## 12.5 手动/维护命令

包括但不限于：

- 机器人回零/复位；
- 抓手测试；
- 输送设备启停；
- 托盘工位锁定/解锁；
- 相机触发测试；
- 秤清零/去皮（如厂家支持且工艺允许）；
- 标定相关命令。

所有操作必须经过权限、模式和状态门禁，不能由 Vue 直接写任意 NodeId。

## 12.6 反向操作矩阵

| 正向业务 | 反向/异常操作 | 必须确认的结果 |
| --- | --- | --- |
| 二维码读取 | 重试/复位 | 是否重新触发相机、是否复用原 ReqSeq |
| 称重 | 重试/复位 | 当前箱是否仍在称重工位、旧重量是否作废 |
| S2 分流 | 取消/复位 | PLC 是否已经执行物理分流 |
| 取箱 | 取消/重置 | 机械手是否已抓住纸箱 |
| 放箱 | 取消/重置 | 纸箱是否已经放到托盘 |
| 托盘生产 | 强制清托 | 当前活动任务如何收尾 |
| 故障 | 故障复位 | PLC 是否允许恢复、新任务是否可以重新开放 |
| 状态冲突 | 人工对账 | 以何种证据作为最终可信事实 |

---

# 13. PLC ↔ DPS 任务握手与核心业务数据合同

## 13.1 统一握手模型

所有生产任务和控制命令建议采用相同骨架：

```text
DPS 写参数
   ↓
DPS 写 RequestSeq / Commit
   ↓
PLC 校验并返回 AcceptedSeq / AcceptedResult
   ↓
DPS 收到已接收 → 本地任务状态 = 执行中
   ↓
PLC 执行动作
   ↓
PLC 返回 DoneSeq / ResultCode / ErrorCode
   ↓
DPS 持久化最终业务结果
```

**不需要 PLC → DPS 的独立 Executing 信号。**

## 13.2 为什么仍需要“接收确认 + 完成结果”两个阶段

“任务已接收”解决：

- DPS 是否可以认为 PLC 已复制/锁存任务快照；
- DPS 是否可以进入执行中；
- 是否可以停止重复写请求；
- 请求序列是否被 PLC 接受。

“任务完成/失败”解决：

- 现场动作最终发生了什么；
- 是否可以推进托盘数量；
- 是否需要重规划/重试/人工处理。

两者语义不能合并。

## 13.3 通用请求头

建议所有任务/命令统一具有：

| 字段 | 说明 |
| --- | --- |
| `RequestSeq` | 请求序列；每个接口域独立递增或使用可证明唯一策略 |
| `CommandType` | PICK / PLACE / CLEAR_PALLET / CANCEL_TASK / RESET_TASK / RESET_FAULT 等 |
| `TargetId` | RobotId、PickPointId、PalletStationId 或目标任务序列 |
| `TaskRevision` | 任务/计划版本 |
| `CorrelationId` | 若 PLC 不适合承载 GUID，可仅在 DPS 内部使用，接口中用 Seq 关联 |

## 13.4 PLC 接收确认

候选逻辑字段：

- `AcceptedSeq`；
- `Accepted`；
- `AcceptResultCode`；
- `RejectReasonCode`。

PLC 只应确认其已经正确读取并接受同一 `RequestSeq` 的完整参数快照。

## 13.5 PLC 最终结果

候选逻辑字段：

- `DoneSeq`；
- `Result`：Completed / Failed / Cancelled / ReplanRequired / Unknown；
- `ResultCode`；
- `ErrorCode`；
- `RelatedPalletStationId`（需要时）；
- `ReplanReason`（需要时）。

## 13.6 完成消费确认

【建议，由 PLC-DPS ICD 冻结】为防止 PLC 不知道 DPS 是否已经消费 `DoneSeq`，可以增加：

- `DoneAckSeq` 或等价消费确认；

但如果 PLC 内部已有可靠的保持/清理机制，也可采用其他合同。PLC-DPS ICD 应明确双方状态拥有权和清理规则。

## 13.7 参数提交顺序

为避免 PLC 读到“半包参数”：

1. DPS 先写全部业务字段；
2. 最后写 RequestSeq/RequestCommit；
3. PLC 只在发现新的 RequestSeq 后读取并锁存参数；
4. PLC 返回 AcceptedSeq；
5. DPS 在同一请求未完成时不得覆盖原参数区。

如果使用双缓冲区或结构体原子读取，可在 ICD 中采用等价实现。

---

# 14. 物料、包装能力与码垛配方业务流程

## 14.1 物料模型

DPS 使用统一 Material：

- 成品物料 `FinishedMaterial`；
- 包装物料 `PackagingMaterial`。

包装物料维护纸箱长/宽/高；包装成品单元标称重量属于 RecipeVersion，不把两者混为同一字段。

## 14.2 配方组成

```text
RecipeVersion
├─ FinishedMaterialCode
├─ PackagingMaterialCode
├─ PalletType
├─ NominalPackedUnitWeight
├─ LayerCount
├─ LayerPatterns
├─ LayerRule
├─ Placement Slots
├─ 每层数量派生结果
├─ 整托总数派生结果
├─ 总高派生结果
└─ 版本/审批/发布信息
```

## 14.3 配方生命周期

```mermaid
stateDiagram-v2
    [*] --> 草稿
    草稿 --> 待评审: 校验通过
    待评审 --> 已批准: 评审批准
    已批准 --> 已发布: 发布
    已发布 --> 已停用: 停用
    已发布 --> 新草稿: 创建新版本
```

已发布版本不允许原地修改。

## 14.4 配方编辑与生产隔离

- 工程师编辑 Draft；
- 自动生产只读取 Published；
- 已发送给 PLC 的 PlaceTask 保存完整配方业务快照；
- 后续创建新配方版本不改变已在执行任务。

## 14.5 每层数量与总数

`BoxesPerLayer` 和 `TotalBoxes` 应由配方层型/层规则派生，不建议作为可以与箱位布局冲突的独立手工事实。

PlaceTask 发送这两个值给 PLC，是为了让 PLC/HMI/机器人逻辑得到当前任务上下文，不代表 PLC 成为这些配方数据的主数据源。

---

# 15. 系统启动、模式、权限与生产前置检查

## 15.1 Server 启动

1. Windows Service 启动。
2. 加载配置与版本信息。
3. 打开 SQLite 并验证 Schema。
4. 恢复未完成 Inbox/Outbox/Task/Command。
5. 建立 PLC OPC UA 会话。
6. 建立 CAM/SCALE TCP 会话。
7. 读取 PLC 当前任务、托盘工位和设备状态。
8. 执行重启对账。
9. 只有对账完成后才进入 OperationalReady。
10. Vue/Edge 随后可打开或重新连接，不影响 Runtime 已建立事实。

## 15.2 运行模式

业务上建议保留两种主模式：

- 自动模式；
- 手动/维护模式。

Paused、Recovery、Faulted 等作为运行状态而非第三种生产模式。

## 15.3 权限

建议角色：

- 操作员；
- 班组长/负责人；
- 工程师；
- 管理员；
- 审计/只读。

强制清托、任务重置、人工对账、配方发布、标定、升级等必须使用更高权限和二次确认。

## 15.4 自动生产前置检查

```mermaid
flowchart TB
    A[请求进入自动模式] --> B{PLC连接正常?}
    B -->|否| X[拒绝]
    B -->|是| C{系统无Recovery阻断?}
    C -->|否| X
    C -->|是| D{关键设备可用?}
    D -->|否| X
    D -->|是| E{配方/物料有效?}
    E -->|否| X
    E -->|是| F{托盘工位状态可信?}
    F -->|否| X
    F -->|是| G[允许自动生产]
```

---

# 16. 报警、异常、Recovery 与重启对账

## 16.1 报警分类

- PLC/OPC UA 通信；
- CAM-01/CAM-02/SCALE-01 通信；
- 读码/称重业务失败；
- 二维码身份不一致；
- S2 路由失败；
- PickTask 拒绝/失败/未知；
- PlaceTask 拒绝/失败/未知；
- 托盘工位清托/满托/故障；
- 数据库/磁盘/配置；
- Recovery 状态冲突；
- 用户命令拒绝。

## 16.2 Unknown 与 Recovery

当 DPS 无法证明物理动作最终状态时必须进入 Unknown/Recovery。例如：

- PLC 在 PlaceTask 执行过程中断线；
- PLC 返回的 DoneSeq 与本地活动任务不一致；
- DPS 重启时发现 PLC 仍持有未完成任务；
- 本地认为放箱完成但 PLC 仍处于旧请求；
- 同一请求序列出现不同二维码或不同目标托盘。

## 16.3 启动恢复矩阵

| 本地事实 | PLC 事实 | 处理 |
| --- | --- | --- |
| 无活动任务 | PLC 空闲 | 正常 |
| 请求已持久化但未确认接收 | PLC 未见请求 | 重发同一请求序列/参数 |
| 等待接收 | PLC AcceptedSeq 匹配 | 本地切换执行中 |
| 本地执行中 | PLC DoneSeq 未完成 | 继续等待/监视 |
| 本地执行中 | PLC DoneSeq=Completed | 提交最终事务 |
| 本地已完成 | PLC 仍保持 DoneSeq | 可选重发 DoneAck，不重复计数 |
| RequestSeq 不一致 | 任意 | Recovery，禁止新任务 |
| 同 ReqSeq 参数不一致 | 任意 | 合同冲突，Recovery/Faulted |

## 16.4 取箱期间重规划恢复

如果服务重启时机械手已持箱：

1. 必须从 PLC 获取“是否持箱/任务结果/当前机械手状态”的可信证据；
2. 本地不能因为 PickTask 尚未标记 Completed 就重新发起另一取箱任务；
3. 对账确认已取箱后，重新检查目标托盘工位并生成 PlaceTask；
4. 若无法判断是否持箱，进入 Recovery，要求人工/PLC 证据确认。

## 16.5 放箱完成的唯一计数点

托盘数量只能在一个地方推进：

> PLC 返回 PlaceTask 完成，且 DPS 完成对应数据库事务提交。

不能在：

- 任务下发时；
- PLC 接收任务时；
- 机械手开始移动时；
- HMI 动画完成时；

提前计数。

---

# 17. 追溯、审计、统计、备份与升级

## 17.1 单箱追溯链

建议至少能查询：

```text
Barcode
→ CAM-01 请求/结果
→ 称重请求/实际重量/NG判定
→ CAM-02 请求/结果/UPPER-LOWER
→ 抓取点到位
→ PickTask
→ PlaceTask
→ Robot
→ PalletStation
→ LayerNo / CurrentLayerSequence
→ X/Y/Z/R
→ 最终结果
```

## 17.2 操作审计

以下操作必须记录用户、时间、原因、目标、命令序列、PLC 结果和最终业务结果：

- 强制清托；
- 任务取消；
- 任务重置；
- 故障复位；
- 托盘工位锁定/解锁；
- 配方发布；
- 标定修改；
- 手动设备操作；
- Recovery 人工处理；
- 备份/恢复/升级。

## 17.3 统计

可统计：

- 产量；
- NG 数量和原因；
- S2 上下层数量；
- Robot1/Robot2 任务数量和耗时；
- 托盘工位完成率；
- 强制清托次数；
- Pick/Place 失败率；
- 设备通信质量和超时。

## 17.4 备份与恢复

SQLite 在线备份必须使用正确的数据库备份机制，而不是运行时直接复制活动 WAL 文件集合。恢复操作必须进入维护状态并阻止新生产任务。

## 17.5 升级

升级前：

1. 阻止新任务；
2. 处理或冻结活动任务；
3. 备份数据；
4. 校验签名/版本；
5. 执行升级；
6. 启动新版本并完成对账；
7. 失败时回滚。

---

# 18. 整体软件架构

## 18.1 正式总体架构

> DPS 正式采用 ASP.NET Core + Vue 总体技术路线：ASP.NET Core Windows Service 作为生产 Runtime 与系统后端，Vue 3 + Edge Kiosk 作为本地工业 HMI。该技术路线已纳入本版本正式架构基线。

```mermaid
flowchart TB
    USER[操作员/工程师/管理员]
    EDGE[Edge Kiosk<br/>Vue 3 工业 HMI]

    subgraph SERVER[DPS Server · .NET 10 · ASP.NET Core Windows Service]
        API[REST API]
        HUB[SignalR]
        APP[业务应用层]
        RT[生产 Runtime<br/>单写者协调器]
        IO[设备通信层]
        REC[恢复/对账]
        OBS[日志/报警/审计]
        PERSIST[持久化]
    end

    DB[(SQLite WAL)]
    PLC[PLC OPC UA Server]
    CAM1[CAM-01 TCP]
    CAM2[CAM-02 TCP]
    SCALE[SCALE-01 TCP]
    ROBOT[机器人控制器/机械手]

    USER --> EDGE
    EDGE <-->|本机 REST| API
    HUB --> EDGE
    API --> APP
    APP --> RT
    RT --> PERSIST
    PERSIST --> DB
    RT --> IO
    RT --> REC
    RT --> OBS
    IO <-->|OPC UA| PLC
    IO <-->|TCP| CAM1
    IO <-->|TCP| CAM2
    IO <-->|TCP| SCALE
    PLC --> ROBOT
```

## 18.2 部署原则

- `Domec.DPS.Server.exe` 作为 Windows Service 长期运行；
- Kestrel 首版建议只绑定 Loopback；
- Vue 静态资源随 Server 同版本发布；
- Edge Kiosk 只连接本机；
- 目标机无需 Node.js、npm、CDN 或互联网；
- 浏览器刷新/关闭不影响设备通信和 Runtime；
- Windows SCM/Watchdog 负责服务异常退出后的重启，重启后必须对账。

## 18.3 逻辑组件

```mermaid
flowchart LR
    WEB[Vue HMI] --> CONTRACT[HTTP/SignalR Contracts]
    CONTRACT --> APP[Application]
    APP --> DOMAIN[Domain]
    RT[Runtime Coordinator] --> APP
    RT --> PORTS[Ports]
    OPC[OPC UA Adapter] -.实现.-> PORTS
    TCP[TCP Device Adapters] -.实现.-> PORTS
    SQL[SQLite Repository] -.实现.-> PORTS
```

### Domain

负责：

- 物料/配方规则；
- 托盘工位业务状态；
- BoxFlow；
- PickTask / PlaceTask；
- 码垛计算；
- 状态机和规则。

### Application

负责：

- 用户命令；
- 权限；
- 编排用例；
- 查询；
- HMI API；
- 业务策略入口。

### Runtime

负责：

- PLC/设备事件串行提交；
- 任务推进；
- 幂等；
- 短事务；
- Outbox；
- 恢复。

### Infrastructure

负责：

- OPC UA；
- TCP；
- SQLite；
- 日志；
- 文件/配置；
- Windows Service 集成。

---

# 19. Runtime、并发、SQLite 与 Inbox/Outbox 设计

## 19.1 单写者原则

OPC UA Subscription、TCP Receive、HTTP 命令、定时器和恢复任务都可能并发产生事件，但生产业务事实应由单一 Runtime Coordinator 串行提交。

```mermaid
flowchart TB
    OPC[OPC UA Worker]
    TCP1[CAM-01 Worker]
    TCP2[CAM-02 Worker]
    TCP3[SCALE Worker]
    API[API Commands]
    REC[Recovery Worker]

    Q[有界 Runtime 消息队列]
    RT[生产协调器<br/>Single Writer]
    DB[(SQLite WAL)]
    OUT[Outbox]
    SIG[SignalR Projection]

    OPC --> Q
    TCP1 --> Q
    TCP2 --> Q
    TCP3 --> Q
    API --> Q
    REC --> Q
    Q --> RT
    RT --> DB
    RT --> OUT
    RT --> SIG
```

## 19.2 不允许 Runtime 等待网络

正确方式：

```text
Runtime 提交“发送 PickTask”意图
→ SQLite Commit
→ OPC UA Outbox Worker 执行写入
→ Worker 将 Accepted/Done 结果重新投递 Runtime
```

而不是：

```text
Runtime 打开事务
→ 等待 OPC UA 网络
→ 等待 PLC
→ 再提交数据库
```

## 19.3 Inbox

Inbox 用于去重：

- QrReqSeq；
- ScaleReqSeq；
- S2ReqSeq；
- PickPointReqSeq；
- AcceptedSeq；
- DoneSeq；
- 用户 CommandSeq 回执。

## 19.4 Outbox

Outbox 用于可靠外部副作用：

- 返回二维码工位结果；
- 返回重量判定；
- 返回 S2 路由 + Barcode；
- 下发 PickTask；
- 下发 PlaceTask；
- 下发强制清托/取消/重置/复位；
- 完成消费 Ack（若采用）。

## 19.5 SQLite 核心表建议

- Materials；
- RecipeVersions；
- LayerPatterns；
- PalletStations；
- PalletCycles；
- BoxFlows；
- InspectionTransactions；
- RoutingTransactions；
- PickTasks；
- PlaceTasks；
- ControlCommands；
- InboxMessages；
- OutboxMessages；
- TraceRecords；
- Alarms；
- AuditLogs；
- RecoveryCases。

## 19.6 唯一性约束建议

- `(SourceStage, ReqSeq)` 唯一；
- PickTaskSeq 唯一；
- PlaceTaskSeq 唯一；
- ControlCommandSeq 唯一；
- 同一 Robot 同时最多一个被 PLC 接收且未达到终态的动作任务；
- 同一 PalletStation 的放箱进度只能由 PlaceTask Completed 推进一次。

---

# 20. OPC UA / TCP 通信架构

## 20.1 PLC OPC UA

DPS 是 OPC UA Client，PLC 是 OPC UA Server。

建议 `OpcUaGatewayHostedService` 单一拥有 Session、Subscription 和写队列，业务层只访问 LogicalPoint/LogicalCommand，不直接使用 NodeId。

## 20.2 LogicalPoint

示例逻辑名：

```text
二维码工位.到位
二维码工位.请求序列
二维码工位.结果二维码
二维码工位.结果序列

称重工位.到位
称重工位.请求序列
称重工位.当前二维码
称重判定.结果
称重判定.结果序列

S2.到位
S2.请求序列
S2.二维码
S2.路由结果
S2.结果序列

上层抓取点.到位
上层抓取点.二维码
下层抓取点.到位
下层抓取点.二维码

取箱任务.请求序列
取箱任务.接收序列
取箱任务.完成序列
取箱任务.结果码

放箱任务.请求序列
放箱任务.接收序列
放箱任务.完成序列
放箱任务.结果码

托盘工位.P01.状态
托盘工位.P01.在位
...

强制清托.请求序列
强制清托.托盘工位
强制清托.接收序列
强制清托.完成序列

任务取消.*
任务重置.*
故障复位.*
```

真实 NodeId、数据类型和命名在 PLC ICD 中冻结。

## 20.3 OPC UA 安全

生产建议：

- SignAndEncrypt；
- 证书互信；
- 禁止自动信任未知证书；
- 固定 Endpoint；
- 会话重连与质量码监控；
- NodeId 合同启动检查。

## 20.4 CAM/SCALE TCP

每个设备拥有独立长期 Session：

- CAM-01；
- CAM-02；
- SCALE-01。

每个 Session 独立：

- 连接；
- 重连；
- 超时；
- Receive Loop；
- Correlation；
- 设备质量；
- 诊断计数。

## 20.5 TCP 设备不能自行开始生产事务

以下事件只能用于健康和诊断，不能直接推进单箱生产：

- TCP Connected；
- Device Ready；
- Heartbeat；
- 未关联的设备主动推送；
- 上一箱残留帧。

生产采集必须有对应 PLC 工位请求作为业务门禁。

---

# 21. HMI 信息架构与 PLC 操作入口

## 21.1 生产总览

应显示：

- 二维码工位；
- 称重工位和 NG；
- S2；
- 上层/下层输送线；
- 上层/下层抓取点；
- 1号/2号机械手；
- 第2层区域/第1层区域托盘工位；
- 当前活动 PickTask / PlaceTask；
- 当前严重报警；
- PLC/相机/秤/数据库状态。

## 21.2 任务页面

分别显示：

- 取箱任务；
- 放箱任务；
- 请求序列；
- 接收状态；
- 当前 DPS 状态；
- PLC 最终结果；
- Barcode；
- Robot；
- PalletStation；
- XYZR；
- 失败/重规划原因。

## 21.3 托盘工位页面

每个工位显示：

- 工位号；
- 第1层区域/第2层区域；
- 托盘在位；
- 当前状态；
- 当前物料；
- 当前配方；
- 当前层；
- 当前层完成数；
- 总完成数；
- 目标总数；
- 满托；
- 锁定；
- 故障；
- 当前内部托盘周期号（工程/追溯视图可见）。

## 21.4 关键操作按钮

- 强制清托；
- 任务取消；
- 任务重置；
- 故障复位；
- 托盘工位锁定/解锁；
- 自动/手动切换；
- 生产暂停/恢复；
- 设备诊断/测试；
- Recovery 对账。

按钮必须显示禁用原因，不能只灰掉不解释。

## 21.5 命令反馈

HMI 操作后不直接显示“成功”，而应经历：

```text
已提交给 DPS
→ 等待 PLC 接收
→ PLC 已接收 / 拒绝
→ 执行中（由 DPS 本地状态表示）
→ 完成 / 失败
```

---

# 22. 核心状态机

## 22.1 BoxFlow

```mermaid
stateDiagram-v2
    [*] --> 等待二维码工位
    等待二维码工位 --> 二维码已获取
    二维码已获取 --> 等待称重
    等待称重 --> 称重完成
    称重完成 --> NG结束: NG
    称重完成 --> 等待S2: 正常
    等待S2 --> 已分层
    已分层 --> 等待抓取点
    等待抓取点 --> 取箱中
    取箱中 --> 持箱待码垛: 取箱完成
    取箱中 --> 需恢复: 状态未知
    持箱待码垛 --> 放箱中
    放箱中 --> 已码垛: 完成
    放箱中 --> 需恢复: 未知/冲突
```

## 22.2 PickTask

```mermaid
stateDiagram-v2
    [*] --> 待下发
    待下发 --> 等待PLC接收: 请求已发送
    等待PLC接收 --> 执行中: PLC任务已接收
    等待PLC接收 --> 已拒绝: PLC拒绝
    执行中 --> 已完成: PLC取箱完成
    执行中 --> 需重新规划: PLC返回重规划条件
    执行中 --> 失败: PLC执行失败
    执行中 --> 状态未知: 断线/结果不确定
```

## 22.3 PlaceTask

```mermaid
stateDiagram-v2
    [*] --> 待计算
    待计算 --> 待下发: 目标工位和XYZR已冻结
    待下发 --> 等待PLC接收: 请求已发送
    等待PLC接收 --> 执行中: PLC任务已接收
    等待PLC接收 --> 已拒绝: PLC拒绝
    执行中 --> 已完成: PLC放箱完成
    执行中 --> 失败: PLC执行失败
    执行中 --> 状态未知: 断线/结果不确定
```

## 22.4 ControlCommand

```mermaid
stateDiagram-v2
    [*] --> 已创建
    已创建 --> 等待PLC接收
    等待PLC接收 --> 执行中: PLC命令已接收
    等待PLC接收 --> 已拒绝
    执行中 --> 已完成
    执行中 --> 失败
    执行中 --> 状态未知
```

## 22.5 PalletStation

采用第 11 章状态机，并明确“运行中”由工位状态和当前 PalletCycle 决定，不需要外部运行托盘 ID。

---

# 23. 安全、权限与责任边界

## 23.1 安全边界

```mermaid
flowchart LR
    DPS[DPS<br/>业务决策/HMI/任务] --> PLC[PLC<br/>普通控制/顺序/互锁]
    PLC --> ROBOT[机器人控制器<br/>轨迹/动作]
    SAFE[安全PLC/安全回路<br/>急停/安全门/光栅] --> PLC
    SAFE --> ROBOT
```

## 23.2 DPS 不得承担

- 急停安全功能；
- 人员安全门联锁；
- 安全光栅逻辑；
- 安全停止等级；
- 机器人硬实时碰撞保护；
- 机械极限保护。

## 23.3 高风险 HMI 操作

强制清托、任务重置、故障复位、手动动作、配方发布、标定、升级和 Recovery 人工处理必须：

- 权限校验；
- 当前模式校验；
- 当前状态校验；
- 二次确认；
- 记录原因；
- 审计；
- PLC 握手；
- 明确最终结果。

---

# 24. 性能、可靠性与非功能要求

## 24.1 软件响应

建议指标：

- PLC 事件进入 Runtime 到业务决策形成：P95 目标 ≤ 200 ms（不含设备实际采集和机械动作）；
- HMI 状态可见刷新：100～250 ms；
- 普通本地 API：P95 ≤ 200 ms；
- 不把二维码工位到称重工位的物理输送时间计入软件处理耗时。

最终指标需在目标一体机 + 真实 PLC + 真实设备 HIL/FAT 验证。

## 24.2 连续运行

- 72 小时以上长稳测试；
- 无持续内存增长；
- 无队列无限增长；
- 日志/数据库容量受控；
- 浏览器反复刷新不影响生产 Runtime。

## 24.3 数据完整性

- 同一 ReqSeq 不重复产生业务事实；
- 同一 PlaceTask 完成只推进一次托盘进度；
- 强杀/断电后可对账；
- 不允许上一箱二维码/重量污染下一箱；
- 不允许旧 PlacePlan 在托盘清托后继续使用。

## 24.4 可诊断性

每个业务动作应能通过：

- Barcode；
- RequestSeq；
- AcceptedSeq；
- DoneSeq；
- RobotId；
- PalletStationId；
- CorrelationId；
- Timestamp；

串成完整因果链。

---

# 25. FAT/SAT 与故障注入建议

## 25.1 二维码/称重

1. 二维码正常读取。
2. CAM-01 超时。
3. 称重工位 PLC 提供二维码与前序不一致。
4. SCALE-01 非稳定。
5. SCALE-01 BadQuality。
6. NG 判定和正常判定。
7. PLC 物理 NG 完成反馈丢失。

## 25.2 S2

1. UPPER 正常。
2. LOWER 正常。
3. CAM-02 失败。
4. DPS 返回 Barcode + Route 后 PLC 重复请求。
5. 抓取点返回二维码与 S2 不一致。

## 25.3 机械手映射

1. UPPER 只能进入 Robot1/第2层区域。
2. LOWER 只能进入 Robot2/第1层区域。
3. 错误域任务被 DPS/PLC 合同拒绝。

## 25.4 PickTask

1. 正常接收并完成。
2. PLC 拒绝。
3. 已接收后失败。
4. 取箱期间目标托盘被清托 → `ReplanRequired`。
5. PLC Accepted 回执丢失。
6. PLC 完成回执重复。
7. DPS 重启时机械手已持箱。

## 25.5 PlaceTask

1. 正常码放。
2. PLC 拒绝参数。
3. 目标托盘在下发前状态改变 → DPS 重新计算。
4. 已接收后执行失败。
5. 完成回执重复。
6. 完成回执丢失。
7. DPS 在收到完成后、事务提交前强杀。
8. DPS 事务已提交、Ack 未发送时强杀。

## 25.6 强制清托/取消/重置

1. 空闲工位强制清托。
2. 运行中但无活动放箱任务时强制清托。
3. 已有活动 PlaceTask 时请求清托。
4. PickTask 等待接收时取消。
5. PickTask 已接收后取消。
6. 机械手持箱状态任务重置。
7. 故障复位被 PLC 拒绝。

## 25.7 HMI/服务

1. Edge 关闭/重启。
2. SignalR 断线重连。
3. Windows Service 重启。
4. PLC 重启。
5. CAM/SCALE 单设备掉线。
6. SQLite busy/磁盘空间不足。

---

# 26. 后续实施冻结事项与正式评审结论

## 26.1 PLC-DPS ICD 必须冻结

以下内容不改变本文件已经通过评审的业务流程和责任边界，属于接口详细设计阶段必须固化的实现合同：

1. 二维码工位、称重工位、S2、上/下抓取点的真实到位信号和请求序列形式。
2. PLC 在称重工位提供“当前待称重纸箱对应二维码”的接口实现；PLC 内部保存、排队和关联方式由 PLC 自主设计。
3. S2 接收 Barcode + UPPER/LOWER 后，在抓取点再次向 DPS 提供对应 Barcode 的接口实现。
4. PickTask 请求、Accepted、Done 的状态拥有方、保持周期和清理规则。
5. PlaceTask 请求、Accepted、Done 的状态拥有方、保持周期和清理规则。
6. 是否采用完成消费 Ack；如采用，明确 Ack 序列、保持与清理规则。
7. PlaceTask 核心字段的真实 NodeId、数据类型、结构体形式；尺寸、重量、姿态等扩展字段按 PLC/机器人实际消费需要决定。
8. 强制清托、取消、重置、故障复位的 PLC 内部状态机、命令接受条件和最终结果码。
9. 取箱期间出现清托/目标失效时 PLC 返回的结果码及现场状态语义。
10. 机械手已持箱但无可用托盘时 PLC 可安全保持的状态、超时和人工处置入口。
11. Barcode 最大长度、字符编码、空值规则和大小写规则。
12. RequestSeq/AcceptedSeq/DoneSeq 数据类型、回绕策略、断电保持策略。
13. NodeId、数据类型、写权限、质量码、采样/订阅周期。
14. PLC 重启后各任务区的保持/清理行为，以及 DPS 重启后的对账合同。

## 26.2 机械/机器人详细参数必须冻结

1. 第1层区域、第2层区域托盘工位清单。
2. 1号机械手服务第2层区域、2号机械手服务第1层区域的最终可达工位映射表。
3. PalletStation 坐标和标定模型。
4. DPS 下发 X/Y/Z/R 的坐标系、单位、旋转方向和精度。
5. PLC/机器人负责的 TCP、接近高度、释放高度、抓手补偿和运动轨迹参数。
6. 清托时机械手持箱/正在放箱场景的安全处理与状态反馈。

## 26.3 工艺参数必须冻结

1. 重量参考来源和公差策略。
2. UPPER/LOWER 路由策略及异常处理。
3. 托盘工位调度优先级。
4. 满托条件。
5. 强制清托原因分类、权限和生产记录要求。
6. 无可用托盘时的业务策略：等待、报警或其他受控处理。
7. 任务取消/重置的操作权限和班组流程。

## 26.4 软件实施基线

以下内容已经纳入本版本正式基线：

1. ASP.NET Core + Vue 作为正式技术路线。
2. 单 Windows Service + Edge Kiosk 的现场部署模式。
3. SQLite WAL + Single Writer + Inbox/Outbox 作为生产可靠性基线。
4. PalletStation 作为 PLC/HMI 对外唯一托盘工位编号，PalletCycleId 仅用于 DPS 内部追溯。
5. PickTask / PlaceTask 分离的数据模型、双向握手和恢复逻辑。
6. DPS HMI 作为 PLC 无独立 HMI 场景下的常规操作入口；现场动作仍由 PLC 执行。
7. `BoxFlowId = Barcode` 作为初期正式单箱身份规则。

## 26.5 正式评审结论

开发团队和项目领导一致通过本版本核心业务流程与整体系统架构。后续工作以本文档为正式基线进入 PLC-DPS ICD、详细设计、Simulator/HIL、FAT 与 SAT 阶段。

任何对以下正式基线的修改均必须通过版本化变更流程执行，不允许在开发或联调阶段口头覆盖：

- 二维码、称重、S2、抓取点、取箱、放箱的端到端业务链；
- 1号机械手负责上层输送线/上层抓取点/第2层区域托盘，2号机械手负责下层输送线/下层抓取点/第1层区域托盘；
- PickTask / PlaceTask 双任务模型和“PLC 已接收后 DPS 进入执行中”的握手语义；
- 放箱前重新确认托盘状态及必要时重新规划；
- PalletStation 对外唯一编号与强制清托、取消、重置、故障复位流程；
- `BoxFlowId = Barcode`；
- ASP.NET Core + Vue、SQLite WAL、Single Writer、Inbox/Outbox、Recovery 等总体架构原则。

---

# 附录 A：核心术语

| 术语 | 定义 |
| --- | --- |
| 二维码相机工位 | CAM-01 所在前置工位，PLC 到位后 DPS 触发读码 |
| 称重工位 | SCALE-01 所在独立工位，PLC 到位并提供当前箱二维码后 DPS 称重 |
| S2 | CAM-02 所在上下层分流工位 |
| 上层抓取点 | 上层输送线最终供 1号机械手抓取纸箱的位置 |
| 下层抓取点 | 下层输送线最终供 2号机械手抓取纸箱的位置 |
| 取箱任务 | 机械手从输送线抓取点抓取纸箱的任务 |
| 放箱任务 | 机械手把已抓纸箱放到目标托盘工位的码垛任务 |
| 第1层区域 | 现场下层托盘区域，由 2号机械手负责；不是配方层号 |
| 第2层区域 | 现场上层托盘区域，由 1号机械手负责；不是配方层号 |
| PalletStation | 固定物理托盘工位，PLC/HMI/放箱任务使用的唯一托盘目标编号 |
| PalletCycle | DPS 内部一次上托到清托的生产周期 ID |
| LayerNo | 配方中的当前码垛层号 |
| CurrentLayerSequence | 当前纸箱是当前码垛层的第几箱 |
| CurrentPalletSequence | 当前纸箱是整托累计第几箱 |
| BoxFlow | DPS 内部一箱完整业务生命周期；初期正式规则 `BoxFlowId = Barcode` |
| Recovery | 状态无法自动证明一致时的受控对账状态 |

---

# 附录 B：OPC UA 逻辑接口基线

> 以下为正式逻辑接口基线。真实 NodeId、数据类型、结构体形式、采样周期和错误码由 PLC-DPS ICD 冻结，但不得改变本文定义的业务语义。

## B.1 二维码工位

```text
QrStation.Arrived
QrStation.RequestSeq
QrStation.Result.Barcode
QrStation.Result.ResultSeq
QrStation.Result.ResultCode
QrStation.Result.Commit
QrStation.Result.AcceptedSeq?   // 是否需要由 PLC-DPS ICD 冻结
```

## B.2 称重工位

```text
ScaleStation.Arrived
ScaleStation.RequestSeq
ScaleStation.Barcode
Inspection.Decision
Inspection.ResultSeq
Inspection.ResultCode
Inspection.PhysicalDoneSeq
```

## B.3 S2

```text
S2.Arrived
S2.RequestSeq
S2.Result.Barcode
S2.Result.Route
S2.Result.ResultSeq
S2.Result.ResultCode
S2.PhysicalDoneSeq
```

## B.4 抓取点

```text
UpperPickPoint.Arrived
UpperPickPoint.RequestSeq
UpperPickPoint.Barcode

LowerPickPoint.Arrived
LowerPickPoint.RequestSeq
LowerPickPoint.Barcode
```

## B.5 PickTask

```text
PickTask.RequestSeq
PickTask.RobotId
PickTask.PickPointId
PickTask.Barcode
PickTask.FinishedMaterialCode
PickTask.PackagingMaterialCode
PickTask.RouteDomain
PickTask.TaskRevision
PickTask.RequestCommit

PickTask.AcceptedSeq
PickTask.AcceptResultCode

PickTask.DoneSeq
PickTask.Result
PickTask.ResultCode
PickTask.ErrorCode
PickTask.ReplanReason
```

## B.6 PlaceTask

```text
PlaceTask.RequestSeq
PlaceTask.RobotId
PlaceTask.Barcode
PlaceTask.FinishedMaterialCode
PlaceTask.PackagingMaterialCode
PlaceTask.RecipeCode
PlaceTask.RecipeVersion
PlaceTask.PalletStationId
PlaceTask.PalletRegion
PlaceTask.LayerNo
PlaceTask.BoxesPerLayer
PlaceTask.TotalBoxes
PlaceTask.CurrentLayerSequence
PlaceTask.CurrentPalletSequence
PlaceTask.PlacementId
PlaceTask.TargetX
PlaceTask.TargetY
PlaceTask.TargetZ
PlaceTask.TargetR
PlaceTask.TaskRevision
PlaceTask.RequestCommit

PlaceTask.AcceptedSeq
PlaceTask.AcceptResultCode

PlaceTask.DoneSeq
PlaceTask.Result
PlaceTask.ResultCode
PlaceTask.ErrorCode
```

## B.7 强制清托

```text
ClearPallet.RequestSeq
ClearPallet.PalletStationId
ClearPallet.ReasonCode
ClearPallet.RequestCommit
ClearPallet.AcceptedSeq
ClearPallet.AcceptResultCode
ClearPallet.DoneSeq
ClearPallet.ResultCode
```

## B.8 取消/重置/复位

```text
CancelTask.RequestSeq
CancelTask.TargetTaskType
CancelTask.TargetTaskSeq
CancelTask.AcceptedSeq
CancelTask.DoneSeq
CancelTask.ResultCode

ResetTask.RequestSeq
ResetTask.TargetTaskType
ResetTask.TargetTaskSeq
ResetTask.AcceptedSeq
ResetTask.DoneSeq
ResetTask.ResultCode

ResetFault.RequestSeq
ResetFault.TargetDeviceId
ResetFault.AcceptedSeq
ResetFault.DoneSeq
ResetFault.ResultCode
```

---

# 附录 C：核心业务字段字典

## C.1 通用字段

| 逻辑字段 | 类型建议 | 说明 |
| --- | --- | --- |
| RequestSeq | UInt32/UInt64 | 请求幂等序列，具体类型由 PLC-DPS ICD 冻结 |
| AcceptedSeq | 同 RequestSeq | PLC 已接收的请求序列 |
| DoneSeq | 同 RequestSeq | PLC 已完成/失败的请求序列 |
| Barcode | String（字母+数字） | 二维码原值；同时作为初期正式 `BoxFlowId`；最大长度 TBC |
| RobotId | Enum/String | Robot1 / Robot2 |
| PalletStationId | String/UInt | P01/P02 等物理工位编号 |
| ResultCode | Int/Enum | 业务结果 |
| ErrorCode | Int/Enum | 错误原因 |
| TaskRevision | UInt32 | 重规划/任务版本 |

## C.2 物料字段

| 字段 | 说明 |
| --- | --- |
| FinishedMaterialCode | 成品物料型号 |
| PackagingMaterialCode | 码垛包装物料型号 |
| RecipeCode | 码垛配方编码 |
| RecipeVersion | 已发布配方版本 |

## C.3 码垛字段

| 字段 | 说明 |
| --- | --- |
| PalletRegion | 第1层区域 / 第2层区域 |
| LayerNo | 当前码垛层号 |
| BoxesPerLayer | 当前层计划码垛数 |
| TotalBoxes | 整托计划码垛总数 |
| CurrentLayerSequence | 当前箱在本层的序号 |
| CurrentPalletSequence | 当前箱在整托中的累计序号 |
| PlacementId | 配方箱位标识 |
| TargetX/Y/Z/R | 最终放置目标坐标/旋转角 |

## C.4 内部追溯字段

以下建议只由 DPS 内部维护或派生：

- `BoxFlowId`：初期正式直接取 `Barcode` 原值，即 `BoxFlowId = Barcode`，不生成第二套独立单箱 ID；
- PalletCycleId；
- CorrelationId；
- InspectionTransactionId；
- RoutingTransactionId；
- AuditId；
- RecoveryCaseId；
- ConfigurationHash；
- RecipeContentHash。

---

# 结语

本 v2.1.1 正式版已经将 DPS 核心业务闭环和整体系统架构统一为可实施、可追溯、可恢复的生产级基线：

- 从二维码、称重、S2 到上/下抓取点；
- 从抓取点取箱任务到码垛放箱任务；
- 从正常执行到强制清托、取消、重置、故障复位；
- 从 PLC 任务接收确认到最终动作结果；
- 从托盘工位状态到码垛层、序号和 XYZR；
- 从 DPS HMI 操作到 OPC UA 控制命令；
- 从异常断线到 SQLite + PLC 对账恢复；
- 从单箱二维码到 `BoxFlowId = Barcode` 的全链路身份追溯。

本文档已经开发团队和项目领导评审通过。后续 PLC-DPS ICD、详细设计、软件实现、Simulator/HIL、FAT 与 SAT 均应以本版本为基线；若核心业务规则或架构原则发生变化，必须通过正式版本变更流程更新本文档及关联 PRD/SAD。
