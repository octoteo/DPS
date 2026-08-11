# DPS · 多麦智能码垛系统

## 系统架构设计文档（SAD）—— ASP.NET Core + Vue 生产级架构

**文档版本：** v2.0.0-DRAFT  
**文档状态：** 全新技术架构评审稿 · 技术栈冻结候选  
**需求基线：** DPS PRD v1.3.0-DRAFT（2026-08-08）  
**历史架构参考：** DPS SAD v1.1（WPF 基线，已作为历史参考）  
**原型参考：** DPS V2.7.0-RC3（2026-08-09）  
**新技术路线：** Windows · .NET 10 · ASP.NET Core · Vue 3 · TypeScript · Vite · SQLite WAL  
**现场通信：** PLC：OPC UA；CAM-01 / CAM-02 / SCALE-01：TCP  
**目标终端：** Windows 工业一体机，本地离线运行，Microsoft Edge Kiosk 作为 HMI 容器；新部署优先 Windows 11 x64，工业长期维护场景优先评估 Windows 11 IoT Enterprise LTSC 2024  
**编制日期：** 2026-08-10  
**责任组织：** Domec Industrial / 多麦智能制造

> **重要变更声明**：PRD v1.3.0 第 27 章仍写明“.NET 10 WPF”。本 SAD 基于已重新确认的技术路线，将正式 HMI 技术实现调整为 **ASP.NET Core + Vue 3**。该调整只改变软件实现架构，不改变 PRD 已冻结的业务职责、安全边界、S1/S2/最终抓取点语义、Material/RecipeVersion/ProductionPallet 模型和验收原则。正式冻结前，应通过变更控制将 PRD 中所有 WPF 专属措辞同步更新为 Web HMI 等价约束。

> **现场事实门禁**：未确认的 NodeId、IP、Port、厂家命令、TCP 帧格式、称重稳定语义、机械绝对能力、机器人服务工位、安全参数、坐标转换和节拍预算必须保持 `TBC` / `TODO_SITE_CONFIRMATION`，本 SAD 不以演示值代替现场签字事实。

---

# 文档控制

| 项目 | 内容 |
| --- | --- |
| 产品 | DPS · Domec Palletizing System · 多麦智能码垛系统 |
| 文档用途 | 架构冻结、详细设计输入、开发拆分、代码评审、测试设计、FAT/SAT、交付与运维 |
| 架构级别 | 生产级系统架构设计（System Architecture Design） |
| 主要读者 | 产品、架构、后端、前端、测试、PLC、机械、交付、售后、客户技术团队 |
| 技术栈 | .NET 10 / ASP.NET Core / Vue 3 / TypeScript / Vite / SQLite WAL / SignalR |
| UI 运行方式 | Edge Kiosk，本地访问 DPS Server；不依赖互联网 |
| 运行模式 | 仅 Automatic / Manual；Paused、Recovery、Faulted、Maintenance 是运行状态而非第三种模式 |
| 安全边界 | DPS 不替代 PLC / 安全 PLC / 硬接线安全回路 |
| 远程访问 | 首版默认关闭；Kestrel 默认仅绑定 Loopback |
| 3D | 可选、延迟加载、可完全关闭；2D 为 P0 生产视图 |

## 文档标记

- **【需求基线】**：直接继承 PRD v1.3.0 已确认语义。
- **【新架构决策】**：本次 ASP.NET Core + Vue 技术路线下新增的实现决策。
- **【工程建议】**：建议值，需目标机或现场验证后才能变成正式验收阈值。
- **【待确认】**：必须由设备、PLC、机械、工艺或客户现场签字冻结。

## 修订记录

| 版本 | 日期 | 状态 | 说明 |
| --- | --- | --- | --- |
| SAD v1.1 | 2026-08-04 | 历史基线 | .NET 10 WPF + DWF 的系统架构。 |
| SAD v2.0.0-DRAFT | 2026-08-10 | 本稿 | 在保持 PRD v1.3.0 业务基线的前提下，完整重构为 ASP.NET Core + Vue 工业 Web HMI 架构。 |

---

# 1. 执行摘要

DPS 是运行在 Windows 工业一体机上的上层码垛 WCS/HMI。它负责 Material 主数据、版本化码垛配方、运行托盘、S1 称重扫码质量分流、S2 上下层物流分流、最终抓取点托盘选择与 XYZR 计算、PLC 业务握手、CAM/SCALE TCP 集成、报警、追溯、权限、诊断、恢复、备份和升级；实时运动、安全互锁和安全额定功能继续由 PLC、机器人控制器、安全 PLC 与硬接线安全系统负责。

本架构采用“**后台运行时与浏览器 HMI 解耦**”的原则：

- `Domec.DPS.Server.exe` 以 Windows Service 运行，是 DPS 的真正生产运行时与唯一业务事实执行者；
- Vue 3 只负责 HMI 显示和用户输入，不直接操作 OPC UA、TCP、SQLite，也不决定生产完成事实；
- Microsoft Edge Kiosk 只承载本地 HMI；Edge 崩溃、刷新或重启不会直接终止后台 OPC UA/TCP 会话与生产状态机；
- Vue 构建产物作为静态文件随 `Domec.DPS.Server` 同一发布包部署，目标工控机不安装 Node.js，也不依赖 CDN 或互联网；
- REST API 用于查询和命令提交，SignalR 用于服务器到 HMI 的实时状态推送；
- 生产状态采用单写者运行时协调器、SQLite WAL、Inbox/Outbox、幂等序列和启动对账，确保重复请求、断线、强杀和 ACK 失败不造成重复分流、重复码放或重复计产。

## 1.1 最终推荐部署形态

```mermaid
flowchart TB
  subgraph WIN[Windows 工业一体机]
    SVC[Domec.DPS.Server.exe\nWindows Service\nASP.NET Core + Runtime]
    EDGE[Microsoft Edge\nKiosk 全屏 HMI]
    KIOSK[Domec.DPS.KioskLauncher.exe\n等待服务健康 / 拉起与恢复 Edge]
    UPD[Domec.DPS.Updater.exe\n签名升级 / 迁移 / 回滚]
    DB[(SQLite WAL\ndps.db)]
    DATA[ProgramData\nConfig / Logs / Backup / Cert / Dump]

    KIOSK --> EDGE
    EDGE <-->|HTTPS Loopback\nREST + SignalR| SVC
    SVC <--> DB
    SVC <--> DATA
    UPD --> SVC
    UPD --> DB
  end

  SVC <-->|OPC UA| PLC[PLC / OPC UA Server]
  SVC <-->|TCP| CAM1[CAM-01]
  SVC <-->|TCP| CAM2[CAM-02]
  SVC <-->|TCP| SCALE[SCALE-01]
  PLC --> ROBOT[Robot1 / Robot2\n运动执行]
  SAFE[安全 PLC / 安全回路] --> PLC
  SAFE --> ROBOT
```

## 1.2 架构核心结论

| 决策 | 结论 |
| --- | --- |
| 主 HMI | Vue 3 + TypeScript，运行在 Edge Kiosk |
| 后台宿主 | .NET 10 ASP.NET Core Windows Service，不使用 IIS |
| 业务真值 | ASP.NET Core 后端 Runtime + SQLite 已提交事实 + PLC 权威物理状态 |
| 前端状态 | 只读投影与交互状态，不是生产事实 |
| 后台任务 | `BackgroundService` / `IHostedService` 管理 OPC UA、TCP、Outbox、恢复与维护任务 |
| 前后端通信 | 同源 REST API + SignalR；控制命令不使用前端直接设备调用 |
| 数据库 | SQLite WAL；生产事实单写者；读模型并发查询 |
| 2D | SVG/Canvas，沿用 RC3 的 1973×532 CAD 平面参考坐标模型 |
| 3D | Three.js，可选、延迟加载、本地打包、失败回退到 2D |
| 外部网络 | 首版运行不依赖互联网；所有前端依赖打包进发布物 |
| 远程 HMI | 首版默认关闭；未来可在安全评审后开放独立配置 |

---

# 2. 架构变更范围与基线继承

## 2.1 保持不变的业务基线

以下来自 PRD v1.3.0 的业务结论保持不变：

1. Material 是统一物料主数据；成品与包装纸箱均是独立物料。
2. 包装物料维护 L/W/H；`RecipeVersion.NominalPackedUnitWeight` 表示装箱后的完整包装单元标称重量。
3. `ProductionPallet` 绑定不可变 `Published RecipeVersion`，固定工位 `PalletStation` 不永久绑定物料或配方。
4. S1 仅负责质量分流：`CONTINUE / NG`。
5. S2 仅负责物流域分流：`UPPER / LOWER`，不得提前选最终托盘、Layer、BoxIndex、XYZR。
6. `UPPER → Pick Point 1 → Robot1`；`LOWER → Pick Point 2 → Robot2`。
7. 最终托盘、层、箱位、XYZR 只在最终抓取点到箱后计算。
8. PLC 是物理执行权威；“网络写成功”不等于 PLC 接受，更不等于机械动作完成。
9. Unknown / ReconciliationRequired 是正式状态，不通过猜测补齐完成事实。
10. 2D 是默认生产视图；3D 不进入 P0 闭环。

## 2.2 被本 SAD 显式替换的实现约束

| PRD / 历史 SAD 旧约束 | 新架构等价约束 |
| --- | --- |
| WPF View 不访问 Socket / OPC UA / DB | Vue Component 不访问设备协议；只调用同源 API/SignalR |
| ViewModel 不决定生产事实 | Pinia Store / Composable 不决定生产事实 |
| UI 线程不得轮询设备 | Browser Main Thread 不轮询设备原始点位；状态由服务器聚合推送 |
| PerMonitorV2 / XAML DPI | Windows 100/125/150% DPI + Edge Kiosk + CSS 响应式实机验证 |
| WPF DataGrid 虚拟化 | Web 表格虚拟滚动 + 后端分页 |
| WPF 3D 独立模块 | Vue Three.js 动态模块，独立 Chunk，失败不影响 2D |
| DWF WPF 组合根 | ASP.NET Core Composition Root + Vue App Shell |
| WPF 主进程内 HostedService | ASP.NET Core Windows Service 内 HostedService，浏览器独立进程 |

## 2.3 DWF 处理原则

历史 SAD 中 DWF 是 WPF 平台依赖。新架构下：

- WPF Shell、XAML 控件、WPF 导航与 WPF ViewModel 基础设施不再作为 DPS 生产依赖；
- 如果 DWF 中存在纯 .NET、无 WPF 引用的认证、升级、配置或诊断能力，可经依赖审计后提取为普通 Class Library 复用；
- 不允许为了“复用 DWF”而让 ASP.NET Core Server 反向引用 WPF 程序集；
- DWF 复用与否不改变本 SAD 的依赖方向和运行模型。

---

# 3. 架构驱动与质量属性

## 3.1 关键驱动

| 驱动 | 架构响应 |
| --- | --- |
| Windows 低成本工业一体机 | 单机部署、Loopback HMI、SQLite、服务化后台、无云依赖 |
| 团队希望避免重新学习完整 XAML/WPF 体系 | Vue 3 / TypeScript 作为主 HMI 技术栈 |
| S1/S2/码垛必须可恢复、不可重复 | 单写者 Runtime + 序列幂等 + SQLite WAL + Inbox/Outbox + 对账 |
| CAM/SCALE 长连接 | 后台长生命周期 HostedService 单一拥有连接 |
| HMI 需 100–250 ms 可见状态刷新 | 服务器聚合状态，SignalR 只推送必要差量/快照 |
| 浏览器刷新不能破坏生产 | 浏览器不是业务事实源；后台状态机独立运行 |
| 现场不能依赖互联网 | 所有 Vue/Three.js/字体/图标等静态资产本地打包 |
| 设备参数仍大量 TBC | LogicalPoint / DeviceProfile 配置化，不把演示值写死 |
| 升级失败必须回滚 | 前后端同包、不可变 Release、数据库备份、外部 Updater、健康门禁 |

## 3.2 P0 质量属性

- **可靠性**：重复 `ReqSeq`、`done_seq`、浏览器刷新、SignalR 断开、服务重启均不能造成业务重复提交。
- **可恢复性**：服务启动必须读取 SQLite 未完成事务，与 PLC/设备权威状态对账后才能允许新自动命令。
- **性能**：必要设备数据齐全后，业务计算 + 事务 + PLC 响应目标 P95 ≤ 200 ms，最终以 HIL/FAT 为准。
- **HMI 响应**：2D 可见状态 100–250 ms 级，普通本地交互反馈目标 ≤ 100 ms。
- **安全**：所有高风险操作必须后端再次授权、校验模式/互锁/质量并审计，不能只靠按钮隐藏。
- **可诊断性**：S1、S2、Pick、Robot、OPC UA、TCP、数据库、认证、升级均可通过 CorrelationId/CommandId/序列关联。
- **稳定性**：目标机完成 8/24/72 小时分阶段长稳，重点验证 Server 与 Edge 两个进程的内存、句柄、WebSocket、日志和 GPU 行为。

---

# 4. 架构决策记录（ADR Summary）

| ADR | 决策 | 主要理由 | 代价 / 风险 |
| --- | --- | --- | --- |
| ADR-001 | 主 HMI 采用 Vue 3，不采用 WPF | 团队 Web 能力、原型连续性、2D/3D 生态、未来多终端能力 | 引入浏览器运行时与 WebSocket 状态管理 |
| ADR-002 | DPS Server 以 Windows Service 运行 | UI 崩溃不应中断设备通信/业务状态机 | 需要服务安装、账户、ACL、恢复策略 |
| ADR-003 | 首版后端采用单 Server 进程而非微服务 | 工业单机更需要简单故障模型和本地事务 | 单 Server 崩溃会同时影响 API 与 Runtime，但可由 SCM 重启与对账恢复 |
| ADR-004 | Vue 与 Server 同源部署 | 无 CORS、版本一致、部署简单、离线可靠 | 前端不能独立发布，必须与 Server 同版本交付 |
| ADR-005 | REST 提交命令，SignalR 只做实时推送 | 命令审计、幂等、错误语义和测试更清晰 | 需要命令回执 + 实时状态两段模型 |
| ADR-006 | SQLite WAL + 单写者生产协调器 | 简化并发、保证跨实体事务和断电恢复 | 写入必须短事务；禁止后台大事务阻塞 Runtime |
| ADR-007 | 设备 I/O 与生产状态机分离 | 单写者不能等待网络；I/O 需并发 | 需要明确消息关联、新鲜度与超时机制 |
| ADR-008 | 2D SVG 为主，3D 延迟加载 | 2D 是 P0；原型已有 CAD 同源模型 | 需控制浏览器 GPU/内存；3D 不可成为事实源 |
| ADR-009 | 不启用 PWA Service Worker | 本地 Server 永远可用，不需要离线缓存；避免升级后旧前端缓存 | 不能依赖 Service Worker 做缓存/离线 |
| ADR-010 | 首版 Kestrel 仅绑定 Loopback | 减少攻击面，避免把工控 HMI 自动变成局域网 Web 服务 | 远程访问需未来单独安全设计 |
| ADR-011 | 前后端依赖全部本地打包 | 现场断网仍运行，供应链可审计 | 发布包略大，需要锁文件/SBOM/漏洞治理 |
| ADR-012 | 原型只作为交互与空间基线，不直接当生产源码 | RC3 是单文件浏览器原型、内存状态，不能承载生产事实 | 需要系统化重写而非复制粘贴 |

---

# 5. 系统上下文与责任边界

```mermaid
flowchart LR
  USER[操作员 / 工程师 / 管理员] --> HMI[Vue HMI\nEdge Kiosk]
  HMI <-->|Loopback HTTPS\nREST + SignalR| DPS[DPS Server\n业务控制 / WCS / HMI Backend]

  DPS <-->|OPC UA| PLC[PLC\n物理执行权威 / 普通互锁]
  DPS <-->|TCP| CAM1[CAM-01]
  DPS <-->|TCP| CAM2[CAM-02]
  DPS <-->|TCP| SCALE[SCALE-01]

  PLC --> R1[Robot1]
  PLC --> R2[Robot2]
  PLC --> LINE[输送 / 提升 / NG 机构]

  SAFE[安全 PLC / 硬接线安全回路] --> PLC
  SAFE --> R1
  SAFE --> R2
```

## 5.1 责任矩阵

| 能力 | DPS Server | Vue HMI | PLC / Robot / Safety |
| --- | --- | --- | --- |
| S1 到位事实 | 订阅、建事务 | 显示 | PLC 权威上报 |
| CAM/SCALE 读取 | 主动通信、解析、质量管理 | 显示诊断 | 设备提供原始数据 |
| S1 CONTINUE/NG | 业务判定 | 显示原因 | PLC 执行物理分流 |
| S2 UPPER/LOWER | 业务判定 | 显示原因 | PLC 执行提升/分流 |
| 最终托盘选择 | 负责 | 展示 | 提供设备状态 |
| Layer/BoxIndex/XYZR | 负责计算 | 2D/3D 展示 | PLC/机器人运动执行 |
| 完成事实 | 依据 PLC Completion 提交业务事务 | 展示 | PLC/机器人权威 |
| 急停/安全门/光栅 | 只读、命令前置门禁 | 高优先显示 | 安全系统最终权威 |
| 用户权限 | 后端最终授权 | 控制可见性与 disabledReason | 不替代 PLC 互锁 |
| 数据持久化 | 负责 | 不直接访问 | 不负责 DPS DB |

## 5.2 事实来源层级

```mermaid
flowchart TB
  PHYS[物理动作与安全状态\nPLC / Robot / Safety Authority]
  DATA[DPS 已提交业务事实\nSQLite]
  RUNTIME[DPS Runtime 内存状态\n可重建投影]
  WEB[Vue / Pinia 状态\n显示与交互缓存]

  PHYS -->|对账 / 完成证据| DATA
  DATA -->|启动重建| RUNTIME
  RUNTIME -->|Snapshot / Delta| WEB
  WEB -.不得反向成为事实源.-> DATA
```

---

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

# 7. 逻辑组件架构与依赖方向

```mermaid
flowchart TB
  WEB[Vue WebUI\nTypeScript / Pinia / Router] --> API[ASP.NET Core API / SignalR]
  API --> APP[DPS.Application\nUse Cases / Command Pipeline]
  API --> READ[DPS.ReadModel\nQueries / Snapshots]
  APP --> DOM[DPS.Domain\nAggregates / Policies / State Machines]
  RUNTIME[DPS.Runtime\nSingle Writer Coordinator] --> APP
  RUNTIME --> DOM

  INF[DPS.Infrastructure] -.implements.-> PORTS[DPS.Application Ports]
  PERSIST[DPS.Persistence.Sqlite] -.implements.-> PORTS
  OPC[DPS.Communication.OpcUa] -.implements.-> PORTS
  TCP[DPS.Communication.Tcp] -.implements.-> PORTS
  SIM[DPS.Simulation] -.implements.-> PORTS

  SERVER[DPS.Server\nComposition Root] --> API
  SERVER --> RUNTIME
  SERVER --> INF
  SERVER --> PERSIST
  SERVER --> OPC
  SERVER --> TCP
  SERVER --> SIM
```

## 7.1 推荐解决方案结构

```text
DPS/
├─ src/
│  ├─ Domec.DPS.Domain/
│  ├─ Domec.DPS.Application/
│  ├─ Domec.DPS.Runtime/
│  ├─ Domec.DPS.Contracts/
│  ├─ Domec.DPS.Persistence.Sqlite/
│  ├─ Domec.DPS.Communication.OpcUa/
│  ├─ Domec.DPS.Communication.Tcp/
│  ├─ Domec.DPS.Infrastructure/
│  ├─ Domec.DPS.Server/
│  ├─ Domec.DPS.Updater/
│  └─ Domec.DPS.KioskLauncher/
├─ web/
│  └─ domec-dps-web/
│     ├─ src/
│     ├─ public/
│     ├─ package.json
│     └─ vite.config.ts
├─ tests/
│  ├─ Domec.DPS.Domain.Tests/
│  ├─ Domec.DPS.Application.Tests/
│  ├─ Domec.DPS.Runtime.Tests/
│  ├─ Domec.DPS.Persistence.Tests/
│  ├─ Domec.DPS.Contract.Tests/
│  ├─ Domec.DPS.Api.Tests/
│  └─ web-e2e/
├─ simulation/
│  ├─ opcua/
│  ├─ tcp-frames/
│  └─ scenarios/
└─ docs/
   ├─ sad/
   ├─ icd/
   ├─ adr/
   └─ fat-sat/
```

## 7.2 依赖约束

- Domain 不引用 ASP.NET Core、EF/SQLite、OPC UA SDK、TCP SDK、Vue 或 Windows UI。
- Application 只依赖 Domain 与抽象 Ports。
- Runtime 只编排 Application/Domain，不直接把 OPC UA SDK 类型传进领域层。
- Infrastructure/Communication/Persistence 实现 Ports。
- Server 是唯一 Composition Root，可引用全部实现项目。
- Vue 只通过 HTTP/SignalR Contract 与 Server 交互。
- 厂家 SDK 必须被适配器隔离，不能污染 Domain/Application。

---

# 8. Runtime 并发模型与单写者设计

## 8.1 核心原则

生产状态采用“**I/O 并发 + 状态提交串行**”：

- OPC UA Subscription、TCP Read/Receive、定时器、API 命令可以并发产生消息；
- 设备网络操作不得占用单写者线程等待；
- 所有改变生产事实的消息进入一个有界 Runtime Channel；
- `ProductionCoordinator` 按顺序处理短事务；
- 事务提交后才发布 UI 投影和外部 Outbox；
- 任何耗时设备操作通过“命令意图 → I/O Worker → 结果消息”两段完成。

```mermaid
flowchart LR
  OPC[OPC UA Worker] --> Q[Bounded Runtime Channel]
  CAM[Camera Workers] --> Q
  SCALE[Scale Worker] --> Q
  API[API Command Endpoint] --> Q
  TIMER[Timers] --> Q

  Q --> COORD[ProductionCoordinator\nSingle Writer]
  COORD --> DB[(SQLite Transaction)]
  COORD --> OUT[Outbox]
  COORD --> PROJ[Read Model / Snapshot]

  OUT --> DEV[Device Dispatchers]
  PROJ --> RT[SignalR Publisher]
```

## 8.2 Runtime Message Envelope

建议所有生产消息至少携带：

```text
MessageId
MessageType
CorrelationId
CausationId
BoxFlowId?            // 如果已建立单箱身份
Source                 // PLC / CAM-01 / CAM-02 / SCALE-01 / HMI / Timer
SourceSequence?        // ReqSeq / ResultSeq / done_seq / DeviceSeq
SourceTimestamp?
ReceivedAt
Payload
```

## 8.3 有界队列与背压

- Runtime Channel 必须是 bounded；容量在性能测试后冻结；
- 队列满时不得丢弃生产关键消息；应报警并阻止新任务/进入 Degraded；
- 高频诊断点位、原始帧和 UI telemetry 不进入同一个关键生产队列；
- 原始点位先在 Adapter 层聚合，再转换为业务事件。

## 8.4 事务原则

1. 单写者内不等待网络。
2. 单次 SQLite 写事务必须短小。
3. 外部副作用必须通过 Outbox 在事务提交后执行。
4. 重复消息先做 Inbox/Sequence 幂等判断。
5. 一次物理完成只能推进一次托盘进度。

---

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
├─ realtime/            # SignalR connection / resync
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
| ProductionPallet 进度 | Server/SQLite | **是** |
| PLC/设备质量 | Server Adapter Snapshot | **是（运行期投影）** |
| 配方 Published 内容 | Server/SQLite | **是** |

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

---

# 10. API 与实时通信架构

## 10.1 同源通信

目标 HMI 与 Server 使用同一 Origin：

```text
https://localhost:<PORT>/                Vue SPA
https://localhost:<PORT>/api/v1/...     REST API
https://localhost:<PORT>/hubs/runtime    SignalR
https://localhost:<PORT>/health/...      Health
```

首版不启用 CORS；如果未来开放远程客户端，另建安全配置与允许列表。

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
  PLC-->>RT: Accepted / Executing / Completed
  RT->>DB: Commit state transition
  RT-->>UI: SignalR CommandStateChanged
```

## 10.5 SignalR 只做“状态推送”

推荐 Hub 事件：

- `RuntimeSnapshotDelta`；
- `AlarmChanged`；
- `DeviceStateChanged`；
- `CommandStateChanged`；
- `ProductionPalletChanged`；
- `S1TransactionChanged`；
- `S2TransactionChanged`；
- `PalletizingTaskChanged`；
- `ServerReleaseChanged`。

禁止：

- 通过 Hub 方法直接执行高风险设备命令；
- 把 Hub ConnectionId 当用户身份；
- 把 WebSocket 消息到达当作业务持久化完成。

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

---
# 11. 领域模型与数据所有权

## 11.1 核心领域对象

```mermaid
classDiagram
  class Material {
    +MaterialId
    +MaterialCode
    +MaterialType
    +Length
    +Width
    +Height
    +TareWeight?
    +Revision
    +State
  }

  class PackagingCapabilityProfile {
    +ProfileId
    +Version
    +DimensionPolicy
    +Status
  }

  class RecipeVersion {
    +RecipeVersionId
    +FinishedMaterialId
    +PackagingMaterialId
    +PalletTypeId
    +NominalPackedUnitWeight
    +LayerCount
    +Status
    +ContentHash
  }

  class LayerPattern {
    +LayerPatternId
    +Name
  }

  class BoxPlacement {
    +Sequence
    +X
    +Y
    +ZOffset
    +R
  }

  class PalletType {
    +PalletTypeId
    +Length
    +Width
    +MaxHeight
  }

  class PalletStation {
    +StationId
    +State
    +WorldPose
    +CalibrationVersion
  }

  class ProductionPallet {
    +ProductionPalletId
    +RecipeVersionId
    +CurrentLayer
    +CurrentBoxIndex
    +CompletedCount
    +State
  }

  class BoxFlow {
    +BoxFlowId
    +TrackingId?
    +Barcode?
    +State
  }

  Material "1" <-- "*" RecipeVersion : FinishedMaterial
  Material "1" <-- "*" RecipeVersion : PackagingMaterial
  PackagingCapabilityProfile "1" <-- "*" RecipeVersion : ValidatedBy
  PalletType "1" <-- "*" RecipeVersion
  RecipeVersion "1" *-- "*" LayerPattern
  LayerPattern "1" *-- "*" BoxPlacement
  PalletStation "1" o-- "0..1" ProductionPallet
  RecipeVersion "1" <-- "*" ProductionPallet
  BoxFlow "1" --> "0..*" ProductionPallet : final trace
```

> Mermaid `classDiagram` 仅表达关系语义，正式数据库键、索引、删除策略以 Schema 设计为准。

## 11.2 数据所有权表

| 数据 | 唯一主数据/事实源 | 说明 |
| --- | --- | --- |
| 包装 L/W/H | PackagingMaterial | RecipeVersion 发布时保存只读尺寸快照 |
| 包装成品单元标称重量 | RecipeVersion | 不是包装空重 |
| 层数 | RecipeVersion | Published 后不可原地修改 |
| 每层数量 | LayerPattern 派生 | 不作为独立手工事实 |
| 总箱数 | LayerRule + LayerPattern + LayerCount 派生 | 奇偶层不同数量时按展开求和 |
| 总高 | 配方引擎派生 | 不允许手工覆盖 |
| 实际重量 | InspectionTransaction | SCALE-01 运行事实 |
| S1 判定 | InspectionTransaction | 记录规则版本与参考源 |
| S2 路由 | RoutingTransaction | 仅 Upper/Lower 域 |
| 最终托盘/XYZR | PalletizingTask | 最终抓取点计算 |
| 机械完成 | PLC Completion | DPS 接收后提交业务完成 |
| HMI 显示状态 | ReadModel | 可从数据库/Runtime 重建 |

## 11.3 BoxFlow 单箱身份

`BoxFlowId` 是 DPS 内部贯穿 S1 → S2 → Pick → Robot → Pallet 的关联 ID，但跨工位自动关联必须有现场可证明的身份依据。

优先级：

1. PLC 提供持久、唯一 `TrackingId`；
2. 已确认唯一的 Barcode；
3. 经现场签字的其他唯一关联机制。

**【待确认 SITE-004】**：如果现场只能提供非唯一 Barcode 且没有 TrackingId，DPS 不得依赖“时间最接近”自动猜测单箱身份。应进入 `IdentityUncertain` / `BoxIdentityMismatch` 等明确状态，或采用经 PLC/工艺签字的替代方案。

---

# 12. S1 · 称重扫码与 NG 分流架构

## 12.1 业务边界

S1 只回答：**当前纸箱 CONTINUE 还是 NG**。

```mermaid
sequenceDiagram
  autonumber
  participant PLC
  participant RT as DPS Runtime
  participant DB as SQLite
  participant IO as Device Dispatchers
  participant CAM as CAM-01 Session
  participant SCALE as SCALE-01 Session

  PLC->>RT: S1.Arrived(ReqSeq, TrackingId?)
  RT->>DB: Tx: InspectionTransaction + DeviceCommand intents
  DB-->>RT: COMMIT
  RT->>IO: Dispatch acquisition intents (non-blocking)
  par CAM-01
    IO->>CAM: TriggerRead(CorrelationId)
    CAM-->>IO: Barcode / QR weights / Raw / Quality / Timestamp
  and SCALE-01
    IO->>SCALE: ReadWeight(CorrelationId)
    SCALE-->>IO: ActualWeight / Stable / Quality / Timestamp
  end
  IO-->>RT: Normalized DeviceResult messages
  RT->>RT: Freshness + Identity + WeightRule Evaluation
  RT->>DB: Commit Decision + RuleVersion + Inputs + Outbox
  DB-->>RT: COMMIT
  RT->>PLC: CONTINUE / NG + ResultSeq + ReasonCode
  PLC-->>RT: PhysicalAck(done_seq / result)
  RT->>DB: Commit physical completion / trace
```

## 12.2 S1 状态机

```mermaid
stateDiagram-v2
  [*] --> Idle
  Idle --> ArrivalReceived: S1 Arrived + ReqSeq
  ArrivalReceived --> Acquiring: 创建事务成功
  Acquiring --> ValidatingInputs: Camera + Scale 返回
  Acquiring --> ReadTimeout: 超时
  ValidatingInputs --> EvaluatingWeight: Quality/Freshness/Identity 有效
  ValidatingInputs --> InvalidInput: Bad / Stale / ParseError / IdentityMismatch
  EvaluatingWeight --> DecisionReady: CONTINUE / NG
  DecisionReady --> ResultSubmitted: Outbox 已提交并发送 PLC
  ResultSubmitted --> AwaitingPhysicalAck
  AwaitingPhysicalAck --> Completed: PLC 完成反馈匹配
  AwaitingPhysicalAck --> Unknown: Ack 超时/状态不确定
  ReadTimeout --> ReconciliationRequired
  InvalidInput --> ReconciliationRequired
  Unknown --> ReconciliationRequired
  Completed --> [*]
```

## 12.3 重量规则架构

重量策略采用版本化 `WeightEvaluationPolicy`：

```text
WeightReferenceSource
├─ QrGrossWeight
├─ QrNetWeight
├─ RecipeVersion.NominalPackedUnitWeight
└─ TODO_SITE_CONFIRMATION 其他正式来源

ToleranceMode
├─ AbsoluteKg
├─ Percentage
└─ LowerUpperBound
```

每次判定必须持久化：

- `WeightPolicyVersion`；
- `WeightReferenceSource`；
- `ReferenceValue`；
- `ToleranceDefinition`；
- `ActualWeight`；
- `Stable` / `Quality`；
- CAM/SCALE `ReadAt`、`ReceivedAt`；
- 最终 Decision 和 ReasonCode。

**禁止**：

- 称重超时后使用上一箱重量；
- CAM 读码失败后使用上一箱 Barcode；
- 多个 RecipeVersion 候选时猜一个标称重量；
- 将技术读写失败静默转换为业务 NG。

---

# 13. S2 · CAMERA-02 上下层分流架构

## 13.1 业务边界

S2 只决定 `UPPER` 或 `LOWER` 的输送/机器人域，不选最终托盘。

```mermaid
sequenceDiagram
  autonumber
  participant PLC
  participant RT as DPS Runtime
  participant DB as SQLite
  participant IO as Device Dispatcher
  participant CAM as CAM-02 Session

  PLC->>RT: S2.Arrived(ReqSeq, TrackingId?)
  RT->>DB: Tx: RoutingTransaction + DeviceCommand intent
  DB-->>RT: COMMIT
  RT->>IO: Dispatch CAM-02 acquisition (non-blocking)
  IO->>CAM: TriggerRead(CorrelationId)
  CAM-->>IO: Barcode / Raw / Quality / Timestamp
  IO-->>RT: Normalized CameraResult
  RT->>RT: Resolve Material / Box Identity
  RT->>RT: Evaluate RoutePolicyVersion
  alt 可确定路由
    RT->>DB: Commit UPPER/LOWER + Reason + Outbox
    RT->>PLC: RouteResult + ResultSeq
    PLC-->>RT: PhysicalRouteAck
    RT->>DB: Commit route completion
  else 不可确定
    RT->>DB: Commit NoRoute / RouteAmbiguous / Unknown
    RT->>PLC: 明确异常结果
  end
```

## 13.2 S2 状态机

```mermaid
stateDiagram-v2
  [*] --> Idle
  Idle --> ArrivalReceived
  ArrivalReceived --> ReadingCamera2
  ReadingCamera2 --> ResolvingIdentity: 读码成功
  ReadingCamera2 --> NoRead: 超时/失败
  ResolvingIdentity --> EvaluatingRoute: 身份可用
  ResolvingIdentity --> IdentityUnknown: 无法解析
  EvaluatingRoute --> RouteReady: UPPER / LOWER
  EvaluatingRoute --> RouteAmbiguous: 多候选无法区分
  EvaluatingRoute --> NoRoute: 无可用域
  RouteReady --> ResultSubmitted
  ResultSubmitted --> AwaitingPhysicalAck
  AwaitingPhysicalAck --> Completed: PLC Ack 匹配
  AwaitingPhysicalAck --> Unknown: 超时/状态不确定
  NoRead --> ReconciliationRequired
  IdentityUnknown --> ReconciliationRequired
  RouteAmbiguous --> ReconciliationRequired
  NoRoute --> ReconciliationRequired
  Unknown --> ReconciliationRequired
  Completed --> [*]
```

## 13.3 路由策略

`IRoutingPolicy` 必须是确定性的、版本化的，并记录决策输入摘要：

- FinishedMaterial；
- PackagingMaterial（若已唯一确认）；
- Upper/Lower 设备可用性；
- Robot1/Robot2 可用性；
- 对应域是否存在可接收的运行托盘；
- 维护锁、故障、Recovery 状态；
- 策略版本与优先级。

**【待确认 SITE-005】**：双域同时可用时的初始优先级必须由产品/工艺冻结，不能以随机、前端按钮或“当前显示哪个托盘”决定。

---

# 14. 最终抓取点与码垛核心计算

## 14.1 业务时序

```mermaid
sequenceDiagram
  autonumber
  participant PLC
  participant RT as DPS Runtime
  participant DB as SQLite
  participant POLICY as Pallet Selection / Recipe Engine

  PLC->>RT: Pick1/2.Arrived(ReqSeq, Box Identity)
  RT->>DB: 幂等建立 PalletizingTask
  RT->>POLICY: Resolve Robot Domain + Candidate Pallets
  POLICY-->>RT: Candidate ProductionPallets
  RT->>POLICY: Select deterministic target
  POLICY-->>RT: ProductionPallet + RecipeVersion
  RT->>POLICY: Resolve LayerPattern + Next BoxPlacement
  POLICY-->>RT: Layer + BoxIndex + LocalPose
  RT->>RT: Convert to world XYZR + validation
  RT->>DB: Tx A: Task + reservation + Outbox
  DB-->>RT: COMMIT
  RT->>PLC: RobotTask(CommandId, Pallet, Layer, BoxIndex, XYZR)
  PLC-->>RT: Accepted
  PLC-->>RT: Executing
  PLC-->>RT: Completed(done_seq)
  RT->>DB: Tx B: Task Completed + Pallet Progress + Trace + Ack Outbox
  DB-->>RT: COMMIT
  RT->>PLC: CompletionAck
```

## 14.2 最终抓取状态机

```mermaid
stateDiagram-v2
  [*] --> PickPointArrived
  PickPointArrived --> ValidatingIdentity
  ValidatingIdentity --> SelectingProductionPallet
  SelectingProductionPallet --> ResolvingLayerPattern
  ResolvingLayerPattern --> CalculatingPlacement
  CalculatingPlacement --> CommandPrepared
  CommandPrepared --> AwaitingAccepted
  AwaitingAccepted --> Executing
  Executing --> PlcCompleted
  PlcCompleted --> CommittingProgress
  CommittingProgress --> CompletionAcknowledged
  CompletionAcknowledged --> [*]

  ValidatingIdentity --> ReconciliationRequired: Identity uncertain
  SelectingProductionPallet --> Waiting: No candidate
  ResolvingLayerPattern --> Rejected: Recipe invalid
  CalculatingPlacement --> Rejected: Geometry invalid
  AwaitingAccepted --> Unknown: Timeout / mismatch
  Executing --> Unknown: Completion uncertain
  PlcCompleted --> ReconciliationRequired: done_seq conflict
```

## 14.3 候选托盘筛选

候选 `ProductionPallet` 至少同时满足：

1. PalletStation 属于当前 Robot 的经现场签字服务集合；
2. 工位 Enabled、Present、未锁定、未 Faulted；
3. ProductionPallet 是 Active/可继续状态；
4. 绑定 `Published RecipeVersion` 且未 `NeedsRevalidation`；
5. FinishedMaterial 与当前箱一致；
6. PackagingMaterial 已知时必须一致；
7. Batch 约束满足；
8. 未满托；
9. 无活动互斥/维护门禁；
10. 机器人、抓取点、PLC 状态质量可接受。

选择策略 `IPalletSelectionPolicy` 必须可解释并记录 `PolicyVersion`。

## 14.4 XYZR 计算边界

```mermaid
flowchart LR
  LP[LayerPattern / BoxPlacement\nLocal X Y Z R] --> CALC[Pose Calculator]
  ST[PalletStation World Base] --> CALC
  C[Calibration Version] --> CALC
  CALC --> BOX[Target Box World Pose\nX/Y = bottom center\nZ = bottom height\nR = world Z rotation]
  BOX --> PLC[PLC / Robot Controller]
  PLC --> TCP[Robot Local / Tool TCP\nApproach / Release / Trajectory]
```

DPS 不计算：

- 机器人完整轨迹；
- 抓手 TCP 接近/退出轨迹；
- 伺服插补；
- 功能安全防碰撞。

---

# 15. ProductionPallet 与 PalletStation 生命周期

## 15.1 概念分离

| 对象 | 定义 | 关键事实 |
| --- | --- | --- |
| PalletType | 托盘规格 | 几何/工艺参数 |
| PalletStation | 固定物理工位 | 坐标、标定、在位、启用、故障、服务域 |
| ProductionPallet | 一次实际托盘周期 | 绑定 RecipeVersion、当前层、箱位、数量、批次 |

## 15.2 PalletStation 运行状态

```mermaid
stateDiagram-v2
  Disabled --> Available: Enabled + ConfigValid
  Available --> Reserved: Runtime reservation
  Reserved --> Available: Task completed / released
  Available --> Locked: Maintenance lock
  Reserved --> Locked: Stop new allocation
  Available --> Faulted: Device / station fault
  Reserved --> Faulted: Runtime fault
  Locked --> Available: Authorized unlock + revalidate
  Faulted --> Available: Reconcile + health restored
```

## 15.3 ProductionPallet 周期状态

```mermaid
stateDiagram-v2
  [*] --> NoPallet
  NoPallet --> Ready: Pallet present + confirmed
  Ready --> Bound: Bind Published RecipeVersion
  Bound --> Active: First placement enabled
  Active --> Active: Completed placement increments once
  Active --> FullWaitingRemoval: Recipe complete
  Active --> Draining: Forced pallet change requested
  Draining --> FullWaitingRemoval: In-flight task settled
  FullWaitingRemoval --> ChangingPallet: Authorized change
  ChangingPallet --> NoPallet: Old pallet removed
  ChangingPallet --> Ready: New pallet confirmed / new cycle
```

关键约束：

- 一个 ProductionPallet 周期内不得更换 RecipeVersion；
- 工位 Locked/Faulted 不自动清空 ProductionPallet；
- 满托后旧周期必须结束，新托盘创建新 ID；
- 只有 `PLC Completed + 匹配 done_seq + Tx B Commit` 才能推进箱数。

---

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
  O --> PAL[ProductionPallet Activation Validation]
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

# 18. OPC UA 通信架构

## 18.1 适配器职责

`OpcUaGatewayHostedService` 单一拥有 OPC UA Session/Subscription：

- Endpoint；
- 证书与安全策略；
- Session 生命周期；
- Subscription 与 MonitoredItem；
- SourceTimestamp / ServerTimestamp；
- Quality；
- Heartbeat；
- 重连；
- LogicalPoint → NodeId Binding；
- 写入/调用命令序列化；
- 合同检查；
- 原始 SDK 类型到内部 DTO 的隔离。

## 18.2 LogicalPoint

领域与 Application 使用：

```text
S1.Arrived
S1.ReqSeq
S1.Decision
S1.ResultSeq
S1.PhysicalDoneSeq
S2.Arrived
S2.ReqSeq
S2.Route
S2.ResultSeq
Pick1.Arrived
Pick2.Arrived
Robot1.State
Robot2.State
Safety.EmergencyStop
...
```

Infrastructure 配置负责把 LogicalPoint 绑定到实际 NodeId。NodeId 不进入 Vue 业务组件或 Domain。

## 18.3 连接与恢复状态

```mermaid
stateDiagram-v2
  [*] --> Disconnected
  Disconnected --> Connecting
  Connecting --> ContractChecking: Session established
  Connecting --> Reconnecting: Failure
  ContractChecking --> Subscribing: Nodes / Types / Access valid
  ContractChecking --> Degraded: Required contract invalid
  Subscribing --> Connected
  Connected --> Reconnecting: Session loss / heartbeat failure
  Reconnecting --> ContractChecking: Reconnected
  Reconnecting --> Degraded: Retry budget exceeded
  Degraded --> Connecting: Operator / automatic retry
```

重连后**不得**直接重发上一个业务命令，必须：

1. 重建 Session/Subscription；
2. 读取关键权威状态；
3. 与本地未完成事务对账；
4. 只有进入 `OperationalReady` 后才允许新自动命令。

## 18.4 OPC UA 安全

- 生产使用签名与加密的安全端点；
- 禁止自动信任未知 PLC 证书；
- 证书私钥由 Windows 受控存储/ACL 保护；
- Endpoint、ApplicationUri、证书更新流程进入交付配置；
- `Bad` / `Unknown` Quality 对危险动作默认 fail closed。

**【待确认 SITE-003】**：真实 NodeId、数据类型、枚举、字符串长度、扫描/采样周期、超时、状态拥有方、错误码必须形成正式 ICD。

---

# 19. CAM-01 / CAM-02 / SCALE-01 TCP 架构

## 19.1 每设备单一 Session Owner

```mermaid
flowchart TB
  AUTO[Automatic Flow] --> ARB[Device Command Arbiter]
  ENG[Engineering Debug Session] --> ARB
  ARB --> CAM1[CAM-01 Session]
  ARB --> CAM2[CAM-02 Session]
  ARB --> SCALE[SCALE-01 Session]
  CAM1 --> RAW[Raw Frame Ring Buffer]
  CAM2 --> RAW
  SCALE --> RAW
  CAM1 --> MSG[Normalized Device Result]
  CAM2 --> MSG
  SCALE --> MSG
  MSG --> RT[Runtime Channel]
```

自动流程和工程调试共享同一个连接所有者，禁止同一设备出现两个 Socket 会话抢写。

## 19.2 DeviceProfile

每个设备配置至少包括：

```text
DeviceCode
ProtocolType
Host / IP
Port
DpsRole = Client / Server
Encoding
Framing
ConnectTimeout
ReceiveTimeout
CommandTimeout
Heartbeat
ReconnectPolicy
TriggerCommand
ReadCommand
ResponseParserVersion
RedactionPolicy
```

以上真实值全部属于 `TODO_SITE_CONFIRMATION`。

## 19.3 TCP Session 状态机

```mermaid
stateDiagram-v2
  [*] --> Disconnected
  Disconnected --> Connecting
  Connecting --> Connected: TCP established
  Connecting --> Backoff: Failed
  Connected --> Ready: Protocol handshake OK if required
  Ready --> Busy: Execute one command
  Busy --> Ready: Response matched
  Busy --> Degraded: Timeout / framing / parse error
  Ready --> Reconnecting: Socket lost
  Degraded --> Reconnecting
  Reconnecting --> Backoff: Failure
  Backoff --> Connecting: Retry timer
```

## 19.4 新鲜度与质量

每个设备结果必须携带：

```text
CorrelationId
ReadAt
ReceivedAt
Quality
Freshness
RawPayload / RawBytes reference
ParseVersion
```

S1/S2 使用结果前必须同时校验：

- CorrelationId 匹配；
- 结果在当前事务允许的新鲜度窗口内；
- Quality 可用；
- SCALE Stable 满足现场协议；
- 原始帧解析成功。

---

# 20. 持久化、事务、Inbox 与 Outbox

## 20.1 SQLite 架构

采用单一业务数据库 `dps.db`，确保码垛完成、托盘进度、Trace 和 Outbox 可以处于同一原子事务。

建议启动 PRAGMA 基线：

```text
journal_mode = WAL
foreign_keys = ON
busy_timeout = configured
synchronous = FULL   // 生产默认建议，最终以性能/断电测试冻结
```

> `synchronous`、checkpoint 周期等属于工程参数，应通过目标 SSD 与断电测试确认，不允许为了压测数字随意降低持久性。

## 20.2 主要表族

```text
Master Data
  Materials
  BarcodeRules
  PalletTypes
  PackagingCapabilityProfiles

Recipe
  Recipes
  RecipeVersions
  LayerPatterns
  BoxPlacements
  RecipeValidationResults

Production
  Batches
  PalletStations
  ProductionPallets
  BoxFlows
  InspectionTransactions
  RoutingTransactions
  PalletizingTasks
  DeviceCommands

Reliability
  InboxMessages
  OutboxMessages
  ReconciliationCases
  RuntimeCheckpoints

Operations
  Alarms
  AlarmEvents
  AuditEvents
  Users / Roles / Permissions
  CalibrationVersions
  ConfigurationVersions
  BackupRecords
  UpgradeRecords
  SchemaHistory
```

## 20.3 关键唯一约束

建议至少建立：

- `(Source, ReqSeq)` 唯一；
- `CommandId` 唯一；
- `(RobotId, ActiveCommand)` 并发业务约束；
- `MaterialCode` 唯一；
- `RecipeVersionId` 唯一且 Published 不变；
- 一个 PalletStation 同时最多一个活动 ProductionPallet；
- `done_seq` 与 CommandId 的匹配约束/幂等记录。

## 20.4 Tx A / Tx B 模型

### Tx A：准备外部命令

```text
Inbox Dedup
+ Business Transaction / Task
+ Reservation
+ Journal / Trace Intent
+ Outbox External Response/Command
= One SQLite Transaction
```

### Tx B：物理完成后提交业务完成

```text
Task Completed
+ ProductionPallet Progress Increment Exactly Once
+ BoxFlow Trace
+ Audit/Journal
+ CompletionAck Outbox
= One SQLite Transaction
```

## 20.5 Outbox 时序

```mermaid
sequenceDiagram
  participant RT as Runtime
  participant DB as SQLite
  participant OUT as Outbox Dispatcher
  participant EXT as PLC / Device

  RT->>DB: BEGIN
  RT->>DB: Write business state
  RT->>DB: Write Outbox message
  RT->>DB: COMMIT
  DB-->>RT: durable
  OUT->>DB: Claim pending outbox
  OUT->>EXT: Send external command
  EXT-->>OUT: Transport response / business ack
  OUT->>DB: Mark delivery state
```

外部通信失败只改变 Outbox 交付状态，不回滚已经提交的业务意图；是否继续、重试或进入 Unknown 由对应状态机判断。

# 21. 启动、恢复与对账

## 21.1 两级 Ready

为了让 HMI 在设备故障时仍可用于诊断，区分：

- `ServiceReady`：Web Server、静态资源、认证、数据库、基础配置可用；允许 HMI 登录和诊断。
- `OperationalReady`：关键设备合同、生产状态对账、模式与数据质量满足自动生产前提；允许创建新自动事务。

`OperationalReady = false` 不应导致整个 Web HMI 无法打开。

## 21.2 启动序列

```mermaid
flowchart TB
  START[Windows Service Start] --> CFG[Load Config / Secrets / ReleaseId]
  CFG --> ACL{Data Path / ACL valid?}
  ACL -->|否| FATAL[Service Faulted\nDiagnostics only if possible]
  ACL -->|是| DB[Open SQLite\nIntegrity / Schema / WAL]
  DB --> AUTH[Initialize Auth / Data Protection]
  AUTH --> WEB[Start Kestrel\nServiceReady]
  WEB --> DEV[Start OPC UA / TCP HostedServices]
  DEV --> CONTRACT[Validate required device contracts]
  CONTRACT --> READ[Read PLC / Device authority state]
  READ --> LOCAL[Load unfinished local transactions / outbox]
  LOCAL --> REC[Reconciliation Matrix]
  REC -->|一致| READY[OperationalReady]
  REC -->|部分设备故障| DEG[Degraded\nblock affected flows]
  REC -->|事实冲突| RECOV[Recovery\nblock new automatic work]
```

## 21.3 对账矩阵原则

| 本地事实 | PLC/设备事实 | 处理 |
| --- | --- | --- |
| 无未完成事务 | Idle / 无请求 | 正常 |
| 已提交结果 Outbox | PLC 仍在相同 ReqSeq Requested | 重发相同结果，不重新计算新事务 |
| Task Active | PLC Accepted / Executing 且 CommandId 一致 | 保持等待 |
| Task 已 Completed | PLC 仍 Completed，Ack 未确认 | 只重试 CompletionAck |
| 本地 Active | PLC Completed 且 done_seq 一致 | 执行一次 Tx B 后 Ack |
| RequestId/ReqSeq 不同 | 无法证明同一事务 | Recovery |
| PLC 状态倒退 | 合同异常 | Recovery / Faulted |
| 设备结果属于旧 CorrelationId | Stale 数据 | 丢弃业务使用、保留诊断 |
| SQLite 无法写 | 无法保证生产事实 | 禁止新自动事务，进入 Degraded/Faulted |

## 21.4 Recovery Authority

人工对账必须通过专用 Use Case：

1. 当前必须处于 Recovery；
2. 用户具备工程师/管理员权限；
3. 展示 PLC 事实、本地事实、时间、序列、关联日志；
4. 要求原因与二次确认；
5. 只能选择系统允许的恢复动作；
6. 前后状态、操作者、证据摘要写入 Audit；
7. 完成后重新读取权威状态，不直接把 UI 按钮结果当 Ready。

---

# 22. 认证、授权、会话与 Web 安全

## 22.1 本地认证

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

## 22.3 Loopback HTTPS

生产推荐：

- Kestrel 仅绑定 `localhost` / Loopback；
- 安装器配置本机可信 HTTPS 证书，或使用客户企业 PKI 证书；
- 证书私钥 ACL 只授予 DPS Service Identity；
- 证书轮换进入运维流程。

如果项目阶段暂时使用 Loopback HTTP，必须经过明确风险接受，且不得同时开放 LAN 监听。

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

Server 与浏览器在同一台机器，网络离线不影响 Loopback。生产 HMI 默认不注册 Service Worker，避免：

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
ReqSeq / ResultSeq         PLC 请求结果链
CommandId                  控制命令链
DoneSeq                    机械完成链
ProductionPalletId         托盘周期链
RecipeVersionId            配方版本链
DeviceSessionId            设备连接链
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
| S1 / S2 / Palletizing Cycle Latency | 业务节拍 |
| SignalR Connected Clients | HMI 在线情况 |
| SignalR Resync Count | HMI 稳定性 |
| Server CPU / Memory / Handle / Thread | 长稳 |
| Edge CPU / Memory / GPU | HMI 长稳 |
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
- WebSocket 断开时 HMI 显式显示 Stale/Offline；
- 后端设备报警不依赖浏览器当前页面；
- Alarm Ack 与设备 Reset 是两个命令；
- 前端不能因为用户切页清除报警。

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

- 必要设备数据已经到达后，DPS 业务计算、事务与 PLC 响应目标 P95 ≤ 200 ms；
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

| 故障 | Server 行为 | HMI 行为 | 自动生产 |
| --- | --- | --- | --- |
| Edge 崩溃 | Runtime 继续 | KioskLauncher 重启 Edge | 是否继续由现场运营策略决定，默认不以浏览器存活作为业务事实 |
| SignalR 断开 | Runtime 继续 | Stale + 自动重连 + 全量 Snapshot | 后端继续；HMI 命令在离线时不可提交 |
| Server 崩溃 | SCM 重启 | 页面显示离线，恢复后重连 | 启动对账完成前禁止新任务 |
| OPC UA 断线 | 进入对应 Degraded/Recovery | 高优先报警 | 阻止依赖 PLC 的新事务 |
| CAM-01 断线 | S1 不使用旧数据 | CAM-01 Fault | S1 阻断/按现场策略 |
| SCALE-01 断线 | S1 不使用旧重量 | SCALE Fault | S1 阻断/按现场策略 |
| CAM-02 断线 | S2 无法自动确定路由 | CAM-02 Fault | S2 阻断/人工流程需现场确认 |
| SQLite 只读/磁盘满 | 禁止新的事实提交 | DB Critical | 禁止新自动事务 |
| Outbox 发送失败 | 保留已提交意图并重试/Unknown | 显示 Command 状态 | 不重复创建业务事务 |
| 浏览器旧版本 | Server 不受影响 | Release mismatch + reload | 后端继续 |
| 3D WebGL 失败 | 无影响 | 自动回 2D | 无影响 |
| 备份失败 | 记录报警 | 管理页阻断升级前置 | 正常生产可按策略继续，但禁止依赖有效备份的升级 |
| 更新时间窗失败 | 回滚 | 显示回滚结果 | 对账后才恢复 |

## 27.1 HMI Offline 与生产是否停机

这是运营而不是纯软件技术问题。

**【待确认】**：是否需要 `RequireLocalHmiOnlineForAutomatic`。推荐默认架构为：

- Server Runtime 不以浏览器连接作为生产真值；
- 浏览器离线产生 `HMI_CLIENT_OFFLINE` 报警；
- 是否强制停止 Automatic，由工艺、客户和 PLC 风险评估冻结。

---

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

首版：

- Kestrel 只绑定 Loopback；
- 不创建厂区 LAN 入站 Web 规则；
- OPC UA/TCP 根据现场合同开放必要出站；
- 如果某 TCP 厂商协议要求 DPS 作为 Server 接收入站连接，则单独生成设备网卡/来源 IP 限定规则。

真实端口全部 `TODO_SITE_CONFIRMATION`。

## 28.5 Edge Kiosk

- 使用企业策略/Kiosk 配置锁定到本地 HMI URL；
- 禁止无关导航和开发工具；
- Edge 更新采用受控策略和版本回归，不依赖永不升级的浏览器；
- Windows 缩放 100/125/150% 分别测试；
- 自动登录 Windows Kiosk 账户时，账户权限必须最小化。

---

# 29. Simulation、测试、HIL、FAT 与 SAT

## 29.1 确定性 Simulation

Simulation 不是随机演示器。每个 Scenario 明确：

```text
ScenarioId
InitialState
InputEvents[]
ExpectedStateTransitions[]
ExpectedDbFacts[]
ExpectedOutbox[]
FaultInjection[]
ExpectedAlarms[]
```

必须支持：

- 正常；
- Rejected；
- Timeout；
- Disconnect；
- BadQuality；
- Out-of-order；
- Duplicate ReqSeq；
- Duplicate done_seq；
- Process Kill；
- PLC Reboot；
- Browser Refresh / Edge Restart；
- SignalR disconnect；
- SQLite busy / disk full simulation；
- Update rollback。

## 29.2 测试金字塔

### Domain Unit Tests

- 配方展开；
- 几何；
- 能力校验；
- S1/S2 决策；
- 托盘选择；
- 状态机合法迁移；
- 幂等规则。

### Application Tests

- 权限；
- 高风险确认；
- ExpectedVersion；
- CommandId；
- Outbox；
- Recovery Use Case。

### Persistence Integration

- WAL；
- 事务原子性；
- 唯一索引；
- Migration；
- Backup/Restore；
- Kill point tests。

### Protocol Contract

- OPC UA LogicalPoint Mapping；
- DataType / Quality / Timestamp；
- TCP framing / encoding / timeout；
- req_seq/result_seq/done_seq。

### API / Web

- REST contract；
- Auth / CSRF；
- SignalR reconnect；
- Snapshot resync；
- Release mismatch；
- Vue E2E；
- 1366×768 / 1920×1080；
- Windows 100/125/150% scaling。

## 29.3 Web 专项故障测试

新增相对 WPF 必测项：

1. 生产中关闭 Edge；
2. 生产中刷新页面；
3. SignalR 断开 1 s / 10 s / 60 s；
4. Server 重启后旧页面自动重连并重取 Snapshot；
5. 前后端 ReleaseId 不一致；
6. Edge GPU 进程重启；
7. WebGL 不可用；
8. 浏览器更新后 Kiosk/触摸/全屏回归；
9. DevTools/URL 导航策略验证；
10. HMI LocalStorage 清空不影响生产事实。

## 29.4 FAT / HIL

必须覆盖 PRD v1.3.0：

- CAM-01 / CAM-02 / SCALE-01 真实协议；
- S1 OK/NG 及 PLC 物理完成；
- S2 UPPER/LOWER 及 PLC 物理完成；
- Pick1/Robot1、Pick2/Robot2；
- 真实 OPC UA NodeId / Type / Sequence；
- A～L 配方；
- 20 个托盘工位；
- 断网、断电、服务强杀、浏览器崩溃；
- BadQuality / done_seq mismatch；
- 8/24/72 小时长稳。

## 29.5 SAT

- 真实安全回路由 PLC/安全系统独立验收；
- 真实节拍；
- 真实托盘、纸箱、抓具、标定；
- 换板、满托、人工干预；
- 备份恢复；
- 软件升级回滚；
- 操作员/工程师培训。

---

# 30. V2.7.0-RC3 原型到 Vue 生产实现的迁移

## 30.1 原型可直接继承的“设计资产”

- 22+ 页面信息架构和导航连续性；
- RC3 1973×532 CAD 平面基线；
- S1/S2/核心码垛聚焦布局；
- CAD Overlay 工程模式；
- Material/Recipe/ProductionPallet 新语义；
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

继续遵循 PRD v1.3.0 第 30 章：

- Product → Material 必须人工确认类型；
- 旧 L/W/H 只有确认属于包装纸箱才迁移；
- 旧 Product.Weight 只能作为 `NominalPackedUnitWeight` 候选，不能自动写 TareWeight；
- Recipe.BoxL/W/H 只作为 PackagingMaterial 匹配提示；
- 逐层布局可迁移为 ExplicitByLayer；
- PalletStation.Product 不直接作为 ProductionPallet 事实；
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
| SITE-003 | S1/S2/PP1/PP2 OPC UA NodeId、类型、时序、错误码 | OPC UA ICD | PLC |
| SITE-004 | 一箱唯一 TrackingId/Barcode 唯一性 | BoxFlow 关联 | PLC/工艺 |
| SITE-005 | S2 双域可用时路由优先级 | RoutingPolicy | 产品/工艺 |
| SITE-006 | Robot1/2 服务 PalletStation 集合、共享区 | PalletSelection / Safety Gate | 机械/PLC |
| SITE-007 | 历史尺寸能力真实机械语义 | Capability Profile | 机械/工艺 |
| SITE-008 | 抓具尺寸、最大箱重、旋转限制 | Recipe Validation | 机械/机器人 |
| SITE-009 | 托盘规格、有效边界、最大高度/载荷 | PalletType | 工艺/机械 |
| SITE-010 | Barcode → Material 正式映射 | Material Resolver | 工艺/IT |
| SITE-011 | 下层输送与人工码垛区域关系 | Layout / fallback flow | 机械/工艺 |
| SITE-012 | S1/S2 端到端节拍预算 | Timeout / Perf | 设备/PLC/软件 |
| WEB-001 | 目标 Windows 版本与 Edge 企业更新策略 | Kiosk / compatibility | 客户 IT |
| WEB-002 | Loopback HTTPS 证书签发方式 | Auth / Cookie / TLS | 客户 IT/软件 |
| WEB-003 | HMI Offline 是否强制停 Automatic | Runtime Gate | 工艺/客户/PLC |

## 33.2 Web 架构新增风险

| 风险 | 影响 | 控制 |
| --- | --- | --- |
| Edge 更新改变行为 | HMI 回归风险 | 企业策略、测试环、版本兼容矩阵 |
| 浏览器进程内存高于 WPF | 低配机资源 | 目标机预算、3D lazy、72h 长稳 |
| SignalR 暂断 | UI 暂时陈旧 | Stale 标识、自动重连、Snapshot resync |
| 缓存导致 UI 旧版本 | API/UI 不一致 | 无 Service Worker、BuildId/ReleaseId、hash assets |
| XSS 通过二维码/原始帧进入 UI | 安全风险 | 默认转义、CSP、严格 DTO、Raw View 安全编码 |
| 前端误把 HTTP 成功当完成 | 业务错误 | Command lifecycle + Server state push |
| LAN 意外开放 Kestrel | 攻击面 | Loopback binding、Firewall、配置门禁 |

---

# 34. 实施阶段与冻结门禁

## Phase 0 · 架构冻结

交付：

- 本 SAD 评审；
- PRD WPF 专属措辞变更单；
- ADR-001～012；
- 技术 PoC：Windows Service + Vue + SignalR + Kiosk + SQLite WAL。

退出条件：

- 产品/软件/PLC 对“Web HMI 不改变业务安全边界”达成一致；
- 目标一体机可离线运行 Server + Edge；
- 关闭 Edge 不影响 Backend HostedServices 的 PoC 通过。

## Phase 1 · Platform Skeleton

- Server/Domain/Application/Runtime 项目骨架；
- Vue Shell / Router / Auth；
- Static asset integration；
- Loopback HTTPS；
- Health；
- SQLite Schema/Migration；
- Audit；
- KioskLauncher。

## Phase 2 · V2.7 UI 迁移

- 22 页面模块化迁移；
- 1973×532 2D；
- Material / Recipe / Pallet；
- Diagnostics / Alarm / Trace；
- 3D lazy module。

## Phase 3 · Production Runtime

- S1；
- S2；
- Pick/Palletizing；
- OPC UA；
- TCP；
- Single Writer；
- Inbox/Outbox；
- Recovery。

## Phase 4 · Reliability / Security

- Auth hardening；
- Backup/Restore；
- Updater；
- Kill tests；
- Browser failure tests；
- Dependency audit/SBOM/signing。

## Phase 5 · HIL / FAT / SAT

- 真实设备；
- 机械/坐标；
- A～L；
- 8/24/72 h；
- Edge update regression；
- 现场安全联调与培训。

---

# 35. 需求追踪矩阵

| PRD 能力域 | 本 SAD 章节 | 主要验收 |
| --- | --- | --- |
| Material 主数据 | 11、16、30 | CRUD、引用、迁移、停用 |
| Packaging Capability | 17 | 版本、Normalized/AxisLocked、影响分析 |
| Recipe Engine | 16 | LayerRule、派生值、发布不可变 |
| ProductionPallet | 15 | 绑定/换板/进度/幂等 |
| S1 | 12、19 | CAM+Scale、OK/NG、重复 ReqSeq、失败 |
| S2 | 13、19 | Upper/Lower、NoRoute、Ambiguous |
| Final Palletizing | 14、20 | Pallet/Layer/Box/XYZR、done_seq、Tx B |
| OPC UA | 18 | Session、Quality、LogicalPoint、reconnect |
| TCP | 19 | framing、timeout、reconnect、single owner |
| 2D/3D | 23 | 1366/1920、CAD overlay、WebGL fallback |
| Auth/Security | 22、32 | 越权、锁屏、再认证、CSP、TLS |
| Trace/Audit | 24 | Correlation chain、support bundle |
| Reliability | 8、20、21、27 | Kill、disconnect、reconciliation |
| Backup/Upgrade | 25 | signed package、migration、rollback |
| Web HMI | 9、10、28、29 | refresh/reconnect/cache/version/kiosk |
| NFR | 26、29 | P95、8/24/72h、资源与稳定性 |

---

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
S2
PickPoints
Robots
PalletStations
ProductionPallets
ActiveCommands
ActiveAlarms
DeviceHealth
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

## 38.2 删除策略

- 已被生产引用的 Material/Recipe/Capability/Calibration 不物理删除；
- 采用 Disabled/Retired/Superseded；
- Audit 不能由普通管理 UI 删除；
- Trace/Alarm 的归档与保留策略由受控后台任务执行。

## 38.3 大数据隔离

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
- [ ] Edge 刷新不影响生产状态。
- [ ] 2D 与 3D 共用一份 PlantLayoutDefinition。
- [ ] CAD 像素坐标与生产世界坐标彻底分离。

## 39.2 数据

- [ ] Material / RecipeVersion 字段归属无重复事实。
- [ ] Published Recipe 不可原地编辑。
- [ ] ProductionPallet 固定 RecipeVersion。
- [ ] 重复 ReqSeq 不重复决策/码放。
- [ ] PLC Completed 前不推进托盘。
- [ ] Ack 失败不重复 Tx B。
- [ ] Migration 有 Dry Run、Diff、Backup、Rollback。

## 39.3 安全

- [ ] 高风险操作后端权限门禁。
- [ ] Loopback 默认，无意外 LAN Web 监听。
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
- [ ] 8/24/72h 长稳覆盖 Server + Edge。

---

# 40. 参考基线与技术依据

## 40.1 项目内部基线

1. `DPS_产品需求文档_PRD_v1.3.0_生产级评审稿.md` / `.docx`，2026-08-08。
2. `DPS-SAD-v1.1.md`，历史 WPF 架构参考。
3. `DPS-PRD-v1.1.md`，历史握手、可靠性与验收参考。
4. `dps_v2.7.0_rc3_prototype.zip`：
   - `README.md`；
   - `DPS_V2.7.0_RC3_RELEASE_NOTE.md`；
   - `docs/16_RC3_LAYOUT_RECONSTRUCTION.md`；
   - `docs/17_RC3_VALIDATION.md`；
   - `docs/03_ACTION_SEMANTICS_MATRIX.md`；
   - `docs/04_WPF_FREEZE_MAPPING.md`；
   - `docs/02_FUNCTION_COMPLETENESS_AUDIT.md`。

## 40.2 官方技术依据（查阅日期：2026-08-10）

- Microsoft Learn · Host ASP.NET Core in a Windows Service  
  https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/windows-service?view=aspnetcore-10.0
- Microsoft Learn · Background tasks with hosted services in ASP.NET Core  
  https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-10.0
- Microsoft Learn · ASP.NET Core SignalR JavaScript client  
  https://learn.microsoft.com/en-us/aspnet/core/signalr/javascript-client?view=aspnetcore-10.0
- Microsoft Learn · Static files in ASP.NET Core  
  https://learn.microsoft.com/en-us/aspnet/core/fundamentals/static-files?view=aspnetcore-10.0
- Microsoft Learn · Configure Microsoft Edge kiosk mode  
  https://learn.microsoft.com/en-us/deployedge/microsoft-edge-configure-kiosk-mode
- Microsoft Lifecycle · Windows 10 end of support / Windows 11 IoT Enterprise LTSC 2024  
  https://learn.microsoft.com/en-us/lifecycle/announcements/windows-10-end-of-support  
  https://learn.microsoft.com/en-us/lifecycle/products/windows-11-iot-enterprise-ltsc-2024
- Vue.js · Production Deployment  
  https://vuejs.org/guide/best-practices/production-deployment.html
- Vite · Building for Production / Static Deployment  
  https://vite.dev/guide/build  
  https://vite.dev/guide/static-deploy

## 40.3 技术可行性结论

ASP.NET Core 官方支持作为 Windows Service 运行，Hosted Services 可承载长生命周期后台任务；ASP.NET Core 可直接提供静态文件，并可使用 SignalR JavaScript Client 完成本地实时推送与重连。Vue/Vite 的生产构建输出静态资产，可由 ASP.NET Core 同源托管；Edge 官方支持 Kiosk 模式。因此，本 SAD 的“Windows Service + ASP.NET Core + Vue 静态资产 + Edge Kiosk”部署方式属于正式可实施技术路线，而不是只适用于演示原型的方案。

---

# 41. 最终架构冻结建议

建议将 DPS 正式生产技术栈冻结为：

```text
Windows 11 x64 Industrial PC（工业长期维护场景优先评估 Windows 11 IoT Enterprise LTSC 2024；旧 Windows 10 仅在仍受支持的 LTSC/ESU 与客户风险接受下使用）

Domec.DPS.Server.exe (.NET 10 / ASP.NET Core / Windows Service)
├─ Application / Domain / Runtime
├─ Single Writer Production Coordinator
├─ SQLite WAL + Inbox / Outbox
├─ OPC UA Client
├─ CAM-01 TCP
├─ CAM-02 TCP
├─ SCALE-01 TCP
├─ REST API
├─ SignalR
├─ Authentication / Authorization / Audit
└─ wwwroot
   └─ Vue 3 + TypeScript + Vite Production Assets

Microsoft Edge Kiosk
└─ Local Vue HMI

Domec.DPS.KioskLauncher.exe
Domec.DPS.Updater.exe
```

**冻结原则：**

1. **Vue 是 HMI，不是 DPS Runtime。**
2. **ASP.NET Core Server 才是生产业务运行时。**
3. **PLC/机器人/安全系统继续掌握物理执行与安全权威。**
4. **浏览器崩溃不得等于业务状态丢失。**
5. **所有外部命令必须有幂等 ID、状态生命周期与最终完成证据。**
6. **所有生产事实必须可从 SQLite + PLC/设备权威状态恢复。**
7. **前后端统一版本、统一升级、离线可运行，不依赖现场互联网。**
8. **2D 为 P0；3D 永远不能成为生产闭环唯一事实源。**
9. **任何 TBC 现场参数必须通过 ICD/配置冻结，不进入源码硬编码。**
10. **正式实施前同步修订 PRD v1.3.0 中的 WPF 专属技术描述。**

---

**End of Document**
