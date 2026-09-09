---
documentId: DPS-SAD
title: DPS 系统架构设计
version: 2.2.0
status: Active
canonical: true
documentType: architecture-overview
---

# DPS 系统架构设计

## 一页系统上下文

```mermaid
flowchart LR
    设备[PLC、相机、称重与机器人] --> 通讯[设备通讯 Runtime]
    通讯 --> 服务端[生产 Runtime<br/>Domec.DPS.Server]
    服务端 --> 数据库[(生产与身份数据库)]
    本地主控[本地主控 HMI] --> 接口[HTTP Command / Query]
    远程终端[受管远程 HMI] --> 接口
    接口 --> 服务端
    服务端 --> 实时[SignalR Realtime]
    实时 --> 本地主控
    实时 --> 远程终端
```

| 中文业务概念 | Code / API 映射 | 架构含义 |
|---|---|---|
| 生产运行时 | `Domec.DPS.Server` | 唯一生产进程与业务事实所有者 |
| 命令运行时 | `Command Runtime` | 排队、执行并追踪副作用命令 |
| 查询投影 | `Query Projection` | 从生产事实形成的只读视图 |
| 实时投影 | `SignalR Realtime` | 可丢弃并通过快照重建的 HMI 视图 |
| 单一写入者 | `Single Writer` | 串行提交生产业务事实 |
| 设备运行时 | `DeviceRuntime` | 稳定设备语义与业务能力边界 |
| 连接运行时 | `ConnectionRuntime` | 物理连接、重连、调度与公共故障域 |
| 控制租约 | `ControlLease` | 持续人工控制的排他所有权 |

DPS 部署为 Windows 工业一体机上的单服务端 Runtime。Vue HMI 既可运行于本机 Edge Kiosk，也可运行于受管远程终端；所有终端均为 Client，不拥有生产事实。

## 架构边界与依赖

```mermaid
flowchart TB
    HMI[Vue HMI] --> Contracts[HTTP / SignalR Contract]
    Contracts --> Application[Application]
    Application --> Domain[Domain]
    Application --> Runtime[Command / Query Runtime]
    Runtime --> Persistence[Persistence]
    Runtime --> Communication[Device Communication]
    Communication --> Field[PLC / Camera / Scale / Robot]
    Identity[Identity] --> Contracts
    Safety[Safety PLC 与硬接线安全] -. 独立边界 .-> Field
```

| 边界 | 必须满足 | 禁止 |
|---|---|---|
| `Domain` | 只表达业务状态与规则 | 依赖 Framework、Persistence、Identity 或 Driver |
| HMI | 通过版本化 Contract 提交命令和查询 | 直连 PLC、SQLite、SignalR connection 或散落 endpoint |
| 生产事实 | 由后端 Runtime 与 Single Writer 管理 | 以前端缓存或设备瞬时值覆盖 |
| 设备通讯 | 映射稳定设备能力到工业协议 | 承担配方、路由或码垛业务决策 |
| 安全 | PLC、Safety PLC、机器人控制器负责机械安全 | DPS 代替急停、互锁或 Hard Real-time |

依赖方向由外向内收敛到 `Domain`。应用层可以编排业务与端口，但不得让协议地址、数据库实现或 UI 状态渗入领域模型。

## 核心组件关系

```mermaid
flowchart LR
    Api[API 与 SignalR Hub] --> Auth[Authentication / Authorization]
    Auth --> Terminal[Terminal Trust]
    Terminal --> Commands[Command Runtime]
    Commands --> Writer[Single Writer]
    Writer --> Domain[Domain Model]
    Writer --> ProdDb[(production.db)]
    Commands --> Outbox[Outbox]
    Outbox --> Devices[DeviceRuntime]
    Devices --> Connections[ConnectionRuntime]
    Connections --> Drivers[OPC UA / Modbus TCP / Custom TCP]
    Queries[Query Service] --> ProdDb
    Identity[Identity Service] --> IdentityDb[(identity.db)]
    Writer --> Realtime[Realtime Projection]
```

| 组件 | 事实或责任 | 关键约束 |
|---|---|---|
| `Domec.DPS.Server` | 托管 API、Runtime、后台任务与静态 HMI | Production 只发布一个服务端入口 |
| `Single Writer` | 推进批次、容器流（ContainerFlow）、任务、托盘（含20工位基线）与恢复状态 | 不等待设备网络 I/O |
| `Outbox/Inbox` | 可靠交付与外部事件去重 | 与业务提交保持可恢复关联 |
| `Query Service` | 构建查询结果 | 不产生副作用 |
| `Realtime Projection` | 推送快照后的增量事件 | 不作为事实源 |
| `DeviceRuntime` | 提供稳定 Read/Write/Observe/Invoke 语义；在 PLC 驱动层封装命令请求/回复电平握手、参数镜像回读防呆校验及 15 种底层错误码映射，维持 DPS 内部通用任务契约；维护 1Hz 上位机心跳看门狗 | 不暴露协议细节给 Application |
| `ConnectionRuntime` | 管理连接、Epoch、调度和背压 | 共享连接即共享故障域 |

## Command、Query 与 Realtime 数据流

```mermaid
sequenceDiagram
    participant H as HMI
    participant A as HTTP API
    participant C as Command Runtime
    participant W as Single Writer
    participant D as Device Runtime
    participant R as SignalR
    H->>A: 提交 Command + Idempotency Key
    A->>C: 校验身份、终端与权限
    C-->>H: 202 + CommandId
    C->>W: 提交业务意图
    W->>D: 通过 Outbox 派发副作用
    D-->>W: Accepted / Done / Failed / Unknown
    W->>R: 发布带 streamSeq 的投影
    R-->>H: Realtime 增量
    H->>A: Query / Snapshot
    A-->>H: 当前事实投影
```

| 数据通道 | 语义 | 失败处理 |
|---|---|---|
| Command | 接受业务意图；HTTP `202` 只表示已接收 | 通过 `CommandId` 查询最终状态 |
| Query | 读取后端事实投影 | 超时可安全重试 |
| Realtime | 低延迟通知变化 | 断线、序列缺口或 Epoch 变化后重新 Bootstrap/Snapshot |
| Device I/O | 设备请求与观察 | Dispatch 后取消或超时可能进入 `Unknown` 与 Reconcile |

所有副作用必须经过 Command Contract。SignalR 只推送投影，不新增业务 Raw WebSocket API，也不允许前端把本地 optimistic state 当作机械完成。

## Runtime 状态与恢复

```mermaid
stateDiagram-v2
    [*] --> 启动中
    启动中 --> 可运行: 配置、数据库与接口合同通过
    启动中 --> 阻断: TBC 或环境门禁失败
    可运行 --> 降级: 设备或投影局部异常
    可运行 --> 对账中: 结果 Unknown 或重启恢复
    降级 --> 对账中: 请求恢复
    对账中 --> 可运行: 事实一致
    对账中 --> 阻断: 无法安全判定
    阻断 --> 启动中: 配置或环境修复
```

| 状态 | 允许行为 | 退出条件 |
|---|---|---|
| 启动中 | 加载不可变 Runtime 图、Migration、快照与设备合同 | 全部门禁明确 |
| 可运行 | 接受符合模式、权限与设备就绪条件的命令 | 故障、停机或未知结果 |
| 降级 | 只开放不扩大风险的查询和恢复入口 | 故障清除并完成校验 |
| 对账中 | 比对数据库、PLC 与设备可观察事实 | 得到唯一安全结论 |
| 阻断 | Fail-closed；保留诊断 | TBC、配置或环境问题关闭 |

恢复顺序为“停止扩大副作用 → 保留证据 → 读取现场事实 → 对账 → 明确继续、取消或人工处置”。不得用重试次数耗尽代替业务结论。

## Persistence、Device 与 Security 设计

| 领域 | 设计 | 不变量 |
|---|---|---|
| Persistence | SQLite WAL、短事务、Single Writer | 生产写入串行；Migration 可验证且可恢复 |
| Identity | 独立 `identity.db` | 用户身份与生产事实生命周期解耦 |
| Device | `DeviceRuntime` + `ConnectionRuntime` + Driver | 写成功不等于动作完成；`Unknown` 是正式状态 |
| Security | User Authorization + Terminal Trust + Control Lease | Remote 控制只允许受管终端；持续动作必须 Dead-man |
| Audit | 统一记录 User、Terminal、Target、Command、Lease 与设备 Evidence | 不保存现场秘密到 Git |

当前 LAN HTTP 是已登记的工程偏离 `SEC-RISK-001`。系统不得把该偏离描述成已满足 Web Security P0；Production Release 必须由 TBC 门禁给出真实状态。

Production build 不得包含 Simulator、演示凭据、CDN、Service Worker 或现场秘密。设备 NodeId、地址、错误码、序列位宽、超时与机械参数未冻结时保持 `Unknown`、`Unconfigured` 或 `TODO_SITE_CONFIRMATION`。

## 部署与发布

```mermaid
flowchart LR
    Source[源码与 Contract] --> Build[Build profile]
    Build --> Full[Full profile]
    Full --> TBC[TBC 与 Security Gate]
    TBC -->|通过| Package[确定性 Package]
    TBC -->|未关闭| Blocked[BLOCKED_TBC / BLOCKED_ENVIRONMENT]
    Package --> Service[Windows Service]
    Service --> HMI[同源 Vue 静态资源]
```

| 门禁 | 覆盖 | 结论 |
|---|---|---|
| Build | locked restore、0-warning backend、frontend typecheck/build | 工程可构建 |
| Full | Build、自动化测试、文档、Contract、Architecture、Migration、Simulator | Engineering Smoke 可判定 |
| Release | Full、Production TBC、SBOM、漏洞与许可证、确定性包 | 只有真实门禁通过才可发布 |

部署采用单机单服务端基线。Vue 静态资源与 Server 同源同包并共享 `ReleaseId`；`InstallRoot/current` 是当前程序根，DataRoot、现场配置、Trust Anchor 与 Recovery Backup 位于其外。

离线 Updater 在 DataRoot/InstallRoot 双锁和任务排空后执行 signed package 双重复验、pre-upgrade 双库+配置备份、durable Journal、同卷目录切换与显式 Migration。失败或硬中断恢复旧程序、旧 Schema 数据和配置；启动后仍必须完成健康检查和 PLC/设备对账。

## 失效模式（Failure Mode）

| 失效模式 | 必须响应 | 禁止响应 |
|---|---|---|
| HTTP 已接受但设备未完成 | 命令保持可查询并等待最终 Evidence | 把 `202` 显示为机械完成 |
| SignalR 断线或 `streamSeq` 缺口 | 丢弃局部推断并重新 Bootstrap/Snapshot | 仅续接旧前端缓存 |
| `serverEpoch` 变化 | 清空旧增量基线 | 合并两个 Runtime 世代的事件 |
| 设备超时或取消发生在 Dispatch 后 | 标记 `Unknown` 并进入 Reconcile | 自动假定失败并重复副作用 |
| SQLite 写入失败 | 停止推进事实并保留诊断 | 仅在 HMI 修补状态 |
| PLC Contract 版本不兼容 | `OperationalReady=false` | 猜测字段或错误码含义 |
| ControlLease 心跳丢失 | 按冻结策略安全收敛持续动作 | 让远程动作无限持续 |
| Production TBC 未关闭 | 返回 `BLOCKED_TBC` | 以示例值发布 |

## 架构门禁（Architecture Gate）

| 决策 ID | 目标架构决策 |
|---|---|
| ADR-001 | Vue 3 + TypeScript 作为统一 HMI；Edge Kiosk 为 LocalSupervisory，受管平板/浏览器为 ManagedRemote |
| ADR-002 | `Domec.DPS.Server.exe` 作为唯一生产 Windows Service Runtime |
| ADR-003 | 首版单 Server 进程，不采用微服务 |
| ADR-004 | Vue 静态资源与 Server 同源同包、`ReleaseId` 一致 |
| ADR-005 | REST 提交查询/命令，SignalR 只推送投影 |
| ADR-006 | SQLite WAL + Single Writer + 短事务 |
| ADR-007 | 设备 I/O 与业务状态提交分离，Single Writer 不等待网络 |
| ADR-008 | 2D P0，3D 可选、延迟加载、可关闭 |
| ADR-009 | 不启用 PWA Service Worker 缓存生产 HMI |
| ADR-010 | Kestrel 支持本机 loopback 与显式配置的受信 HMI LAN HTTPS；禁止无控制暴露到非受信网络或公网 |
| ADR-011 | 前后端依赖本地打包并做供应链与版本治理 |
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

Architecture Gate 要求相应测试证明依赖方向、Single Writer、Contract 兼容、Migration、恢复语义与 Production 构建隔离。决策背景与替代方案由 [ADR 索引](../adr/README.md) 提供。

## Code/API Mapping

| 中文概念 | Code / API | 事实源 |
|---|---|---|
| 命令提交 | `POST /api/v1/commands/*` | Contract Schema 与 Contract Test |
| 命令状态 | `CommandId` / `CommandStatus` | Command Contract |
| 查询与快照 | `GET /api/v1/*` | Query Contract |
| 实时投影 | `/hubs/dps`、`streamSeq`、`serverEpoch` | Realtime Contract |
| 生产数据库 | `production.db` | Migration 与 Persistence Test |
| 身份数据库 | `identity.db` | Identity Migration |
| 设备图快照 | `ActiveRuntimeGraphSnapshot` | Device Communication Contract |
| 未决现场事实 | `contracts/tbc-register.json` | [TBC Register](../../contracts/tbc-register.json) |
| 需求追踪 | `contracts/traceability.json` | [Traceability](../../contracts/traceability.json) |

详细业务流程见 [核心业务架构](core-business.md)，设备接入见 [设备通讯架构](device-communication.md)，产品验收见 [产品需求](../product/prd.md)。
