---
documentId: DPS-SAD
title: DPS 系统架构设计
version: 2.2.0
status: Active
canonical: true
---

# DPS 系统架构设计

## 多麦智能码垛系统生产架构

### 中文术语与代码映射

| 中文概念 | Code / API 映射 | 架构含义 |
|---|---|---|
| 生产运行时 | `Domec.DPS.Server` | 唯一生产进程与业务事实所有者 |
| 命令运行时 | `Command Runtime` | 接收、排队并追踪副作用命令 |
| 实时投影 | `SignalR Projection` | 可丢弃并通过 Snapshot 重建的 HMI 视图 |
| 单一写入者 | `Single Writer` | 串行推进生产业务事实 |

**文档版本：** v2.2.0  
**文档状态：** 正式实施基线 · 面向 Coding Agent / 开发 / 测试  
**需求基线：** DPS PRD v2.2.0（由 PRD v2.0.0 + v2.0.1 + 核心业务正式版 v2.1.1 无损继承，并新增多终端工业 HMI / 远程控制正式需求）  
**通讯基线：** DPS 统一多协议设备通讯架构 v1.2.0 正式版  
**现有工程证据：** 2026-08-17 Code Wiki 工作区快照，仅用于判断当前实现状态与增量收敛，不覆盖目标架构事实  
**技术路线：** Windows · .NET 10 · ASP.NET Core Windows Service · Vue 3 · TypeScript · Vite · SQLite WAL · HTTPS REST · SignalR · Edge Kiosk + Managed Remote HMI  
**当前现场通信：** PLC ↔ DPS：OPC UA；CAM-01 / CAM-02 / SCALE-01 ↔ DPS：TCP  
**日期：** 2026-08-17  
**新增架构能力：** 多终端 HMI、Terminal Trust、Control Ownership/Lease、Local Supervisory Authority、Disconnect Policy、远程控制审计与网络隔离  
**责任组织：** Domec Industrial / 多麦智能制造

> **文档定位：** 本 SAD 不从零重新设计 DPS。它完整继承 SAD v2.0.0/v2.0.1 的部署、Web HMI、Single Writer、SQLite、恢复、安全、2D/3D、升级、测试等生产设计，并融合已批准核心业务 v2.1.1 与通讯架构 v1.2.0。对于当前已在搭建的真实仓库，本 SAD 要求“增量收敛，不重复脚手架、不推翻已正确实现的基础设施”。
>
> **工程实施原则：** `Current Source/Code Wiki` 回答“现在是什么”；本 SAD 回答“目标应该是什么”。Coding Agent 必须先做 Gap Analysis，再对现有项目最小化重构与增量开发。
>
> **现场事实门禁：** NodeId、PLC ErrorCode 数值、Seq 位宽、IP/Port、厂商 TCP 命令、机械坐标、安全参数等未冻结值保持 TBC；任何实现不得以演示值充当 Production Active 配置。

> **多终端 HMI 架构门禁：** Remote HMI 不是第二套 Runtime，也不是“浏览器直控 PLC”。所有终端统一进入 DPS.Server 的 Authentication → TerminalTrust → Authorization → ControlLease（持续控制适用）→ Command Runtime → Communication Runtime → PLC/Device 路径。LocalSupervisory 上的 SuperAdministrator 是本地主控控制权管理员，但仍不能绕过 PLC/Safety。SignalR 是 HMI 的唯一业务实时合同；Raw WebSocket 仅可能作为 SignalR 底层 Transport，不另设业务协议。

# 文档控制

| 项目 | 内容 |
| --- | --- |
| 产品 | DPS · Domec Palletizing System · 多麦智能码垛系统 |
| 文档用途 | 目标系统架构、现有仓库收敛、代码边界、详细设计输入、测试/HIL/FAT/SAT |
| 架构级别 | Production System Architecture |
| 主要读者 | Coding Agent、架构、后端、前端、测试、PLC/设备联调、交付 |
| Server | .NET 10 ASP.NET Core Windows Service |
| HMI | Vue 3 + TypeScript；Edge Kiosk 为 LocalSupervisory，本机/受管平板/浏览器统一通过 HTTPS REST + SignalR |
| 数据 | SQLite WAL；生产事实 Single Writer；Identity 可独立 SQLite |
| 通讯 | Device/Connection Runtime 双运行时 + Protocol Driver；当前 OPC UA/TCP |
| 安全边界 | DPS 不替代 Safety PLC / 硬接线安全 / Robot Safety |

## 文档标记

- **【FROZEN】**：来自已批准 PRD v2.2.0 / 核心业务 v2.1.1 / 通讯 v1.2.0 的不可擅自修改约束。
- **【INHERITED】**：v2.0.0/v2.0.1 中未被后续决策替换的有效设计。
- **【CURRENT】**：Code Wiki/源码当前实现证据；不是目标真值。
- **【TARGET】**：本 SAD 要求的收敛目标。
- **【TBC】**：需现场/ICD 冻结的参数。

## 修订记录

| 版本 | 日期 | 状态 | 说明 |
| --- | --- | --- | --- |
| SAD v2.0.0-DRAFT | 2026-08-10 | 历史基线 | ASP.NET Core + Vue、Windows Service、SQLite WAL、Single Writer、Web HMI 与恢复/交付架构。 |
| SAD v2.0.1-DRAFT | 2026-08-13 | 增量基线 | 在 v2.0.0 上修正 S1 两物理工位，并更新身份交接、状态机、OPC UA/TCP 与测试。 |
| 核心业务 v2.1.1 | 2026-08-15 | 已批准业务输入 | Pick/Place 拆分、S2 Barcode 往返、Robot 固定区域、PalletStationId、反向操作、BoxFlowId=Barcode。 |
| 通讯 v1.2.0 | 2026-08-16 | 已批准子架构 | DeviceRuntime/ConnectionRuntime、Binding Compiler、Sync/Async、Error Mapping、Unknown、接口版本门禁。 |
| **SAD v2.1.1** | **2026-08-17** | **正式实施基线** | 将以上事实融合到单一目标架构，并加入当前仓库增量收敛原则。 |
| **SAD v2.2.0** | **2026-08-17** | **正式实施基线** | 在 v2.1.1 上融合多终端 HMI、Terminal Trust、ControlLease、LocalSupervisory 超级管理员控制权、断线安全收敛、全量审计与 Remote HMI 网络安全；原生产业务与统一设备通讯 v1.2.0 保持不变。 |
# 1. 一页系统上下文

DPS 是 Windows 工业一体机上的码垛 WCS/HMI。Server 负责所有业务事实与生产 Runtime；Vue HMI 可以运行在本机 Edge Kiosk（LocalSupervisory）或已登记受管平板/浏览器（ManagedRemote），但所有终端都只是 Client。系统的正式生产主线为：

```text
QrStation
→ Scale/NG
→ S2 Route
→ PickPoint identity
→ PickTask
→ HeldByRobot
→ Replan Place Target
→ PlaceTask
→ SQLite Commit
→ PalletStation/PalletCycle progress
```

架构由五个彼此隔离但协同的核心体系组成：

1. **Domain/Application**：Material、Recipe、BoxFlow、Pick/Place、PalletStation、Recovery 等业务规则；
2. **Production Runtime**：Single Writer、Command Pipeline、Inbox/Outbox、状态机和对账；
3. **Unified Device Communication**：Logical Device、Binding、DeviceRuntime、ConnectionRuntime、Protocol Driver；
4. **Persistence**：SQLite WAL，短事务，生产事实与 Identity/配置按边界管理；
5. **Multi-terminal Web HMI**：HTTPS REST + SignalR、LocalSupervisory Edge Kiosk + ManagedRemote Tablet/Browser、Terminal Trust、Control Lease、2D 为 P0、3D 可降级。

正式业务不变量：

```text
BoxFlowId = Barcode
Robot1 = 上层抓取点 = 第2层区域托盘
Robot2 = 下层抓取点 = 第1层区域托盘
PickTask != PlaceTask
PLC Accepted => DPS Local Executing
Write != Accepted != Done != DB Commit
Place前必须重新规划/验证PalletStation
PalletStationId是对PLC唯一托盘目标
HeldByRobot是一等状态
Unknown/Reconcile是一等状态
Remote HMI != Runtime
HMI -> Device direct access = forbidden
Continuous Manual Control => Active ControlLease
Terminal Disconnect != Cancel one-shot command
LocalSupervisory + SuperAdministrator => Revoke/Takeover/DisableRemoteControl authority
ForceTakeover => old continuous control converges before new Lease granted
All side effects => User + Terminal + Target + Command/Lease + Result Audit
```

## 1.1 部署与多终端 HMI 形态

```mermaid
flowchart LR
  subgraph HMI_NET[受控 HMI 网络]
    K[工控一体机 Edge Kiosk\nLocalSupervisory]
    T1[生产平板\nManagedRemote]
    T2[受管浏览器\nManagedRemote]
  end

  subgraph IPC[Windows 工业一体机]
    SVC[Domec.DPS.Server.exe\nWindows Service\nASP.NET Core + Production Runtime]
    KL[Domec.DPS.KioskLauncher]
    UPD[Domec.DPS.Updater]
    DB[(dps.db\nSQLite WAL)]
    IDB[(identity.db\nSQLite)]
    DATA[ProgramData\nConfig / Logs / Backups / Cert / Dump]
    KL --> K
    SVC <--> DB
    SVC <--> IDB
    SVC <--> DATA
    UPD --> SVC
  end

  K <-->|HTTPS REST + SignalR\nloopback/local| SVC
  T1 <-->|HTTPS REST + SignalR\ntrusted HMI LAN| SVC
  T2 <-->|HTTPS REST + SignalR\ntrusted HMI LAN| SVC

  SVC <-->|OPC UA| PLC[PLC OPC UA Server]
  SVC <-->|TCP| CAM1[CAM-01]
  SVC <-->|TCP| SCALE[SCALE-01]
  SVC <-->|TCP| CAM2[CAM-02]

  PLC --> EXEC[Robot1/Robot2/输送/NG/托盘执行]
  SAFE[Safety PLC / 硬接线] --> PLC
  SAFE --> EXEC

  T1 -.禁止直连.-> PLC
  T2 -.禁止直连.-> PLC
```

推荐网络边界：

```text
HMI Client Network
    ↓ HTTPS / SignalR only
DPS.Server
    ↓ Industrial Device Network
PLC / CAM / SCALE
```

如果硬件支持，优先使用独立 NIC/VLAN；最低要求也必须通过 Windows Firewall/ACL/路由策略阻止 Remote HMI 直接访问现场设备 Endpoint。Server 不得直接暴露公网。

## 1.2 当前仓库实施原则

2026-08-17 Code Wiki 已证明仓库拥有 Domain/Application/Runtime/Contracts、SqlSugar Persistence、Identity、Communication.Abstractions/Runtime/OpcUa/Modbus/Tcp、Server、Simulation、KioskLauncher、Updater、Vue HMI 和测试工程。**Coding Agent 不得重新创建一套平行 Solution**；必须在现有项目上收敛到本 SAD。
# 2. 架构变更范围与基线继承

## 2.1 从 v2.0.0 / v2.0.1 无损继承

继续有效且不得因重编丢失：

- ASP.NET Core Windows Service + Vue 3/TypeScript + Edge Kiosk；
- Browser Is Not Runtime；
- Local-First、同源 REST/SignalR、前后端同包；
- SQLite WAL、Single Writer、Inbox/Outbox、短事务；
- Material/Packaging Capability/RecipeVersion/LayerPattern/LayerRule；
- 2D P0、3D 可选降级；
- Authentication/Authorization/Audit/Backup/Updater/ReleaseId；
- Simulation、Contract Test、Fault Injection、HIL/FAT/SAT、72h；
- S1 两物理工位、PLC 到位驱动采集、跨工位身份显式交接。

## 2.2 v2.1.1 正式业务覆盖

以下覆盖 v2.0.x 冲突项：

1. `BoxFlowId = Barcode`；
2. 旧版对 PLC 跨工位身份实现的具体化描述删除：只要求上游 DPS 返回 Barcode、下游 PLC 提供当前 Barcode；PLC 内部关联实现由 ICD 冻结；
3. S2 返回 `Barcode + UPPER/LOWER`，抓取点 PLC 再提供 Barcode；
4. Robot1 = 上层/第2层区域；Robot2 = 下层/第1层区域；
5. 最终码垛拆分 PickTask/PlaceTask；
6. Pick Done 后存在 HeldByRobot；
7. Place 前重新验证与重规划；
8. 对 PLC 只使用 PalletStationId，历史 ProductionPallet 运行周期语义归并为 PalletCycle；
9. ClearPallet、CancelTask、ResetTask、ResetFault 为正式业务流程；
10. PLC Accepted 后 DPS 本地进入 Executing，不依赖 PLC Executing。

## 2.3 通讯 v1.2.0 正式覆盖

v2.0.1 中“每设备直接持有 ProtocolConnection”的简化结构被正式通讯架构替换为：

```text
Application
→ Logical Device Contract
→ Binding Profile
→ DeviceRuntime
→ ConnectionRuntime
→ ProtocolDriver
→ Transport/SDK
→ Physical Endpoint
```

多个 PLC 逻辑设备域允许共享一个 `PLC-01.OPCUA ConnectionRuntime`。

## 2.4 当前代码与目标架构

当前源码/Code Wiki 只用于差距分析。若当前 `DeviceRuntime` 仍直接调用 `IProtocolDriver.ConnectAsync`，Coding Agent 应进行增量重构引入 ConnectionRuntime，而不是以“已有代码”为理由降低正式通讯架构要求。
## 2.5 v2.2.0 多终端 HMI 架构覆盖

新增但不改变生产 Runtime 主线：

```text
HMI Client
→ HTTPS REST / SignalR
→ Authentication
→ TerminalTrust
→ Authorization
→ ControlLease / SupervisoryAuthority
→ Command/Control Runtime
→ Existing Application / Production Runtime
→ Communication Runtime v1.2.0
→ PLC/Device
```

这属于 Server/HMI 控制平面增强，不要求修改统一设备通讯架构 v1.2.0 的 Driver/Binding 核心。持续人工控制的 PLC Watchdog/Dead-man 合同在 PLC ICD 中补充。

# 3. 架构驱动与质量属性

| 驱动 | 架构响应 |
| --- | --- |
| 单机工业现场、低运维复杂度 | 单 ASP.NET Core Windows Service，不引入微服务/K8s/消息中间件 |
| HMI 崩溃不能停生产 | Browser/Edge 与 Runtime 分离 |
| 生产事实不可重复 | Single Writer + SQLite WAL + Inbox/Outbox + Seq 幂等 |
| 外部动作不确定 | Write/Accepted/Done/Commit 分离，Unknown/Reconcile |
| Pick/Place 分离 | 独立任务状态机、HeldByRobot、放箱前重新规划 |
| 托盘状态并发变化 | PalletStation StateVersion/等价版本检查与冲突矩阵 |
| 多逻辑域共享 PLC Endpoint | DeviceRuntime 与 ConnectionRuntime 分离，Shared Fault Domain |
| 多协议扩展 | Device Profile + Binding Profile + Protocol Driver |
| 配置错误要在生产前发现 | Binding Compiler + ActiveRuntimeGraphSnapshot 原子激活 |
| PLC 错误可解释 | Versioned PLC Error Mapping Catalog |
| Agent 自动开发 | 明确 Source of Truth、Architecture Tests、TBC Stop Conditions、证据化 Gate |
| 多终端 HMI | HmiTerminal + TerminalTrust；所有终端统一 Server/Command/SignalR 合同 |
| 远程持续控制断线 | ControlLease + Heartbeat + DisconnectPolicy + PLC Watchdog/Dead-man |
| 多终端控制冲突 | 排他 ControlOwnership + ExpectedLeaseVersion + LocalSupervisory 强制治理 |
| 全量追溯 | User/Session/Terminal/Target/Command/Lease/PLC Seq 统一 Correlation |

P0 质量属性：可靠性、恢复性、可诊断性、安全边界、离线运行、版本一致性、可测试性。具体节拍/P95/P99 在 HIL/FAT 后冻结，不以架构示例值替代现场证据。
# 4. 架构决策记录（ADR Summary）

| ADR | 决策 |
| --- | --- |
| ADR-001 | Vue 3 + TypeScript 作为统一 HMI；Edge Kiosk 为 LocalSupervisory，受管平板/浏览器为 ManagedRemote |
| ADR-002 | `Domec.DPS.Server.exe` 作为唯一生产 Windows Service Runtime |
| ADR-003 | 首版单 Server 进程，不采用微服务 |
| ADR-004 | Vue 静态资源与 Server 同源同包、ReleaseId 一致 |
| ADR-005 | REST 提交查询/命令，SignalR 只推送投影 |
| ADR-006 | SQLite WAL + Single Writer + 短事务 |
| ADR-007 | 设备 I/O 与业务状态提交分离，Single Writer 不等待网络 |
| ADR-008 | 2D P0，3D 可选、延迟加载、可关闭 |
| ADR-009 | 不启用 PWA Service Worker 缓存生产 HMI |
| ADR-010 | Kestrel 支持本机 loopback 与显式配置的受信 HMI LAN HTTPS；禁止无控制暴露到非受信网络/公网 |
| ADR-011 | 前后端依赖本地打包并做供应链/版本治理 |
| ADR-012 | RC3 只作为 UI/布局设计资产，不作为生产 Runtime 源码 |
| ADR-013 | PLC Arrival-Driven Acquisition |
| ADR-014 | Cross-Station Identity Handoff 只定义“上游返回 Barcode、下游 PLC 提供 Barcode”，不规定 PLC 内部关联实现 |
| ADR-015 | `BoxFlowId = Barcode` |
| ADR-016 | PickTask 与 PlaceTask 独立，Accepted 后 DPS 本地 Executing |
| ADR-017 | HeldByRobot 为一等业务状态，Place 前重规划 |
| ADR-018 | 对 PLC 只使用 PalletStationId；PalletCycleId 仅内部追溯 |
| ADR-019 | 设备通讯采用 DeviceRuntime + ConnectionRuntime 双运行时 |
| ADR-020 | Logical Device 与协议地址通过 Binding Profile 解耦 |
| ADR-021 | Binding 激活前编译校验；配置以 ActiveRuntimeGraphSnapshot 原子激活 |
| ADR-022 | Sync/Async Device I/O 同一语义 |
| ADR-023 | PLC Error Mapping 版本化，错误域隔离 |
| ADR-024 | Unknown/Reconcile 作为所有副作用命令的正式恢复语义 |
| ADR-025 | HMI 多终端统一使用 HTTPS REST + SignalR，不新增业务 Raw WebSocket API |
| ADR-026 | User Authorization 与 Terminal Trust 双门禁；Remote 设备控制只允许 ManagedRemote |
| ADR-027 | 持续型人工控制必须使用排他 ControlLease + Heartbeat/Dead-man |
| ADR-028 | 工控一体机为 LocalSupervisory；SuperAdministrator 仅在该信任终端上拥有 Revoke/ForceTakeover/DisableRemoteControl 能力 |
| ADR-029 | Terminal Disconnect 不取消已进入 Command Runtime 的一次性命令 |
| ADR-030 | ForceTakeover 必须先撤销旧 Lease 并确认持续动作收敛，再授予新 Lease |
| ADR-031 | 所有控制权与设备副作用操作写入统一 Audit Trail，并关联 User/Terminal/Target/Command/Lease/PLC evidence |
# 5. 系统上下文与责任边界

```mermaid
flowchart LR
  U[操作员/工程师/管理员/超级管理员]
  K[LocalSupervisory\nEdge Kiosk]
  T[ManagedRemote\nTablet/Browser]
  DPS[DPS Server\nAuth + TerminalTrust + ControlLease + Command Runtime]
  PLC[PLC\n物理到位/执行权威]
  CAM1[CAM-01]
  SCALE[SCALE-01]
  CAM2[CAM-02]
  R1[Robot1]
  R2[Robot2]
  LINE[输送/分层/NG/托盘执行]
  SAFE[Safety PLC/硬接线]

  U --> K
  U --> T
  K <-->|HTTPS REST + SignalR| DPS
  T <-->|HTTPS REST + SignalR| DPS
  DPS <-->|OPC UA| PLC
  DPS <-->|TCP| CAM1
  DPS <-->|TCP| SCALE
  DPS <-->|TCP| CAM2
  PLC --> R1
  PLC --> R2
  PLC --> LINE
  SAFE --> PLC
  SAFE --> R1
  SAFE --> R2
  T -.禁止直连.-> PLC
```

## 5.1 业务责任矩阵

| 能力 | DPS | PLC/Robot/Safety |
| --- | --- | --- |
| QR/Scale/S2/PickPoint 到位 | 订阅/幂等消费 | PLC 传感器权威上报 |
| Barcode | 读取、解析、保存、关联 | 在规定下游工位提供当前 Barcode |
| CONTINUE/NG、UPPER/LOWER | DPS 业务判定 | PLC 物理执行 |
| Pick/Place 计划与业务状态 | DPS 负责 | PLC/Robot 执行动作并返回证据 |
| PalletStation 选择/层/序号/XYZR | DPS 负责 | PLC/Robot 执行 |
| 安全 | 显示/前置门禁 | Safety 最终权威 |
| 生产事实 | SQLite 已提交事实 | 提供物理完成证据 |

## 5.2 事实层级

```text
Safety/Physical Reality (PLC/Robot/Safety)
        ↓ evidence
Committed Business Facts (SQLite)
        ↓ rebuild
Production Runtime State
        ↓ projection
Vue/Pinia
```

`DeviceStateStore` 与 SQLite Business Fact 处于不同层：前者是带 Quality/Epoch/Version 的设备实况快照，后者是业务事务提交结果。
# 6. 进程与部署架构

## 6.1 生产进程

### 6.1.1 `Domec.DPS.Server.exe`

单一 Windows Service，内部同时承载：

- ASP.NET Core Kestrel；
- Vue 静态资源；
- REST API；
- SignalR Hub；
- Authentication / Authorization；
- Production Runtime；
- OPC UA Gateway；
- CAM-01 / CAM-02 / SCALE-01 TCP Session；
- SQLite Persistence；
- Inbox / Outbox Worker；
- Recovery / Reconciliation；
- Structured Logging / Metrics；
- Backup Orchestration API；
- Upgrade Coordination API。

### 6.1.2 Microsoft Edge Kiosk

只做本地显示：

- 地址固定到 `https://localhost:<PORT>/`；
- 禁止普通导航、开发工具和无关下载；
- HMI 关闭/崩溃时由 KioskLauncher 或 Windows Kiosk 机制恢复；
- Edge 不持有设备连接与生产状态机。

### 6.1.3 `Domec.DPS.KioskLauncher.exe`

轻量 .NET 10 无 UI 进程，不需要 XAML：

1. 等待 `/health/service-ready`；
2. 启动 Edge Kiosk；
3. 监视 Edge 退出并按策略重启；
4. 记录 HMI 启动失败；
5. 不参与生产业务、不访问数据库写事务。

### 6.1.4 `Domec.DPS.Updater.exe`

独立于 Server：

- 验证签名与哈希；
- 创建数据库/配置备份；
- 停止 Server；
- 安装不可变 Release；
- 执行 Schema Migration；
- 启动 Server；
- 检查健康与 ReleaseId；
- 失败时回滚程序和数据库。

## 6.2 为什么首版不拆 `Runtime.Service + Web.Gateway`

首版部署目标是单台工业一体机。将 Runtime 和 Web 再拆成两个 Windows Service 会增加 IPC、版本兼容、双进程升级、跨进程读模型同步和故障矩阵。当前通过“**Server Service 与 Edge 浏览器进程分离**”已经解决最主要的 UI 故障隔离问题。

未来出现以下条件时再评估拆分：

- 多个远程 HMI 同时访问；
- Web API 暴露到厂区网络；
- 客户要求 HMI/Web 更新不能影响生产 Runtime；
- 需要 Windows Service 级别的独立安全账户或资源隔离；
- 需要 HA / 双机运行。

---
# 7. 逻辑组件架构、现有工程与依赖方向

## 7.1 目标逻辑架构

```mermaid
flowchart TB
  WEB[Vue HMI] --> API[Server API / SignalR]
  API --> APP[Application\nUse Cases / Gate / Orchestration]
  APP --> DOM[Domain\nAggregates / Policies / State Machines]
  RUNTIME[Production Runtime\nSingle Writer / Recovery / Outbox] --> APP
  RUNTIME --> DOM
  APP --> DEVIO[Communication Abstractions\nIDeviceIo / Logical Contracts]
  DEVRT[Communication Runtime\nDeviceRuntime / ConnectionRuntime / BindingCompiler] --> DEVIO
  DRV[OpcUa / Modbus / Tcp Drivers] --> DEVRT
  PERSIST[Persistence.SqlSugar] --> APP
  ID[Identity] --> API
  SERVER[Server Composition Root] --> API
  SERVER --> RUNTIME
  SERVER --> DEVRT
  SERVER --> DRV
  SERVER --> PERSIST
  SERVER --> ID
```

## 7.2 当前真实仓库基线（2026-08-17）

当前 Code Wiki 已证明以下项目存在；本 SAD 以此为**增量开发起点**：

```text
backend/src/
├─ Domec.DPS.Domain
├─ Domec.DPS.Application
├─ Domec.DPS.Contracts
├─ Domec.DPS.Runtime
├─ Domec.DPS.Persistence.SqlSugar
├─ Domec.DPS.Identity
├─ Domec.DPS.Infrastructure
├─ Domec.DPS.Server
├─ Domec.DPS.Communication.Abstractions
├─ Domec.DPS.Communication.Runtime
├─ Domec.DPS.Communication.OpcUa
├─ Domec.DPS.Communication.Modbus
├─ Domec.DPS.Communication.Tcp
├─ Domec.DPS.Simulation
├─ Domec.DPS.KioskLauncher
└─ Domec.DPS.Updater

frontend/
contracts/
deploy/
docs/
```

**禁止为了匹配旧 SAD 示例目录而重新搭一套平行工程。** 目标是保留现有项目边界，在项目内部补齐正式架构。

## 7.3 Communication.Runtime 目标内部结构

```text
Domec.DPS.Communication.Runtime/
├─ Catalog/
├─ Bindings/
│  ├─ BindingCompiler
│  └─ CompiledBinding
├─ Graph/
│  ├─ ActiveRuntimeGraphSnapshot
│  └─ RuntimeGraphActivator
├─ Devices/
│  ├─ DeviceRuntime
│  └─ DeviceRuntimeRegistry
├─ Connections/
│  ├─ ConnectionRuntime
│  ├─ ConnectionRuntimeRegistry
│  ├─ ConnectionScheduler
│  └─ ConnectionFaultDomain
├─ State/
│  └─ DeviceStateStore
├─ Io/
│  └─ DeviceIoService
└─ Protocols/
   └─ ProtocolDriverRegistry
```

## 7.4 依赖约束

- Domain 零外部基础设施依赖；
- Application 只依赖 Domain 与 Abstractions，不依赖具体 Driver/SqlSugar/AspNetCore；
- Protocol Drivers 不引用 Application/业务实体；
- Communication Runtime 不直接修改 BoxFlow/Pallet/Task 业务事实；
- Server 是 Composition Root；
- Simulation 不得被 Production 项目反向依赖；
- Vue 不访问 SQLite/OPC UA/TCP；
- 所有规则由 Architecture Tests 强制。
# 8. Production Runtime、并发模型与 Single Writer

## 8.1 两类并发必须分离

```text
I/O 并发：OPC UA/TCP/HTTP/SignalR 可以并发
业务事实提交：Single Writer 串行化关键生产状态变更
```

Single Writer 绝不能等待网络。正确模式：

```text
Domain/Application 产生 I/O Intent
→ Outbox / I/O Scheduler
→ Communication Runtime 执行网络
→ I/O Result Message
→ Production Runtime
→ Single Writer 短事务提交业务事实
```

## 8.2 现有 Command Runtime 的演进

当前仓库已有 `ProductionCoordinator / CommandExecutionQueue / CommandExecutionWorker / CommandRecoveryService / RealtimeOutboxDispatcher` 等基础设施，应复用并演进：

- 不重写已有正确的 Command Gate/Queue/Outbox；
- 对 Pick/Place/Clear 等外部副作用引入 `Dispatched / RemoteAccepted / Unknown/Reconcile` 语义；
- `CommandRecoveryService` 不得把所有 Executing 在重启后盲目 Retry；必须读取 PLC Req/Accepted/Done 证据；
- Production Runtime 增加 BoxFlow、Pick、HeldByRobot、Place、Pallet、Recovery 的领域协调器/状态机。

## 8.3 有界队列与背压

- Control/Command：满时等待或明确拒绝，绝不静默 Drop；
- Observation：允许 Coalesce 最新状态；
- Diagnostic：可丢旧但必须计数；
- Safety E-Stop 不通过软件队列承担安全功能。

## 8.4 事务原则

- 网络 I/O 不在 SQLite 事务内；
- Place Done 的 Task/BoxFlow/PalletProgress/Trace/Outbox 必须同一业务事务；
- 任何回调线程不得直接 `PalletCount++`；
- 数据库失败进入受控阻断，不继续产生新的不可持久化生产事实。
# 9. Web HMI 架构

## 9.1 Vue 技术基线

- Vue 3；
- TypeScript；
- Vite；
- Pinia；
- Vue Router；
- SignalR JavaScript Client；
- SVG / Canvas 负责 2D；
- Three.js 仅用于可选 3D；
- 所有依赖由锁文件固定并打包为本地静态资源。

## 9.2 前端分层

```text
src/
├─ app/                 # AppShell、Router、全局 Provider
├─ modules/
│  ├─ auth/
│  ├─ overview/
│  ├─ plant-layout/
│  ├─ materials/
│  ├─ recipes/
│  ├─ batches/
│  ├─ pallets/
│  ├─ manual/
│  ├─ remote-control/
│  ├─ terminals/
│  ├─ control-ownership/
│  ├─ devices/
│  ├─ diagnostics/
│  ├─ alarms/
│  ├─ traceability/
│  ├─ reports/
│  ├─ audit/
│  ├─ security-admin/
│  ├─ settings/
│  ├─ calibration/
│  ├─ backups/
│  └─ upgrade/
├─ stores/              # 会话、runtime快照、报警、UI偏好
├─ api/                 # OpenAPI client / command client
├─ realtime/            # SignalR connection / resync / lease heartbeat transport
├─ terminal/            # Terminal identity/trust/bootstrap
├─ control/             # ControlLease/Owner UI client; no device protocol
├─ components/          # 工业通用组件
├─ layout-model/        # RC3 CAD 同源的 2D/3D 定义
└─ styles/
```

## 9.3 前端状态分类

| 状态类型 | 存放位置 | 是否可作为事实 |
| --- | --- | --- |
| 当前用户/会话 UI | Pinia | 否，以 Server Session 为准 |
| Runtime Snapshot | Pinia 内存 | 否，可随时从 Server 重建 |
| 表格筛选/页码 | URL / Pinia | 否 |
| Theme / 布局偏好 | LocalStorage 可选 | 否 |
| 密码/Token | 不写 LocalStorage | 否 |
| PalletCycle 进度 | Server/SQLite | **是** |
| PLC/设备质量 | Server Adapter Snapshot | **是（运行期投影）** |
| 配方 Published 内容 | Server/SQLite | **是** |
| Terminal Registration/Trust | Server/SQLite | **是** |
| Active ControlLease / ControlOwner | Server Runtime + SQLite/Audit（按策略持久） | **是（Server权威）** |
| SignalR ConnectionId | Server/Client runtime | 否，只是瞬时连接标识，不能作为用户或终端身份 |

## 9.4 页面原则

- 页面不得通过 `setInterval` 高频轮询所有状态；
- 页面不得通过浏览器直接建立 PLC/TCP 连接；
- 页面切换不得影响后台连接；
- 大表格后端分页 + 前端虚拟滚动；
- 页面只订阅当前业务所需快照，隐藏页面不做重型重绘；
- 浏览器 refresh 是正常场景，刷新后通过 Bootstrap + Snapshot 恢复显示。

## 9.5 关键工业组件

建议建立统一组件：

- `AlarmBanner`：严重报警始终可见；
- `ConnectionBadge`：Connection + Quality + Freshness；
- `IndustrialButton`：统一 disabledReason；
- `HighRiskConfirmDialog`：二次确认 + 原因 + 再认证；
- `CommandProgressPanel`：Requested/Accepted/Executing/Completed；
- `NumericKeypadInput`：触摸数值输入；
- `VirtualTable`：日志/追溯/报警分页；
- `StatusTag`：颜色 + 图标 + 文字三重表达；
- `RecoveryBanner`：Recovery/Faulted 时阻断性提示。

## 9.6 多终端 HMI 架构

HMI 终端类型：

```text
LocalSupervisory
  工控一体机 Edge Kiosk
  可信本地主控终端

ManagedRemote
  已登记/批准的生产平板或浏览器终端

Unregistered
  未登记终端；默认不得执行现场控制
```

服务端决策必须使用：

```text
AuthorizationDecision =
    UserPermissions
  + TerminalTrust
  + TerminalPolicy
  + OperatingMode
  + TargetState/Quality
  + ControlLease
  + ExpectedVersion
```

任何前端按钮隐藏/禁用只属于 UX，不能替代 Server Gate。

## 9.7 Control Ownership UI

所有 HMI 都应可看到其权限范围内的：

- `RemoteControlEnabled`；
- Target 当前 `ControlOwner`；
- Owner User / Terminal；
- Lease 状态、获得时间和心跳健康；
- 其它终端控制时的禁用原因。

LocalSupervisory + SuperAdministrator 额外显示：

- Active Lease 全局列表；
- Revoke；
- ForceTakeover；
- Disable/Enable Remote Control；
- Terminal Trust 管理；
- 相关审计跳转。



---
# 10. API 与实时通信架构

## 10.1 HMI Endpoint 与通信协议

本机 Kiosk 与 Remote HMI 使用同一 ASP.NET Core 应用、同一 API 和同一 SignalR Hub：

```text
https://<DPS-HMI-ENDPOINT>/                 Vue SPA
https://<DPS-HMI-ENDPOINT>/api/v1/...      REST API
https://<DPS-HMI-ENDPOINT>/hubs/runtime    SignalR
https://<DPS-HMI-ENDPOINT>/health/...      Health
```

本机 Kiosk 可使用 `localhost`/本地主机名；Remote HMI 使用受信 HMI LAN 的正式主机名/IP 和 HTTPS 证书。默认不跨公网。

如果 SPA/API/Hub 保持同源部署，则不需要开放宽泛 CORS。确有跨源部署时必须显式 allowlist，禁止 `*` + credential。

业务实时层只暴露 SignalR。WebSocket 是 SignalR 可能选择的底层 Transport 之一，SAD 不定义第二套 Raw WebSocket 业务协议。

## 10.2 查询 API

典型资源：

```text
GET /api/v1/bootstrap
GET /api/v1/runtime/snapshot
GET /api/v1/materials
GET /api/v1/recipes
GET /api/v1/pallet-stations
GET /api/v1/production-pallets
GET /api/v1/batches
GET /api/v1/alarms
GET /api/v1/traceability
GET /api/v1/devices
GET /api/v1/diagnostics
GET /api/v1/audit-events
GET /api/v1/system/versions
GET /api/v1/hmi/terminals
GET /api/v1/control/leases
GET /api/v1/control/remote-policy
```

## 10.3 命令 API

所有有副作用动作使用命令接口，建议统一语义：

```text
POST /api/v1/commands/{commandType}
```

请求至少包含：

```text
CommandId
ExpectedVersion?       // 防止用户基于旧状态提交
Reason?                // 高风险命令必填
Payload
ClientTimestamp
TerminalId
SessionId
ControlLeaseId?        // 持续人工控制/受租约保护动作
ExpectedLeaseVersion?   // 防控制权竞争
```

Server 返回命令回执，而不是把“HTTP 200”当作机械完成：

```text
202 Accepted
CommandId
CurrentState = Requested / Validating / ...
```

最终状态由 SignalR 推送或 `GET /api/v1/commands/{id}` 查询。

## 10.4 UI 命令时序

```mermaid
sequenceDiagram
  participant UI as Vue HMI
  participant API as ASP.NET Core API
  participant APP as Application Pipeline
  participant RT as Runtime Coordinator
  participant DB as SQLite
  participant PLC as PLC / Device

  UI->>API: POST Command(CommandId, ExpectedVersion, Payload)
  API->>APP: Authenticate + Authorize + Validate
  APP->>RT: Enqueue normalized command
  RT->>DB: Persist command intent / Outbox
  DB-->>RT: COMMIT
  RT-->>API: Command receipt
  API-->>UI: 202 Accepted(CommandId)
  RT->>PLC: Outbox dispatcher sends external command
  PLC-->>RT: Accepted / Rejected
  Note over RT,PLC: Accepted 后 DPS 本地任务进入 Executing
  PLC-->>RT: Done / Failed
  RT->>DB: Commit state transition
  RT-->>UI: SignalR CommandStateChanged
```

## 10.5 SignalR 作为统一实时合同

推荐 Hub 事件：

- `RuntimeSnapshotDelta`；
- `AlarmChanged`；
- `DeviceStateChanged`；
- `CommandStateChanged`；
- `PalletCycleChanged`；
- `S1TransactionChanged`；
- `S2TransactionChanged`；
- `PickTaskChanged`；
- `PlaceTaskChanged`；
- `RobotHeldBoxChanged`；
- `ServerReleaseChanged`；
- `ControlOwnerChanged`；
- `ControlLeaseChanged`；
- `TerminalPresenceChanged`；
- `RemoteControlPolicyChanged`。

禁止：

- 绕过 Application/Command Runtime 直接从 Hub 调 Protocol Driver/PLC；
- 把 Hub ConnectionId 当用户身份或 TerminalId；
- 把 SignalR 消息到达当作业务持久化完成；
- 为 HMI 额外建立一套 Raw WebSocket 业务命令协议。

允许的持续控制 Heartbeat/ControlFrame 即使经 SignalR Hub 进入，也必须经过 Authentication → TerminalTrust → Authorization → Lease → Mode/State Gate → Control Runtime。

## 10.6 断线重连与全量重同步

每个 Runtime 推送携带：

```text
ServerEpoch
SnapshotVersion
StreamSeq
OccurredAt
```

Vue 发现断线、序列缺口或 `ServerEpoch` 变化时必须重新获取完整 Snapshot。

```mermaid
flowchart TB
  C[SignalR Connected] --> D{连接断开?}
  D -->|否| C
  D -->|是| STALE[UI 标记 Stale\n控制按钮按策略禁用]
  STALE --> R[Automatic Reconnect]
  R -->|成功| SNAP[GET Runtime Snapshot]
  SNAP --> CMP{Epoch / Seq 一致?}
  CMP -->|是| APPLY[替换本地投影\n恢复 Live]
  CMP -->|否| APPLY
  R -->|持续失败| OFF[Server Offline Banner\n仅保留本地非事实 UI]
  OFF --> R
```

### 10.6.1 Client 断线与 ControlLease

SignalR `Disconnected` 是 Lease 失效的重要输入，但不能直接等价于“一次性命令取消”。

```text
SignalR disconnect / heartbeat timeout / session revoked
    ↓
ControlLeaseManager
    ↓
Mark Revoking/Expired
    ↓
Reject old owner new control frames
    ↓
ContinuousControlCoordinator executes DisconnectPolicy
    ↓
PLC hold/watchdog converges
    ↓
Audit + Alarm/Recovery when evidence insufficient
```

一次性命令继续由 Command Runtime 根据外部证据推进到 Completed/Failed/Unknown。

---
## 10.7 Control Lease / Supervisory API

推荐逻辑端点（最终路由可按项目规范调整）：

```text
POST /api/v1/control/leases/acquire
POST /api/v1/control/leases/{leaseId}/release
POST /api/v1/control/leases/{leaseId}/heartbeat

POST /api/v1/control/leases/{leaseId}/revoke          # LocalSupervisory only
POST /api/v1/control/targets/{target}/force-takeover # LocalSupervisory only

POST /api/v1/control/remote/disable
POST /api/v1/control/remote/enable

GET  /api/v1/control/leases
GET  /api/v1/hmi/terminals
```

高风险 Supervisory API 必须要求 Recent Re-auth + Reason，并通过服务端 TerminalTrust 验证调用终端确为 LocalSupervisory。

# 11. 领域模型与数据所有权

## 11.1 核心领域对象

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
RecoveryCase
Alarm / Trace / Audit
HmiTerminal / TerminalRegistration
ControlLease / ControlLeaseEvent
RemoteControlPolicy
ManualControlSession
```

### BoxFlow

```text
BoxFlowId = Barcode
```

业务状态包含 QR/Scale/S2/Pick/HeldByRobot/Place/Completed/NG/Recovery 等阶段。内部数据库技术主键不得成为第二业务 BoxId。

### PalletStation / PalletCycle

- `PalletStationId`：固定物理工位，发送给 PLC；
- `PalletCycleId`：内部历史周期，用于区分同一工位历次物理托盘，不发送给 PLC；
- `StateVersion`：用于防止基于过期状态下发 Place/Clear 等命令。

### PickTask / PlaceTask

两个独立聚合/事务，分别持有 RequestSeq、PLC Accepted/Done、Error、Correlation、状态和审计。

### PlacePlan

Place 下发前创建的不可变计算快照，至少记录 PalletStationId、PalletStationStateVersion、RecipeVersionId、Layer、LayerSequence、PalletSequence、Placement、XYZR、PlanVersion。

### HmiTerminal / TerminalRegistration

`HmiTerminal` 是稳定的 Server 端终端实体，不等同于 IP 或 SignalR ConnectionId。

推荐核心字段：

```text
TerminalId
Name
TerminalType
TrustLevel
Enabled
RegistrationState
LastSeenAt
LastClientIp
ClientVersion
Revision
```

### ControlLease

```text
LeaseId
TargetControlKey
OwnerUserId
OwnerTerminalId
SessionId
Status
LeaseVersion
GrantedAt
LastHeartbeatAt
ExpiresAt
DisconnectPolicy
RevokedBy?
RevokeReason?
```

核心不变量：

- 每个 TargetControlKey 最多一个 Active Lease；
- ControlOwner = Active Lease 的 User + Terminal；
- Lease 过期后旧 LeaseId 永久不能恢复为 Active；重新控制必须获取新 Lease；
- ForceTakeover 不原地修改旧 Lease Owner，而是关闭旧 Lease，再创建新 Lease；
- 旧持续动作未收敛或结果 Unknown 时，不允许建立新冲突 Lease。

### RemoteControlPolicy

按 Target/Action 定义：

```text
AllowLocal
AllowManagedRemote
RequiresLease
DisconnectPolicy
RequiredPermission
RequiresRecentReauth
```

不能把策略隐藏在 Vue 按钮里。

## 11.2 数据所有权

| 数据 | Owner |
| --- | --- |
| Material L/W/H | Material |
| NominalPackedUnitWeight | RecipeVersion |
| ActualWeight | InspectionTransaction |
| Barcode/BoxFlowId | BoxFlow |
| Route | RoutingTransaction |
| Pick 状态 | PickTask |
| 最终目标/XYZR | PlacePlan/PlaceTask |
| 托盘进度 | PalletStation + PalletCycle |
| 设备瞬时值 | DeviceStateStore，不是业务事实 |
| PLC Error Mapping | Versioned Configuration Asset |

## 11.3 核心不变量

- 同一 Robot 同时最多一个未结束的 Pick/Held/Place 链；
- Pick 完成后必须保持 HeldByRobot 直到 Place 完成或有明确恢复处置；
- Place 发送前重新验证 PalletStation StateVersion；
- Place Done 只有业务事务提交成功才计数；
- Robot1/2 服务域不可越界；
- 活动 Barcode 重复无法解释时阻断。
# 12. S1 · 二维码工位、称重工位与 NG 架构

## 12.1 两阶段业务时序

```mermaid
sequenceDiagram
  participant PLC
  participant APP as DPS Application
  participant CAM as CAM-01
  participant SCALE as SCALE-01
  PLC->>APP: QrArrival / QrReqSeq
  APP->>CAM: Trigger/Read
  CAM-->>APP: Barcode
  APP->>APP: Commit BoxFlow(BoxFlowId=Barcode)
  APP-->>PLC: BarcodeResult / ResultSeq
  Note over PLC: PLC内部如何保存/关联Barcode由ICD定义
  PLC->>APP: ScaleArrival / ScaleReqSeq + CurrentBarcode
  APP->>APP: Validate Identity
  APP->>SCALE: ReadStable
  SCALE-->>APP: Weight + Quality
  APP->>APP: Evaluate CONTINUE/NG
  APP-->>PLC: InspectionResult
  PLC-->>APP: PhysicalDone
  APP->>APP: Commit S1 Completion
```

## 12.2 身份边界

禁止在 SAD 中假设 PLC FIFO、队列或“Barcode 物理跟随”。架构只依赖接口事实：上游 DPS 返回 Barcode，下游 PLC 提供当前 Barcode。

## 12.3 幂等与恢复

二维码工位、称重工位分别独立 ReqSeq/ResultSeq/DoneSeq；Server 重启后：

- 已完成 CAM-01 且 Barcode 已提交：恢复 AwaitingScaleArrival，不重触发相机；
- Scale 到位身份不一致：ReconciliationRequired；
- SCALE 超时/Bad/Stale：不使用上一箱；
- PLC PhysicalDone 不确定：对账后再提交最终完成。
# 13. S2 · CAM-02 上下层分流架构

```mermaid
sequenceDiagram
  participant PLC
  participant APP as DPS Application
  participant CAM as CAM-02
  PLC->>APP: S2Arrival / ReqSeq
  APP->>CAM: Trigger/Read
  CAM-->>APP: Barcode
  APP->>APP: Resolve BoxFlow + Route
  APP-->>PLC: Barcode + UPPER/LOWER + ResultSeq
  PLC-->>APP: RoutePhysicalDone
  Note over PLC,APP: 到抓取点时PLC再提供当前Barcode
```

固定映射：

```text
UPPER → 上层抓取点 → Robot1 → 第2层区域托盘
LOWER → 下层抓取点 → Robot2 → 第1层区域托盘
```

RoutingFlow 不持有最终 PalletStation/XYZR。RouteAmbiguous/NoRoute 不随机选择。
# 14. 抓取点、PickTask、HeldByRobot、重新规划与 PlaceTask

## 14.1 Pick 时序

```mermaid
sequenceDiagram
  participant PLC
  participant APP as DPS Application
  participant DB as SQLite
  PLC->>APP: PickPointArrival + Barcode
  APP->>DB: Validate BoxFlow / Robot lane
  APP-->>PLC: PickRequestSeq + Pick Payload
  PLC-->>APP: AcceptedSeq / Reject
  alt Accepted
    APP->>DB: PickTask=Executing
    PLC-->>APP: DoneSeq / Success|Failed
    alt Success
      APP->>DB: PickTask=Completed; BoxFlow=HeldByRobot
    else Failed/Unknown
      APP->>DB: Failed or ReconciliationRequired
    end
  end
```

## 14.2 Place 前重新规划

Pick Done 后才最终冻结 Place 目标：

```text
Load latest PalletStation states
→ filter by Robot fixed service region
→ filter Runnable/PalletPresent/NotFull/NotFaulted/NotClearing
→ validate Recipe/Material binding
→ read StateVersion
→ calculate Layer/Sequence/Placement/XYZR
→ recheck StateVersion immediately before dispatch
→ create PlaceTask
```

如果 Pick 期间发生清托/满托/锁定/故障，旧 Plan 作废。无可用工位时 BoxFlow 保持 HeldByRobot。

## 14.3 Place 时序

```mermaid
sequenceDiagram
  participant APP as DPS Application
  participant PLC
  participant DB as SQLite
  APP->>APP: Replan + Validate PalletStation
  APP-->>PLC: PlaceRequestSeq + Barcode + Material + PalletStationId + Layer/Count/XYZR
  PLC-->>APP: AcceptedSeq / Reject
  alt Accepted
    APP->>DB: PlaceTask=Executing
    PLC-->>APP: DoneSeq / Success|Failed
    alt Success
      APP->>DB: Atomic Tx: Place Completed + BoxFlow Completed + Pallet Progress + Trace + Outbox
    else Replan-capable Failure
      APP->>DB: PlaceTask Failed; BoxFlow remains HeldByRobot; Replan
    else Unknown
      APP->>DB: ReconciliationRequired
    end
  end
```

## 14.4 统一任务字段边界

Pick 与 Place 必须使用独立 Seq。Place 必须含用户已确认核心业务字段：Barcode、FinishedMaterial、PackagingMaterial、当前层计划数量、整托目标总数、当前层序号、坐标、PalletStationId；并含 RobotId、RecipeVersionId、层号、整托累计序号、PlanVersion 等实现所需核心字段。
# 15. PalletStation 与 PalletCycle 生命周期

## 15.1 对外模型

对 PLC/HMI 的生产目标只使用 `PalletStationId`。是否可运行由工位状态决定，不再建模独立“RunningPalletId”。

## 15.2 内部周期

`PalletCycle` 用于记录同一工位上一块具体物理托盘从激活到满托/强制清托结束的历史：

```text
CycleId
PalletStationId
RecipeVersionId
StartedAt
EndedAt
EndReason
ActualPlacedCount
FinalLayer/Sequence
```

不发送给 PLC。

## 15.3 并发冲突

建议使用 PalletStation `StateVersion` + Application 命令仲裁：

| 状态 | Place | ClearPallet |
| --- | --- | --- |
| Pick Done、Place 未下发 | 可重新规划 | 可执行；旧 Plan 作废 |
| Place Request 已准备但未 RemoteAccepted | 必须按合同先解决 Place/Cancel，再 Clear | 不与 Place 并发 |
| Place 已 Accepted（DPS 本地 Executing） | 正常执行 | 默认拒绝，除非先成功 Cancel 且 PLC 明确完成取消 |
| Place Done 待 DB Commit | 等待 Commit | 禁止 Clear |
| Idle/Ready | 可新 Place | 经权限/模式/状态门禁允许 |

## 15.4 强制清托

HMI → Application 权限/模式/状态/二次确认/原因 → PLC Clear Request → Accepted → PLC 内部动作 → Done/Failed → DPS 结束 PalletCycle/清理运行数据。PLC 的物理“清托”具体动作由 ICD 定义，DPS 不假设一定是输送走还是仅状态复位。
# 16. 配方引擎架构

## 16.1 配方生命周期

```mermaid
stateDiagram-v2
  [*] --> Draft
  Draft --> ReviewReady: Required data complete
  ReviewReady --> Approved: Validation + approval
  Approved --> Published: Publish transaction
  Published --> Disabled: Retire / disable
  Published --> Draft: Create new revision only
  Disabled --> Draft: Fork historical revision
```

Published 版本不可原地修改。

## 16.2 RecipeVersion 组成

```text
RecipeVersion
├─ FinishedMaterialId
├─ PackagingMaterialId
├─ PackagingMaterialRevision
├─ DimensionSnapshot
├─ PalletTypeId
├─ CapabilityProfileVersion
├─ NominalPackedUnitWeight
├─ LayerCount
├─ LayerPatterns[]
├─ LayerRule
├─ BoxGap / EdgeClearance
├─ Placements[]
├─ DerivedMetrics
├─ ValidationRuleVersion
├─ ValidationResult
├─ ContentHash
└─ Approval / Publish metadata
```

## 16.3 LayerRule

P0：

- `SinglePatternRepeat`；
- `OddEvenAlternating`。

P1：

- `CyclicSequence`；
- `ExplicitByLayer`。

配方发布前，Server 端 Validation 必须重新运行，前端校验只能用于即时 UX，不能替代后端发布门禁。

## 16.4 配方编辑器前后端边界

Vue 负责：

- 拖放、旋转、吸附、对齐、框选；
- 编辑工作区 dirty state；
- 2D/3D 即时预览；
- 显示 Server 校验结果。

Server 负责：

- 物料/能力引用有效性；
- 越界、重叠、间隙、总高；
- LayerRule 展开；
- 派生总箱数；
- 版本生命周期；
- 内容哈希；
- 发布权限与审计；
- 运行资格 `Valid / NeedsRevalidation`。

---
# 17. Packaging Capability Profile

## 17.1 两级能力

```mermaid
flowchart TB
  M[Mechanical Envelope\n机械绝对能力] --> O[Operational Profile\n运行允许范围]
  O --> MAT[PackagingMaterial Enable Validation]
  O --> RCP[Recipe Publish Validation]
  O --> PAL[PalletCycle Activation Validation]
```

- Operational 必须是 Mechanical 的子集；
- Active 版本不可原地修改；
- 新版本激活需要手动模式、无自动命令、权限、二次确认和审计；
- 收窄能力后，Published Recipe 内容不变，但运行资格重新评估。

## 17.2 DimensionPolicy

- `NormalizedHorizontalSides`：`LongSide=max(L,W)`、`ShortSide=min(L,W)`；
- `AxisLocked`：严格按 Length/Width 机械方向。

**【待确认 SITE-007】**：历史 `110×330×135 ～ 693×455×525` 的机械语义只作为候选输入，不作为硬编码生产常量。

---
# 18. 统一多协议设备通讯架构融合

本节只给出系统级集成边界；完整细节以《DPS 统一多协议设备通讯架构 v1.2.0》为准。

## 18.1 分层

```text
Application
→ Logical Device Model
→ Binding Profile
→ DeviceRuntime
→ ConnectionRuntime
→ ProtocolDriver
→ Transport/SDK
→ Physical Endpoint
```

## 18.2 核心对象

- `DeviceProfile`：稳定 LogicalPoint/LogicalOperation，不含 NodeId/IP；
- `DeviceLedger`：现场逻辑设备实例与 Profile/Binding/Connection/Timing/Revision；
- `ConnectionProfile`：真实 Endpoint、Protocol、SharingPolicy、ActivationStrategy；
- `BindingProfile`：Logical Key → Node/Register/Vendor Command；
- `BindingCompiler`：激活前完成类型、能力、完整性校验并生成 CompiledBinding；
- `DeviceRuntime`：逻辑设备状态/Quality/Operation Admission，不创建 Socket/Session；
- `ConnectionRuntime`：真实 Session/Socket、Reconnect、ConnectionEpoch、Scheduler、健康指标；
- `ProtocolDriver`：OPC UA/Modbus/Custom TCP 具体实现；
- `DeviceStateStore`：设备实况快照，不是业务事实。

## 18.3 同一 PLC 共享连接

```mermaid
flowchart TB
  QR[DeviceRuntime PLC.QrStation]
  SC[DeviceRuntime PLC.ScaleStation]
  RT[DeviceRuntime PLC.RouteStation]
  R1[DeviceRuntime PLC.Robot1]
  R2[DeviceRuntime PLC.Robot2]
  PC[DeviceRuntime PLC.PalletControl]
  C[ConnectionRuntime PLC-01.OPCUA]
  D[OpcUaDriver]
  PLC[PLC OPC UA Server]
  QR --> C
  SC --> C
  RT --> C
  R1 --> C
  R2 --> C
  PC --> C
  C --> D --> PLC
```

同一 PLC 不因多个业务域无意义建立多个 Session。

## 18.4 统一 I/O API

正式保留 Sync/Async：

```text
Read / ReadAsync
Write / WriteAsync
Observe / ObserveAsync
Invoke / InvokeAsync
```

同一操作必须共享相同 Binding、Scheduler、Timeout、Quality、ErrorDomain、ConnectionEpoch 与审计语义。同步 API 不得通过危险的 `.Result/.Wait()` 粗暴包装形成第二套实现。

## 18.5 Read 新鲜度

读语义显式区分 `CacheOnly / PreferCache / RequireFresh` 或等价模型。业务关键校验必须明确所需新鲜度，不能默认把缓存当实时值。
# 19. 协议驱动、PLC 合同与 TCP 设备实现

## 19.1 OPC UA

- 使用官方/成熟 SDK 的 Session、Subscription、MonitoredItem、Read/Write/Method、KeepAlive、Reconnect 能力；
- Binding 建议使用 NamespaceUri + Identifier，避免 NamespaceIndex 变化污染配置；
- PLC Logical Device 共享一个 ConnectionRuntime；
- InterfaceContractVersion 不兼容时关键设备不 Ready；
- Connection 重建 `Epoch+1`，旧 Epoch 通知不得覆盖新状态；
- Subscription/MonitoredItem 应去重并 Fan-out 给多个逻辑消费者。

## 19.2 Custom TCP

CAM-01、SCALE-01、CAM-02 当前各自拥有独立长期 TCP ConnectionRuntime；协议解析拆为 `TcpSession + Codec`，处理粘包/拆包/半包/重复响应/迟到响应/超时/重连。厂商业务命令不泄漏到 Application。

## 19.3 Modbus TCP

作为通讯框架首期能力保留。Observe 通过受控 Polling Plan 实现，连续地址可合并读取；默认单连接、单在途事务，只有 HIL 证明设备兼容后才提高并发。

## 19.4 PLC Task Contract

统一：

```text
RequestSeq + Payload + Commit
AcceptedSeq + AcceptResult + AcceptErrorCode
DoneSeq + CompletionResult + DoneErrorCode
```

PLC Accepted 后 Application 把对应 Task 置为 Executing。

## 19.5 Error Mapping

PLC 数值 ErrorCode → 版本化 Catalog：ErrorName、中文 MessageKey、Category、Command、Phase、Severity、Retryable、RequiresReplan、RequiresOperator、RecommendedAction、Owner、MappingVersion。

通信错误/协议错误/PLC Remote Error/DPS Business Error 分域。未知 PLC ErrorCode 保留原码并触发合同告警，不猜测、不默认重试。
# 20. 持久化、事务、Inbox 与 Outbox

## 20.1 SQLite 架构

生产业务库使用 SQLite WAL + Single Writer；Identity 可使用独立 `identity.db`。所有写事务必须短小、明确、可恢复。需要固定 busy timeout、checkpoint、磁盘空间阈值、备份、integrity check、migration rollback 和损坏恢复策略。

## 20.2 主要表族

```text
Material*
PackagingCapability*
Recipe*
PalletStation
PalletCycle
BoxFlow
InspectionTransaction
RoutingTransaction
PickTask
PlacePlan
PlaceTask
ControlCommand
Alarm/Trace/Audit
Inbox
Outbox
PLCErrorMappingVersion / Entry
DeviceConfigRevision / ActiveRuntimeGraphMetadata
```

## 20.3 核心唯一约束

- MaterialCode；
- RecipeVersion immutable identity；
- 活动 BoxFlow 的 Barcode 冲突保护；
- 各命令域 RequestSeq 幂等；
- CommandId/Idempotency-Key；
- Outbox EventId；
- PalletStation 单活动 PalletCycle；
- 同一 Robot 单活动 Pick/Held/Place 链。

## 20.4 Place 完成事务

```text
BEGIN
  PlaceTask = Completed
  BoxFlow = Completed/Palletized
  PalletStation/PalletCycle Progress +1
  Trace Append
  Outbox CompletionAck/Projection Event
COMMIT
```

失败则全部回滚。只有 COMMIT 成功，托盘数量才被视为 DPS 业务事实。
## 20.5 ControlLease 与审计事务

ControlLease 的 Acquire/Release/Revoke/ForceTakeover 必须通过并发受控的事务/Single Writer 或等价串行化机制维护唯一 Owner。

推荐约束：

```text
UNIQUE_ACTIVE(TargetControlKey)   # 逻辑唯一，SQLite 可通过状态索引/事务门禁实现
LeaseId UNIQUE
LeaseVersion monotonic per lease
```

`ForceTakeover` 推荐采用状态机而不是一个覆盖 UPDATE：

```text
Active(old)
→ Revoking
→ ContinuousControlStopRequested
→ StopConfirmed / NoActiveMotion
→ Revoked(old)
→ Granted(new)
```

如果 Stop 无法确认：

```text
old Lease = Revoking/Unknown
target = RecoveryRequired
new Lease = NOT GRANTED
```

AuditEvent 与 Command/Lease 状态应在同一业务提交边界或可靠 Outbox 中关联，避免“动作发生但审计丢失”。

# 21. 启动、恢复与对账

## 21.1 启动序列

```text
Host start
→ DB migration/integrity/config validation
→ Build ActiveRuntimeGraphSnapshot
→ Connect ConnectionRuntime(s)
→ Synchronize DeviceRuntime(s)
→ Validate PLC ContractVersion
→ Scan incomplete business state
→ Read PLC Req/Accepted/Done and station/robot facts
→ Reconcile
→ OperationalReady
```

## 21.2 Unknown 规则

副作用命令 Dispatch 后：

- Timeout 不能证明 PLC 未执行；
- Cancellation 不能证明远端动作被取消；
- Server 重启不能把 Executing 直接标 Failed 或直接 Retry；
- 先读取权威证据，再决定 Completed/Failed/Retryable/Replan/ManualRecovery。

## 21.3 HeldByRobot 恢复

如果证据表明 Pick Done 而 Place 未完成：

- BoxFlow 恢复为 HeldByRobot；
- Robot 不允许下一 Pick；
- 重新读取 PalletStation 后重新规划；
- 如果 Place 可能已经执行但 Done 丢失，必须先对账，绝不能先下发新 Place。

## 21.4 Recovery Authority

人工强制恢复必须具备权限、二次确认、原因、当前证据快照、审计记录，不得提供“直接改数据库状态为成功”的普通功能。
## 21.5 多终端控制恢复

Server 启动时必须处理残留的 `Active/Revoking` Lease：

- 任何上次进程的 SignalR Connection 不可视为仍有效；
- 默认将旧 Lease 进入 Expired/Reconcile，不自动恢复远程控制权；
- 若现场可能存在上一会话启动的持续动作，必须读取 PLC/设备控制实况并执行 DisconnectPolicy/Recovery；
- 一次性 Command 仍按 RequestSeq/AcceptedSeq/DoneSeq 对账；
- LocalSupervisory HMI 重新连接后显示真实 Server 状态，不以浏览器缓存恢复 Owner。

# 22. 认证、授权、会话与 Web 安全

## 22.1 用户认证

建议使用 ASP.NET Core 本地身份体系：

- 用户/角色/权限持久化到 SQLite；
- 使用经过审计的现代密码哈希实现；
- 首次管理员凭据由安装流程/受控秘密提供，首次登录强制改密；
- 登录失败锁定；
- 会话超时和工作站锁屏；
- 密码变更、用户禁用后撤销其他会话；
- 高风险动作支持再认证。

Vue 不保存明文密码，不把长期凭据写入 LocalStorage。

## 22.2 Cookie 会话

同源 HMI 优先使用服务端 Cookie Session，而不是把 JWT 长期保存在浏览器：

- `HttpOnly`；
- `SameSite=Strict`；
- HTTPS 环境设置 `Secure`；
- Anti-forgery Token 保护有副作用请求；
- 后端每次命令重新授权。

## 22.3 HTTPS、Terminal Registration 与信任

HMI 网络入口与设备网络入口必须隔离。Remote HMI 只访问 HTTPS REST + SignalR。

终端身份不以 IP 为唯一依据。Server 维护 `TerminalRegistration`：

```text
TerminalId
TerminalType
TrustLevel
Enabled
Enrollment/Registration metadata
LastSeenAt
Revision
```

生产策略：

- Kiosk 安装时登记为 `LocalSupervisory`；
- 平板经管理员批准后登记为 `ManagedRemote`；
- 未登记/禁用终端默认禁止现场控制；
- TerminalId 不能只靠请求 Header 自报即可信；
- 部署可以使用终端证书/MDM/其它受控 Enrollment 增强终端可信度；
- 如果未配置密码学设备身份，不宣称终端层“不可抵赖”。

Kestrel 只绑定显式配置的 HMI Endpoint；证书必须覆盖本机/生产 HMI 主机名或地址。禁止直接公网监听。

## 22.4 后端授权管道

```mermaid
flowchart LR
  REQ[User Command] --> AUTHN[Authentication]
  AUTHN --> AUTHZ[Permission]
  AUTHZ --> REAUTH{High Risk?}
  REAUTH -->|是| R[Recent Re-authentication]
  REAUTH -->|否| MODE[Operating Mode Gate]
  R --> MODE
  MODE --> QUAL[Device Quality / Freshness Gate]
  QUAL --> SAFE[Safety Readonly / Interlock Gate]
  SAFE --> VER[ExpectedVersion / State Gate]
  VER --> IDEM[CommandId Idempotency]
  IDEM --> AUDIT[Audit Intent]
  AUDIT --> RT[Runtime Command]
```

前端 `disabled` 只用于 UX，任何人直接调用 API 也必须通过完整管道。

## 22.5 Web 安全头

生产建议：

- CSP 仅允许本地资源；禁止外部 CDN；
- 禁止 `unsafe-eval`；
- `frame-ancestors 'none'`；
- `X-Content-Type-Options: nosniff`；
- `Referrer-Policy: no-referrer`；
- 敏感 API 使用 `Cache-Control: no-store`；
- 禁止把诊断原始数据直接拼入 HTML；
- 所有动态文本默认转义，避免二维码/设备帧携带 XSS 内容。

## 22.6 Windows 账户

推荐：

- Server 使用专用 Windows Service Identity 或虚拟服务账户；
- Kiosk 使用普通非管理员本地用户；
- Kiosk 用户不得拥有 Program Files/ProgramData 生产数据写权限；
- 工程师在 DPS 内部提权，不通过给 Kiosk Windows 管理员权限实现；
- Updater 使用受控高权限入口，普通 HMI 进程不拥有更新目录任意写权限。

---
## 22.7 控制权管理权限模型

权限建议增加：

```text
Control.Lease.Acquire
Control.Lease.Release
Control.Remote.Use
Control.Remote.Disable
Control.Remote.Enable
Control.Remote.Revoke
Control.Remote.ForceTakeover
Terminal.Read
Terminal.Manage
```

`Control.Remote.Revoke/ForceTakeover/Disable/Enable` 除权限外必须受 LocalSupervisory Terminal Gate。

Local Kiosk 本身不是“免登录超级管理员”。`普通用户 + LocalSupervisory` 仍只有其用户权限。

---
# 23. 2D 全线布局与 3D 架构

## 23.1 RC3 布局基线的继承

V2.7.0-RC3 已把现场参考图数字化为 `1973 × 532` 平面坐标，并验证 2D、3D 共用一份 CAD 平面锚点。正式 Vue 实现应继承**数据模型与语义**，而不是复制单文件原型的全局 JavaScript。

```mermaid
flowchart TB
  CAD[Plant Layout Reference\n1973 x 532] --> DEF[PlantLayoutDefinition\nVersioned JSON / TS Model]
  DEF --> SVG[Vue 2D SVG View]
  DEF --> THREE[Three.js Scene Builder]
  RT[Runtime Object States] --> SVG
  RT --> THREE
  CAL[Robot / Pallet Calibration] -.never mixed with CAD pixels.-> GEO[Production Geometry]
```

## 23.2 两套坐标绝对分离

### HMI CAD 坐标

用于：

- 2D 布局；
- 3D 平面定位参考；
- 点击命中；
- 设备相对位置；
- 图纸对照。

不能用于：

- Robot Target XYZR；
- PalletStation 世界坐标；
- 安全距离；
- 机械包络；
- 标定。

### 生产世界坐标

由现场坐标表/标定管理，属于 Production Geometry，完全独立于 UI 像素。

## 23.3 2D 设计

- SVG `viewBox="0 0 1973 532"` 作为默认全线基线；
- 设备对象使用稳定 `ObjectId`；
- 状态颜色、文字、图标由 Runtime Overlay 注入；
- 保留 S1、S2、码垛核心聚焦视图；
- 保留 CAD 图纸对照作为工程工具；
- 1920×1080 与 1366×768 均需独立验证；
- 不能为适配小屏重新改变设备平面拓扑。

## 23.4 3D 设计

- Three.js 作为 npm 构建依赖打包进静态资产，不运行时从互联网加载；
- 动态 `import()`，只有进入 3D 页时加载；
- 共享 `PlantLayoutDefinition` 平面锚点；
- UPPER / LOWER 仅在高度维度分层；
- 3D 资源加载失败、WebGL 不可用、GPU 异常时直接回退 2D；
- 3D 不参与任务完成、托盘计数、路由和安全判定；
- Three.js 版本由项目 lockfile 固定，升级需回归测试，不永久绑定原型使用的 0.160.1。

## 23.5 不使用 PWA Service Worker

LocalSupervisory Kiosk 与 Server 同机，外部网络离线不影响本机操作；ManagedRemote 断网则按 SignalR/ControlLease 规则进入 Stale/Offline。所有生产 HMI 默认不注册 Service Worker，避免：

- 更新后旧 `index.html` / JS 被缓存；
- Server/API 已升级但浏览器运行旧前端；
- 回滚时缓存版本难以同步。

Vite Hash 资产使用长缓存，`index.html` 使用 `no-cache`；Server/UI 使用相同 `ReleaseId` 检测版本一致性。

---
# 24. 设备诊断、报警、追溯与可观测性

## 24.1 统一 Correlation 体系

建议全链路同时保留：

```text
TraceId / CorrelationId    软件调用链
BoxFlowId                  单箱业务链
QrReqSeq / QrResultSeq      二维码工位请求/结果链
ScaleReqSeq / ResultSeq      称重工位请求/判定链
S2/Pick ReqSeq / ResultSeq   后续 PLC 请求结果链
CommandId                  控制命令链
DoneSeq                    机械完成链
PalletCycleId         托盘周期链
RecipeVersionId            配方版本链
DeviceSessionId            设备连接链
TerminalId                 HMI终端链
SessionId                  用户会话链
ControlLeaseId             人工控制权链
ControlTargetKey           控制目标链
```

## 24.2 日志分类

- Business；
- Device / Communication；
- Security；
- Audit；
- Upgrade；
- System / Runtime。

普通运行日志可写滚动结构化文件；生产审计和关键业务追溯写数据库。不能把所有高频原始 TCP/OPC 数据无限写入主数据库。

## 24.3 关键指标

建议至少采集：

| 指标 | 目的 |
| --- | --- |
| Runtime Queue Depth | 发现生产消息积压 |
| Runtime Handle P50/P95/P99 | 验证业务时延 |
| SQLite Tx Duration | 发现慢事务 |
| WAL Size / Checkpoint | 数据库健康 |
| OPC UA Session / Subscription State | 通信健康 |
| OPC UA Last Good Age | 新鲜度 |
| TCP Reconnect / Timeout / Parse Error | 外设健康 |
| QrStation / ScaleStation / S2 / Palletizing Stage Latency | 分阶段业务节拍；跨工位物理输送单独计量 |
| SignalR Connected Clients | HMI 在线情况 |
| SignalR Resync Count | HMI 稳定性 |
| Server CPU / Memory / Handle / Thread | 长稳 |
| Edge CPU / Memory / GPU | HMI 长稳 |
| HMI Active Terminal Count | 多终端在线规模 |
| Active Control Lease Count | 当前人工控制占用 |
| Lease Heartbeat Age P95/Max | 持续控制链路健康 |
| Lease Expired/Revoke/ForceTakeover Count | 控制权事件 |
| Remote Control Reject Count by Reason | 权限/状态/终端故障诊断 |
| Audit Pipeline Lag/Failure | 防动作无审计 |
| Disk Free / Log Growth / Backup Age | 运维风险 |

## 24.4 Health Endpoints

```text
/health/live             进程是否活着
/health/service-ready    Web/Auth/DB 是否可用于 HMI
/health/operational      是否允许新的自动生产事务
/health/version          ReleaseId / SchemaVersion / UI BuildId
```

Health API 必须只返回必要诊断，不能泄露密码、证书私钥、完整连接字符串或敏感协议帧。

## 24.5 报警优先级

遵循 `Alarm Always Wins`：

- 安全相关只读报警和严重 Runtime 报警全局显示；
- SignalR/网络断开时 HMI 显式显示 Stale/Offline；
- 后端设备报警不依赖浏览器当前页面；
- Alarm Ack 与设备 Reset 是两个命令；
- 前端不能因为用户切页清除报警。

---
## 24.6 全量操作审计

Audit 必须覆盖：

```text
Authentication/Login/Logout
Terminal Register/Enable/Disable/TrustChanged
Request/Grant/Reject/Release/Expire ControlLease
RevokeControl / ForceTakeover
Disable/Enable RemoteControl
Manual Jog / Conveyor / Hold Control
ClearPallet / Cancel / Reset / FaultReset
Recipe/Capability/Material changes
Backup/Restore/Upgrade/Recovery
Alarm Ack / Manual Reconciliation
```

最少关联：

```text
UserId / Role
SessionId
TerminalId / TerminalType / TrustLevel
ClientIp / UserAgent
TargetType / TargetId
Action / Reason
CommandId / CorrelationId / ControlLeaseId
PLC RequestSeq / AcceptedSeq / DoneSeq
Result / ErrorDomain / ErrorCode
TimestampUtc / Duration
```

普通业务 API 不提供 Audit UPDATE/DELETE。归档/保留由受控后台任务执行。

---
# 25. 备份、恢复、升级与回滚

## 25.1 备份范围

必须至少包含：

- SQLite `dps.db`；
- SchemaVersion；
- 配置版本；
- Material；
- Recipe / RecipeVersion；
- Packaging Capability Profile；
- Pallet/Calibration 配置；
- 必需证书公钥/信任配置；
- 升级/备份元数据。

私钥与密码必须采用受控安全备份策略，不能直接明文打包进普通 ZIP。

## 25.2 SQLite 备份

禁止在生产写入期间简单复制 `dps.db` 主文件并忽略 WAL。应使用受支持的 SQLite 在线备份/一致性快照机制，或在受控维护状态下完成 checkpoint + exclusive backup。

备份后至少验证：

- 文件可读；
- SchemaVersion；
- SQLite integrity check；
- Hash；
- 记录创建者、时间、ReleaseId。

## 25.3 恢复

恢复必须：

1. Automatic 停止，进入受控维护；
2. 确认无不可中断在途物理任务；
3. 二次确认 + 原因；
4. 备份当前状态；
5. 验证待恢复包；
6. 恢复数据库/配置；
7. 启动 Server；
8. 执行 PLC/设备对账；
9. OperationalReady 后才恢复生产。

## 25.4 前后端同包升级

前端和 Server 不允许独立现场升级：

```text
Release Package
├─ Server self-contained win-x64 files
├─ wwwroot Vue hashed assets
├─ Updater metadata
├─ DB migrations
├─ Config schema
├─ SBOM
├─ hashes
└─ signature
```

## 25.5 升级流程

```mermaid
flowchart TB
  P[Select Signed Package] --> V[Verify Signature / Hash / Compatibility]
  V -->|失败| X[Reject + Audit]
  V -->|通过| PRE[Preflight\nManual/Maintenance + Queue Safe + Disk]
  PRE --> B[Create Backup / Rollback Point]
  B --> STOP[Stop DPS Server]
  STOP --> INSTALL[Install Immutable New Release]
  INSTALL --> MIG[Dry Run / Apply Schema Migration]
  MIG -->|失败| RB[Restore Previous DB + Release]
  MIG -->|成功| START[Start New Server]
  START --> H[ServiceReady + Operational Checks]
  H -->|失败| RB
  H -->|成功| COMMIT[Mark Release Active]
  RB --> OLD[Start Previous Release + Reconcile]
```

## 25.6 浏览器版本同步

Server 启动后暴露 `ReleaseId`。Vue `BuildId` 与 Server 不一致时：

- 阻止高风险配置写入；
- 提示“前后端版本不一致”；
- 自动触发整页 reload；
- `index.html` 不使用 immutable cache；
- 不依赖 Service Worker 清缓存。

---
# 26. 性能、资源与容量设计

## 26.1 业务性能

继承 PRD P0：

- 每个工位的必要输入已经到达后，DPS 业务计算、事务与 PLC 响应目标 P95 ≤ 200 ms；二维码工位到称重工位之间的物理输送时间不计入软件处理指标；
- 2D 可见状态更新 100–250 ms；
- 普通本地交互反馈目标 ≤ 100 ms；
- 性能最终以目标一体机 HIL/FAT P50/P95/P99 数据签字。

## 26.2 后端性能原则

- 单写者只做 CPU/短 DB 事务，不等待 TCP/OPC；
- 对配方、物料、布局等低频数据使用缓存/读模型；
- 不在请求路径扫描大型日志目录；
- 大查询必须分页；
- 索引根据实际查询与 Trace 关联设计；
- 自动 checkpoint/vacuum 不得在生产高峰阻塞关键事务。

## 26.3 SignalR 性能原则

- 不向浏览器推送 PLC 原始扫描周期数据；
- Runtime 变化可即时处理，但 UI 状态按 100–250 ms 聚合；
- 报警、命令状态、严重连接变化可立即推送；
- 统计卡片可 500–1000 ms 级更新；
- 同一个对象在一个刷新窗口内多次变化只发送最终可见状态或合并 Delta。

## 26.4 Browser 性能

- 2D SVG 元素按业务对象粒度，不为每个 PLC 点位创建 DOM；
- 大表格使用虚拟滚动；
- 配方编辑拖动使用 `requestAnimationFrame`；
- Three.js 独立 Chunk，离开 3D 时释放 Scene/Geometry/Texture；
- 不使用持续后台动画作为装饰；
- 页面不可见时暂停非关键图表重绘。

## 26.5 资源预算

由于 Web 架构新增独立 Edge 进程，历史 WPF “总内存约 400 MB”目标不能直接沿用。建议在目标 N100/N95、8 GB RAM 设备上重新冻结预算。

**【工程建议，非已签字验收值】**：

- DPS Server 常态 Working Set 建议控制在约 400 MB 以内；
- Edge Kiosk 建议控制在约 700 MB 以内；
- DPS 全栈常态总内存建议控制在 1.5 GB 以内，并保留足够 Windows/驱动余量；
- 72 小时内不得出现持续单调增长。

这些值必须通过真实 Vue 页面、Three.js、设备连接和日志量实测后调整。

---
# 27. 故障模型与降级策略

| 故障 | 目标行为 |
| --- | --- |
| Edge/SignalR 故障 | Runtime 继续；HMI Stale/Offline；恢复 Full Snapshot |
| PLC ConnectionRuntime 断线 | 依赖该共享 Endpoint 的逻辑设备统一显示 Shared Root Cause；其他 TCP 设备不被重连 |
| CAM-01 断线 | 只影响二维码读码链；不重启 PLC/SCALE/CAM-02 Runtime |
| SCALE-01 断线 | 当前称重阻断，不使用旧重量 |
| CAM-02 断线 | S2 阻断，不随机路由 |
| PLC Error Replan | 按 MappingVersion `RequiresReplan` 处理，BoxFlow 保持 HeldByRobot/对应状态 |
| 未知 ErrorCode | 合同告警 + 受控失败/Recovery，不猜测 |
| SQLite 磁盘满 | 禁止新生产事实和新自动副作用，进入阻断状态 |
| Config activation fail | 保持/回滚旧 ActiveRuntimeGraphSnapshot |
| InterfaceContractVersion 不兼容 | 关键 PLC Logical Device 不 Ready，自动生产阻断 |
| SeqAmbiguous | ReconciliationRequired |

HMI Offline 是否允许生产继续由当前业务安全条件决定，但 HMI 本身故障不得被等同于 PLC 物理故障。


## 27.2 多终端/远程控制故障模型

| 故障 | 架构处理 |
| --- | --- |
| Tablet Wi-Fi 断开 | SignalR Disconnected + Lease Heartbeat Age 超限；持续控制撤 Lease 并执行 DisconnectPolicy；一次性命令继续 Server 跟踪 |
| Tablet 休眠/Browser Crash | 同上，不能依赖 beforeunload 释放 Lease |
| SignalR 自动重连 | 新连接必须重新绑定 Session/Terminal；旧 Lease 是否有效由 Server 决定，不按 ConnectionId 自动恢复 |
| User Session 被撤销 | 立即阻断后续控制，Active Lease 进入 Revoking/Expired |
| Terminal 被禁用 | 终止其控制能力；Active Lease 受控撤销 |
| LocalSupervisory ForceTakeover | 旧 Owner 新帧先被拒绝；持续动作收敛确认后再授予新 Lease |
| DPS↔PLC 在持续控制时断开 | 停止刷新控制；PLC 侧 Watchdog/Dead-man 必须在 ICD/HIL 定义的窗口内收敛；DPS 报警并 Recovery |
| PLC Stop/Watchdog 结果未知 | 不授予冲突新 Lease；目标进入 RecoveryRequired |
| 全部 HMI 关闭 | Automatic Runtime 按生产策略继续；Server/PLC不依赖浏览器 |

# 28. 构建、发布与 Windows 部署

## 28.1 构建流水线

```mermaid
flowchart LR
  SRC[Source] --> DOTNET[dotnet restore / build / test]
  SRC --> NPM[npm ci / typecheck / unit / build]
  DOTNET --> PUB[Self-contained win-x64 publish]
  NPM --> DIST[Vue dist]
  DIST --> WWW[Copy to Server wwwroot]
  PUB --> PKG[Immutable Release Package]
  WWW --> PKG
  PKG --> AUDIT[NuGet/npm audit + SBOM + licenses]
  AUDIT --> SIGN[Code/Package Signing]
  SIGN --> ART[Release Artifact]
```

## 28.2 目标机不安装开发依赖

生产工控机不需要：

- Visual Studio；
- Node.js / npm；
- Vite dev server；
- Git；
- 开发证书；
- 在线 CDN。

推荐 .NET Server 使用 `win-x64 self-contained` 文件夹发布，减少目标机 .NET Runtime 版本漂移。

## 28.3 生产目录

```text
C:\Program Files\Domec\DPS\
├─ releases\
│  ├─ 2.0.0+build.1001\
│  └─ 2.0.0+build.1002\
├─ current -> active release        // 由 Updater 管理的目录指向/配置
└─ tools\
   ├─ Domec.DPS.Updater.exe
   └─ Domec.DPS.KioskLauncher.exe

C:\ProgramData\Domec\DPS\
├─ Data\dps.db
├─ Config\
├─ Logs\
├─ Backups\
├─ Certificates\
├─ CrashDumps\
├─ Updates\
└─ SupportBundles\
```

程序目录只读；运行写入全部进入 ProgramData。

## 28.4 端口与防火墙

生产端口必须显式配置，真实端口全部 `TODO_SITE_CONFIRMATION`。

- Kestrel 同时服务 LocalSupervisory 与 ManagedRemote，但只绑定 loopback/本机主机名和显式配置的受信 HMI LAN Endpoint；
- 仅对受控 HMI 网络创建 HTTPS/SignalR 入站规则；禁止直接公网暴露；
- OPC UA/TCP 根据现场合同开放 DPS Server 到设备网的必要连接；
- Remote HMI 不得获得 PLC/CAM/SCALE Endpoint 的路由/防火墙访问权限；
- 如果某 TCP 厂商协议要求 DPS 作为 Server 接收入站连接，则只在设备网络接口上开放来源 IP 限定规则。

```text
HMI HTTPS/SignalR Endpoint   -> 允许受控 HMI LAN
OPC UA / TCP Device Endpoint -> 仅 DPS Server 到设备网
Database / ProgramData       -> 不开放网络访问
```

如果硬件有多网口，优先采用 HMI NIC/VLAN 与设备 NIC/VLAN 分区；单网口场景至少使用 Windows Firewall/ACL/交换网络策略实现逻辑隔离。

## 28.5 Edge Kiosk

- 使用企业策略/Kiosk 配置锁定到本地 HMI URL；
- 禁止无关导航和开发工具；
- Edge 更新采用受控策略和版本回归，不依赖永不升级的浏览器；
- Windows 缩放 100/125/150% 分别测试；
- 自动登录 Windows Kiosk 账户时，账户权限必须最小化。

---
# 29. Simulation、测试、HIL、FAT 与 SAT

## 29.1 自动化测试层

- Domain：Material/Recipe/Pallet/BoxFlow/Pick/Place/Recovery 不变量；
- Application：Gate、Command、Replan、Error Mapping 动作；
- Runtime：Single Writer、Backpressure、Outbox、Unknown、Restart Recovery；
- Persistence：WAL、唯一约束、迁移、Kill Point、Place 原子事务；
- Communication：Binding Compiler、DeviceRuntime/ConnectionRuntime、Epoch、Sync/Async、ReadMode、三协议；
- Server：API Idempotency、Auth、SignalR Resync；
- Frontend：权限投影、Stale/Offline、关键 HMI 操作；
- Architecture Tests：依赖方向与禁止直接协议/DB 访问。

## 29.2 Simulator

Simulation 必须是 Production 代码的替代 Adapter/Driver，不得让 Production 项目依赖 Simulation。场景必须确定性可回放：正常、拒绝、执行失败、Unknown、Seq 重复/回绕、ErrorCode、断线、迟到、清托重规划、HeldByRobot。

## 29.3 Multi-terminal HMI / Remote Control P0 Test Matrix

至少包括：

- Local Kiosk + 2 台 ManagedRemote 同时在线；
- 两终端竞争同一 ControlLease；
- Wi-Fi 瞬断/30s blackout/漫游、Browser kill、Tablet sleep；
- SignalR reconnect 与 Full Snapshot；
- 一次性命令发出后 Client 断开；
- 持续 Jog/Manual Conveyor 的 Lease timeout；
- PLC-side Watchdog/Dead-man；
- LocalSupervisory Revoke；
- LocalSupervisory ForceTakeover during active continuous control；
- Remote SuperAdministrator 被禁止本地主控专属操作；
- DisableRemoteControl/EnableRemoteControl；
- Terminal Disabled/TrustChanged while lease active；
- 伪造 TerminalId、旧 LeaseId、过期 LeaseVersion；
- Audit completeness：User+Terminal+Target+Command/Lease+PLC evidence；
- 网络隔离：Remote HMI 无法访问 PLC/CAM/SCALE Endpoint。

## 29.4 HIL/FAT P0

1. S1 上游 Barcode 返回 PLC、Scale 工位 PLC 再提供 Barcode；
2. S2 Barcode+Route 返回 PLC、PickPoint 再提供 Barcode；
3. Robot1 上层/第2层、Robot2 下层/第1层；
4. Pick/Place 两独立握手，Accepted 后本地 Executing；
5. Pick Done + 清托 → HeldByRobot + Replan；
6. Place Done → SQLite 原子事务 → Progress +1；
7. Clear/Cancel/Reset/FaultReset 冲突矩阵；
8. PLC Error Mapping 与未知错误码；
9. OPC UA shared ConnectionRuntime、重连 Epoch、ContractVersion；
10. TCP 真实协议；
11. Server/PLC/设备/网络/磁盘故障；
12. 8/24/72 小时长稳。

SAT 继续覆盖真实机械/安全/节拍/备份升级/培训/客户签署。
# 30. V2.7.0-RC3 原型到 Vue 生产实现的迁移

## 30.1 原型可直接继承的“设计资产”

- 22+ 页面信息架构和导航连续性；
- RC3 1973×532 CAD 平面基线；
- S1/S2/核心码垛聚焦布局；
- CAD Overlay 工程模式；
- Material/Recipe/PalletCycle 新语义；
- 2D/3D 同源平面模型；
- 配方编辑交互语义；
- Action Semantics Matrix；
- 角色与高风险操作语义；
- 告警、诊断、追溯、升级页面结构。

## 30.2 不应直接继承的实现

- 单个 `index.html` 中的大量内联 JS；
- 全局可变内存业务状态；
- Browser 端生产状态机；
- Demo 账号 `admin / 12345678`；
- 演示设备协议/IP/端口；
- Runtime 动态依赖外部 CDN；
- 将页面 Toast 当业务完成；
- 任何随机成功 Simulation。

## 30.3 映射

| RC3 原型 | Vue/Server 生产实现 |
| --- | --- |
| Renderer Registry | Vue Router + Module Pages |
| 全局状态对象 | Server ReadModel + Pinia Projection |
| `handleAction` | REST Command Endpoints |
| `queueCommand` | Runtime Channel + DeviceCommand + Outbox |
| 内存用户 | ASP.NET Core Auth + SQLite |
| 2D PlantLayout | `PlantLayoutDefinition` + SVG Components |
| Three.js 动态外链 | npm 本地打包 + lazy chunk |
| 原型日志数组 | Structured Logs + DB Trace/Audit |
| 演示状态推进 | Deterministic Simulation Adapter |

## 30.4 数据迁移

继续遵循 PRD v2.0.1 的数据迁移原则（其主体继承 v2.0.0/v1.3.0）：

- Product → Material 必须人工确认类型；
- 旧 L/W/H 只有确认属于包装纸箱才迁移；
- 旧 Product.Weight 只能作为 `NominalPackedUnitWeight` 候选，不能自动写 TareWeight；
- Recipe.BoxL/W/H 只作为 PackagingMaterial 匹配提示；
- 逐层布局可迁移为 ExplicitByLayer；
- PalletStation.Product 不直接作为 PalletCycle 事实；
- 生产迁移必须有 SchemaVersion、Backup、Dry Run、Diff Report、Rollback。

---
# 31. WPF → ASP.NET Core + Vue 需求等价映射

| 原 WPF 要求 | Web 架构落地 | 验收 |
| --- | --- | --- |
| Generic Host + DI | ASP.NET Core Generic Host/DI | Server integration test |
| 外设长生命周期服务 | BackgroundService 单一拥有连接 | UI 切页/刷新不断连 |
| UI 不轮询设备 | Adapter → Runtime → SignalR | 网络抓包/前端审计 |
| View 不访问 Socket | Vue 只访问 `/api` 与 `/hubs` | Source audit |
| ViewModel 不决定安全权限 | 后端 Authorization Pipeline | 直接 API 越权测试 |
| SQLite WAL 单写者 | Runtime Coordinator + WAL | Kill/fault tests |
| DataGrid 虚拟化 | 后端分页 + Virtual List | 10万级日志性能 |
| 3D 独立/延迟 | dynamic import Three.js | 3D failure keeps 2D |
| PerMonitorV2 | Edge + Windows scaling | 100/125/150% |
| 1366/1920 | CSS Grid + SVG viewBox | 实机截图与触摸 |
| Updater / Watchdog | Updater + SCM + KioskLauncher | Upgrade rollback |
| WPF Shell ready gate | ServiceReady + OperationalReady | Startup test |

---
# 32. 安全边界与功能安全声明

```mermaid
flowchart TB
  subgraph DPS[DPS Server + Vue HMI\n非安全额定上层系统]
    BIZ[业务规则 / 配方 / 托盘 / XYZR]
    GATE[权限 / 模式 / 数据质量 / 普通前置校验]
  end

  subgraph PLC[PLC / Robot Controller\n实时工艺控制]
    EXEC[输送 / 提升 / 机器人运动]
    INT[普通工艺互锁 / 状态保持]
  end

  subgraph SAFE[Safety PLC / Hardware\n功能安全]
    ESTOP[急停 / 安全门 / 光栅]
    STO[STO / SS1 / 安全停止等]
  end

  BIZ --> EXEC
  GATE --> INT
  INT --> EXEC
  ESTOP --> STO
  STO --> EXEC
  GATE -.不得替代安全功能.-> ESTOP
```

本系统的 Vue、ASP.NET Core、SignalR、SQLite、Edge 均**不声明为功能安全组件**。任何需要安全等级保证的停机、人员保护、速度/位置安全、防碰撞功能必须由经过评估的 PLC/安全控制系统实现。

---
# 33. 风险、依赖与待冻结事项

## 33.1 现场 TBC

| ID | 待确认项 | 架构影响 | 责任方 |
| --- | --- | --- | --- |
| SITE-001 | S1 重量参考源、公差类型与数值 | WeightPolicy | 工艺/客户 |
| SITE-002 | CAM-01/02、SCALE-01 品牌、IP/Port、DPS Client/Server、协议 | TCP Adapter | 设备供应商 |
| SITE-003 | 二维码工位、称重工位、S2、上层/下层抓取点逻辑域的 OPC UA NodeId、类型、Barcode 字符串约束、两阶段序列/时序、Ack 和错误码 | OPC UA ICD | PLC |
| SITE-004 | Barcode 在活动 BoxFlow 窗口内的唯一性、历史重复与异常处置规则 | BoxFlow 关联 | PLC/工艺 |
| SITE-013 | PLC 如何接收二维码工位 Barcode、内部保存/关联该身份，并在称重工位提供当前纸箱 Barcode，以及缓冲/FIFO/丢箱/多箱并发语义 | Inspection Handoff / Recovery / 防串箱 | PLC/软件/工艺 |
| SITE-005 | S2 双域可用时路由优先级 | RoutingPolicy | 产品/工艺 |
| SITE-006 | Robot1/2 服务 PalletStation 集合、共享区 | PalletSelection / Safety Gate | 机械/PLC |
| SITE-007 | 历史尺寸能力真实机械语义 | Capability Profile | 机械/工艺 |
| SITE-008 | 抓具尺寸、最大箱重、旋转限制 | Recipe Validation | 机械/机器人 |
| SITE-009 | 托盘规格、有效边界、最大高度/载荷 | PalletType | 工艺/机械 |
| SITE-010 | Barcode → Material 正式映射 | Material Resolver | 工艺/IT |
| SITE-011 | 下层输送与人工码垛区域关系 | Layout / fallback flow | 机械/工艺 |
| SITE-012 | 二维码工位、跨工位输送/身份交接、称重工位、S2 的分阶段节拍预算 | Timeout / Perf | 设备/PLC/软件 |
| WEB-001 | 目标 Windows 版本与 Edge 企业更新策略 | Kiosk / compatibility | 客户 IT |
| WEB-002 | Local Kiosk + 受控 HMI LAN 的 HTTPS 证书签发、SAN 与信任分发方式 | Auth / Cookie / TLS | 客户 IT/软件 |
| WEB-003 | HMI Offline 是否强制停 Automatic | Runtime Gate | 工艺/客户/PLC |
| WEB-004 | Remote HMI 的受信网络/VLAN、DPS HMI Endpoint、HTTPS 证书发行与信任分发 | Network/Security | 客户IT/交付 |
| WEB-005 | ManagedRemote Enrollment/Terminal Trust 的交付机制（终端证书/MDM/其它） | Terminal Identity | 客户IT/软件 |
| CTRL-001 | 各持续控制动作的 Lease heartbeat、MaxAge、DisconnectPolicy | Runtime/UX | 软件/PLC/HIL |
| CTRL-002 | PLC 侧持续人工控制 Watchdog/Dead-man 点位与时序 | PLC ICD | PLC/软件 |
| CTRL-003 | RemoteControlPolicy：哪些设备/动作允许平板控制 | Product/Safety | 产品/客户/PLC |


## 33.2 Web 架构新增风险

| 风险 | 影响 | 控制 |
| --- | --- | --- |
| Edge 更新改变行为 | HMI 回归风险 | 企业策略、测试环、版本兼容矩阵 |
| 浏览器进程内存高于 WPF | 低配机资源 | 目标机预算、3D lazy、72h 长稳 |
| SignalR 暂断 | UI 暂时陈旧 | Stale 标识、自动重连、Snapshot resync |
| 缓存导致 UI 旧版本 | API/UI 不一致 | 无 Service Worker、BuildId/ReleaseId、hash assets |
| XSS 通过二维码/原始帧进入 UI | 安全风险 | 默认转义、CSP、严格 DTO、Raw View 安全编码 |
| 前端误把 HTTP 成功当完成 | 业务错误 | Command lifecycle + Server state push |
| Remote HMI 断线时持续动作继续 | 设备风险 | ControlLease + Heartbeat + DisconnectPolicy + PLC Watchdog |
| 多终端同时控制同一设备 | 冲突动作 | 排他 Lease + LeaseVersion + ForceTakeover 状态机 |
| HMI断线被当命令取消 | 业务/物理分叉 | Client disconnect != cancel；一次性命令由 Server 持续跟踪 |
| Terminal 身份伪造 | 错误授权/审计 | Server Registration + Trust Gate + 可选证书/MDM |
| HMI Endpoint 暴露到非受信网络 | 攻击面 | 显式受信 HMI 网络绑定、HTTPS、TerminalTrust、Firewall/ACL、无公网直连 |

---
# 34. 当前工程收敛阶段与实施门禁

旧 SAD v2.0.x 的 “Phase 1 Platform Skeleton” 已不再代表当前实际起点。2026-08-17 Code Wiki 显示平台骨架、命令 Runtime、Identity、Persistence、三协议 Driver、Simulation、Vue 框架和测试体系已有实现。因此当前实施顺序调整为：

## C0 · Current Repository Re-baseline

- 以源码 + Code Wiki 验证当前真实实现；
- 建立 PRD v2.2.0 / SAD v2.2.0 / Communication v1.2.0 与代码 Gap Matrix；
- 不重新创建已有 Solution/Project/CI 基础设施。

## C1 · Communication v1.2.0 Convergence

- 引入/验证 ConnectionProfile、ConnectionRuntime、共享 PLC Session；
- DeviceRuntime 不再直接拥有物理连接；
- Sync/Async I/O、ReadMode、Error Mapping、ContractVersion、ActiveRuntimeGraphSnapshot；
- Architecture/Integration Tests 全通过。

## C2 · Core Production Domain

BoxFlow、Inspection、Routing、PickTask、HeldByRobot、PlacePlan、PlaceTask、PalletStation/PalletCycle、ControlCommand、RecoveryCase。

## C3 · Production Persistence

正式 Schema、唯一约束、Place 完成事务、Inbox/Outbox、迁移和恢复。

## C4 · PLC Logical Contract + Simulator

不等待真实 NodeId 即可完成逻辑合同与 Simulator；Production Binding 中真实 NodeId 保持 TBC，未冻结时禁止 Production Active。

## C5 · S1/S2 Workflows

二维码→称重→NG→S2→抓取点身份。

## C6 · Pick/Held/Replan/Place

完整双任务闭环。

## C7 · Pallet / Clear / Cancel / Reset

并发冲突与反向操作。

## C8 · Recovery / Reconciliation

重启、Unknown、Seq、Error Mapping、HeldByRobot 对账。

## C9 · HMI Production Integration

生产总览、任务、托盘工位、报警、追溯、设备诊断，以及：

- HmiTerminal/TerminalTrust；
- ManagedRemote 登录与终端登记；
- ControlLease/ControlOwner；
- LocalSupervisory Revoke/ForceTakeover；
- RemoteControlPolicy；
- 多终端 SignalR Snapshot/Delta；
- 全量 Audit Trail。

## C10-C12 · Fault Injection / Deployment / HIL-FAT-72h

每阶段必须 Build/Test/Architecture Contract PASS；阻断 TBC 使用 `BLOCKED_TBC`，禁止 Agent 自行填值。
# 35. 需求追踪矩阵

| PRD 需求域 | 主要架构实现 | 主要验证 |
| --- | --- | --- |
| MAT/CAP/RCP | Domain + Application + Persistence + Vue | Unit/Integration/E2E |
| PAL | PalletStation/PalletCycle + StateVersion + Single Writer | Concurrency/Recovery/HIL |
| INS/BOX | BoxFlow + S1 Workflow + PLC Logical Devices + CAM/SCALE | Contract/Fault/HIL |
| RTE | RoutingWorkflow + CAM-02 + PLC Route Logical Device | Contract/HIL |
| PLZ/ROB | PickTask/HeldByRobot/PlacePlan/PlaceTask | Domain/Runtime/HIL |
| OPC/TCP | Communication v1.2.0 stack | Protocol/Integration/HIL |
| CMD/API | Command Pipeline + Idempotency + ExpectedVersion | API/Runtime Tests |
| REC | RecoveryCoordinator + Req/Accepted/Done reconciliation | Restart/Fault Tests |
| UI/HMI | REST/SignalR + Vue ReadModel | E2E/Offline/Resync |
| NFR/SEC/BAK/UPD | Host/Identity/Observability/Updater | Security/Release/72h |
| MTHMI/TERM | HmiTerminal + TerminalTrust + HTTPS/SignalR | Registration/Network/E2E |
| CTL | ControlLeaseManager + ContinuousControlCoordinator + Policy | Lease race/disconnect/takeover/HIL |
| AUDC | AuditEvent + Correlation | User/Terminal/Target/Command/Lease/PLC evidence |
# 36. 推荐 API 权限域

| 权限 | 典型动作 |
| --- | --- |
| `Production.Read` | 生产总览、布局、任务 |
| `Production.Control` | Start/Pause/Stop 等普通生产命令 |
| `Material.Read/Edit` | 物料查询/维护 |
| `Recipe.Read/Edit/Publish` | 配方与发布 |
| `Pallet.Read/Change` | 托盘查看/换板 |
| `Device.Read` | 设备状态 |
| `Device.Debug` | 主动测试、重连、诊断命令 |
| `Device.Control` | 手动设备命令 |
| `Calibration.Read/Edit` | 标定 |
| `Alarm.Read/Acknowledge/Reset` | 报警 |
| `Trace.Read/Export` | 追溯 |
| `Audit.Read` | 审计 |
| `User.Manage` | 用户管理 |
| `Role.Manage` | 角色/权限 |
| `System.Configure` | 系统配置 |
| `Capability.Activate` | 能力版本激活 |
| `Backup.Create/Restore` | 备份恢复 |
| `Upgrade.Install/Rollback` | 升级回滚 |
| `Recovery.Resolve` | 人工对账 |
| `Control.Lease.Acquire` | 申请/使用人工控制权 |
| `Control.Remote.Use` | ManagedRemote 设备控制 |
| `Control.Remote.Revoke` | 本地主控撤销远程 Lease |
| `Control.Remote.ForceTakeover` | 本地主控强制接管 |
| `Control.Remote.Disable` | 本地主控禁用远程控制 |
| `Terminal.Read/Manage` | 查看/管理终端登记与信任 |

---
# 37. 推荐 HTTP/SignalR Contract 规则

## 37.1 DTO 原则

- API DTO 不直接暴露 EF Entity；
- 所有枚举使用稳定字符串或显式数值合同；
- 金额/重量/尺寸明确单位；
- 时间统一 ISO 8601 + UTC，UI 本地化显示；
- 设备 SourceTimestamp 与 DPS ReceivedAt 同时保留；
- 所有写请求支持 `CommandId`；
- 需要并发保护的管理实体携带 `Version` / ETag 等等价机制。

## 37.2 Problem Details

API 失败统一返回结构化错误：

```text
Type
Title
Status
Code
Detail
CorrelationId
FieldErrors?
DisabledReason?
RecoveryHint?
```

用户界面显示面向操作者的文案，工程详情保留 Code/CorrelationId。

## 37.3 Snapshot

`RuntimeSnapshot` 建议按域拆分：

```text
Header
  ServerEpoch
  SnapshotVersion
  GeneratedAt
  OperatingMode
  RuntimeState
  OperationalReady

Line
S1
  QrStationStage
  ScaleStationStage
  IdentityHandoffState
S2
PickPoints
Robots
PalletStations
PalletCycles
ActiveCommands
ActiveAlarms
DeviceHealth
HmiTerminalsSummary
ControlOwners
ActiveControlLeases
RemoteControlPolicy
```

禁止把所有历史日志塞进实时 Snapshot。

---
# 38. 生产数据库设计原则补充

## 38.1 审计字段

关键表建议统一：

```text
CreatedAtUtc
CreatedBy
UpdatedAtUtc
UpdatedBy
Version
CorrelationId?
```

Published / Completed 等不可变事实用追加事件或显式状态迁移，避免“更新覆盖历史”。

## 38.2 HMI / Control 数据建议

```text
HmiTerminal
  TerminalId PK
  Name
  TerminalType
  TrustLevel
  Enabled
  RegistrationState
  LastSeenAtUtc
  Revision

ControlLease
  LeaseId PK
  TargetControlKey
  OwnerUserId
  OwnerTerminalId
  SessionId
  Status
  LeaseVersion
  GrantedAtUtc
  LastHeartbeatAtUtc
  ExpiresAtUtc
  DisconnectPolicy
  RevokedByUserId?
  RevokeReason?

ControlLeaseEvent
  EventId PK
  LeaseId
  EventType
  UserId
  TerminalId
  TimestampUtc
  CorrelationId

RemoteControlPolicy
  PolicyId
  TargetPattern
  ActionPattern
  AllowManagedRemote
  RequiresLease
  DisconnectPolicy
  Revision
```

ControlLease 状态变化与关键审计必须具备事务/可靠消息边界，不能只保存在 SignalR 内存。

## 38.3 删除策略

- 已被生产引用的 Material/Recipe/Capability/Calibration 不物理删除；
- 采用 Disabled/Retired/Superseded；
- Audit 不能由普通管理 UI 删除；
- Trace/Alarm 的归档与保留策略由受控后台任务执行。

## 38.4 大数据隔离

以下不应无限增长在主业务表：

- 原始 TCP 帧；
- 高频 OPC UA 原始值；
- 浏览器前端调试日志；
- 全量 3D 帧状态。

Raw Frame 采用有限 ring buffer + 重要错误持久化 + 支持包导出。

---
# 39. 设计评审 Checklist

## 39.1 架构

- [ ] Vue 不含设备 SDK/Socket/OPC UA 访问。
- [ ] Server 是唯一生产事实执行者。
- [ ] Runtime 单写者不等待网络。
- [ ] 外部副作用均在事务后通过 Outbox。
- [ ] SignalR 断线可 Snapshot 重建。
- [ ] 任意 HMI 刷新/断线不影响 Server 生产状态。
- [ ] HMI 不存在 Raw WebSocket 业务旁路。
- [ ] Remote HMI 不可直连设备网。
- [ ] ControlLease/ControlOwner 为 Server 权威。
- [ ] 2D 与 3D 共用一份 PlantLayoutDefinition。
- [ ] CAD 像素坐标与生产世界坐标彻底分离。

## 39.2 数据

- [ ] Material / RecipeVersion 字段归属无重复事实。
- [ ] Published Recipe 不可原地编辑。
- [ ] PalletCycle 固定 RecipeVersion。
- [ ] 重复 ReqSeq 不重复决策/码放。
- [ ] PLC Completed 前不推进托盘。
- [ ] Ack 失败不重复 Tx B。
- [ ] Migration 有 Dry Run、Diff、Backup、Rollback。

## 39.3 安全

- [ ] 高风险操作后端权限门禁。
- [ ] HMI Endpoint 仅监听显式受信网络；无公网/非受信 LAN 暴露。
- [ ] TerminalTrust + UserPermission 双门禁。
- [ ] LocalSupervisory 专属接管权限受后端强制。
- [ ] Wi-Fi/SignalR/Session 断开时持续控制可安全收敛。
- [ ] 无默认生产密码。
- [ ] Cookie/CSRF/CSP/输出编码完成。
- [ ] 设备原始帧在 Web 中安全编码。
- [ ] Edge Kiosk 用户不是管理员。
- [ ] 软件/升级包签名。

## 39.4 运维

- [ ] Server Service Recovery 配置。
- [ ] Kiosk 自动拉起。
- [ ] Backup 可恢复演练。
- [ ] Upgrade 失败回滚。
- [ ] Crash dump / logs / support bundle 可导出。
- [ ] 8/24/72h 长稳覆盖 Server + Edge + ManagedRemote/SignalR 多终端。
- [ ] Audit 可按 User/Terminal/Target/Command/Lease 串联。

---
# 40. 参考基线与技术依据

## 40.1 项目内部基线

目标事实优先级：

1. 已签署现场 ICD/参数表（仅其冻结字段）；
2. `DPS PRD v2.2.0`；
3. `DPS SAD v2.2.0`；
4. `DPS 统一多协议设备通讯架构 v1.2.0`；
5. Coding Agent Implementation Pack；
6. 当前源码/Code Wiki（Implementation Evidence）；
7. v2.0.0/v2.0.1、v1.x、RC3 历史资料。

本 SAD 的直接结构底座是 SAD v2.0.0/v2.0.1；后续覆盖来自核心业务 v2.1.1 与通讯 v1.2.0。未被覆盖的旧架构内容继续保留，因此无需 Coding Agent 同时读取旧 SAD 才能获得完整要求。

## 40.2 技术依据

原 SAD v2.0.x 已引用的 .NET/ASP.NET Core/Vue/SQLite/OPC UA 等官方技术依据继续有效；通讯协议细节以通讯 v1.2.0 的正式技术依据为准。实现时应以锁定 SDK/包版本对应的官方文档为准，并通过依赖/SBOM/漏洞治理记录实际版本。
# 41. 最终架构结论

DPS 目标架构正式收敛为：

```text
Windows Industrial PC
│
├─ Domec.DPS.Server.exe
│  ├─ HTTPS API / SignalR / Auth / TerminalTrust
│  ├─ ControlLease / ControlOwnership / SupervisoryAuthority
│  ├─ Application / Domain
│  ├─ Production Runtime / Single Writer / Recovery
│  ├─ Communication Runtime
│  │  ├─ DeviceRuntime × N
│  │  ├─ ConnectionRuntime × M
│  │  ├─ Binding Compiler / Active Runtime Graph
│  │  └─ Protocol Drivers
│  ├─ SQLite WAL / Identity
│  └─ Static Vue Assets
│
├─ Edge Kiosk · LocalSupervisory
├─ ManagedRemote HMI (Tablet/Browser via trusted HMI LAN)
├─ KioskLauncher
└─ Updater
```

生产事实主链：

```text
PLC/Device Evidence
→ Communication Runtime
→ DeviceState/I/O Result
→ Application Workflow
→ Production Runtime Single Writer
→ SQLite Commit
→ Outbox/SignalR Projection
```

禁止反向路径：

```text
Vue → Device SDK
Driver → PalletCount++
DeviceStateStore → Completed Business Fact
Timeout → assume Failed
Restart → blind retry side-effect command
```

现有仓库应增量收敛到该架构，不重建平行框架。所有 Coding Agent 实现必须以本 SAD + PRD v2.2.0 + Communication v1.2.0 为最新目标事实源。

# 42. 版本继承与覆盖矩阵（Coding Agent）

本 SAD 采用“历史架构有效信息无损继承 + 已批准新架构定向覆盖”的策略。

v2.2.0 在 v2.1.1 目标架构上新增多终端 HMI/远程控制控制面；v2.0.0/v2.0.1 与核心业务 v2.1.1 的未冲突内容继续有效。

| 来源 | 处理 | 当前目标架构 |
| --- | --- | --- |
| SAD v2.0.0 | 完整底座 | ASP.NET Core Windows Service、Vue/Edge、SQLite WAL、Single Writer、REST/SignalR、2D/3D、Security、Updater、测试/交付等保留 |
| SAD v2.0.1 | S1 增量修订 | 二维码工位/称重工位物理拆分、PLC 到位驱动采集、跨工位身份交接/恢复语义保留 |
| 核心业务正式版 v2.1.1 | 业务架构覆盖 | PickTask/PlaceTask、HeldByRobot、Replan、PalletStation/PalletCycle、S2 Barcode、Robot 固定服务域、控制命令/恢复 |
| PRD/SAD v2.2.0 | 多终端 HMI 正式覆盖 | LocalSupervisory、ManagedRemote、TerminalTrust、ControlLease、DisconnectPolicy、ForceTakeover、全量审计 |
| 通讯架构正式版 v1.2.0 | **通讯子系统覆盖** | `DeviceRuntime → ConnectionRuntime → ProtocolDriver`、共享 PLC Session、Binding Compiler、Sync/Async、ReadMode、Error Mapping、ActiveRuntimeGraphSnapshot |
| Code Wiki / 当前源码 | Current Evidence | 作为增量收敛起点；保留已正确实现代码，缺口按最新目标架构重构/补齐，不重新搭平行框架 |

若本 SAD 与历史 SAD 发生冲突，以本 SAD 为准；若通讯子系统细节与本 SAD 摘要发生冲突，以通讯架构 v1.2.0 的更具体条款为准，但不得改变 PRD v2.2.0 的业务语义。

---

**End of Document**
