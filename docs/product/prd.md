---
documentId: DPS-PRD
title: DPS 产品需求
version: 2.2.0
status: Active
canonical: true
---

# DPS 产品需求

## 多麦智能码垛系统业务基线

**文档版本：** v2.2.0  
**文档状态：** 正式实施基线 · 供 Coding Agent / 开发 / 测试直接执行  
**重编原则：** 以 PRD v2.0.0 与 PRD v2.0.1 为完整需求底座，不删除未被后续正式决策替换的需求；以《DPS 核心业务流程与整体系统架构 正式版 v2.1.1》覆盖其后已评审通过的业务变化；通讯实现边界与《DPS 统一多协议设备通讯架构 正式版 v1.2.0》保持一致。  
**目标实现：** Windows · .NET 10 · ASP.NET Core Windows Service · Vue 3 · TypeScript · Vite · SQLite WAL · HTTPS REST · SignalR · Edge Kiosk + Managed Remote HMI  
**当前现场通信：** PLC ↔ DPS：OPC UA；CAM-01 / CAM-02 / SCALE-01 ↔ DPS：TCP  
**日期：** 2026-08-17  
**新增正式能力：** 多终端工业 HMI、受控远程设备操作、Control Lease、Local Supervisory Authority、终端断线控制收敛、全量操作审计  
**责任组织：** Domec Industrial / 多麦智能制造

> **文档定位：** 本 PRD 是面向后续 Coding Agent、开发、测试、PLC ICD 和 FAT/SAT 的最新产品需求主基线。它不是重新设计一套产品，而是对 v2.0.0、v2.0.1 与已评审通过的核心业务 v2.1.1 做无损重编。凡 v2.0.x 中未被后续正式决策替换的 Material、Packaging Capability、Recipe、Web HMI、安全、备份、升级、测试与交付要求继续有效。
>
> **后续正式业务覆盖：** `BoxFlowId = Barcode`；S1 为二维码工位与称重工位两个物理工位；S2 必须将 `Barcode + UPPER/LOWER` 返回 PLC 并在抓取点由 PLC 再提供 Barcode；Robot1 固定服务上层输送/上层抓取点/第2层区域托盘，Robot2 固定服务下层输送/下层抓取点/第1层区域托盘；最终码垛拆成独立 PickTask 与 PlaceTask；对 PLC 的托盘目标统一使用 PalletStationId；强制清托、取消、重置、故障复位与 Recovery 均属于正式业务。
>
> **现场事实门禁：** 未冻结的 OPC UA NodeId、数据类型、PLC ErrorCode 数值、Seq 位宽、设备 IP/Port、厂家 TCP 命令与帧格式、Barcode 长度、称重 Stable/Quality 语义、机械包络、机器人坐标、安全参数、节拍阈值继续保持 `TBC` / `TODO_SITE_CONFIRMATION`。Coding Agent 不得为“让代码或测试通过”自行生成生产值。

> **v2.2.0 新增正式产品能力：** DPS HMI 不再限定为本机 Edge Kiosk。工控一体机作为 `LocalSupervisory` 本地主控 HMI，授权平板/浏览器可作为 `ManagedRemote` 远程 HMI 接入同一 DPS.Server。所有终端统一通过 HTTPS REST + SignalR 使用同一 Command Runtime；HMI 不得直连 PLC/相机/秤。持续型人工控制必须取得排他的 `ControlLease` 并维持应用层 Heartbeat；终端断线、会话失效或 Lease 超时必须撤销控制权并触发该控制动作定义的受控停止/安全收敛。一次性命令一旦进入 Server Command Runtime，不因终端断线或 Lease 被撤销而自动取消。工控一体机上经认证的 `SuperAdministrator` 具备本地主控权限，可查看、撤销、强制接管远程终端控制权并全局禁止/恢复远程控制；这些高权限动作必须填写原因并完整审计。

## 文档控制

| 项目 | 内容 |
| --- | --- |
| 产品 | DPS · Domec Palletizing System · 多麦智能码垛系统 |
| 文档用途 | 产品范围与业务规则主基线、SAD 输入、Coding Agent 实施、PLC/设备 ICD 输入、测试验收、FAT/SAT |
| 版本 | v2.2.0 |
| 状态 | 正式实施基线 |
| 需求优先级 | P0 必须；P1 重要；P2 增强 |
| 运行模式 | 仅 Automatic / Manual；Paused、Recovery、Faulted、Maintenance 属于状态，不新增半自动模式 |
| 安全边界 | DPS 不替代 PLC / 安全 PLC / 机器人安全控制器 / 硬接线安全回路 |
| 主业务身份 | `BoxFlowId = Barcode`；Barcode 为字母+数字字符串；不再创建第二套业务单箱编号 |
| 现场目标托盘标识 | `PalletStationId`；PalletCycleId 仅为 DPS 内部历史追溯，不作为 PLC 目标托盘号 |

### 修订记录

| 版本 | 日期 | 状态 | 主要变化 |
| --- | --- | --- | --- |
| v2.0.0-DRAFT | 2026-08-10 | 历史基线 | 将 v1.3.0 业务语义完整迁移至 ASP.NET Core + Vue 技术路线，建立 Web HMI、Windows Service Runtime、SQLite WAL、Single Writer、恢复、升级与发布门禁。 |
| v2.0.1-DRAFT | 2026-08-13 | 增量基线 | 在 v2.0.0 上将 S1 修正为二维码工位与称重工位两个物理独立工位，并更新身份交接、状态机、恢复与测试。 |
| 核心业务 v2.1.1 | 2026-08-15 | 已评审通过 | Pick/Place 两阶段任务、S2 Barcode 回传/抓取点再提供、Robot1/2 固定服务域、PalletStationId 单一托盘目标、强制清托/取消/重置、`BoxFlowId=Barcode`。 |
| **PRD v2.1.1** | **2026-08-17** | **正式实施基线** | 完整继承 v2.0.0/v2.0.1 未废止需求，并把 v2.1.1 已批准业务规则直接融合到唯一最新 PRD，供 Coding Agent 读取。 |
| **PRD v2.2.0** | **2026-08-17** | **正式实施基线** | 在 v2.1.1 上新增多终端工业 HMI、LocalSupervisory 本地主控、ManagedRemote 平板、Control Lease、持续控制断线收敛、强制撤权/接管、远程控制总开关、终端身份与全量操作审计；原有生产业务与通讯架构不变。 |

### 历史模型保留与替换说明

| 旧术语/旧模型 | v2.2.0 处理 |
| --- | --- |
| `ProductionPallet` 作为对外“运行托盘编号” | 对外业务目标统一为 `PalletStationId`；原运行周期语义保留为 DPS 内部 `PalletCycle`，用于历史与审计。 |
| 旧版曾具体化 PLC 的跨工位身份实现 | 正式语义仅要求：DPS 在上游工位把 Barcode 返回 PLC；下游工位 PLC 再提供当前纸箱对应 Barcode。PLC 内部保存/关联方式由 PLC ICD 冻结，DPS 不假设 FIFO/队列实现。 |
| 单一 `PalletizingTask` | 拆为 `PickTask` 与 `PlaceTask` 两个独立业务事务和握手。 |
| 旧版候选独立单箱业务 ID | 首期取消；正式业务身份为 `BoxFlowId = Barcode`。如数据库需要技术主键，只能作为内部存储键，不能形成第二套业务身份。 |
| S2 只返回 UPPER/LOWER | 更新为返回 `Barcode + UPPER/LOWER`；抓取点到位时 PLC 再把当前 Barcode 提供给 DPS。 |
# 1. 一页业务全景

DPS 是运行于 Windows 工业一体机的上层码垛 WCS/HMI。系统负责 Material 主数据、Packaging Capability、版本化码垛配方、托盘工位运行事实、二维码采集、称重与 NG 判定、S2 上下层分流、抓取点单箱身份恢复、PickTask、放箱前重新规划、PlaceTask、PLC 业务握手、设备通讯、报警、追溯、权限、诊断、备份、升级和异常恢复。

生产运行以 `Domec.DPS.Server.exe`（.NET 10 / ASP.NET Core Windows Service）为唯一后台 Runtime；Vue 3 + TypeScript 可运行于工控一体机 Edge Kiosk（`LocalSupervisory`）或已登记授权的平板/浏览器（`ManagedRemote`），仅承载显示、查询和授权用户输入。任何 HMI 关闭、刷新、休眠或 SignalR 中断不得清空设备连接、生产状态机或已提交业务事实。

正式端到端主线：

```mermaid
flowchart LR
  A[包装/前处理] --> QR[二维码工位\nPLC 到位]
  QR --> CAM1[DPS 触发 CAM-01]
  CAM1 --> B1[Barcode\nBoxFlowId = Barcode]
  B1 --> PLC1[DPS 返回 Barcode 给 PLC]
  PLC1 --> SCALEARR[称重工位\nPLC 到位 + 当前 Barcode]
  SCALEARR --> SCALE[DPS 触发 SCALE-01]
  SCALE --> DEC{身份 + 重量规则}
  DEC -->|NG| NG[PLC 执行 NG]
  DEC -->|CONTINUE| S2ARR[S2 到位]
  S2ARR --> CAM2[DPS 触发 CAM-02]
  CAM2 --> ROUTE[DPS 计算 UPPER/LOWER]
  ROUTE --> PLC2[DPS 返回 Barcode + Route 给 PLC]
  PLC2 -->|UPPER| UP[上层输送/上层抓取点]
  PLC2 -->|LOWER| LOW[下层输送/下层抓取点]
  UP --> PICK1[PLC 到位 + Barcode\nRobot1 PickTask]
  LOW --> PICK2[PLC 到位 + Barcode\nRobot2 PickTask]
  PICK1 --> HELD[Pick 完成\nHeldByRobot]
  PICK2 --> HELD
  HELD --> REPLAN[重新读取托盘工位\n重新计算目标/层/序号/XYZR]
  REPLAN --> PLACE[PlaceTask]
  PLACE --> DONE[PLC Done + SQLite 事务提交\n托盘进度推进]
```

正式固定映射：

```text
Robot1 = 上层输送线 = 上层抓取点 = 第2层区域托盘
Robot2 = 下层输送线 = 下层抓取点 = 第1层区域托盘
```

核心产品原则：

1. `BoxFlowId = Barcode`，Barcode 为单箱业务身份；活动流程中不得无控制地产生相同 Barcode 的第二个活动 BoxFlow。
2. PLC 是到位、物理动作与完成结果的权威；DPS 是业务规则、任务计划与已提交业务事实的权威。
3. Write Success、PLC Accepted、机械 Completed、SQLite Commit 是四个不同事实。
4. PickTask 与 PlaceTask 独立；PLC 返回 Accepted 后，DPS 本地任务进入 Executing，不要求 PLC 再返回 Executing。
5. Pick 成功后纸箱可能处于 `HeldByRobot`；未完成 Place 前，该机械手不得开始下一箱 Pick。
6. Place 下发前必须重新确认 PalletStation 状态；Pick 期间发生清托、锁定、满托或故障时，旧放箱计划作废并重新规划。
7. 对 PLC 的托盘目标只使用 `PalletStationId`；内部 `PalletCycleId` 只用于历史追溯。
8. Unknown / ReconciliationRequired 是正式状态；超时、断线、ACK 丢失时禁止猜测结果。
9. 配方、包装尺寸、能力边界、协议参数、错误码映射均版本化治理。
10. Local-First：生产运行不依赖互联网、CDN 或云服务。
# 2. 产品定位、目标与非目标

## 2.1 产品定位

DPS 不是机器人运动控制器，也不是纯数据看板。它是码垛单元的上层业务控制与工业 HMI：负责业务身份、质量判定、分流、物料与配方、托盘工位运行事实、Pick/Place 任务规划、目标位姿、通讯协调、恢复、追溯和运维；实时运动、安全互锁和低层执行由 PLC、机器人控制器和安全系统负责。

## 2.2 产品目标

1. 建立“二维码工位 → 称重/NG → S2 → 抓取点 → PickTask → HeldByRobot → 重新规划 → PlaceTask → 托盘完成”的可确定、可追溯、可恢复闭环。
2. 建立统一 Material 主数据，使成品与包装物料职责清晰。
3. 建立版本化 Packaging Capability 和通用 RecipeVersion 配方引擎。
4. 使用 PalletStation 表达生产目标工位，使用内部 PalletCycle 区分同一工位历次物理托盘周期。
5. 使所有 PLC 副作用命令具备明确的 Requested / Accepted / Completed|Failed / Unknown 证据链。
6. 在低成本 Windows 工业一体机上稳定运行，支持离线部署、故障诊断、备份恢复和原子升级回滚。
7. 为 Coding Agent 提供可直接实现与验证的 P0/P1/P2 需求、状态机、不变量和验收门禁，减少隐式推断。

## 2.3 非目标

- 不直接驱动电磁阀、电机、气缸、变频器、安全继电器或安全回路。
- 不在 DPS Server、Vue HMI、SignalR 或浏览器中实现安全额定急停、安全门、光栅、安全速度或机器人安全防碰撞。
- 不计算机器人完整轨迹、伺服插补或安全运动学。
- 不建设 WMS/MES/ERP 或云多工厂平台；平板/浏览器仅作为受控 HMI Client，不形成绕过 DPS.Server 的独立“移动主控”。
- 不负责上游 Barcode 打印。
- 不以 3D 作为生产闭环唯一信息源。
- 不在未拿到 ICD/厂家协议时虚构 NodeId、ErrorCode、IP/Port、TCP 帧或机械参数。
- 不默认支持混合 SKU 同托盘；如未来需要另立需求和配方策略。
# 3. 系统边界与全线拓扑

## 3.1 控制责任

| 对象/能力 | DPS | PLC / Robot / Safety |
| --- | --- | --- |
| 二维码工位到位 | 订阅 PLC 到位/ReqSeq，幂等创建/推进 BoxFlow | 传感器权威判断并通过 OPC UA 上报 |
| CAM-01 | 到位后通过设备通讯层触发/读取/解析 | 不负责 DPS 业务解析 |
| 上游 Barcode 交接 | 保存 Barcode，并把结果返回 PLC | 接收 Barcode；其内部如何保存并与后续纸箱关联由 PLC ICD 冻结 |
| 称重工位到位 | 接收 PLC 到位 + 当前纸箱 Barcode，校验身份后触发 SCALE-01 | 提供当前纸箱对应 Barcode |
| S1 判定 | 结合身份、配方/重量规则、Stable/Quality 输出 CONTINUE/NG | 执行物理继续/NG，返回物理完成证据 |
| S2 | 触发 CAM-02，解析 Barcode，计算 UPPER/LOWER，并向 PLC 返回 Barcode+Route | 执行上下层分流；抓取点到位时再提供当前 Barcode |
| PickTask | 生成业务任务；Accepted 后本地 Executing；等待 Done/Failed | 执行抓取并返回接收/完成/失败 |
| Place 规划 | Pick 成功后重新确认 PalletStation，计算层/序号/XYZR | 提供工位/机器人当前物理状态 |
| PlaceTask | 生成并下发放箱任务；Done 经 SQLite 事务提交后推进托盘进度 | 执行放箱并返回接收/完成/失败 |
| 强制清托/Cancel/Reset/FaultReset | HMI 入口、权限/模式/状态校验、命令追踪与审计 | 执行具体 PLC 控制流程并返回结果 |
| 安全 | 只读显示、命令前置门禁 | 最终安全权威 |

## 3.2 当前物理业务拓扑

```mermaid
flowchart LR
  IN[包装/前处理] --> QR[二维码工位\nCAM-01]
  QR --> LINE1[输送]
  LINE1 --> SCALE[称重工位\nSCALE-01]
  SCALE -->|NG| NG[NG 支路]
  SCALE -->|CONTINUE| S2[S2\nCAM-02]
  S2 -->|UPPER| U[上层输送]
  S2 -->|LOWER| L[下层输送]
  U --> P1[上层抓取点]
  L --> P2[下层抓取点]
  P1 --> R1[Robot1]
  P2 --> R2[Robot2]
  R1 --> P2F[第2层区域托盘工位]
  R2 --> P1F[第1层区域托盘工位]
```

当前通信：

```text
DPS ↔ PLC       OPC UA
DPS ↔ CAM-01    TCP
DPS ↔ SCALE-01  TCP
DPS ↔ CAM-02    TCP
PLC → Robot/输送/NG/现场执行机构
```

Robot1、Robot2、输送和托盘执行可在 DPS 中建模为 PLC 下的逻辑设备域，但这不意味着 DPS 必须分别直连机器人控制器。

## 3.3 事实权威顺序

1. 安全与物理动作：PLC / Robot / Safety 系统。
2. 已提交生产业务事实：DPS SQLite。
3. 当前设备实况：DeviceStateStore/PLC/设备协议输入，必须带质量、新鲜度和连接世代。
4. Runtime 内存状态：可由 1～3 重建。
5. Vue/Pinia：只读投影与交互缓存，不是事实源。

## 3.4 现场布局参考

RC3/既有 CAD 布局可以作为 UI 空间与交互参考，但不得作为 NodeId、世界坐标、机械包络、安全距离和机器人可达性的工程依据。
# 4. 产品原则

1. **Alarm Always Wins**：严重活动报警优先于统计、动画和 3D。
2. **Safety Before Convenience**：高风险动作必须先通过后端权限、模式、状态、质量和现场互锁门禁。
3. **2D First**：2D 是 P0 生产视图；3D 可关闭、可延迟加载、可降级。
4. **Single Source of Truth**：每个业务字段只存在一个主维护源；发布版本只读快照不得成为第二份可编辑主数据。
5. **Box Identity Is Barcode**：首期 `BoxFlowId = Barcode`，不额外生成第二套业务单箱编号。
6. **Routing Is Not Palletizing**：S1/S2 不提前锁定最终 PalletStation/Layer/XYZR。
7. **Pick Is Not Place**：取箱和放箱是两个独立事务、独立 Seq、独立错误与恢复路径。
8. **Accepted Creates Local Executing**：PLC Accepted 后 DPS 本地进入 Executing；不要求 PLC 再发 Executing。
9. **Write Success Is Not Completion**：协议成功、PLC 接收、物理完成、业务落库分别建模。
10. **HeldByRobot Is First-Class**：Pick Done 到 Place Done 之间的“机器人持箱”是正式业务状态。
11. **Replan Before Place**：Place 下发前必须重新验证 PalletStation 并计算最终目标。
12. **Unknown Is First-Class**：无法证明最终状态时进入 Unknown / ReconciliationRequired。
13. **Configuration Over Hardcode**：能力、配方、绑定、错误映射、超时与现场参数受版本治理。
14. **No Silent Override**：越过机械绝对能力、质量门禁或安全边界不得通过普通“强制”按钮绕过。
15. **One Control Plane**：本机 Kiosk、平板和其他授权 HMI 必须进入同一认证、权限、Control Lease、Command Runtime、PLC 合同和审计链路；禁止终端拥有旁路控制通道。
16. **Local Supervisory Authority**：工控一体机是本地主控 HMI；只有 `LocalSupervisory` 终端上的 `SuperAdministrator` 才可强制撤销/接管远程控制或全局禁用远程控制。
17. **Lease Before Continuous Control**：Jog、手动输送、保持动作等持续型控制必须先取得排他 ControlLease，并以 Heartbeat/Dead-man 语义维持。
18. **Disconnect Is Not Cancel**：终端断线只影响终端会话/控制租约；已经进入 Command Runtime 的一次性命令继续由 Server 跟踪至 Completed/Failed/Unknown。
19. **Audit Every Side Effect**：任何改变生产、设备、控制权、配置、权限或恢复状态的操作必须关联用户、终端、目标对象、CommandId/CorrelationId 和最终结果。
20. **SignalR Is the Realtime Contract**：HMI 实时通道统一使用 SignalR；业务层不再设计独立 Raw WebSocket API。
# 5. 用户、权限与运行模式

## 5.1 角色

| 角色 | 主要职责 | 典型限制 |
| --- | --- | --- |
| 操作员 | 生产值守、报警确认、托盘工位/换托、查看追溯 | 不编辑配方、能力参数、通信参数和手动点动 |
| 工程师 | 物料、配方、层型、经授权手动控制、标定、设备诊断、运行能力范围 | 不管理系统级账号策略和软件发布治理 |
| 管理员 | 用户、权限、系统配置、机械能力参数、备份恢复、升级回滚 | 默认无“远程控制强制接管”权；仍受 PLC 安全互锁和审计约束 |
| 超级管理员 `SuperAdministrator` | 本地主控权限管理、查看全部 Control Lease、强制撤销/接管远程终端控制、禁用/恢复远程控制、终端信任治理 | **只有在 `LocalSupervisory` 工控一体机终端上登录并通过近期再认证后才生效**；不能绕过 PLC/Safety 安全边界 |

## 5.2 运行模式

系统只存在：

- 自动模式：执行自动生产流程；禁止危险工程调试和点动。
- 手动模式：允许经授权的手动控制、标定和工程调试；停止创建新的自动码垛任务。

暂停、恢复、故障、对账属于生产/业务状态，不是第三种运行模式。

## 5.3 高风险操作

以下动作必须经过 Application 层统一权限管道：能力参数激活、机械绝对边界修改、配方发布、强制清托/换托相关受控操作、标定、受控 PLC 写入、设备主动调试、备份恢复、升级回滚。高风险动作至少记录用户、角色、时间、原因、前后值、CommandId/CorrelationId 和最终结果。

## 5.4 HMI 终端类型、信任等级与授权

DPS 将“用户权限”和“终端信任”作为两个独立维度。某用户有某项权限，不代表可从任意终端执行该操作。

| TerminalType / Trust | 典型终端 | 允许范围 |
| --- | --- | --- |
| `LocalSupervisory` | 工控一体机 Edge Kiosk | 全部本地生产 HMI；经 SuperAdministrator 认证后可管理全局控制权、撤销/接管 Remote Lease、禁用/恢复远程控制 |
| `ManagedRemote` | 已登记并批准的生产平板/受管浏览器 | 监控、报警、业务操作；根据用户角色、终端策略、运行模式和目标设备策略申请 ControlLease 后执行允许的远程控制 |
| `Untrusted/Unregistered` | 未登记普通浏览器 | 默认拒绝设备控制；可按部署策略完全拒绝登录，或仅开放低风险只读能力 |

P0 规则：

- `TerminalId` 必须是 Server 端登记的稳定身份，不能只用 IP 作为终端身份；
- Client IP、User-Agent、ClientVersion 作为审计辅助属性，不替代 TerminalId；
- Remote Control 默认只允许受信任的厂内/工业局域网终端；互联网远程控制不在本版范围内；
- SuperAdministrator 的控制权管理能力必须同时满足：`UserRole=SuperAdministrator + TerminalTrust=LocalSupervisory + RecentReAuthentication`；
- 普通用户即使登录 LocalSupervisory，也不自动获得超级管理员能力；
- SuperAdministrator 即使从 ManagedRemote 登录，也不得执行 `ForceTakeover`、`RevokeRemoteControl`、`DisableRemoteControl` 等本地主控专属动作。
# 6. 物料管理（由“产品管理”重构）

## 6.1 业务定义

“产品管理”在正式产品中定义为 **物料管理（Material Management）**。成品和纸箱包装均是独立物料，不采用“成品 + 包装子表”的专用数据结构。

示例：

```text
Material XMSU7
类型：成品物料
名称：手机型号 XMSU7

Material XMSU7BZ
类型：包装物料
名称：XMSU7 手机包装盒/纸箱
尺寸：由该物料自身维护
```

## 6.2 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| MAT-001 | P0 | 系统必须以 Material 为统一主数据实体，至少支持“成品物料、包装物料”两种业务类型。 | 同一页面可创建两种类型并按类型筛选。 |
| MAT-002 | P0 | MaterialCode 必须唯一、不可为空；已被配方/生产引用的物料不得物理删除。 | 重复编码被拒绝；引用物料仅允许停用。 |
| MAT-003 | P0 | 包装物料必须支持 Length、Width、Height、单位、状态和备注；这些字段描述纸箱物料自身几何规格。 | 正数、单位、精度和范围校验生效。 |
| MAT-004 | P0 | 成品物料与包装物料均可维护 Barcode/GTIN 或识别映射信息，但不得默认 Barcode=MaterialCode。 | 未配置映射时系统不进行字符串猜测。 |
| MAT-005 | P0 | 包装物料尺寸必须由 Material 主数据维护，配方不得创建第二套可编辑长宽高。 | 配方页面尺寸字段为只读引用。 |
| MAT-006 | P0 | 包装物料启用“可用于码垛”前必须通过当前有效 Packaging Capability Profile。 | 超出运行允许范围时不能被新配方发布使用。 |
| MAT-007 | P1 | 物料支持 CSV/JSON 导入导出、模板校验和批量停启用。 | 导入错误返回行级/字段级原因。 |
| MAT-008 | P1 | 物料详情显示反向引用：被哪些配方版本、托盘周期、批次和追溯记录使用。 | 引用关系可查询且历史不可丢失。 |
| MAT-009 | P1 | 如现场需要记录空包装物料自重，可维护可选 TareWeight；该值与 A～L 表“单重”语义严格区分。 | UI/导出明确标注“空包装自重”，不会被默认用于 S1 包装成品重量判定。 |
| MAT-010 | P0 | 系统不得把 A～L 表中的“单重”自动迁移为 PackagingMaterial 自重。 | 旧数据迁移必须先确认语义，未确认时保持待映射。 |

## 6.3 字段建议

| 字段 | 说明 |
| --- | --- |
| MaterialId | 内部不可变 ID |
| MaterialCode | 业务物料编码，例如 XMSU7 / XMSU7BZ |
| MaterialName | 名称 |
| MaterialType | FinishedGoods / Packaging / 扩展类型 |
| BarcodeRuleId | 可选识别规则 |
| Length / Width / Height | 包装物料必填；单位 mm；纸箱几何唯一主数据源 |
| TareWeight | 可选；空包装物料自重，kg；不等于包装成品单元标称重量 |
| UnitOfMeasure | 件、箱等 |
| EnabledForPalletizing | 是否允许进入码垛配方 |
| State | 启用 / 停用 |
| CreatedAt / UpdatedAt | 时间 |
| Revision | 主数据修订号 |

## 6.4 字段归属与派生规则

为避免物料、配方和运行数据形成多份可冲突事实，DPS 对包装与码垛字段采用以下唯一归属：

| 字段 | 业务归属 | 维护方式 | 规则 |
| --- | --- | --- | --- |
| 长 / 宽 / 高 | PackagingMaterial | 工程师维护 | 纸箱物料几何主数据；RecipeVersion 只读引用并在发布时快照。 |
| 码垛层数 | RecipeVersion.LayerCount | 工程师维护 | 配方输入参数；发布后版本不可原地修改。 |
| 码垛数量/层 | LayerPattern 派生 | 系统计算 | 由该层型实际 BoxPlacement 数量得到；奇偶层型数量允许不同。 |
| 总数 | RecipeVersion 派生 | 系统计算 | 按 LayerRule 展开全部层后对 BoxPlacement 求和，不允许独立手工覆盖。 |
| 总高 | RecipeVersion 派生 | 系统计算 | 由包装高度与实际层序计算；作为配方发布校验结果，不允许独立手工覆盖。 |
| 单重 | RecipeVersion.NominalPackedUnitWeight | 工程师维护 | 表示装入成品后的完整包装单元标称重量；不是空纸箱自重。 |
| 实际重量 | InspectionTransaction.ActualWeight | SCALE-01 采集 | 单箱运行事实，只用于判定/追溯，不回写物料或配方主数据。 |
| 最大/最小尺寸能力 | PackagingCapabilityProfile | 受控配置 | 版本化、可审计；运行范围不得超出机械绝对能力。 |
# 7. 包装物料能力配置（Packaging Capability Profile）

## 7.1 设计目的

历史资料出现过“最小 110×330×135 mm、最大 693×455×525 mm”的能力表达。本版明确：**这些数字不得写死在配方代码中，最大/最小必须可调整、可版本化、可审计。**

同时，A～L 已确认规格中 B/C/H 的水平短边小于 330 mm，因此历史“110×330×135”不能未经解释地直接实现为 `LengthMin=110 / WidthMin=330 / HeightMin=135` 的逐轴硬限制。系统必须支持明确的水平尺寸方向策略。

## 7.2 两级能力模型

```text
机械绝对能力边界 Mechanical Envelope
       ↓ 运行允许范围必须是其子集
运行允许能力 Operational Profile
       ↓
物料启用校验 / 配方发布校验 / 托盘周期激活校验
```

- 机械绝对能力：由机械、抓具、输送和机器人能力共同确认；管理员/授权工程人员才能变更。
- 运行允许能力：工程师/管理员可在机械边界以内调整，用于当前项目工艺限制。
- 两者均采用版本化配置；激活新版本必须记录变更原因和审批信息。

## 7.3 水平尺寸方向策略

支持至少两种策略：

1. **NormalizedHorizontalSides（推荐）**：`LongSide=max(L,W)`，`ShortSide=min(L,W)` 后校验，适用于纸箱可在水平面旋转且 L/W 命名不应成为能力障碍的场景。
2. **AxisLocked**：严格按 Length / Width 固定机械方向校验，仅在现场确认输送方向和抓取方向固定时启用。

若采用 Normalized 模式，历史表达可作为候选初始值解释为：

```text
LongSide   330 ～ 693 mm
ShortSide  110 ～ 455 mm
Height     135 ～ 525 mm
```

以上初始值仍属于待机械确认参数，不作为软件硬编码常量。

## 7.4 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| CAP-001 | P0 | 纸箱/包装物料最小与最大尺寸必须可配置，不得硬编码。 | 修改配置无需重新编译。 |
| CAP-002 | P0 | 系统必须区分机械绝对能力与运行允许能力；运行范围不得超出机械范围。 | 超界保存/激活被阻断。 |
| CAP-003 | P0 | 尺寸能力必须支持 NormalizedHorizontalSides 与 AxisLocked 策略。 | A～L 校验可按配置得到可解释结果。 |
| CAP-004 | P0 | 能力配置采用 Draft → Active → Superseded 生命周期；Active 版本不可原地修改。 | 每次调整形成新版本和差异。 |
| CAP-005 | P0 | 激活能力配置前必须处于手动模式、无正在执行的自动命令，并通过权限、二次确认和审计。 | 自动模式下无法激活。 |
| CAP-006 | P0 | 新能力版本激活后，现有 Published Recipe 必须重新评估并标记 Valid / NeedsRevalidation。 | 不静默修改配方内容。 |
| CAP-007 | P0 | 未通过当前能力复核的配方不得用于创建新的 PalletCycle。 | 新托盘周期绑定被阻断并显示原因。 |
| CAP-008 | P1 | 能力配置可扩展包装成品单元重量范围、最大码垛高度、允许旋转、最小间隙等字段。 | Schema 可版本化扩展。 |

## 7.5 配置变更影响

能力范围被收窄时：

- Draft 配方立即重新校验。
- Published 配方内容保持不可变，但运行资格标记为 NeedsRevalidation。
- 已完成历史生产不受影响。
- 正在执行的自动生产不得通过中途激活能力版本被静默改变；能力版本激活应在手动模式和受控停机窗口完成。
# 8. 托盘规格、托盘工位与托盘周期

## 8.1 三个概念必须分离

| 概念 | 定义 | 是否发送给 PLC 作为目标 |
| --- | --- | --- |
| `PalletType` | 托盘物理规格、尺寸、允许层高等主数据 | 通常否；按 ICD 需要可传规格编码 |
| `PalletStation` | 现场固定托盘物理工位，如 P01/P02 | **是，唯一目标托盘标识** |
| `PalletCycle` | DPS 内部表示某 PalletStation 上一块具体物理托盘从启用到满托/强制清托结束的历史周期 | **否**，只用于内部追溯 |

历史 `ProductionPallet` 所承载的“物理托盘运行周期”信息不删除，而是归并为 `PalletCycle`；不再对 PLC 或操作员暴露第二套“运行托盘编号”。

是否可继续生产由 `PalletStation` 当前状态判断，例如：Enabled、PalletPresent、Runnable、Faulted、Locked、Full、ActiveRecipeVersionId、CurrentLayer、CurrentLayerCount、TotalPlacedCount、TargetTotalCount、StateVersion。

## 8.2 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| PAL-001 | P0 | 每个 PalletStation 具有唯一 `PalletStationId`，作为 DPS 与 PLC 的托盘目标标识。 | PLC Place/Clear 等合同不得同时传第二套“运行托盘号”。 |
| PAL-002 | P0 | PalletStation 运行状态必须可持久化/恢复，并包含单调递增或等价的 `StateVersion`。 | 状态变化后旧放箱计划可被识别为过期。 |
| PAL-003 | P0 | PalletCycle 在新托盘开始时创建，在满托、强制清托或经批准的周期终止时结束。 | 同一工位连续两块物理托盘的历史可区分。 |
| PAL-004 | P0 | PalletCycle 绑定已发布 RecipeVersion；周期内不得因配方原地编辑而漂移。 | 历史任务可恢复当时配方版本。 |
| PAL-005 | P0 | Place 下发前重新验证 PalletStation 可用性、配方/物料匹配、未满、无故障、未锁定。 | 任一变化使旧计划失效并重新规划。 |
| PAL-006 | P0 | Place Done 经业务事务提交成功后才能推进 CurrentLayerCount/TotalPlacedCount。 | PLC Done 回调本身不直接 +1。 |
| PAL-007 | P0 | 满托后 PalletStation 进入不可继续放箱状态，等待物理换托/PLC 状态恢复和新 PalletCycle。 | 满托后不会继续生成 PlaceTask。 |
| PAL-008 | P0 | 强制清托可在未满时提前终止 PalletCycle；必须记录原因、用户、实际数量、PLC 结果。 | 审计与追溯完整。 |
| PAL-009 | P1 | HMI 显示工位、当前周期、配方、层、层内序号、总数、目标总数、状态版本和阻断原因。 | 页面可解释“为什么不可码放”。 |
# 9. 码垛配方引擎

## 9.1 配方职责

码垛配方描述：**某成品物料使用某包装物料，在某托盘规格上，按照哪些层型和层规则进行码垛，并经过哪些校验后允许生产。**

配方不是纸箱主数据，也不是机器人轨迹文件。

## 9.2 配方核心字段

```text
RecipeVersion
├─ RecipeCode / Version / Status
├─ FinishedMaterialId
├─ PackagingMaterialId
├─ PackagingMaterialRevision / DimensionSnapshot
├─ PalletTypeId
├─ CapabilityProfileVersion
├─ NominalPackedUnitWeight
├─ LayerCount
├─ LayerPatterns
├─ LayerRule
├─ BoxGap / EdgeClearance
├─ Placements(X,Y,ZOffset,R,Sequence,LabelDirection)
├─ DerivedMetrics(BoxCountByPattern / TotalBoxes / CalculatedStackHeight)
├─ ValidationResult / RuleVersion / ContentHash
└─ CreatedBy / ApprovedBy / PublishedAt / ChangeReason
```

## 9.3 配方与物料关系

- `FinishedMaterialId`：业务成品，例如 XMSU7。
- `PackagingMaterialId`：机器人实际抓取并码放的包装物料，例如 XMSU7BZ。
- 包装长/宽/高从 Packaging Material 读取，配方中只读显示。
- `NominalPackedUnitWeight` 属于 RecipeVersion，表示“成品 + 包装物料”形成的完整包装单元标称重量；若包装物料另有 `TareWeight`，仅表示空包装自重。
- RecipeVersion 发布时保存包装物料修订号及尺寸快照，同时冻结 `NominalPackedUnitWeight`，用于历史可重复性；这些快照不反向修改主数据。
- 同一个成品可存在多个配方；同一个包装物料也可被多个配方引用。

## 9.4 层型、层规则、垛型与配方术语

| 术语 | 定义 |
| --- | --- |
| LayerPattern 层型 | 单层纸箱的二维/局部三维布局，包含各箱位 XYZR、顺序、标签方向。 |
| LayerRule / Palletizing Layer Rule 码垛层规则 | 决定第 N 层使用哪个层型，例如奇偶层交替。 |
| StackPattern 垛型 | 将层规则展开后的整托层序列与所有箱位结果，可用于预览和验收。 |
| RecipeVersion 码垛配方版本 | 成品物料 + 包装物料 + 托盘规格 + 层型 + 层规则 + 校验与版本治理。 |

## 9.5 层规则

首版必须支持：

- SinglePatternRepeat：单层型重复，例如 A/A/A/A。
- OddEvenAlternating：奇偶层交替，例如 A/B/A/B/A/B。

首版建议支持：

- CyclicSequence：自定义周期，例如 A/B/C/A/B/C。
- ExplicitByLayer：逐层指定，例如 A/A/B/C/A。

奇偶层示例：

```text
LayerPattern A = 奇数层层型
LayerPattern B = 偶数层层型

第1层 → A
第2层 → B
第3层 → A
第4层 → B
...
```

## 9.6 配方功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| RCP-001 | P0 | 配方必须选择 FinishedMaterial、PackagingMaterial 和 PalletType。 | 缺任一字段不能进入 ReviewReady。 |
| RCP-002 | P0 | PackagingMaterial 必须是启用且通过当前能力配置的包装物料。 | 不合格物料不可发布。 |
| RCP-003 | P0 | 配方中包装尺寸为只读引用，并在版本发布时保存尺寸快照。 | 修改物料后历史配方仍能还原原尺寸。 |
| RCP-004 | P0 | 配方采用 Draft → ReviewReady → Approved → Published → Disabled 生命周期。 | Published 不可原地修改。 |
| RCP-005 | P0 | 2D 编辑器必须支持层型创建、复制、删除、箱体拖放、旋转、对齐、吸附、顺序和偏移。 | 不启用 3D 也能完成全部配方编辑。 |
| RCP-006 | P0 | 必须支持 SinglePatternRepeat 与 OddEvenAlternating。 | 可创建 A/B 层型并自动展开 N 层。 |
| RCP-007 | P1 | 支持 CyclicSequence 与 ExplicitByLayer。 | 规则展开结果稳定且可预览。 |
| RCP-008 | P0 | 总箱数必须由展开后的 BoxPlacement 自动计算，不允许作为独立事实手工冲突输入。 | 修改层型后总数自动更新。 |
| RCP-009 | P0 | 理论总高必须由包装高度与层数/层结构计算，显示为派生字段。 | 与已知 A～L 基线一致。 |
| RCP-010 | P0 | 发布校验至少覆盖能力范围、越界、重叠、间隙、层序、总高度、标签方向、支撑率、重心和必填数据。 | 任一阻断项存在时不能发布。 |
| RCP-011 | P0 | 发布前必须校验包装物料和 CapabilityProfileVersion 的有效性。 | 过期/NeedsRevalidation 不能用于新托盘。 |
| RCP-012 | P0 | 发布记录父版本、修改原因、规则版本、内容哈希、物料修订、发布人和时间。 | 任一生产记录可追溯到精确版本。 |
| RCP-013 | P1 | 支持配方复制、版本差异、历史引用和从历史版本创建新修订。 | 历史版本不可直接篡改。 |
| RCP-014 | P1 | 支持 JSON 导入导出，包含 SchemaVersion、MaterialCode、PalletType、LayerPattern、LayerRule 和哈希。 | 不兼容 Schema 被明确拒绝。 |
| RCP-015 | P0 | 配方必须支持 `NominalPackedUnitWeight`；当当前 S1 重量策略选择“配方标称包装单元重量”作为参考时，该字段为发布必填。 | 空值/非正值时对应重量策略下禁止发布；生产追溯可还原该版本重量。 |
| RCP-016 | P0 | “码垛数量/层、总数、总高”必须是配方引擎派生结果，不得作为可与层型冲突的独立主数据。 | 修改 LayerPattern、LayerRule 或 LayerCount 后三项实时重算；发布结果与展开垛型一致。 |

## 9.7 几何与可执行性原则

- 托盘局部坐标原点与轴方向必须由标定规范统一。
- XY 表示纸箱底面中心或经签字确认的统一参考点；Z 表示纸箱底面目标高度；R 为绕世界 Z 轴旋转。
- R 标准化为 `[-180°,180°)`；允许方向由配方/能力配置决定。
- DPS 计算最终纸箱目标位姿，不负责抓手 TCP 的接近高度、真空补偿和运动轨迹。
- 机器人可达性、抓具覆盖、负载和实体碰撞所需的机械参数必须在正式生产算法阶段接入；无参数时不得伪造“可执行”。
# 10. 批次与物料/配方约束

批次继续保留，但业务主体从 Product 调整为 FinishedMaterial。

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| BAT-001 | P0 | 批次维护 FinishedMaterial、计划数量、实际数量、状态、起止时间和来源。 | 逐箱追溯可回溯到批次。 |
| BAT-002 | P0 | 若存在活动批次，当前 PalletCycle 绑定的 RecipeVersion.FinishedMaterial 必须与批次一致。 | 不一致的托盘周期激活被阻断。 |
| BAT-003 | P0 | 换批/结班不得修改已在执行中的托盘周期配方版本。 | 现有 PalletCycle 按策略完成或受控结束。 |
# 11. S1 · 二维码采集、称重与 NG 分流

## 11.1 业务职责与两个物理工位

S1 的最终业务结果仍是 `CONTINUE / NG`，但必须拆成两个物理独立工位：

```text
二维码相机工位
PLC 到位 → DPS 触发 CAM-01 → 获取 Barcode → 持久化 → DPS 返回 Barcode 给 PLC

称重工位
PLC 到位 + 当前纸箱 Barcode → DPS 身份校验 → 触发 SCALE-01 → 重量/质量判定 → CONTINUE/NG → PLC 物理执行
```

禁止实现成“CAM-01 与 SCALE-01 同工位并行采集”。

## 11.2 跨工位身份规则

- `BoxFlowId = Barcode`。
- DPS 在二维码工位把 Barcode 返回 PLC。
- 到称重工位时，PLC 必须向 DPS 提供**当前纸箱对应 Barcode**。
- DPS 不规定 PLC 内部使用 FIFO、寄存器队列、站内状态还是其他机制完成纸箱/Barcode 关联；该实现属于 PLC 设计并在 ICD 冻结。
- DPS 不得用“最近时间的一箱”“队列第一箱”等推测代替 PLC 明确提供的身份。
- 收到与活动 BoxFlow 不匹配的 Barcode 时进入 `IdentityMismatch / ReconciliationRequired`，不得继续默认 CONTINUE/NG。

## 11.3 重量规则

重量判定策略必须配置化并版本化：

- 参考重量来源可以是 Barcode 业务字段、`RecipeVersion.NominalPackedUnitWeight` 或经评审的其他字段；
- 公差支持绝对值、百分比或上下限模式；
- SCALE-01 只有 Stable/Quality 满足已冻结协议语义时才可作为有效输入；
- 不得使用上一箱重量、旧缓存或 Stale 值补齐当前箱失败；
- 每次判定追溯 WeightReferenceSource、ReferenceValue、ToleranceRuleVersion、ActualWeight、Quality、Decision。

## 11.4 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| INS-001 | P0 | PLC 通过独立 QrReqSeq 通知二维码工位到位，DPS 幂等创建/推进 BoxFlow。 | 重复 Seq 不重复触发相机和不生成第二个业务效果。 |
| INS-002 | P0 | DPS 只在二维码到位请求有效时触发 CAM-01。 | 相机后台数据不自行开启生产事务。 |
| INS-003 | P0 | 成功 Barcode 必须形成 `BoxFlowId=Barcode` 并持久化，再通过 OPC UA 返回 PLC。 | Server 重启后不需要重复读码才能恢复身份。 |
| INS-004 | P0 | PLC 在称重工位通过独立 ScaleReqSeq 提供当前 Barcode；DPS 必须先验证身份再触发 SCALE-01。 | 身份不一致时不称重或不判正常结果。 |
| INS-005 | P0 | SCALE-01 的实际重量必须满足新鲜度、Stable、Quality 要求。 | Bad/Stale/Unstable 不可被当作有效重量。 |
| INS-006 | P0 | DPS 输出 CONTINUE/NG 及原因，并通过独立结果 Seq 返回 PLC。 | Write 成功不记物理完成。 |
| INS-007 | P0 | PLC 必须返回物理继续/NG 的完成证据；DPS 消费完成后提交业务完成事实。 | 重复完成反馈不重复提交。 |
| INS-008 | P0 | 读码失败、称重超时、解析失败、IdentityMismatch 均不得默认判 OK。 | 进入明确失败/Unknown/Recovery。 |
| INS-009 | P0 | NG 业务结果与设备故障报警分离。 | 重量不合格不等于通讯故障。 |
| INS-010 | P0 | 重量基准必须能唯一解析；歧义时不得猜测。 | 返回明确业务错误。 |
| INS-011 | P1 | HMI 显示上游 Barcode、称重工位 PLC Barcode、重量、偏差、规则版本和判定依据。 | 单箱可解释。 |
| INS-012 | P0 | 二维码工位完成后 Server 重启，恢复时不得再次触发 CAM-01；应恢复为等待称重到位。 | 故障注入通过。 |
| INS-013 | P0 | Barcode 在同一活动生产窗口出现重复且无法证明是同一物理箱时必须阻断并进入异常处理。 | 不创建并行同身份活动流程。 |
# 12. S2 · CAM-02 上下层分流

## 12.1 业务职责

S2 只决定物流分层，不决定最终托盘、层、箱位或 XYZR。

```text
PLC 检测 S2 到位
→ DPS 触发 CAM-02
→ CAM-02 返回 Barcode
→ DPS 解析 Barcode / 业务路由
→ DPS 产生 UPPER 或 LOWER
→ DPS 向 PLC 返回 Barcode + Route
→ PLC 物理分流
→ 抓取点到位时 PLC 再向 DPS 提供当前纸箱 Barcode
```

## 12.2 固定服务域

```text
UPPER → 上层输送线 → 上层抓取点 → Robot1 → 第2层区域 PalletStation
LOWER → 下层输送线 → 下层抓取点 → Robot2 → 第1层区域 PalletStation
```

任何旧的“Robot1 负责 1～5 列 / Robot2 负责 6～10 列”规则均不再作为当前设计依据。

## 12.3 Route Domain 原则

- 路由只能返回 `UPPER / LOWER / NoRoute / RouteAmbiguous` 或经版本化扩展的等价结果；
- 多候选、无匹配时不得随机选择；
- CAM-02 Barcode 必须关联已存在 BoxFlow；找不到时进入受控异常；
- DPS 返回 PLC 的 Barcode 是 PLC 在下游抓取点再次提供身份的业务输入；PLC 内部关联方式由 ICD 冻结。

## 12.4 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| RTE-001 | P0 | S2 自动读码只能由 PLC 到位事件触发。 | TCP 推送不能自行创建 RoutingFlow。 |
| RTE-002 | P0 | CAM-02 Barcode 必须命中活动 BoxFlow。 | 未命中进入异常，不猜测。 |
| RTE-003 | P0 | DPS 根据正式路由规则产生 UPPER/LOWER。 | 规则可测试、可版本追溯。 |
| RTE-004 | P0 | DPS 将 **Barcode + Route** 一起返回 PLC。 | PLC 端可把身份用于下游抓取点交接。 |
| RTE-005 | P0 | PLC 执行分流并返回物理完成证据。 | 写 Route 成功不等于分流完成。 |
| RTE-006 | P0 | 抓取点到位时 PLC 必须提供当前 Barcode。 | DPS 不按时间队列猜身份。 |
| RTE-007 | P0 | UPPER/LOWER 与 Robot1/Robot2/托盘区域固定映射不得被普通配方修改。 | 自动测试覆盖。 |
# 13. 最终抓取点、PickTask、重新规划与 PlaceTask

## 13.1 核心原则

最终码垛不是一个单一“机器人任务”，而是两个独立业务事务：

```text
抓取点到位 + Barcode
→ PickTask
→ PLC Accepted
→ DPS 本地 PickTask=Executing
→ PLC Pick Done/Failed
→ Pick Done 后 BoxFlow=HeldByRobot
→ 重新读取 PalletStation / 配方 / 进度 / 状态版本
→ 计算最终目标、层、序号、XYZR
→ PlaceTask
→ PLC Accepted
→ DPS 本地 PlaceTask=Executing
→ PLC Place Done/Failed
→ SQLite 完成事务
→ 托盘进度推进 / 满托
```

“取箱”专指机器人在输送线最终抓取点抓取纸箱，不是从托盘取箱。

## 13.2 PickTask 核心字段

P0 建议字段：

```text
PickRequestSeq
RobotId
PickPointId
Barcode / BoxFlowId
FinishedMaterialCode
PackagingMaterialCode
RecipeVersionId (用于业务追溯，可按 PLC 需要评审是否下发)
CommandType = Pick
TaskVersion
```

反馈至少包含：`AcceptedSeq / AcceptResult / AcceptErrorCode / DoneSeq / CompletionResult / DoneErrorCode`。

## 13.3 HeldByRobot

Pick 完成后、Place 完成前，纸箱位置正式定义为 `HeldByRobot`。此状态下：

- 同一 Robot 不得接收下一箱 Pick；
- 原先预计算的放箱目标只能视为候选，不得因为 Pick 已完成而强制沿用；
- 如托盘清托、故障、锁定、满托或状态版本变化，必须重新规划；
- 暂无可用托盘时保持“持箱等待放箱目标/人工处理”，不得把 BoxFlow 退回 PickPoint。

## 13.4 Place 前重新规划

候选 PalletStation 必须满足：

- 属于当前 Robot 固定服务区域；
- Enabled、PalletPresent、Runnable；
- 非 Faulted/Locked/Full/Clearing；
- 配方/物料绑定允许当前 BoxFlow；
- 当前周期和层进度有效；
- `StateVersion` 与规划读取版本一致或在发送前重新验证。

最终计算至少得到：

```text
PalletStationId
RecipeVersionId
CurrentLayerNumber
CurrentLayerPlannedCount
CurrentLayerSequence
PalletTotalSequence
TargetTotalCount
PlacementId / SlotId
X / Y / Z / R
PlanVersion
```

## 13.5 PlaceTask 核心字段

用户确认的必传业务数据至少包括：

```text
PlaceRequestSeq
RobotId
Barcode / BoxFlowId
FinishedMaterialCode
PackagingMaterialCode
PalletStationId
RecipeVersionId
CurrentLayerNumber
CurrentLayerPlannedCount
TargetTotalCount
CurrentLayerSequence
PalletTotalSequence
X
Y
Z
R
PlanVersion / TaskVersion
CommandType = Place
```

尺寸、抓取姿态、标签方向、坐标系版本等仅在 PLC/机器人详细设计证明有需要时加入，不得无理由扩大接口。

## 13.6 任务握手

两个任务均使用“一问一答接收 + 最终结果”模型：

```text
DPS Request
→ PLC Accepted / Rejected
→ 若 Accepted，DPS 本地 Task=Executing
→ PLC Done / Failed
```

不要求 PLC 额外返回 `Executing`。

## 13.7 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| PLZ-001 | P0 | 抓取点到位必须包含当前 Barcode，并与活动 BoxFlow 匹配。 | 不按时间队列猜身份。 |
| PLZ-002 | P0 | PickTask 与 PlaceTask 必须独立 RequestSeq、状态、错误和审计。 | 任一失败可单独恢复。 |
| PLZ-003 | P0 | Accepted 后 DPS 本地进入 Executing。 | PLC 不需要 Executing 节点。 |
| PLZ-004 | P0 | Pick Done 后进入 HeldByRobot，Robot 在 Place 结束前不可开始下一 Pick。 | 并发测试通过。 |
| PLZ-005 | P0 | Place 前必须重新验证 PalletStation 并计算最终计划。 | Pick 期间清托会触发重规划。 |
| PLZ-006 | P0 | 对 PLC 的目标托盘只发送 PalletStationId。 | 不发送第二套运行托盘编号。 |
| PLZ-007 | P0 | Place Done 只有在 SQLite 完成事务成功后才推进托盘计数。 | Done 重复不重复计数。 |
| PLZ-008 | P0 | Timeout/断线后无法证明结果时进入 Unknown/Reconcile，禁止自动生成新的等价 Place。 | 故障注入通过。 |
| ROB-001 | P0 | Robot1 仅服务上层抓取点和第2层区域托盘。 | 越域计划被拒绝。 |
| ROB-002 | P0 | Robot2 仅服务下层抓取点和第1层区域托盘。 | 越域计划被拒绝。 |
# 14. 机器人、上下层输送与托盘服务域

正式映射不可由普通配置或配方改变：

| 路由 | 输送 | 抓取点 | 机械手 | 托盘服务区域 |
| --- | --- | --- | --- | --- |
| UPPER | 上层输送线 | 上层抓取点 | Robot1 / 1号机械手 | **第2层区域 PalletStation** |
| LOWER | 下层输送线 | 下层抓取点 | Robot2 / 2号机械手 | **第1层区域 PalletStation** |

DPS 不负责机器人运动轨迹和安全互锁。机器人 Ready/Fault/动作结果可通过 PLC Logical Device 提供给 DPS；是否存在机器人控制器独立协议连接由现场架构与通讯台账决定，不得因为业务对象是 Robot 就强制建立独立 Socket/Session。

P0：

- 任一 PickTask 必须绑定唯一 RobotId 与 PickPointId；
- PlaceTask 的 PalletStationId 必须位于该 Robot 固定服务域；
- Robot 处于 HeldByRobot 时禁止接受下一 Pick；
- Robot/PLC 故障导致任务结果不确定时进入 Unknown/ReconciliationRequired；
- 机器人安全停止、急停、安全门等最终权威仍由 PLC/安全系统管理。
# 15. Barcode、物料解析与一箱全链路身份

## 15.1 正式身份

首期正式规则：

```text
BoxFlowId = Barcode
```

Barcode 是字母+数字字符串。DPS 不额外生成 GUID/UUID 作为第二套业务单箱 ID。

数据库如为 FK、历史分区或性能需要内部技术主键，可以存在 `BoxFlowRecordId` 一类存储键，但必须满足：

- 不发送给 PLC；
- 不展示为第二套业务箱号；
- 不改变 `BoxFlowId = Barcode` 的业务语义。

## 15.2 全链路身份

```text
CAM-01 Barcode
→ BoxFlowId
→ DPS 返回 PLC
→ 称重工位 PLC 提供 Barcode
→ S1 关联
→ CAM-02 Barcode 再确认
→ DPS 返回 PLC Barcode+Route
→ 抓取点 PLC 提供 Barcode
→ PickTask
→ PlaceTask
→ PalletStation / PalletCycle / Trace
```

## 15.3 数据语义与校验

- Barcode 与 MaterialCode 不是同一概念；必须通过正式解析/映射规则获得成品与包装物料。
- Barcode 的字段结构、最大长度、字符集和校验规则由现场/上游合同冻结；未冻结前不猜测。
- 同一活动生产窗口如出现无法证明属于同一物理箱的重复 Barcode，必须进入 `DuplicateActiveBarcode` 或等价受控异常。
- 所有跨工位身份输入必须记录 Source、ReceivedAt、ReqSeq、质量/新鲜度和关联结果。

## 15.4 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| BOX-001 | P0 | 业务单箱主键语义为 Barcode。 | API/Domain/Trace 不再产生第二套业务 BoxId。 |
| BOX-002 | P0 | 每个活动 BoxFlow 具有可证明的来源和状态。 | 全链路可追溯。 |
| BOX-003 | P0 | 跨工位 Barcode 不一致时禁止自动继续。 | 进入 IdentityMismatch/Recovery。 |
| BOX-004 | P0 | S2 与抓取点均通过 Barcode 恢复当前箱业务上下文。 | 不按时间猜测。 |
| BOX-005 | P0 | 历史 Barcode 如允许重复，数据库不得简单依赖 Barcode 的永久全局唯一索引。 | 历史可保留且活动唯一规则仍成立。 |
# 16. PLC OPC UA 接口需求

## 16.1 通信与业务原则

1. PLC 是当前现场唯一主要 OPC UA Endpoint；Robot/输送/托盘等可在 DPS Logical Device 层拆成多个业务域并共享同一物理 PLC ConnectionRuntime。
2. Application 不直接依赖 NodeId；业务只依赖 LogicalPoint / LogicalOperation。
3. 协议写成功不等于 PLC 业务接收，也不等于动作完成。
4. Pick、Place、ClearPallet、CancelTask、ResetTask、ResetFault 等副作用命令采用统一 Request / Accepted / Done 合同。
5. PLC Accepted 后 DPS 本地进入 Executing；不要求 PLC 返回 Executing。
6. PLC 在接收阶段可以 `Rejected + AcceptErrorCode`；执行阶段可以 `Failed + DoneErrorCode`。
7. PLC 返回稳定数值错误码；DPS 使用版本化 Error Mapping Catalog 映射中文说明、严重度、Retryable、RequiresReplan、RequiresOperator、RecommendedAction。
8. 通信/协议错误、PLC Remote Error、DPS Business Error 必须分域，禁止混成同一错误码空间。
9. Interface Contract Version 不兼容时，关键 PLC Logical Device 不得进入 Ready。
10. RequestSeq/AcceptedSeq/DoneSeq 的位宽、回绕、PLC 重启保持、重复窗口和比较算法必须由 ICD 冻结。

## 16.2 推荐逻辑接口域

```text
PLC.QrStation
  Arrival/RequestSeq
  BarcodeResult / ResultSeq / Ack

PLC.ScaleStation
  Arrival/RequestSeq
  CurrentBarcode
  InspectionResult / ResultSeq / PhysicalDoneSeq

PLC.RouteStation
  Arrival/RequestSeq
  Barcode
  RouteResult / ResultSeq / PhysicalDoneSeq

PLC.PickPoint.Upper
PLC.PickPoint.Lower
  Arrival/ReqSeq
  CurrentBarcode

PLC.Task.Pick
PLC.Task.Place
  RequestSeq
  Payload...
  AcceptedSeq / AcceptResult / AcceptErrorCode
  DoneSeq / CompletionResult / DoneErrorCode

PLC.PalletControl
  PalletStation State
  ClearPallet
  Cancel / Reset / FaultReset
```

以上仅定义逻辑语义，真实 NodeId、DataType、NamespaceUri、权限、字符串长度与多字段提交方式保持 ICD TBC。

## 16.3 Error Mapping 产品需求

Error Mapping 必须版本化，建议字段：

```text
ErrorCode
ErrorName
MessageKey / 中文描述
Category
ApplicableCommand
Phase (Accept/Completion)
Severity
Retryable
RequiresReplan
RequiresOperator
RecommendedAction
Owner
MappingVersion
Deprecated
```

未知 PLC ErrorCode：保留原始码、产生合同告警、不默认重试、不误判成功。
# 17. CAM-01 / CAM-02 / SCALE-01 TCP 集成

## 17.1 当前生产拓扑

```text
CAM-01    → TCP
SCALE-01  → TCP
CAM-02    → TCP
```

具体厂商命令、帧格式、编码、CRC、IP/Port、KeepAlive、超时和重试由设备 ICD 冻结。

DPS 通讯底座允许通过 `Device Profile + Binding Profile + DeviceRuntime + ConnectionRuntime + Protocol Driver` 支持 Custom TCP、OPC UA、Modbus TCP 等协议，但“架构支持”不等于当前现场实际启用。业务流程不得绑定某设备类型必然使用某协议。

## 17.2 连接与触发边界

- 每个独立物理 TCP Endpoint 默认拥有长期 ConnectionRuntime；
- TCP 连接长期在线不等于可以自行开始生产事务；CAM/SCALE 自动调用必须由对应 PLC 到位/业务请求门控；
- TCP 接收与协议解析不得直接修改 PalletStation、BoxFlow 完成或托盘计数等业务事实；只能生成设备 I/O 结果/状态，由 Application/Runtime 决定业务效果；
- 连接重建后必须产生新的 ConnectionEpoch，旧连接迟到反馈不得污染新状态；
- 设备读取必须保留 ReceivedTimestamp，并在协议支持时保留 SourceTimestamp；
- Stale/Bad/Unknown 数据不得作为生产正常输入。

## 17.3 功能需求

保留 v2.0.0/v2.0.1 的全部 TCP 诊断、录制/回放、粘包/拆包、超时、断线、重连、质量、新鲜度与 Simulation 要求，并增加：

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| TCP-NEW-001 | P0 | Application 不得直接使用 Socket/NetworkStream/厂商命令。 | Architecture Test 阻断。 |
| TCP-NEW-002 | P0 | 同一逻辑操作的同步/异步 I/O 具有一致结果、质量、错误域、Epoch、Timeout 语义。 | Contract Test 通过。 |
| TCP-NEW-003 | P0 | 控制队列满时不得静默丢弃命令。 | 明确拒绝/等待且有指标。 |
| TCP-NEW-004 | P0 | Timeout 后远端结果不确定时返回 Unknown，而不是默认 Failed。 | 故障注入通过。 |
# 18. 设备诊断与工程 HMI

保留现有“设备与通信 / 设备诊断 · 工程 HMI”模块，不新增一级导航。

设备树至少包含：PLC、Robot1、Robot2、输送、CAM-01、CAM-02、SCALE-01。

外围设备页签：

```text
总览 | 实时数据 | 工程调试 | 原始通信 | 事件日志
```

相机显示：连接、Ready、质量、设备ID、位置、编码、最新Barcode、二维码毛/净重、原始载荷、读码/接收时间、成功/失败计数。  
称重显示：连接、质量、实时重量、Stable、单位、更新时间、接收计数和错误。

主动 Trigger/Read/重连仅允许工程师/管理员在手动模式和设备允许状态下执行；置零/去皮等影响测量状态的命令只有厂家协议与安全要求确认后才启用。
# 19. 2D 全线布局重构要求

## 19.1 范围

2D 必须从“码垛核心局部图”升级为“完整 DPS 业务控制范围图”，表达：

- 前段包装/输送上下文；
- S1 二维码相机工位（CAM-01）；
- 二维码工位到称重工位之间的输送，以及“上游 Barcode 返回 PLC / 下游 PLC 提供当前 Barcode”的身份交接关系；
- S1 称重与 NG 工位（SCALE-01）；
- NG 回收支路；
- S2 CAMERA-02 扫码分流；
- 提升/分层结构；
- Upper / Lower 两条输送路径；
- 上层抓取点 / 下层抓取点；
- Robot1 / Robot2；
- 20 个托盘工位；
- 如现场保留，人工码垛区域作为物理上下文显示。

## 19.2 展示原则

建议在同一 PlantLayoutView 内提供：`全线 | S1扫码 | S1称重/NG | S2分流 | 码垛核心` 聚焦，不新增一级导航。

物流颜色/线型必须能区分：正常路径、NG路径、Upper、Lower；状态必须同时使用颜色、图标和文字。

对象点击后展示实时详情，但原始 TCP 帧、长日志等工程细节留在诊断模块，避免主图过载。

## 19.3 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| UI2D-001 | P0 | 2D 完整表达“二维码工位→称重/NG 工位→S2→Upper/Lower→上/下层抓取点→Robot1/2→托盘”的真实拓扑，并明确两个 S1 子工位不是同一物理位置。 | 现场人员可一眼解释物流方向和身份交接位置。 |
| UI2D-002 | P0 | 2D 默认生产视图，在 1366×768、1920×1080、100/125/150% DPI 可用。 | 关键对象和报警无遮挡。 |
| UI2D-003 | P0 | S1 必须分别显示二维码工位阶段、PLC 身份交接/在途阶段、称重工位阶段，以及 S2 Route、NG、设备质量和抓取点状态。 | 页面不需进入日志即可判断纸箱当前处于哪个工位/阶段。 |
| UI2D-004 | P0 | 托盘工位显示当前 PalletCycle、RecipeVersion、成品/包装物料、当前层、进度和状态。 | 与托盘详情数据一致。 |


## 19.4 Web HMI 布局模型与坐标隔离

V2.7.0-RC3 已验证 `1973 × 532` CAD 平面参考模型可同时驱动 2D 与 3D 的展示锚点。正式产品可以继承这一 **HMI 布局模型语义**，但必须与机器人/托盘生产世界坐标彻底隔离。

```mermaid
flowchart LR
  CAD[HMI CAD Coordinate\n1973 x 532 reference] --> SVG[Vue 2D SVG]
  CAD --> V3[Optional 3D Scene]
  RT[Runtime ReadModel] --> SVG
  RT --> V3

  WORLD[Production World Coordinate\nPallet/Robot XYZR] --> ROBOT[PLC / Robot]
  CAD -.不得作为生产坐标.-> WORLD
```

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| UI2D-005 | P0 | HMI CAD 坐标仅用于显示、点击和相对位置，不得直接参与机器人目标 XYZR、机械包络或安全距离计算。 | 坐标代码/数据模型审查通过。 |
| UI2D-006 | P0 | 2D 对象必须使用稳定 ObjectId，并由 Runtime ReadModel 叠加实时状态，不把 SVG/DOM 属性作为状态事实。 | 页面刷新后状态从 Server 重建。 |
| UI2D-007 | P0 | 2D 应支持全线、S1扫码、S1称重/NG、S2、码垛核心聚焦视图，聚焦不改变底层设备拓扑和对象 ID。 | 五种视图状态一致。 |
| UI2D-008 | P1 | 工程模式可提供现场 CAD/机械图对照入口，但必须明确“参考图，不作为坐标/安全签字依据”。 | 页面提示和权限符合要求。 |
# 20. 3D 布局与配方预览

3D 是可选能力，默认关闭并延迟加载。全线 3D 不追求完整数字孪生；重点正确表达：

- Upper / Lower 的真实 Z 向层级；
- 上层抓取点 → Robot1、下层抓取点 → Robot2；
- 两机器人、20托盘工位和当前纸箱/托盘状态；
- S1/S2/NG 仅做轻量空间标识；
- 配方 3D 用于整托层型/垛型预览，不作为唯一发布校验来源。

3D 加载失败时，所有 P0 生产、配方、报警、诊断和追溯仍可在 2D 完成。


## 20.1 3D 功能需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| UI3D-001 | P0 | 3D 必须是可关闭、延迟加载的独立能力；从不进入生产完成、路由或安全判定。 | 禁用 3D 后所有 P0 功能正常。 |
| UI3D-002 | P0 | Three.js 等依赖必须本地打包并由锁文件固定，不允许运行时从 CDN 加载。 | 断网/抓包验证。 |
| UI3D-003 | P0 | WebGL 不可用、GPU 异常、3D 资源加载失败时自动回退 2D，并显示可诊断原因。 | 禁用 WebGL 后 2D 可用。 |
| UI3D-004 | P0 | 3D 与 2D 共用 PlantLayoutDefinition/HMI 平面锚点，但生产世界坐标仍独立。 | 同一 ObjectId 在 2D/3D 可关联，生产坐标不依赖 CAD 像素。 |
| UI3D-005 | P1 | 配方 3D 预览必须按 Published/Draft 配方数据生成，不允许用手工演示模型替代实际层序。 | 与 2D 展开结果一致。 |
| UI3D-006 | P0 | 3D 页面隐藏或离开后应停止重型动画/渲染，避免低成本工控机持续 GPU 占用。 | 浏览器性能测试通过。 |
# 21. 报警、追溯、日志与审计

## 21.1 报警分类

业务 NG 与设备技术故障必须分开：

- 业务结果：重量不合格、NoRoute、物料/配方不匹配等。
- 技术异常：相机离线、秤离线、TCP 超时、帧解析失败、OPC UA Bad、PLC动作超时、done_seq不一致、数据库写入失败等。

## 21.2 单箱追溯

完整事件链至少记录：

```text
S1-A · 二维码相机工位
QrReqSeq / BoxFlowId(=Barcode) / CAM-01 RawQR / QrCapturedBarcode / QrGross / QrNet / QrResultSeq
  ↓
PLC 跨工位身份交接
BarcodeSentToPlc / HandoffAck(TBC) / InTransit
  ↓
S1-B · 称重工位
ScaleReqSeq / ScalePresentedBarcode / IdentityMatchResult / SCALE-01 ActualWeight / Stable / Quality
  ↓
S1 Decision
WeightRuleVersion / WeightReference / CONTINUE|NG / ResultSeq / PhysicalAck
  ↓
S2
Barcode / MaterialResolution / RouteResult / RoutePolicyVersion
  ↓
Final Pick
PickPoint / Robot / PalletCycle / RecipeVersion / Layer / BoxIndex / XYZR
  ↓
Completion
PLC accepted / executing / done_seq / 完成时间 / 托盘进度事务
```

关联键至少包括 BoxFlowId(=Barcode)、CorrelationId、QrReqSeq/QrResultSeq、ScaleReqSeq、S2/Pick ReqSeq、PickTaskSeq、PlaceTaskSeq 和对应 DoneSeq。

## 21.3 审计

必须审计：物料修改、配方发布、层规则修改、能力范围修改、PalletCycle 配方绑定、强制清托/换托、手动控制、设备调试、受控 PLC 写入、用户权限、备份恢复、升级回滚。

## 21.4 多终端控制与命令全生命周期审计

所有来自工控一体机、平板和其他授权 HMI 的副作用操作均进入统一 Audit Trail，不因“本地操作”而豁免。

每条控制/高风险操作至少记录：

```text
AuditEventId
TimestampUtc
UserId / UserName / Role
SessionId
TerminalId / TerminalName / TerminalType / TerminalTrust
ClientIp / UserAgent / ClientVersion

Action
Reason
TargetType / TargetId
DeviceId / RobotId / PalletStationId / PickPointId（适用时）

CommandId
CorrelationId
ControlLeaseId（持续控制/控制权操作适用）
RequestSeq / AcceptedSeq / DoneSeq（PLC合同适用）

LifecycleStage
Result
ErrorDomain / ErrorCode / RawErrorCode / MappingVersion
Duration
BeforeStateVersion / AfterStateVersion（适用时）
```

必须审计的控制权事件至少包括：

`RequestControl`、`ControlGranted`、`ControlRejected`、`ReleaseControl`、`LeaseExpired`、`RevokeControl`、`ForceTakeover`、`DisableRemoteControl`、`EnableRemoteControl`、`TerminalRegistered`、`TerminalTrustChanged`。

审计目标是**可归因、可追溯、可关联业务与 PLC 证据**。如果部署需要密码学意义上的不可抵赖性，应由项目安全方案另行启用终端证书/签名等机制，不在未配置时虚假宣称“不可抵赖”。
# 22. 核心状态机与命令语义

## 22.1 BoxFlow

```mermaid
stateDiagram-v2
  [*] --> AwaitingQrArrival
  AwaitingQrArrival --> ReadingQr: PLC二维码工位到位
  ReadingQr --> AwaitingScaleArrival: Barcode成功并已返回PLC
  ReadingQr --> Faulted: 读码失败/解析失败
  AwaitingScaleArrival --> Weighing: PLC称重到位+Barcode匹配
  AwaitingScaleArrival --> ReconciliationRequired: Barcode不匹配
  Weighing --> RejectedNg: NG
  Weighing --> AwaitingS2: CONTINUE
  Weighing --> Faulted: Scale失败/Bad/Stale
  AwaitingS2 --> Routing: PLC S2到位
  Routing --> AwaitingPickPoint: Barcode+Route已返回PLC且分流完成
  Routing --> Faulted: NoRoute/RouteAmbiguous
  AwaitingPickPoint --> Picking: 抓取点到位+Barcode匹配
  Picking --> HeldByRobot: PickDone
  Picking --> ReconciliationRequired: Unknown/结果不确定
  HeldByRobot --> AwaitingPlaceTarget: 重新确认/规划
  AwaitingPlaceTarget --> Placing: PlaceAccepted
  AwaitingPlaceTarget --> HeldByRobot: 暂无可用目标/重新规划
  Placing --> Completed: PlaceDone + DB事务提交
  Placing --> HeldByRobot: 可重规划失败路径
  Placing --> ReconciliationRequired: Unknown
  RejectedNg --> [*]
  Completed --> [*]
```

## 22.2 PickTask / PlaceTask

```text
Requested
→ Accepted → Executing（DPS本地）
→ Completed | Failed | Unknown | Cancelled(有证据)

Requested
→ Rejected
```

`Accepted` 与 `Done` 是不同 PLC 证据。`Cancelled` 只有在能够证明远端副作用未继续或 PLC 明确取消完成时成立；否则进入 Unknown/Reconcile。

## 22.3 ControlCommand

ClearPallet、CancelTask、ResetTask、ResetFault 等统一：

```text
Requested → Accepted/Rejected → Completed/Failed/Unknown
```

写成功不进入 Completed。

## 22.4 PalletStation

建议状态组合应表达：Disabled/Empty/Ready/Reserved/Placing/Full/Clearing/Faulted/Locked/RecoveryRequired 等业务语义；具体可采用状态枚举 + 标志组合实现，但必须保证 Place 与 Clear 等冲突命令由 Application 单点仲裁。
# 23. 数据模型

核心业务对象：

```text
Material
PackagingCapabilityProfile
PalletType
Recipe / RecipeVersion
LayerPattern / LayerRule / BoxPlacement
PalletStation
PalletCycle
BoxFlow
InspectionTransaction
RoutingTransaction
PickTask
PlacePlan
PlaceTask
ControlCommand
Alarm
TraceRecord
AuditRecord
InboxMessage
OutboxMessage
PLCErrorMappingCatalog / Version
DeviceConfigurationRevision
```

## 23.1 核心身份与唯一性

- `BoxFlowId = Barcode`；
- `PalletStationId` 是 PLC/HMI 的托盘目标；
- `PalletCycleId` 仅用于内部历史，不替代 PalletStationId；
- `PickRequestSeq` 与 `PlaceRequestSeq` 分开；
- 各 PLC 命令 Seq 必须以 `(LogicalCommandDomain, RequestSeq, InterfaceContractVersion)` 或等价唯一约束防重复业务效果；
- 历史 Barcode 允许重复时，可使用内部技术主键保持数据库关系，但不得产生第二套业务单箱编号。

## 23.2 事务边界

Place 完成的核心事务必须原子包含至少：

1. PlaceTask → Completed；
2. BoxFlow → Completed/Palletized；
3. PalletStation / PalletCycle 进度推进；
4. TraceRecord；
5. CompletionAck/后续 Outbox（如合同需要）。

任一失败必须整体回滚。PLC Done 回调线程不得绕过 Single Writer 直接修改上述事实。

## 23.3 DeviceState 与业务事实分离

`DeviceStateStore` 只保存外部设备当前快照（值、Quality、Timestamp、Epoch、Version），不得作为 BoxFlow/Task/Pallet 已完成的数据库替代品。
# 24. 配方编辑器与物料/托盘交互设计要求

配方编辑器继续采用高信息密度的工业工作区，但信息架构调整为：

```text
左侧：配方库 / 版本 / 状态 / 搜索
中部：基本信息 + LayerPattern 2D编辑画布
右侧：校验 / 参数 / 可选3D预览
底部：规则展开结果 / 总层数 / 总箱数 / 总高 / 保存 / 发布
```

基本信息至少显示：

```text
成品物料        [XMSU7 ▼]
包装物料        [XMSU7BZ ▼]
包装尺寸        550 × 410 × 380 mm    来源：包装物料，只读
包装成品单元标称重量 [21.39] kg       归属：配方
托盘规格        [PAL-1400x1200 ▼]
码垛层规则      [奇偶层交替 ▼]
奇数层层型      [Pattern A ▼]          6 箱/层（自动）
偶数层层型      [Pattern B ▼]          6 箱/层（自动）
总层数          [5]
总箱数          30                     自动计算，只读
理论总高        1900 mm                自动计算，只读
```

层型编辑应支持：选择、框选、多选、复制、粘贴、删除、旋转、对齐、均匀分布、毫米级吸附、方向键微调、抓取/放置顺序重排、撤销/重做。
# 25. 系统设置与能力参数 UI

不新增一级导航，在现有“系统设置”内增加“设备能力 / 包装尺寸能力”区域。

页面必须同时显示：

- 当前 Active 机械绝对能力版本；
- 当前 Active 运行允许范围版本；
- DimensionPolicy；
- 修改前/后差异；
- 受影响的包装物料数量；
- 受影响 Published Recipe 数量；
- 激活前置条件；
- 修改原因和审批人。

运行范围编辑对工程师开放；机械绝对边界调整至少需要管理员权限和高风险确认。所有保存与激活动作由 Application 层再次授权，不能依赖按钮隐藏。
# 26. 认证、安全、备份与升级

沿用生产基线：

- 本地账号、现代密码哈希、失败锁定、首次改密、锁屏、注销和会话撤销。
- 操作员/工程师/管理员三级默认角色与动作级权限。
- Windows 安全存储保护证书/敏感配置。
- 数据库、配置、物料、配方和能力参数均纳入备份。
- 恢复必须在受控停机状态完成，随后与 PLC/设备对账。
- 在线/离线升级包必须签名、校验哈希、支持 Schema 迁移、外部 Updater 和失败回滚。
# 27. 产品级技术路线与部署约束

## 27.1 技术路线

正式产品基线：

```text
Windows
.NET 10
ASP.NET Core Windows Service
Vue 3 + TypeScript + Vite
SQLite WAL
SignalR
Edge Kiosk
```

设备通讯底座以《DPS 统一多协议设备通讯架构 正式版 v1.2.0》为实现约束，核心概念：

```text
Device Profile
Device Ledger
Connection Profile
Binding Profile
Binding Compiler
Device Runtime
Connection Runtime
Protocol Driver
Device State Store
```

当前现场启用 OPC UA + TCP；Modbus TCP 为通讯框架首期能力，不代表当前生产线必须使用。

## 27.2 产品级实现原则

- Server 是唯一生产 Runtime；Browser 不是 Runtime；
- REST 负责查询/命令意图，SignalR 负责投影推送，不直接承载设备控制真值；
- SQLite WAL + Single Writer + Inbox/Outbox；
- I/O 并发、业务状态提交串行；Single Writer 不等待网络；
- 同步与异步设备 I/O 可并存，但必须同一语义；
- 当前逻辑设备与协议地址解耦；Application 不知道 NodeId/Register/厂商 TCP 命令；
- 多个 PLC 逻辑域允许共享同一个 PLC OPC UA ConnectionRuntime；
- 所有前端依赖本地打包；目标机不依赖 Node.js/npm/CDN；
- Kestrel 必须同时满足本机 Kiosk 与受控 Remote HMI 的访问需求：本机可使用 loopback，同一 Server 可在显式配置的受信 HMI 网络接口上提供 HTTPS/SignalR；不得无控制绑定到非受信网络或公网；
- 发布包必须包含版本、SBOM/依赖清单、数据库迁移与回滚证据。

## 27.3 功能需求

保留 v2.0.0/v2.0.1 TECH-*、发布、离线、浏览器故障隔离、ReleaseId、Windows Service、Kiosk、升级回滚全部 P0/P1 要求；如与本节/通讯 v1.2.0 冲突，以后者为准。
# 28. Web HMI 产品需求

## 28.1 HMI 定位

Vue HMI 是 DPS 的统一工业操作界面，可运行于本机 `LocalSupervisory` Kiosk 或已登记的 `ManagedRemote` 平板/浏览器，负责：

- 展示生产事实和设备状态；
- 接收授权用户输入；
- 提交命令意图；
- 展示命令的 Requested / Accepted / Executing / Completed / Failed 等完整生命周期；
- 在 Server Offline / Stale / Recovery / Faulted 时给出明确、阻断性的工业提示；
- 不承担设备协议、数据库事务和生产完成判定。

## 28.2 信息架构

一级导航建议冻结为：

```text
生产总览
物料管理
码垛配方
托盘工位
批次
设备与通信
报警中心
追溯
报表
系统管理
```

系统管理/工程二级能力包括：

```text
用户与权限
包装能力
标定
设备配置
诊断
审计
备份恢复
升级
系统信息
```

不因为 Web 化而无节制增加一级导航；RC3 已验证的空间布局、操作路径和模块命名可作为交互基线，但最终权限与事实来源以本 PRD 为准。

## 28.3 全局工业 Shell

所有页面持续可见：

- 当前运行模式；
- `ServiceReady / OperationalReady`；
- PLC 连接与关键 Quality；
- Robot1 / Robot2 状态；
- 当前严重报警；
- 当前用户/角色；
- Server/HMI ReleaseId；
- 当前时间；
- 网络/实时推送状态。

严重报警与 Recovery Banner 的层级必须高于普通统计卡片、3D 或装饰信息。

## 28.4 实时状态与断线行为

```mermaid
stateDiagram-v2
  [*] --> Live
  Live --> Stale: SignalR 断开/Seq 缺口
  Stale --> Reconnecting: 自动重连
  Reconnecting --> Resyncing: 连接恢复
  Resyncing --> Live: Full Snapshot 成功
  Reconnecting --> Offline: 超出短时重连窗口
  Offline --> Reconnecting: Server 恢复
  Live --> VersionMismatch: ReleaseId 变化
  VersionMismatch --> Resyncing: 重新 Bootstrap
```

- HMI 不得把“最后一次成功显示的值”继续伪装为 Live。
- Stale/Offline 时，所有依赖实时状态的危险操作必须按策略禁用。
- 断线后恢复必须先全量 Snapshot，再恢复差量流，不允许直接假定中间事件没有丢失。

## 28.5 Web HMI 功能需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| HMI-001 | P0 | 工控一体机必须提供 Edge Kiosk 本地主控体验；同时允许已登记授权的 ManagedRemote 平板/浏览器通过受控 HTTPS 访问同一 HMI。 | Kiosk 开机自动进入 DPS；受管平板可在权限和终端策略允许时访问，二者使用同一前端与 Server 合同。 |
| HMI-002 | P0 | 页面不得直接连接 PLC/TCP/SQLite；只能访问同源 DPS API/SignalR。 | 源码审查与网络抓包通过。 |
| HMI-003 | P0 | 页面切换、刷新和路由跳转不得影响设备后台连接。 | 在 CAM/SCALE 连续会话中切换所有主要页面，连接不断开。 |
| HMI-004 | P0 | 实时状态默认由 SignalR 推送；禁止以 100 ms `setInterval` 轮询全系统。 | 前端性能审查；无全局高频 API 轮询。 |
| HMI-005 | P0 | 浏览器刷新后必须通过 Bootstrap + Snapshot 恢复当前用户允许看到的运行状态。 | F5/强刷后 5 秒内恢复到正确状态或明确 Offline。 |
| HMI-006 | P0 | 生产总览、报警、托盘工位、S1/S2、Pick/Robot 的关键状态必须使用颜色 + 图标 + 文字三重表达。 | 色盲/灰阶审查仍可判断关键状态。 |
| HMI-007 | P0 | 所有禁用按钮必须显示 `disabledReason` 或等价原因，不允许仅灰掉。 | 操作员测试可解释不可用原因。 |
| HMI-008 | P0 | 危险动作必须显示影响对象、当前状态、预计动作、风险提示，并二次确认；高风险动作要求再认证与原因。 | 权限/交互测试通过。 |
| HMI-009 | P0 | 1366×768、1920×1080、Windows 100/125/150% 缩放下关键操作无遮挡、无横向整体缩放导致的不可读。 | 实机截图与触摸验收。 |
| HMI-010 | P0 | 触摸主要操作目标建议不小于约 44–48 CSS px；数字参数提供工业数字键盘/软键盘。 | 目标触摸屏完成操作员任务。 |
| HMI-011 | P0 | 报警/追溯/审计/日志等大表格必须后端分页，并支持前端虚拟滚动或等价机制。 | 10 万级历史数据测试不导致页面长时间冻结。 |
| HMI-012 | P0 | 前端输入校验只用于即时反馈；所有业务规则、权限与发布校验必须在 Server 再执行。 | 绕过 UI 直接调用 API 时仍被正确拒绝。 |
| HMI-013 | P1 | 支持中文/英文切换；业务代码、错误码与内部字段不因 UI 语言变化。 | 同一追溯记录中英文显示一致。 |
| HMI-014 | P1 | 支持浅色/深色工业主题，但报警严重度、状态含义在主题间必须一致。 | 主题切换不改变语义。 |
| HMI-015 | P0 | HMI 必须明确显示 SignalR Stale/Offline，而不是继续显示“在线”。 | 强制断开 SignalR Transport/网络后状态明显变化。 |
| HMI-016 | P0 | 浏览器本地存储只允许保存非事实偏好，如主题和列表列宽；不得保存长期凭据、生产计数或配方发布事实。 | LocalStorage/IndexedDB 审计通过。 |

## 28.6 多终端工业 HMI 统一模型

```mermaid
flowchart LR
  K[工控一体机\nLocalSupervisory Kiosk]
  T1[授权平板\nManagedRemote]
  T2[授权浏览器\nManagedRemote]
  S[DPS.Server\n唯一生产 Runtime]
  P[PLC]
  D[CAM / SCALE]

  K <-->|HTTPS REST + SignalR| S
  T1 <-->|HTTPS REST + SignalR| S
  T2 <-->|HTTPS REST + SignalR| S
  S <-->|OPC UA| P
  S <-->|TCP| D

  T1 -.禁止直连.-> P
  T2 -.禁止直连.-> P
```

HMI 终端只是 Client。生产 Runtime、设备连接、Command Runtime、Control Lease、业务状态机和 SQLite 事实全部位于 DPS.Server。

## 28.7 Control Ownership / Control Lease

持续型人工控制必须先取得独占 ControlLease。典型范围包括：Robot Jog、手动输送、保持型执行机构动作以及其它“按住/保持才继续”的人工动作。

ControlLease 至少绑定：

```text
LeaseId
TargetControlKey
OwnerUserId
OwnerTerminalId
SessionId
GrantedAt
LastHeartbeatAt
ExpiresAt
LeaseVersion
Status
DisconnectPolicy
```

核心规则：

1. 同一 `TargetControlKey` 同一时刻最多一个 Active Lease；
2. 控制命令必须携带 `LeaseId + TerminalId + UserId + ExpectedLeaseVersion`，Server 每次重新校验；
3. SignalR 连接存在不等于 Lease 有效；Lease 必须通过应用层 Heartbeat/Dead-man 机制维持；
4. Lease 失效后原终端的后续控制请求必须立即拒绝；
5. 持续控制的 PLC 合同应采用“保持/刷新 + Watchdog”语义，避免仅发送一次 Start 后等待 Stop；具体周期由 PLC ICD/HIL 冻结；
6. ControlLease 只管理人工控制权，不替代 PLC/Safety PLC 安全回路。

## 28.8 一次性命令与持续型控制的断线语义

| 类型 | 示例 | HMI 断线后的产品语义 |
| --- | --- | --- |
| 一次性命令 | Reset、ClearPallet、CancelTask、FaultReset | 命令已被 Server 接收后继续由 Command Runtime 跟踪；不得因浏览器/平板断线自动取消。无法证明结果时进入 Unknown/Reconcile。 |
| 持续型人工控制 | Jog、手动输送、保持动作 | 依赖 Active ControlLease；SignalR 断线、Lease Heartbeat 超时、Session 失效时撤销 Lease，停止继续刷新持续控制，并执行该动作配置的 DisconnectPolicy。 |
| 只读/监控 | 设备状态、报警、追溯 | 进入 Stale/Offline；恢复后 Full Snapshot。 |

“撤销 Lease”不等于“取消已被 PLC Accepted 的一次性命令”。如需取消，必须发起独立 `CancelCommand` 并以 PLC 结果为准。

## 28.9 Local Supervisory Authority

工控一体机是 DPS 的本地主控 HMI。经 SuperAdministrator 在 LocalSupervisory 终端完成近期再认证后，必须具备：

- 查看全部在线终端、会话、ControlLease、当前控制 Owner；
- `RevokeControl`：撤销指定远程终端的 ControlLease；
- `ForceTakeover`：在原控制持续动作安全收敛并确认无冲突后取得目标设备控制权；
- `DisableRemoteControl`：全局或按设备禁用新的远程控制申请；
- `EnableRemoteControl`：恢复远程控制；
- 终止/禁用某个 Terminal 的后续控制能力；
- 查看并导出相关审计链。

`ForceTakeover` 不是“直接覆盖 Owner”。如果原 Lease 正在持续动作，必须先进入 Revoking，阻断旧终端新命令，触发受控停止并取得可接受证据；无法确认安全收敛时进入 Recovery，不能立即授予新 Lease。

## 28.10 多终端 HMI 新增需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| MTHMI-001 | P0 | Kiosk、平板和授权浏览器必须使用同一 DPS.Server、同一 REST/SignalR 合同和同一命令管道。 | 不存在 Remote-only 或 Kiosk-only 设备控制旁路。 |
| MTHMI-002 | P0 | 业务实时通道统一为 SignalR；不额外暴露业务 Raw WebSocket API。 | 接口清单和源码审查通过。 |
| MTHMI-003 | P0 | Remote HMI 必须经过 Terminal Registration/Trust Gate；未登记终端不得执行设备控制。 | 未登记浏览器控制请求 403/明确拒绝。 |
| MTHMI-004 | P0 | 同一目标设备的持续人工控制采用排他 ControlLease。 | 双终端同时申请只允许一个 Owner。 |
| MTHMI-005 | P0 | Lease 心跳超时、SignalR 断开、会话撤销、终端失效时执行 DisconnectPolicy。 | Wi-Fi 断开/浏览器强杀测试通过。 |
| MTHMI-006 | P0 | 一次性命令在 Client 断开后由 Server 继续跟踪，不自动取消。 | 命令下发后断网仍得到最终或 Unknown 状态。 |
| MTHMI-007 | P0 | LocalSupervisory + SuperAdministrator 可 Revoke/ForceTakeover/DisableRemoteControl。 | 权限矩阵和端到端测试通过。 |
| MTHMI-008 | P0 | Remote SuperAdministrator 不能执行 LocalSupervisory 专属接管操作。 | 从平板以同账号调用被后端拒绝。 |
| MTHMI-009 | P0 | ForceTakeover 必须阻断原 Owner 新命令，并在持续动作安全收敛后才授予新 Lease。 | 在 Jog 中执行接管不会出现两个控制者同时有效。 |
| MTHMI-010 | P0 | 所有控制、撤权、接管、远程控制开关、终端信任变化必须进入 Audit Trail。 | 可按 User/Terminal/Device/CommandId 还原事件链。 |
| MTHMI-011 | P0 | HMI 必须显示当前 ControlOwner、来源终端、Lease 状态和远程控制 Enabled/Disabled。 | 三终端同时查看状态一致。 |
| MTHMI-012 | P1 | 支持按设备/设备组配置 RemoteControlPolicy，例如只读、允许一次性命令、允许持续控制。 | 配置切换后权限实时生效并审计。 |
# 29. API、实时通信与命令产品语义

## 29.1 查询与命令分离

- Query API 读取 Server 投影/ReadModel；
- 所有产生副作用的 HMI 操作提交 Command，不允许页面直接写 DB/设备；
- HTTP 200/202 只表示 HTTP/应用层接收，不等于 PLC Accepted/Completed；
- 命令 API 应支持 `CommandId`/`Idempotency-Key` 与 `ExpectedVersion`/`expectedStateVersion`，防止 HMI 双击和过期状态操作。

## 29.2 统一业务命令生命周期

```text
Requested
→ Accepted（DPS命令管道接受）
→ Dispatching/Dispatched（向外部设备/PLC）
→ RemoteAccepted 或 RemoteRejected
→ Executing（若 RemoteAccepted，则DPS本地推导）
→ Completed / Failed / Unknown
```

对 PLC Task 的 `RemoteAccepted` 对应 PLC `AcceptedSeq`。不新增依赖 PLC Executing 信号。

## 29.3 Command Contract

每条危险/副作用命令至少携带：

```text
CommandId
CommandType
ActorUserId
Reason (按风险级别要求)
ExpectedVersion / ExpectedStateVersion
CorrelationId
RequestedAt
PayloadVersion
```

执行结果必须可关联外部 RequestSeq、AcceptedSeq、DoneSeq、ErrorDomain、RawErrorCode、MappingVersion。

## 29.4 Realtime Contract

SignalR 只传服务器投影和命令生命周期事件。断线恢复必须先 Full Snapshot，再接 Delta；Seq 缺口或 ReleaseId 不一致时强制重同步。

## 29.5 REST + SignalR 的远程控制边界

- REST：身份/终端登记、查询、普通 CRUD、一次性 Command 提交、申请/释放/撤销/接管 ControlLease；
- SignalR：设备/生产状态投影、Command 生命周期、ControlOwner/Lease 状态、报警、Terminal/Session 状态与应用层 Lease Heartbeat；
- SignalR 底层可使用 WebSocket 等 Transport，但这是框架传输细节，不形成第二套业务 WebSocket 协议；
- 持续型人工控制允许通过 SignalR Hub 或低延迟 Command API 提交“保持/刷新”消息，但必须仍经过 Server 的 Lease/Permission/Mode/State Gate，并映射到统一 Command/Control Runtime；
- HMI 断线事件只能改变 Client/Lease 状态；不能直接把 Server/PLC 命令标记为 Cancelled。

## 29.6 Control Command Contract

持续控制请求至少携带：

```text
CommandId / ControlFrameId
LeaseId
LeaseVersion
TerminalId
UserId
TargetControlKey
Action
RequestedAt
CorrelationId
```

Server 必须拒绝：Lease 不存在、Owner 不匹配、Lease 过期、Terminal 不匹配、RemoteControl Disabled、用户权限已撤销、模式不允许、目标状态/质量不允许的控制帧。
# 30. 认证、授权、会话与 Web 安全

## 30.1 身份与角色

默认角色继续为操作员、工程师、管理员；如交付项目需要班组长、维护、审计等角色，可通过权限集扩展，不改变领域核心。

权限至少分为：

```text
页面可见
查询
普通业务命令
高风险命令
工程调试
配方/能力发布
标定
用户与权限
备份恢复
升级回滚
Recovery Authority
```

## 30.2 授权管道

```mermaid
flowchart LR
  C[用户提交命令] --> N[Authentication]
  N --> Z[Permission]
  Z --> R{High Risk?}
  R -->|是| A[Recent Re-authentication]
  R -->|否| M[Mode Gate]
  A --> M
  M --> Q[Device Quality / Freshness]
  Q --> S[State / Interlock Gate]
  S --> V[ExpectedVersion]
  V --> I[CommandId Idempotency]
  I --> U[Audit Intent]
  U --> RT[Runtime]
```

Vue 的按钮隐藏/禁用只是 UX，后端是最终授权点。

## 30.3 安全需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| SEC-001 | P0 | 系统不得提供通用默认管理员密码；首次管理员凭据必须由受控安装流程/秘密提供，首次登录强制改密。 | 新装实例无已知通用密码。 |
| SEC-002 | P0 | 密码必须使用经审计的现代密码哈希方案；禁止明文、可逆加密或源码硬编码。 | 数据库与代码扫描通过。 |
| SEC-003 | P0 | 登录失败必须有锁定/节流策略并记录安全日志。 | 自动暴力尝试触发锁定/延迟。 |
| SEC-004 | P0 | 高风险动作要求后端再认证或满足“近期再认证”策略，并强制填写原因。 | 过期会话无法直接发布配方/恢复/升级。 |
| SEC-005 | P0 | 同源 HMI 优先采用服务端 Cookie Session；长期 Token 不得保存在 LocalStorage。 | 浏览器存储审计通过。 |
| SEC-006 | P0 | 有副作用请求必须具备 CSRF/Anti-forgery 防护或经安全评审批准的等价机制。 | 伪造跨站请求测试失败。 |
| SEC-007 | P0 | 生产 HMI 应启用严格 CSP、本地资源策略、禁止外部脚本/CDN与 `unsafe-eval`。 | CSP 报告/浏览器控制台无生产违规。 |
| SEC-008 | P0 | 二维码、TCP 原始文本、设备返回字符串展示时必须安全转义，不能成为 XSS 输入。 | 注入 `<script>`/HTML 载荷不执行。 |
| SEC-009 | P0 | Kiosk Windows 用户不得拥有 Server 程序目录、数据库、证书私钥和升级目录的任意写权限。 | ACL 审查通过。 |
| SEC-010 | P0 | Server 应使用专用 Service Identity/受控账户运行，遵循最小权限。 | Windows 服务账户与 ACL 检查通过。 |
| SEC-011 | P0 | 本机 Kiosk 与 Remote HMI 均必须使用 HTTPS；Server 只监听显式配置的 HMI 网络接口/地址，禁止无控制地暴露到不受信网络。 | 证书、监听地址、防火墙和端口扫描通过。 |
| SEC-012 | P0 | 证书、私钥、敏感设备凭据必须通过 Windows 受控存储/ACL 保护，不得写入前端静态文件。 | 发布包与浏览器 DevTools 中无秘密。 |
| SEC-013 | P0 | 用户禁用、改密、权限降低后必须按策略撤销现有会话。 | 权限变更后旧会话不能继续高权限操作。 |
| SEC-014 | P0 | 审计日志不得由普通用户删除；备份/恢复/升级/Recovery 等事件必须完整审计。 | 权限和删除测试通过。 |
| SEC-015 | P0 | 远程设备控制必须同时通过 User Authorization 与 Terminal Trust Policy；只检查用户角色不够。 | 同账号从不同终端得到不同受控权限。 |
| SEC-016 | P0 | LocalSupervisory 专属强制撤权/接管必须要求 SuperAdministrator + 近期再认证 + 原因。 | 平板或普通管理员调用被拒绝。 |
| SEC-017 | P0 | TerminalId 必须由 Server 端登记和管理；客户端自报 TerminalId 不得直接成为可信身份。 | 伪造 TerminalId 无法获得受信权限。 |
| SEC-018 | P0 | Remote HMI 不得访问 PLC/设备网络服务；应通过网络分区、Windows Firewall/ACL 和路由策略保证只访问 DPS HTTPS/SignalR。 | 平板网络扫描无法连接 PLC/相机/秤端口。 |
| SEC-019 | P0 | 远程控制默认限于受控厂内/工业网络；如未来需要跨公网/VPN，必须重新进行威胁建模和安全评审。 | 生产配置无直接公网监听。 |
| SEC-020 | P1 | 受管终端可采用终端证书、MDM 或等价设备身份增强；如果未启用，不得在合规文案中宣称密码学不可抵赖。 | 安全配置与文案一致。 |
# 31. 启动、Ready、恢复与可控降级

## 31.1 两级 Ready

- `ServiceReady`：进程、数据库、核心配置、API 可用；
- `OperationalReady`：自动生产依赖的 PLC 合同版本、关键 Logical Device、必需配置、Recovery 对账均满足。

## 31.2 启动流程

```text
进程启动
→ 配置/数据库/迁移校验
→ 加载 Active Runtime Graph
→ 建立 ConnectionRuntime
→ 同步 DeviceRuntime 必需状态
→ 校验 PLC InterfaceContractVersion
→ 扫描未完成 BoxFlow/Pick/Place/ControlCommand
→ 读取 PLC AcceptedSeq/DoneSeq/工位状态等权威证据
→ Reconcile
→ 无阻断项后 OperationalReady
```

## 31.3 Recovery 原则

- Side-effect 命令一旦 Dispatch，Cancellation/Timeout 不能证明远端未执行；
- 不得因为 Server 重启把 `Executing` 直接重新发送；
- 先读取 PLC/设备证据，对照 SQLite RequestSeq/AcceptedSeq/DoneSeq；
- 结果不确定进入 `Unknown / ReconciliationRequired`；
- 人工恢复必须权限、原因、二次确认与审计；
- HeldByRobot 是恢复时必须识别的物理业务状态，不能当“无任务”。

## 31.4 关键恢复场景

| 场景 | 要求 |
| --- | --- |
| 二维码已返回 PLC 后 Server 重启 | 恢复等待称重，不重触发 CAM-01 |
| 称重工位 Barcode 不一致 | 阻断正常判定，Recovery |
| S2 Route 已写但 ACK 丢失 | 对账，不随机重发新的业务请求 |
| Pick Accepted 后断线 | 读取 Accepted/Done；不能直接创建新 Pick |
| Pick Done 后原托盘清托 | BoxFlow 保持 HeldByRobot，重新规划 Place |
| Place Done ACK 丢失 | 只重试消费确认/对账，不重复推进托盘进度 |
| SQLite 磁盘满/事务失败 | 禁止新的生产事实提交与新自动事务 |
| Edge/SignalR 中断 | Server Runtime 继续；恢复后全量同步 |
| Remote HMI 在一次性命令 Accepted 前/后断线 | Server 继续根据 Command/PLC 证据处理；不能因 Client 消失而假定取消 |
| 持续控制 Lease Heartbeat 丢失 | 立即进入 Lease Revoking/Expired；阻断新控制帧，执行 DisconnectPolicy；必要时报警/Recovery |
| ForceTakeover 时原持续动作停止证据缺失 | 不授予新 Lease，进入 Recovery/人工确认 |
| LocalSupervisory 断线/重启 | 远程 Lease 按其自身策略运行；如配置为“本地主控必须在线”则进入受控撤权，具体部署策略可配置并测试 |

# 32. 备份、恢复、升级与回滚

## 32.1 备份范围

至少包括：

- `dps.db` 一致性快照；
- 配置；
- Material / Recipe / Capability；
- PalletStation 与标定版本；
- 用户/角色/权限；
- 证书信任信息（私钥按安全策略处理，不默认明文导出）；
- 必要的生产运行事实；
- SchemaVersion / ReleaseId；
- 备份清单、哈希、时间、创建人/来源。

## 32.2 备份/恢复需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| BAK-001 | P0 | 备份必须使用 SQLite 一致性机制，不得在数据库活跃写入时直接复制单个主文件作为唯一方案。 | 备份恢复后 integrity/checkpoint 验证通过。 |
| BAK-002 | P0 | 支持手动备份、升级前自动备份和配置的周期备份。 | 三种场景均产生可验证备份记录。 |
| BAK-003 | P0 | 恢复必须在受控停机/Maintenance 下执行；恢复后必须进行 Schema、配置、身份和 PLC/设备对账。 | 有自动生产时恢复按钮被阻断。 |
| BAK-004 | P0 | 备份文件需包含 Manifest/Hash/SchemaVersion/ReleaseId。 | 篡改备份被拒绝或明确报警。 |
| BAK-005 | P1 | 支持导出脱敏支持包；不得包含密码、私钥和明文长期凭据。 | 支持包安全审查通过。 |

## 32.3 前后端同包升级

```mermaid
flowchart TB
  A[选择升级包] --> B[Verify Signature / Hash / ProductId]
  B --> C{前置条件满足?}
  C -->|否| X[拒绝升级 + 明确原因]
  C -->|是| D[进入 Maintenance / 停新任务]
  D --> E[处理在途任务]
  E --> F[Backup DB + Config]
  F --> G[Stop Server]
  G --> H[Install Immutable Release]
  H --> I[Schema Migration]
  I --> J[Start Server]
  J --> K[Health + ReleaseId + Migration Check]
  K -->|成功| L[启动/刷新 Kiosk\n重新对账]
  K -->|失败| R[Rollback Program + DB/Config]
  R --> J
```

## 32.4 升级需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| UPD-001 | P0 | 在线/离线升级包必须签名并验证哈希、ProductId、目标版本和兼容性。 | 错签、损坏、错误产品包被拒绝。 |
| UPD-002 | P0 | 升级前必须停止创建新自动事务，并按策略等待/处置在途任务。 | 有活动 RobotTask 时直接升级被阻断或进入受控 Drain。 |
| UPD-003 | P0 | 升级前自动创建数据库/配置备份；Schema Migration 失败必须回滚。 | 故意破坏 Migration 后自动恢复旧版本。 |
| UPD-004 | P0 | Server 与 Vue 必须同一 ReleaseId；升级后 Edge 必须加载新前端，不能继续使用旧缓存。 | 升级后前后端版本一致。 |
| UPD-005 | P0 | 首版不依赖 PWA Service Worker；`index.html` 应避免持久旧缓存，Hash 静态资产可长期缓存。 | 浏览器缓存回归测试。 |
| UPD-006 | P0 | 回滚必须同时考虑程序、数据库 Schema 和配置兼容，不允许只替换 EXE。 | 双向升级/回滚演练通过。 |
| UPD-007 | P0 | 升级、回滚、失败原因、包版本、签名、备份和健康结果必须审计。 | 审计记录完整。 |
| UPD-008 | P1 | 支持 U 盘离线升级；生产终端不要求访问互联网更新源。 | 断网状态完成升级与回滚。 |
# 33. 非功能需求

## 33.1 性能、实时性与资源

| ID | 类别 | P | 要求 | 验收 |
| --- | --- | --- | --- | --- |
| NFR-PERF-001 | 业务性能 | P0 | 每个工位在其所需输入齐全后，DPS 业务计算 + SQLite 短事务 + PLC 结果准备目标 P95 ≤ 200 ms；二维码工位到称重工位之间的物理输送时间不计入该软件处理指标，最终阈值以 HIL/FAT 签字为准。 | 分别测量 QrStation 与 ScaleStation 的 P50/P95/P99。 |
| NFR-PERF-002 | HMI | P0 | 2D 可见状态 100–250 ms 级更新；普通本地点击/切页反馈目标 ≤100 ms（不含机械执行）。 | 1366/1920 实机。 |
| NFR-PERF-003 | API | P0 | 本地只读查询在常用数据规模下 P95 不应阻塞 HMI；大历史查询必须分页。 | 10 万级历史数据压测。 |
| NFR-PERF-004 | Runtime | P0 | 单写者生产事务不得等待 OPC UA/TCP 网络 I/O；设备 I/O 必须通过异步 Worker/结果消息返回。 | 代码审查 + 故障注入。 |
| NFR-RES-001 | 资源 | P0 | 目标 N100/N95/8GB/SSD 或最终冻结硬件上，Server + Edge 长稳无持续内存、句柄、WebSocket、GPU 资源泄漏。 | 8/24/72 h 资源曲线。 |
| NFR-RES-002 | 队列 | P0 | 生产关键 Runtime 队列必须有界且不可静默丢关键消息；背压必须可报警。 | 压力注入触发 Degraded/报警。 |

## 33.2 可靠性与可恢复性

| ID | 类别 | P | 要求 | 验收 |
| --- | --- | --- | --- | --- |
| NFR-REL-001 | 幂等 | P0 | 重复 ReqSeq、ResultSeq、CommandId、done_seq 不产生重复分流、重复码放或重复计产。 | 100 次重复注入。 |
| NFR-REL-002 | 断线 | P0 | OPC UA/TCP/SignalR 断线重连不能使用旧数据冒充新数据。 | Stale/Freshness 测试。 |
| NFR-REL-003 | 崩溃 | P0 | Server 在 Tx A/外部发送/Accepted/Executing/Completed/Tx B/Ack 任意关键点崩溃后可明确恢复或进入 Recovery。 | 崩溃点矩阵。 |
| NFR-REL-004 | UI 隔离 | P0 | Edge 强杀/刷新不造成生产事实丢失。 | Web 专项故障测试。 |
| NFR-REL-005 | 数据 | P0 | SQLite 写失败、磁盘满、损坏嫌疑时不得继续产生无法可靠持久化的新生产事实。 | 磁盘/SQLite 故障注入。 |
| NFR-STAB-001 | 长稳 | P0 | 目标硬件完成 8/24/72 小时分阶段长稳；无崩溃、无任务丢失、无持续资源增长。 | 长稳报告。 |

## 33.3 安全、功能安全边界与数据保护

| ID | 类别 | P | 要求 | 验收 |
| --- | --- | --- | --- | --- |
| NFR-SEC-001 | 身份 | P0 | 无默认密码、无明文长期凭据、最小权限、完整审计。 | 安全验收。 |
| NFR-SEC-002 | Web | P0 | HTTPS、显式 HMI 网络绑定、CSRF/CSP/XSS 防护、严格 Cookie、无 CDN；Remote HMI 受 Terminal Trust 与防火墙控制。 | Web 安全与网络边界测试。 |
| NFR-SEC-003 | 供应链 | P0 | .NET/NPM 依赖锁定、漏洞审计、SBOM/许可证清单进入发布证据。 | CI 发布证据。 |
| NFR-SAFE-001 | 安全边界 | P0 | Vue/ASP.NET Core/SignalR/SQLite/Edge 均不声明为功能安全组件；急停、安全门、光栅、安全停止等由安全系统实现。 | 安全责任矩阵签字。 |
| NFR-SAFE-002 | Fail Closed | P0 | 安全/设备关键状态 Bad/Unknown/Stale 时危险操作默认禁止。 | PLC/软件联合故障测试。 |

## 33.4 UX、兼容性、可维护性与可观测性

| ID | 类别 | P | 要求 | 验收 |
| --- | --- | --- | --- | --- |
| NFR-UX-001 | 屏幕 | P0 | 1366×768、1920×1080、Windows 100/125/150% 缩放可用，关键报警/按钮无遮挡。 | 目标机截图与操作员任务。 |
| NFR-UX-002 | 状态 | P0 | 颜色 + 图标 + 文字表达状态；禁用给原因；严重报警始终可见。 | 可用性评审。 |
| NFR-UX-003 | 触摸 | P0 | 主要操作支持触摸、软键盘、数字键盘；误触高风险动作必须有确认。 | 现场触摸测试。 |
| NFR-OBS-001 | 关联 | P0 | S1/S2/Pick/Robot/API/TCP/OPC UA/DB/升级均可通过 CorrelationId/BoxFlowId/ReqSeq/CommandId/done_seq 等关联。 | 支持包演练。 |
| NFR-OBS-002 | 质量 | P0 | 设备状态必须显示 Connection + Quality + Freshness，不能只显示“Connected”。 | 断线与旧值测试。 |
| NFR-MNT-001 | 配置 | P0 | 物料、配方、能力、设备、LogicalPoint/NodeId、协议、路由策略、服务工位、保留策略必须配置化/版本化。 | 配置替换测试。 |
| NFR-MNT-002 | 诊断 | P0 | 在 `OperationalReady=false` 时仍能通过 HMI 进入诊断、查看合同/数据库/设备状态。 | PLC 离线启动测试。 |
| NFR-COMP-001 | OS | P0 | 新部署以受支持的 Windows 11 x64 为主；工业长期维护场景优先评估 Windows 11 IoT Enterprise LTSC 2024；旧 Windows 10 仅在仍受支持的 LTSC/ESU 与客户风险接受下使用。 | 安装/兼容性矩阵。 |
| NFR-COMP-002 | 浏览器 | P0 | 生产 Edge 版本/更新策略应纳入目标机验证，浏览器更新不得破坏 Kiosk/HMI。 | 浏览器版本回归。 |
| NFR-DATA-001 | 数据 | P0 | 任务、物料、配方、托盘、追溯、审计具备版本、备份、迁移、恢复和保留策略。 | 恢复演练。 |
## 33.5 多终端与远程控制非功能要求

| ID | 类别 | P | 需求 | 验收 |
| --- | --- | --- | --- | --- |
| NFR-RC-001 | 一致性 | P0 | 多终端看到的 ControlOwner/Lease/RemoteControlPolicy 必须来自 Server 同一版本化投影。 | 三终端并发状态一致性测试。 |
| NFR-RC-002 | 延迟 | P0 | Lease/Heartbeat/持续控制时延预算不得在文档中硬编码生产数值；必须由 HIL 测量并冻结 MaxAge/Timeout/PLC Watchdog。 | HIL 报告有 P50/P95/P99/Max。 |
| NFR-RC-003 | 可恢复 | P0 | SignalR 瞬断、Wi-Fi 漫游、平板休眠、浏览器强杀、Server 重启都必须有确定的 Lease/Command 状态收敛。 | 故障注入矩阵通过。 |
| NFR-RC-004 | 可观测 | P0 | 指标至少包含 ActiveTerminal、ActiveLease、LeaseHeartbeatAge、LeaseExpired、ForceTakeover、RemoteControlRejected。 | 诊断页/指标可查询。 |
| NFR-RC-005 | 安全 | P0 | Remote HMI 不能直接访问现场协议 Endpoint。 | 网络隔离测试。 |
| NFR-RC-006 | 可审计 | P0 | 所有副作用操作必须能按 User、Terminal、Target、CommandId、时间范围检索并串联 PLC 证据。 | 审计查询用例通过。 |
| NFR-RC-007 | 可用性 | P1 | Remote HMI 断线不影响自动生产 Runtime；除非业务策略明确要求 HMI 在线。 | 关闭全部浏览器后自动流程继续。 |

# 34. V2.7.0-RC3 原型到生产产品的重构范围

## 34.1 可继承的设计资产

V2.7.0-RC3 可作为以下**设计基线**：

- 页面与模块信息架构；
- 生产总览交互；
- S1/S2/码垛核心视觉关系；
- 1973×532 CAD 平面参考坐标模型；
- 2D/3D 共用布局锚点的思想；
- 配方编辑器交互；
- 工业主题、状态卡片、诊断页交互；
- 已经过评审的字段与业务术语。

这些资产是产品设计输入，不等于生产代码。

## 34.2 不得直接继承的原型实现

- 单文件全局 JavaScript 状态；
- 浏览器内存作为生产事实；
- `handleAction` 一类统一演示动作分发；
- 随机业务成功/失败；
- 动态 CDN Three.js；
- 演示 IP/Port/NodeId；
- 前端模拟 PLC/Robot 完成；
- 无认证或仅前端认证；
- LocalStorage 持有关键生产状态；
- 原型日志数组代替正式追溯/审计。

## 34.3 原型到生产映射

| RC3 原型概念 | 生产实现/产品要求 |
| --- | --- |
| Renderer Registry | Vue Router + 模块化页面 |
| 全局状态 | Server ReadModel + Pinia 只读投影 |
| `handleAction` | REST Command Endpoint |
| `queueCommand` | Runtime Command + Outbox |
| 内存用户 | Server 本地认证 + SQLite |
| 2D PlantLayout | Versioned `PlantLayoutDefinition` + SVG |
| Three.js 动态外链 | npm 锁定、本地打包、lazy chunk |
| 原型日志 | Structured Log + Trace/Audit |
| 演示状态推进 | Deterministic Simulation Adapter |
| 浏览器启动即“Ready” | ServiceReady / OperationalReady |
| 页面连接设备 | HostedService / Device Session Owner |

## 34.4 重构需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| MIG-UI-001 | P0 | 生产 Vue UI 可以继承 RC3 视觉与交互语义，但不得复制其全局内存状态模式作为 Runtime。 | 源码架构审查。 |
| MIG-UI-002 | P0 | 1973×532 只作为 HMI CAD 坐标；生产世界坐标/XYZR 必须独立。 | 坐标模型测试与工程评审。 |
| MIG-UI-003 | P0 | 2D 为 P0；3D 必须可完全关闭，加载失败不影响配方、报警、诊断和生产。 | 禁用 WebGL/删除 3D chunk 后 P0 功能仍可用。 |
| MIG-UI-004 | P0 | Simulation 必须确定性，可按场景控制拒绝、超时、BadQuality、乱序和断线。 | 相同 seed/scenario 得到相同结果。 |
| MIG-UI-005 | P0 | 生产模式不得加载 Simulator 作为现场设备替代。 | Release 配置/启动门禁。 |
# 35. 数据模型迁移要求

## 35.1 迁移原则

数据迁移继续遵循“**不猜语义、不覆盖历史、不把原型演示数据当生产事实**”。

| 当前/历史模型 | 目标模型 | 迁移原则 |
| --- | --- | --- |
| Product | Material | 人工确认 FinishedGoods / Packaging，不自动猜类型。 |
| Product.L/W/H | PackagingMaterial.L/W/H | 只有确认描述纸箱/包装几何才迁移。 |
| Product.Recipe | RecipeVersion 关系 | 只作为映射提示，不直接形成生产运行事实。 |
| Product.Weight / 旧单重 | RecipeVersion.NominalPackedUnitWeight 候选 | 只有确认语义为装箱后完整包装单元标称重量才迁移；不得自动写 TareWeight。 |
| Recipe.BoxL/W/H | PackagingMaterial + DimensionSnapshot | 旧字段只用于匹配/差异报告。 |
| Recipe Layers | LayerPattern + LayerRule | 逐层布局可迁移为 ExplicitByLayer；重复模式可人工归并为 A/B/C。 |
| PalletStation.Product（历史模型） | PalletCycle.RecipeVersion | 固定工位不永久绑定产品/配方。 |
| 原型前端状态 | 不迁移 | 运行事实重新由 Server/DB/PLC 建立。 |

## 35.2 数据迁移功能需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| MIG-DATA-001 | P0 | 每次生产数据迁移必须记录 SourceSchemaVersion、TargetSchemaVersion、工具版本和时间。 | Migration Report 完整。 |
| MIG-DATA-002 | P0 | 正式迁移前必须支持 Dry Run、字段级差异报告和阻断项。 | Dry Run 不修改目标库。 |
| MIG-DATA-003 | P0 | 迁移前必须创建可恢复备份；失败自动回滚或保留原库。 | 注入失败后原库可恢复。 |
| MIG-DATA-004 | P0 | 无法确认物料类型、重量语义、Barcode 映射或 Recipe 归属的数据必须进入 `NeedsMapping`，禁止自动猜。 | 模糊样本不会自动进入 Published/Active。 |
| MIG-DATA-005 | P0 | Published 历史配方迁移后应保存尺寸/重量/规则快照与内容哈希。 | 历史追溯可复原。 |
| MIG-DATA-006 | P0 | 迁移后的 PalletCycle/在途任务不得仅由旧 UI 状态恢复；必须与 PLC/现场事实对账。 | 带在途数据的迁移演练。 |
| MIG-DATA-007 | P1 | 导入工具应支持 JSON/CSV 业务数据模板并返回行级/字段级错误。 | 批量错误可定位。 |
# 36. 测试与验收策略

## 36.1 评审与自动化门禁

- PRD/SAD/Communication Architecture/ICD 版本可追溯；
- P0 需求必须存在 Requirement → Code → Test 映射；
- 所有 TBC 必须登记 Owner、ClosureGate、证据；
- Architecture Tests 阻止 Domain/Application 越层依赖协议 SDK、DB 或 Web；
- 测试不得为了通过而使用生产 TBC 的臆造值。

## 36.2 软件与 Simulation

必须覆盖：Material、Capability、Recipe、PalletStation/PalletCycle、BoxFlow、S1、S2、PickTask、HeldByRobot、Replan、PlaceTask、ClearPallet、Cancel/Reset、PLC Error Mapping、Single Writer、Inbox/Outbox、幂等、Unknown/Reconcile、API Idempotency、SignalR Resync、三协议通讯核心能力与 Simulator。

关键故障测试：

1. 重复 QrReqSeq/ScaleReqSeq/S2ReqSeq/PickReqSeq/PlaceReqSeq；
2. PLC Accepted 返回丢失；
3. PLC Done 返回丢失/重复/迟到；
4. Pick Done 后清托导致重新规划；
5. HeldByRobot 时无可用 PalletStation；
6. Place 执行中尝试 ClearPallet；
7. PLC 返回未知 ErrorCode；
8. Seq 回绕/PLC 重启/InterfaceContractVersion 不兼容；
9. OPC UA Session 重建与旧 Epoch 通知迟到；
10. TCP 粘包/拆包/半包/错误帧/超时/重复响应；
11. SQLite 写失败、磁盘满、进程强杀；
12. Edge 强杀、刷新、SignalR 断开、ReleaseId 变化。

## 36.3 多终端 HMI 与远程控制专项测试

P0 自动化/集成/HIL 场景至少包括：

1. Kiosk、Tablet-01、Tablet-02 同时在线，状态投影一致；
2. 两平板同时申请同一 Robot ControlLease，仅一个成功；
3. Owner 平板 Wi-Fi 断开，Lease 超时后持续 Jog/手动输送停止刷新并触发 DisconnectPolicy；
4. Browser 强杀、平板休眠、SignalR 重连、Session 失效均能正确撤销/恢复终端状态；
5. 一次性 ClearPallet/Reset 在 Client 断线后继续由 Server 跟踪，不被自动取消；
6. LocalSupervisory + SuperAdministrator 强制 Revoke Remote Lease；
7. ForceTakeover 在原设备处于持续动作时必须先收敛旧动作，再授予新 Lease；
8. Remote SuperAdministrator 尝试 ForceTakeover 被拒绝；
9. DisableRemoteControl 后所有新 Remote Lease 请求被拒绝，本地控制仍按权限策略可用；
10. 旧 LeaseId、伪造 TerminalId、过期 LeaseVersion、失效 Session 的控制帧全部被拒绝；
11. PLC/DPS 网络在持续控制期间中断时，PLC 侧 Watchdog/保持语义按 ICD 收敛，DPS 产生对应告警/Unknown；
12. 所有上述事件能按 User + Terminal + Target + CommandId/LeaseId 还原完整审计链。

## 36.4 HIL / FAT

必须使用真实 PLC/设备或经过批准的 HIL：

- 全部 NodeId、DataType、权限、Quality、Seq、ErrorCode、ContractVersion；
- 二维码工位 → Barcode 返回 PLC → 称重工位 PLC 再提供 Barcode；
- S2 `Barcode + UPPER/LOWER` 返回 PLC，抓取点 PLC 再提供 Barcode；
- Robot1 上层/第2层区域、Robot2 下层/第1层区域映射；
- Pick/Place 两阶段握手、Accepted 后本地 Executing；
- Place 前重新规划、HeldByRobot、强制清托冲突；
- PLC 错误码 MappingVersion 与 RequiresReplan 等动作；
- CAM/SCALE 真实协议；
- 断网、PLC 重启、设备重启、Server 强杀、Windows 重启；
- 8/24/72 小时长稳。

## 36.5 SAT

保留 v2.0.0/v2.0.1 SAT 的真实节拍、真实包装、真实 NG、真实托盘、机械坐标、安全系统独立验收、UPS/断电、培训、备份恢复、离线升级与客户签署要求。
# 37. 包装规格 A～L 与当前码垛验收基线

以下数据继续作为当前确认的生产样本/验收输入，不构成配方引擎的白名单。配方引擎必须支持在当前 Active Capability Profile 内创建其他自定义包装物料与配方。

| 纸箱规格 | 长（mm） | 宽（mm） | 高（mm） | 码垛层数 | 码垛数量/层 | 总数 | 总高（mm） | 单重（kg） |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A | 550 | 410 | 380 | 5 | 6 | 30 | 1900 | 21.39 |
| B | 420 | 285 | 330 | 6 | 9 | 54 | 1980 | 17.5 |
| C | 523 | 275 | 315 | 6 | 10 | 60 | 1890 | 29 |
| D | 540 | 360 | 465 | 4 | 7 | 28 | 1860 | 19.825 |
| E | 540 | 360 | 425 | 5 | 7 | 35 | 2125 | 21.96 |
| F | 693 | 455 | 525 | 4 | 5 | 20 | 2100 | 26.57 |
| G | 693 | 455 | 425 | 5 | 5 | 25 | 2125 | 13.375 |
| H | 500 | 240 | 210 | 10 | 12 | 120 | 2100 | 23 |
| I | 615 | 375 | 520 | 4 | 6 | 24 | 2080 | 15.175 |
| J | 450 | 370 | 455 | 4 | 9 | 36 | 1820 | 12.11 |
| K | 693 | 455 | 455 | 4 | 5 | 20 | 1820 | 19.27 |
| L | 693 | 455 | 500 | 4 | 5 | 20 | 2000 | 18.334 |

数据归属：

- L/W/H → `PackagingMaterial`；
- LayerCount → `RecipeVersion`；
- 每层数量 → `LayerPattern` 派生；
- TotalBoxes → LayerRule 展开派生；
- CalculatedStackHeight → 配方引擎派生；
- “单重” → `RecipeVersion.NominalPackedUnitWeight`，表示装入成品后的完整包装单元标称重量；
- `PackagingMaterial.TareWeight` 仅表示空包装自重，不能从该列自动迁移。

A～L 的实际层型、间隙、标签方向、支撑率、抓具覆盖和可达性仍需通过工程/实物试码验证。
# 38. 风险、依赖与待确认事项

## 38.1 现场 TBC

| ID | 待确认/风险 | 影响 | 责任方 |
| --- | --- | --- | --- |
| SITE-001 | S1 重量参考源、公差类型与数值 | WeightPolicy / NG | 工艺/客户 |
| SITE-002 | CAM-01/02、SCALE-01 品牌、IP/Port、DPS Client/Server 角色、协议 | TCP Adapter | 设备供应商 |
| SITE-003 | 二维码工位、称重工位、S2、上层/下层抓取点、Robot 逻辑域的 OPC UA NodeId、类型、两阶段 ReqSeq/ResultSeq/Ack 时序、Barcode 字符串约束和错误码 | PLC ICD | PLC |
| SITE-004 | Barcode 在“活动 BoxFlow 窗口”内的唯一性约束、历史重复规则与异常处置 | BoxFlow 防串箱 | PLC/工艺 |
| SITE-005 | S2 双域同时可用时 UPPER/LOWER 优先级 | RoutingPolicy | 产品/工艺 |
| SITE-006 | Robot1/2 服务 PalletStation 集合、共享可达区 | 最终调度 | 机械/PLC |
| SITE-007 | 历史 `110×330×135 ～ 693×455×525` 的机械语义 | Capability Profile | 机械/工艺 |
| SITE-008 | 抓具尺寸、最大箱重、旋转限制、标签方向 | Recipe Validation | 机械/机器人 |
| SITE-009 | PalletType、有效区域、最大高度/载荷 | 配方/机械校验 | 工艺/机械 |
| SITE-010 | Barcode → FinishedMaterial/PackagingMaterial 正式映射 | Identity | 工艺/IT |
| SITE-011 | 下层输送与人工码垛区域最终关系 | Layout / 旁路 | 机械/工艺 |
| SITE-012 | 二维码工位响应、跨工位输送/交接、称重工位判定、S2/Pick 的分阶段节拍预算 | 性能门禁 | 设备/PLC/软件 |
| SITE-013 | Edge/Windows 目标版本、更新策略、企业策略 | HMI 稳定性 | 客户 IT/交付 |
| SITE-014 | HTTPS 证书发行/轮换、Local Kiosk 与受控 HMI LAN 的主机名/IP SAN、信任分发方案 | Web 安全 | 客户 IT/交付 |
| SITE-015 | 日志、追溯、审计、原始帧的保留周期 | 容量/合规 | 客户/产品 |
| SITE-016 | HMI 不可用时是否允许继续新自动事务 | 生产策略 | 工艺/PLC/客户 |
| SITE-017 | PLC 在二维码工位接收 Barcode、内部保存/关联该身份，并在称重工位提供当前纸箱 Barcode 的具体数据结构、缓冲/队列策略和交接确认语义 | 防串箱 / Recovery / PLC ICD | PLC/软件 |
| SITE-018 | Remote HMI 允许的网络区域、VLAN/防火墙、证书域名/地址与受管平板登记流程 | 远程 HMI 安全 | 客户 IT/软件 |
| SITE-019 | 各持续人工控制动作的 Lease Heartbeat、MaxAge、DisconnectPolicy 与 PLC Watchdog/Dead-man 具体时序 | 断线控制收敛 | PLC/软件/HIL |
| SITE-020 | 哪些 Device/Action 允许 Remote Control、哪些只允许 LocalSupervisory | 权限/终端策略 | 产品/客户/安全 |
| SITE-021 | 终端身份增强方案（MDM、终端证书或等价机制）是否纳入交付基线 | 终端可信度/审计强度 | 客户 IT/交付 |


## 38.2 Web 技术路线新增风险

| 风险 | 后果 | 缓解 |
| --- | --- | --- |
| 浏览器更新导致兼容性变化 | Kiosk/HMI 异常 | 冻结目标版本策略、回归矩阵、浏览器更新纳入变更控制 |
| SignalR 短时断开 | UI 旧值 | Stale 明示、序列检测、全量重同步 |
| 前后端缓存版本不一致 | UI/API 合同漂移 | 同包 ReleaseId、无 PWA Service Worker、index no-cache |
| HMI 被误认为 Runtime | 浏览器崩溃导致错误设计 | Runtime/事实全部后端持有 |
| HMI 服务暴露到非受信网络 | 攻击面扩大 | 仅监听受控 HMI 网络、HTTPS、Terminal Trust、Windows Firewall/ACL、禁止公网直连 |
| DOM/原始设备文本 XSS | 本地 HMI 被注入 | 默认转义、CSP、无 `unsafe-eval` |
| 3D/GPU 占用过高 | 低配机卡顿 | 2D P0、3D lazy、隐藏页停止渲染、可关闭 |
| npm 供应链 | 漏洞/许可 | lockfile、SBOM、漏洞/许可证审计、离线构建产物 |
| 平板 Wi-Fi/休眠导致持续控制失联 | 动作可能继续 | ControlLease + Heartbeat + DisconnectPolicy + PLC Watchdog/Dead-man + HIL |
| 多终端抢控制权 | 冲突操作 | 排他 Lease、ExpectedLeaseVersion、LocalSupervisory 受控接管 |
| TerminalId 被伪造 | 审计/授权失真 | Server 端登记、信任策略、可选终端证书/MDM |
| HMI 断线被错误当作命令取消 | PLC动作与软件事实分叉 | Disconnect != Cancel；Server Command Runtime 持续追踪 |

# 39. 需求追踪矩阵

| 产品目标 | 需求族 | 关键对象/事实 | 主要验收 |
| --- | --- | --- | --- |
| Material 主数据 | MAT-* | Material/Revision | 建档、引用、迁移 |
| 包装能力 | CAP-* | PackagingCapabilityProfile | 版本、范围、重验证 |
| 配方 | RCP-* | RecipeVersion/LayerPattern/LayerRule | 发布、派生、A～L |
| 托盘运行 | PAL-* | PalletStation + PalletCycle | 状态版本、满托、清托、恢复 |
| S1 | INS-* / BOX-* | BoxFlow + InspectionTransaction | QR→PLC→Scale Barcode→CONTINUE/NG |
| S2 | RTE-* | RoutingTransaction | Barcode+UPPER/LOWER→PLC→抓取点身份 |
| Pick | PLZ-* / ROB-* | PickTask + HeldByRobot | Accepted/Done、故障恢复 |
| Place | PLZ-* / PAL-* | PlacePlan + PlaceTask | 重规划、PalletStationId、XYZR、事务完成 |
| PLC 合同 | OPC/API/CMD-* | Req/Accepted/Done + Error Mapping | Reject/Fail/Unknown/版本门禁 |
| 通讯 | TCP/TECH-* | Logical Device/Binding/Runtime | 重连、Epoch、质量、Sync/Async |
| HMI | UI2D/HMI-* | ReadModel | 触摸、DPI、断线、3D降级 |
| 恢复 | REC-* | SQLite + PLC Evidence | 强杀、断网、Ack/Seq/Identity故障 |
| 运维 | BAK/UPD/AUD-* | Backup/Updater/Trace | 恢复、升级、回滚、审计 |
| 可交付性 | NFR/SITE-* | Evidence Gates | CI/HIL/FAT/SAT/72h |
| 多终端 HMI | MTHMI-* / TERM-* | HmiTerminal / Session / ReadModel | Kiosk+多平板并发、注册与信任 |
| 远程控制权 | MTHMI-* / CTL-* | ControlLease / ControlOwner / RemoteControlPolicy | 双终端竞争、撤权、接管、断线 |
| 控制审计 | AUD-* / MTHMI-* | AuditEvent + Command/Lease correlation | User+Terminal+Target+PLC证据全链路 |
| 远程控制安全 | SEC-015~020 / NFR-RC-* | TerminalTrust / NetworkPolicy | 未登记终端、网络隔离、权限矩阵 |

# 40. 生产发布门禁与 Definition of Done

## 40.1 软件构建门禁

P0：

- .NET Restore/Build/Test/Publish 成功；
- Vue `npm ci`/TypeScript/Vite production build 成功；
- 前端 lint/test/e2e 达到项目冻结要求；
- Warning 必须为 0 或有批准记录；
- .NET/NPM 漏洞审计；
- SBOM 与许可证清单；
- 一方 EXE/DLL/升级包签名；
- OpenAPI/Contract 兼容检查；
- 数据库 Migration 测试；
- 发布物不包含开发 secret、私钥、源码映射敏感信息和 Simulator 默认启用配置。

## 40.2 功能门禁

- 所有 P0 Requirement 通过；
- 所有 `TODO_SITE_CONFIRMATION` 在生产配置中不得以演示默认值伪装“已确认”；
- S1/S2/Pick/Robot 完成序列合同通过；
- Material/Recipe/PalletCycle 迁移通过；
- 权限/审计通过；
- 多终端 HMI、Terminal Registration/Trust、ControlLease、RemoteControlPolicy 通过；
- LocalSupervisory + SuperAdministrator 撤权/接管/远程控制总开关通过；
- Wi-Fi 断线、SignalR 中断、浏览器强杀、平板休眠和 Lease 超时专项通过；
- 一次性命令 Client 断线后的继续跟踪/Unknown-Reconcile 通过；
- 持续人工控制 PLC Watchdog/Dead-man HIL 通过；

- 备份/恢复通过；
- 升级/回滚通过；
- Edge 强杀/Server 强杀通过；
- 断网/断电恢复通过；
- 72 h 长稳通过。

## 40.3 现场门禁

```mermaid
flowchart LR
  PRD[PRD v2.0 批准] --> SAD[SAD v2.0 批准]
  SAD --> ICD[OPC UA/TCP ICD 冻结]
  ICD --> SIM[Simulation / Contract Tests]
  SIM --> HIL[HIL]
  HIL --> FAT[FAT]
  FAT --> SAT[SAT]
  SAT --> GA[Production GA / Customer Sign-off]
```

任何一个阶段通过都不能替代后续阶段：源码完成不等于 Windows 实机通过；Simulation 不等于 PLC 合同通过；FAT 不等于现场安全/SAT 通过。
# 41. 实施阶段与版本计划

> 本章定义“从零到生产”的完整产品实施路线。若仓库已存在实现，Coding Agent 必须先读取真实源码、测试、迁移与构建脚本校准各任务状态，只实施缺口；不得因本章存在 Phase 0 而重复创建已正确存在的平行框架。

| Phase | 主要范围 | 退出条件 |
| --- | --- | --- |
| Phase 0 · Baseline & Source Calibration | PRD v2.2.0、SAD v2.2.0、Communication v1.2.0、Agent Pack、现场 TBC 登记；读取真实源码/测试校准当前进度 | Source of Truth 无冲突；任务状态有代码/测试证据；阻断 TBC 有责任人 |
| Phase 1 · Platform Foundation | Windows Service、Auth/Identity、SQLite WAL、Single Writer、Vue Shell、Edge Kiosk、ReleaseId、Health、基础 CI | Server/HMI 分离、离线启动、构建/测试/架构门禁通过 |
| Phase 2 · Domain & Master Data | Material、Packaging Capability、RecipeVersion、PalletStation/PalletCycle、BoxFlow、Pick/Place、ControlCommand、HmiTerminal、ControlLease | 领域不变量和非法状态转换测试通过 |
| Phase 3 · Unified Communication | Device Profile、Binding、Binding Compiler、DeviceRuntime、ConnectionRuntime、OPC UA/TCP、Error Mapping、InterfaceContractVersion、Simulator | Communication v1.2.0 合同和协议测试通过 |
| Phase 4 · Production Runtime & Workflows | S1、Scale/NG、S2、Pick、HeldByRobot、Replan、Place、Clear/Cancel/Reset、Inbox/Outbox、Recovery | Simulation/E2E 主线与异常路径通过；副作用 Unknown/Reconcile 可证明 |
| Phase 5 · Multi-terminal HMI & Control | LocalSupervisory、ManagedRemote、TerminalTrust、REST+SignalR、ControlLease、Heartbeat/Dead-man、Revoke/ForceTakeover、Audit | 双终端竞争、断线、撤权/接管、一次性命令断线继续追踪等 P0 测试通过 |
| Phase 6 · Reliability, Security & Operations | 备份/恢复、升级/回滚、Web/终端安全、网络隔离、故障注入、诊断、审计、供应链证据 | P0 安全/可靠性/恢复门禁通过 |
| Phase 7 · HIL / FAT | 真实 PLC/CAM/SCALE、A～L、ControlLease Watchdog/Dead-man、目标机、证书、长稳 | Active ICD 冻结；HIL/FAT 签署；无阻断 P0 |
| Phase 8 · SAT / Operations | 现场机械/坐标/安全/节拍、培训、备份演练、升级治理、支持包、72h/SAT | 客户 SAT/生产发布门禁签署 |

# 42. 正式冻结结论与现场责任项

本 PRD 为正式实施基线，下列产品/业务结论视为当前冻结事实。标记为 `SITE-TBC` 的项目只表示其**现场参数值**仍需责任方在 ICD/HIL/FAT 阶段冻结，不允许 Coding Agent 自行填充生产值。

| 项目 | 状态 | 说明 |
| --- | --- | --- |
| Material 统一模型：成品与包装均为 Material | FROZEN | 继承 v2.0.x |
| L/W/H 归 PackagingMaterial；NominalPackedUnitWeight 归 RecipeVersion | FROZEN | 领域职责固定 |
| RecipeVersion Published 不可变 | FROZEN | 修改必须形成新版本 |
| PalletCycle 绑定 Published RecipeVersion | FROZEN | PalletCycle 仅内部历史周期 |
| LayerPattern + LayerRule + 派生总数/总高 | FROZEN | 配方核心模型 |
| S1 = 二维码工位 → PLC 身份交接 → 称重工位 | FROZEN | 两个物理独立工位 |
| S2 = Barcode + UPPER/LOWER 返回 PLC；抓取点 PLC 再提供 Barcode | FROZEN | 禁止时间近邻猜箱 |
| Robot1=上层抓取点/第2层区域；Robot2=下层抓取点/第1层区域 | FROZEN | 禁止恢复旧列区映射 |
| PickTask 与 PlaceTask 独立；Pick 后存在 HeldByRobot | FROZEN | Place 前重新确认/重规划 |
| PalletStationId 是 PLC/HMI 唯一托盘目标 | FROZEN | PalletCycleId 不发送 PLC |
| PLC/Robot/Safety 是物理与安全权威；DPS 是业务事实权威 | FROZEN | 软件控制不替代安全回路 |
| .NET 10 ASP.NET Core Windows Service + Vue 3 | FROZEN | Server 是 Runtime；HMI 是 Client |
| SQLite WAL + Single Writer + Inbox/Outbox + Reconciliation | FROZEN | Write/Accepted/Done/Commit 分离 |
| Communication v1.2.0 统一通讯模型 | FROZEN | DeviceRuntime → ConnectionRuntime → ProtocolDriver |
| LocalSupervisory + ManagedRemote 多终端 HMI | FROZEN | REST + SignalR；无 Raw WebSocket 业务旁路 |
| 持续人工控制使用排他 ControlLease + Heartbeat/Dead-man | FROZEN | 具体时间参数为 SITE-TBC |
| LocalSupervisory 上的 SuperAdministrator 可撤权/接管/禁用远程控制 | FROZEN | 需近期再认证 + Reason + Audit |
| 终端断线不自动取消已进入 Command Runtime 的一次性命令 | FROZEN | Server 继续追踪到 Completed/Failed/Unknown |
| 所有副作用、控制权、配置、恢复操作全量审计 | FROZEN | User + Terminal + Target + Command/Lease + PLC Evidence |
| OPC UA NodeId/DataType、PLC ErrorCode 数值、Seq 位宽、设备 TCP 命令/地址、坐标、安全/时序参数 | SITE-TBC | 由 PLC/设备/机械/安全/HIL 责任方冻结 |

# 43. 关键术语

| 术语 | 定义 |
| --- | --- |
| BoxFlowId | 首期等于 Barcode 的单箱业务身份。 |
| Barcode | CAM-01/CAM-02/PLC 抓取点身份交接使用的字母+数字字符串。 |
| PalletStationId | 固定物理托盘工位编号，也是发给 PLC 的目标托盘标识。 |
| PalletCycleId | DPS 内部区分同一 PalletStation 历次物理托盘的历史周期 ID，不发给 PLC。 |
| PickTask | 机器人在输送线最终抓取点取箱的独立业务任务。 |
| PlaceTask | Pick 完成后，把机器人所持纸箱放到最终 PalletStation 箱位的独立业务任务。 |
| HeldByRobot | Pick Done 到 Place Done 之间纸箱位于机械手上的正式业务状态。 |
| PlacePlan | Place 下发前基于最新 PalletStation/Recipe/Progress 计算出的目标、层、序号、XYZR 快照。 |
| AcceptedSeq | PLC 明确接收某 RequestSeq 的证据；收到后 DPS 本地任务进入 Executing。 |
| DoneSeq | PLC 最终完成/失败某 RequestSeq 的证据。 |
| PLC Error Mapping | 将 PLC 数值 ErrorCode 映射为可解释语义和处理策略的版本化目录。 |
| Unknown | 已发生外部副作用但无法证明最终结果的状态。 |
| ReconciliationRequired | 必须依据 SQLite + PLC/设备权威证据进行对账的状态。 |
| Logical Device | 与具体 NodeId/Register/TCP 命令无关的稳定设备业务语义。 |
| DeviceRuntime | 一个逻辑设备实例的运行时。 |
| ConnectionRuntime | 一个实际 OPC UA Session/TCP 连接等物理 Endpoint 的长期运行时。 |
| Inbox/Outbox | 防重复输入/可靠输出副作用的持久化模式。 |
| FAT/HIL/SAT | 工厂验收/硬件在环/现场验收。 |
| TBC | 未由责任方冻结，生产实现不得猜测。 |
## 43.1 多终端与远程控制术语补充

| 术语 | 定义 |
| --- | --- |
| `HmiTerminal` | 访问 DPS HMI 的已识别终端实体。 |
| `LocalSupervisory` | 工控一体机本地主控终端信任级别。 |
| `ManagedRemote` | 已登记并批准用于生产访问的平板/远程浏览器。 |
| `TerminalTrust` | Server 对终端身份与允许能力的信任策略，不等同于用户角色。 |
| `ControlLease` | 对指定控制目标的有期限、排他的人工控制权。 |
| `ControlOwner` | 当前 Active ControlLease 的用户+终端。 |
| `LeaseHeartbeat` | 维持持续人工控制权的应用层心跳/Dead-man 信号。 |
| `DisconnectPolicy` | ControlLease 失效时持续控制应采取的收敛策略。 |
| `RevokeControl` | 本地主控撤销其它终端的 ControlLease。 |
| `ForceTakeover` | 经本地主控授权，在旧控制安全收敛后强制取得控制权。 |
| `RemoteControlPolicy` | 决定某设备/动作是否允许远程控制的受控策略。 |

# 44. 参考基线与文档优先级

## 44.1 直接编制来源

本 PRD 的信息不是重新从零推导，而按以下来源无损重编：

1. `DPS_PRD_v2.0.0_ASPNETCore_Vue_生产级产品需求文档`：完整产品范围、Material/Capability/Recipe、Web HMI、NFR、迁移、测试与交付底座；
2. `DPS_PRD_v2.0.1_ASPNETCore_Vue_生产级产品需求文档_两工位流程修订`：在 v2.0.0 上修正 S1 两物理工位、身份交接、恢复与验收；
3. `docs/architecture/core-business.md`：核心业务规则；
4. `docs/architecture/device-communication.md`：通讯实现边界与错误合同；
5. DPS V2.7.0-RC3：仅作为 UI/布局/交互设计资产，不覆盖正式业务事实。

## 44.2 Coding Agent 文档优先级

发生冲突时：

1. 已签署 PLC/设备/机械/安全 ICD、参数表（仅对其明确冻结的现场事实有最高权威）；
2. **本 PRD v2.2.0**（产品需求与业务事实）；
3. **DPS SAD v2.2.0**（系统实现架构）；
4. **DPS 统一多协议设备通讯架构 v1.2.0**（通讯子系统实现约束）；
5. Coding Agent Implementation Pack（实施方法、测试合同、TBC 机制）；
6. 当前源码与 Code Wiki（判断“现在已经实现什么”，不是覆盖产品事实）；
7. v2.0.0/v2.0.1、v1.x、RC3（历史追溯/设计资产）。

## 44.3 冲突处理

- 本 PRD 已融合的 v2.1.1 后续业务决策覆盖 v2.0.x 中冲突的旧描述；
- 不冲突的 v2.0.0/v2.0.1 功能需求继续保留；
- SAD/通讯架构不得削弱本 PRD P0 业务不变量；
- Code Wiki 只能证明当前实现状态，不能反向修改业务需求；
- 未冻结现场值保持 TBC；Agent 遇到阻断 TBC 必须标记并停止相关生产激活，不得猜值。

# 45. 版本继承与覆盖矩阵（Coding Agent）

本章用于防止 Coding Agent 因历史版本过多而遗漏有效需求。**除下表明确写为“覆盖/废止”的内容外，PRD v2.0.0 与 v2.0.1 的有效需求均已保留在本 v2.2.0 中。**

| 来源 | 处理 | v2.2.0 结果 |
| --- | --- | --- |
| PRD v2.0.0 | 完整业务/技术路线底座 | Material、Capability、Recipe、Web HMI、权限、安全、备份升级、非功能、测试与交付等继续有效 |
| PRD v2.0.1 | 在 v2.0.0 上的增量修订 | 保留 S1 两物理工位与 PLC 到位驱动采集；不保留后续已被 v2.2.0 替换的身份/最终码垛旧表达 |
| PRD v2.2.0 | 当前正式产品基线 | 完整继承 v2.0.0/v2.0.1 与核心业务 v2.1.1，并新增多终端 HMI、远程控制权治理、断线收敛、LocalSupervisory Authority 与全量审计 |
| 核心业务正式版 v2.1.1 | **业务覆盖源** | `BoxFlowId=Barcode`、S2 Barcode 往返、Robot 固定服务域、Pick/Place 拆分、HeldByRobot、PalletStationId、反向操作、Recovery |
| 通讯架构正式版 v1.2.0 | **通讯实现约束源** | Logical Device/Binding/DeviceRuntime/ConnectionRuntime/Driver、Sync/Async、Error Mapping、Unknown、InterfaceContractVersion 等 |
| Code Wiki / 当前源码 | 实现证据 | 只用于判断“当前已实现什么”，不得覆盖本 PRD 产品事实 |

Coding Agent 默认只需读取本 PRD、同版本 SAD、通讯架构 v1.2.0 和最新 Agent 基线说明；历史 PRD v2.0.0/v2.0.1 仅在审计或追溯时读取。

---

**End of Document**
