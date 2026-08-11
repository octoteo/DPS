# dps-front 生产级 Vue HMI 实施计划

## 1. 基线、范围与执行前置

### 文档优先级

后续规划、实现和验收统一采用以下优先级：

1. `docs/DPS_PRD_v2.0.0_ASPNETCore_Vue_生产级产品需求文档.md`：业务需求、产品行为、P0/P1/P2 和验收标准。
2. `docs/DPS_SAD_v2.0.0_ASPNETCore_Vue_生产级架构设计.md`：ASP.NET Core + Vue 架构、REST/SignalR Contract、安全与部署约束。
3. `docs/dps-device-communication-architecture-v1.0.md`：Logical Device、Quality、Freshness、Command 和设备诊断的服务端语义。
4. `docs/DPS HTML 原型生产级 Vue 项目拆分方案.md`：前端拆分、页面迁移和视觉复刻指导；与 PRD/SAD 冲突时服从前两项。
5. RC3 HTML、截图和验证文件：仅作为视觉、交互、1973×532 CAD 布局和迁移清单输入。

`.tmp/dps_v2.7.0_rc3_prototype/docs/00_APPROVED_PRD_v1.3.0.md` 不再作为业务语义基线，只作为历史来源随原型归档，不参与需求冲突裁决。

### 仓库与计划

- 当前目录就是 `dps-front` 根目录，不创建嵌套项目目录。
- 不依赖 ASH 或 Superpowers；计划文件固定为 `docs/plans/dps-front-vue-migration.md`。
- 正式执行时第一步运行：

```powershell
git init -b main
git rev-parse --show-toplevel
```

- 确认根目录为 `D:\Dev\Domec\dps-front` 后再写入计划、`.gitignore` 和工程文件。
- `.tmp/` 保持输入目录并加入 `.gitignore`；将原型 HTML、资产、截图、验证脚本和清单原样复制至 `reference/prototype/`，记录 SHA256。
- PRD/SAD 当前标记为 `v2.0.0-DRAFT`。它们可作为当前计划基线，但正式进入 Production Candidate 实现前必须通过 Phase 0 评审门禁。

### 项目边界

本仓库负责：

- Vue 3 + TypeScript Web HMI；
- REST Query/Command Client；
- SignalR Client、Bootstrap、Snapshot、Resync；
- 前端权限 UX、安全交互和状态投影；
- 确定性的 Frontend Contract Simulator；
- 2D/3D、测试、构建产物和发布证据。

本仓库不负责实现：

- `Domec.DPS.Server.exe`；
- ASP.NET Core Runtime、SQLite、Inbox/Outbox、Single Writer；
- OPC UA、Modbus TCP、Custom TCP Driver；
- KioskLauncher、Updater、Windows Service；
- PLC、机器人或安全控制。

这些能力由 Server/Runtime 持有，`dps-front` 只通过冻结 Contract 集成。

## 2. 前端架构与公共 Contract

### 生产通信模型

生产环境固定同源通信：

```text
/                         Vue SPA
/api/v1/...               REST Query / Command
/hubs/runtime             SignalR State Push
/health/...               Health
```

- 生产构建不得配置外部 API Base URL、CORS、CDN、远程字体或互联网依赖。
- Query 读取 Bootstrap、Snapshot、列表和详情。
- Command 提交有副作用的业务意图。
- SignalR 只推送已经发生的状态变化，不承担高风险命令提交。
- Vue、Pinia、LocalStorage 和 DOM 都不是生产事实来源。

### Bootstrap 与实时状态

启动顺序固定为：

1. 获取 `/api/v1/bootstrap`，读取用户、权限、Server/HMI ReleaseId、ServiceReady、OperationalReady 和 Contract Version。
2. ReleaseId 或 Contract 不兼容时进入 `VersionMismatch`，阻断高风险操作。
3. 获取 `/api/v1/runtime/snapshot`，原子替换 Pinia Runtime Projection。
4. 建立 `/hubs/runtime` SignalR 连接。
5. 只有 Snapshot 和增量流连续时进入 `Live`。

实时事件必须包含：

```ts
interface RealtimeEnvelope<T> {
  serverEpoch: string
  snapshotVersion: number
  streamSeq: number
  occurredAt: string
  type: string
  data: T
}
```

客户端状态机固定为：

```text
Bootstrapping
→ Live
→ Stale
→ Reconnecting
→ Resyncing
→ Live

或

Offline / VersionMismatch
```

- SignalR 断线、序列缺口或 ServerEpoch 变化立即标记 Stale。
- 恢复连接后必须重新 Bootstrap/Snapshot，不能直接续用旧投影。
- Stale/Offline/VersionMismatch 时，依赖实时状态的危险操作默认禁用。
- UI 必须区分 SignalR 故障、Server Offline、设备故障和 OperationalReady=false。

### Command Contract

所有副作用请求统一包含：

```ts
interface CommandRequest<T> {
  commandId: string
  expectedVersion?: number
  reason?: string
  clientTimestamp: string
  payload: T
}
```

命令状态覆盖：

```text
Requested
Validating
Accepted
Executing
Completed
Rejected
Failed
TimedOut
Cancelled
Unknown
```

- HTTP `202 Accepted` 只表示命令已接收，不显示为机械完成。
- 最终状态由 SignalR 或 `GET /api/v1/commands/{id}` 获取。
- 重复 `commandId` 不得在 UI 产生重复动作、重复 Toast 或重复状态推进。
- 高风险动作必须展示对象、当前状态、动作影响和风险，收集 Reason，并支持近期再认证。
- `Unknown` 是正式状态，必须引导对账，不能自动解释为成功或失败。

统一错误采用 Problem Details 投影：

```text
type
title
status
code
detail
correlationId
fieldErrors?
disabledReason?
recoveryHint?
```

### 状态与模块边界

- Pinia 只保存可重建投影：Session、Runtime Snapshot、Alarm Projection、UI Preference 和页面临时状态。
- Material、Recipe、ProductionPallet 等可编辑对象通过 Version/ETag 防止旧状态覆盖。
- LocalStorage 仅允许 Theme、Language、Density、列宽等非事实偏好。
- 密码、长期 Token、生产计数、配方发布事实和设备状态不得写入浏览器持久化存储。
- 页面不得直接使用 `fetch`、SignalR connection、Command endpoint；统一经过 Query Client、Command Client 和 Realtime Coordinator。
- Feature 不导入其他 Feature 私有目录；通过公开 Contract、Domain Projection 或共享组件通信。
- 禁止 `any`、`@ts-ignore`、`innerHTML`、全局 Action Dispatcher、页面级高频轮询和浏览器设备连接。

### 身份与 Web 安全

- 同源 HttpOnly、Secure、SameSite=Strict Cookie Session。
- 所有副作用请求携带 Anti-forgery Token。
- 前端权限仅用于菜单、路由和 disabledReason；Server 是最终授权方。
- 二维码、TCP 原始帧、日志和设备字符串全部按纯文本转义。
- 生产 CSP 禁止外部资源、`unsafe-eval` 和非必要 inline script。
- 不注册 PWA Service Worker；`index.html` 使用 no-cache，Hash 静态资产允许长期缓存。
- 生产构建不得包含演示账号、演示密码、现场秘密或默认启用的 Simulator。

## 3. 分阶段实现

### Phase 0 — 基线冻结与可追踪性

- 完成 Git 初始化、原型冻结、文档清单和 checksum。
- 建立 PRD Requirement ID → SAD Section → Vue Module → Test Case 追踪矩阵。
- 标记 PRD/SAD Draft 状态、审批结论和 SITE-001～016 责任人。
- 未确认现场值统一使用 `TODO_SITE_CONFIRMATION` 或 Unconfigured/Unknown，不写入演示默认值。
- 从 RC3 提取 22+ 页面、全部具体 Action、角色矩阵、视觉 Token、1973×532 布局对象和验证场景。
- Phase 0 退出条件：PRD/SAD 技术路线批准，前端 Contract、ReleaseId、Bootstrap/Snapshot 和 SignalR Envelope 冻结。

### Phase 1 — Platform Skeleton

- 建立 Vue 3、TypeScript strict、Vite、Vue Router、Pinia、vue-i18n、SignalR JavaScript Client、Zod、Vitest、Playwright。
- 包管理固定 pnpm，锁定全部依赖；提供 lint、stylelint、typecheck、unit、integration、E2E、visual、build、audit 和 SBOM 脚本。
- 建立 Query Client、Command Client、Problem Details Mapper、Anti-forgery 支持和 Realtime Coordinator。
- 实现 Bootstrap、Snapshot、ReleaseId/Contract compatibility、SignalR reconnect/resync 状态机。
- 创建确定性 Contract Simulator，仅供开发和测试；production build 通过构建门禁彻底排除。
- 构建产物支持由 ASP.NET Core Server 放入 `wwwroot`，并接收构建期 `ReleaseId`。

### Phase 2 — Industrial Shell、认证与 Design System

- 迁移工业 Shell，并持续显示：

```text
OperatingMode
ServiceReady
OperationalReady
PLC Connection + Quality + Freshness
Robot1 / Robot2
Critical Alarm
User / Role
Server ReleaseId / HMI ReleaseId
SignalR State
Current Time
```

- Recovery、Offline、VersionMismatch 和 Critical Alarm Banner 的优先级高于统计卡片与 3D。
- 实现登录、首次改密、锁屏、解锁、注销、会话撤销和高风险再认证 UI。
- 建立工业组件：AlarmBanner、RecoveryBanner、ConnectionBadge、IndustrialButton、HighRiskConfirmDialog、CommandProgressPanel、NumericKeypadInput、VirtualTable、StatusTag。
- 所有关键状态使用颜色、图标、文字三重表达；所有禁用按钮提供 `disabledReason`。
- 主要触摸目标按约 44–48 CSS px 设计，数值输入使用工业数字键盘。
- Edge Kiosk 生命周期由 KioskLauncher 管理；不再规划 WPF HostBridge，也不提供虚假的最小化/关闭控制。

### Phase 3 — 信息架构与只读投影页面

一级导航按 PRD 收敛为：

```text
生产总览
物料管理
码垛配方
运行托盘 / 托盘工位
批次
设备与通信
报警中心
追溯
报表
系统管理
```

- RC3 的 Layout、Manual、Diagnostics、Observability、Audit、Calibration、Backup、Upgrade、Profile 等能力作为二级路由或用户菜单保留，不因一级导航收敛而删除。
- 优先迁移 Overview、Alarm、Traceability、Reports、Audit、Observability。
- Overview 展示 S1、S2、Pick1/2、Robot1/2、Active Commands、PalletStations 和 ProductionPallet 投影。
- 历史表格必须使用后端分页；前端采用虚拟滚动或等价方案，不将历史记录塞入 Runtime Snapshot。
- OperationalReady=false 时仍允许授权用户登录并访问诊断、合同状态和恢复证据。

### Phase 4 — Material、Capability、Recipe 与 Pallet

- 实现 FinishedGoods 与 Packaging 两类 Material，不自动猜测原型 Product 类型。
- 实现 Mechanical/Operational 两级 Packaging Capability、DimensionPolicy 和 `NeedsRevalidation`。
- Recipe 支持 Draft → ReviewReady → Approved → Published、LayerPattern、LayerRule、DimensionSnapshot、NominalPackedUnitWeight 和派生总数/总高。
- ProductionPallet 固定 Published RecipeVersion；PalletStation 不永久绑定物料或配方。
- Recipe Editor 保留 RC3 左库、中间 2D、右 Inspector/Preview 的操作结构。
- 所有编辑提交携带 Version/ExpectedVersion；发布、激活能力版本等高风险动作要求再认证和原因。
- 数据导入只展示 Server Dry Run、Diff、NeedsMapping 和 Migration Report，不在浏览器自行决定迁移语义。

### Phase 5 — Device、Diagnostics 与 Manual Control

- 前端只消费 Logical Device、Logical Point、Logical Operation 和 Device Health Contract。
- UI 不出现可执行的 OPC UA NodeId、Modbus Register 或厂商 TCP 命令；协议详情仅在授权工程诊断视图只读展示。
- Device 状态统一显示 Connection、Quality、Freshness、SourceTimestamp 和 ReceivedAt。
- 支持 CAMERA、Scale、Robot、Conveyor 的诊断投影和受控 Operation Command。
- Manual/Jog 必须经过 Command API；PointerDown 发起 StartJog，PointerUp、PointerCancel、PointerLeave、WindowBlur、路由离开和连接丢失均请求 StopJog。
- 前端禁用只是第一层 UX；Server 必须重新检查 Permission、Mode、Quality/Freshness、State、ExpectedVersion、Idempotency 和 Audit。
- 写成功、协议成功和机械完成在 UI 中分别呈现，不得合并为一个“成功”。

### Phase 6 — 2D 与可选 3D

- 以 Versioned `PlantLayoutDefinition` 重建 1973×532 SVG 2D。
- 保留全线、S1、S2、码垛核心聚焦、CAD Overlay、ObjectId 点击与 Runtime Overlay。
- HMI CAD 坐标与生产世界坐标完全分离；CAD 像素不得用于 XYZR、标定、安全距离或机械包络。
- 2D 为 P0，删除 3D Chunk 后所有生产、报警、诊断和配方 P0 功能仍可用。
- Three.js 由 npm 本地打包并 dynamic import；不固定沿用原型 0.160.1。
- 3D 隐藏或关闭时停止 RAF、释放 WebGL/geometry/material/texture 和事件监听。
- WebGL/GPU/资源加载失败立即回退 2D，不影响 Runtime Projection。

### Phase 7 — 系统管理、Recovery、Backup 与 Upgrade UI

- 完成 Users、Roles、Permissions、Settings、Calibration、Backups、Upgrade、System Information。
- 权限域使用 SAD 定义的 `Production.*`、`Material.*`、`Recipe.*`、`Device.*`、`Recovery.Resolve` 等稳定标识。
- Recovery 页面展示本地/PLC 两侧证据、序列、时间、CommandId、CorrelationId 和处置原因；前端不得直接修改生产事实。
- Backup/Restore/Upgrade 页面只提交受控命令并展示 Server 生命周期。
- Restore、Upgrade、Rollback、Calibration、Recipe Publish、Capability Activate 必须支持再认证、Reason、版本检查和明确阻断原因。
- 升级后发现 ReleaseId 变化时重新 Bootstrap/Snapshot，不继续使用旧内存投影。

### Phase 8 — 工程硬化与交付证据

- 完成 CSP 兼容、XSS 测试、Anti-forgery、会话失效、权限绕过和浏览器存储审计。
- 验证生产网络请求仅访问同源 `/api`、`/hubs`、`/health` 和本地静态资源。
- 生成 npm lockfile、依赖漏洞报告、SBOM 和许可证清单。
- 生产 Source Map 按安全策略处理，不包含秘密、原型演示地址或 Simulator 默认配置。
- 每个 Phase 通过门禁后创建小粒度 Conventional Commit；不依赖插件自动编排。
- 前端交付物包括 `dist/`、ReleaseId manifest、测试报告、视觉回归报告、依赖清单和 ASP.NET Core 静态资产集成说明。

## 4. 测试与发布门禁

### 自动化测试

- Unit：Mapper、Problem Details、权限投影、Data Quality、Command 状态、Snapshot Reducer、Seq/Epoch 检测、Recipe 派生和 disabledReason。
- Component：AlarmBanner、RecoveryBanner、ConnectionBadge、CommandProgress、HighRiskConfirm、NumericKeypad、VirtualTable、JogControl。
- Contract：Bootstrap、RuntimeSnapshot、Command、Problem Details 和全部 SignalR Event Schema。
- Integration：Bootstrap → Snapshot → SignalR、断线 → Stale → Resync、VersionMismatch、Cookie/Anti-forgery、ExpectedVersion 冲突。
- E2E：登录、首次改密、锁屏、三级角色、报警确认、配方发布、换板、Manual Command、Recovery、Backup、Upgrade 和 System Information。
- Fault Matrix：F5、SignalR 断开、ServerEpoch 变化、StreamSeq 缺口、Server Offline、旧前端/新 Server、恶意 Barcode/RawPayload、重复 CommandId。
- Production build 测试：不得包含 Simulator、演示凭据、CDN、Service Worker、外部 URL 或设备直连代码。

### 视觉与兼容性

- 覆盖 1920×1080、1366×768，以及 Windows 100/125/150% 缩放；1600×900 和 1280×720作为补充回归视口。
- Light/Dark、zh-CN/en-US、主要角色和关键 Live/Stale/Offline/Recovery 状态建立 Screenshot Baseline。
- 冻结时钟、动画、实时值和 3D 帧后使用 Playwright screenshot；默认 `threshold=0.15`、`maxDiffPixelRatio=0.002`。
- 视觉复刻以 RC3 为设计输入，但 PRD 的 Ready、Recovery、触摸、安全提示和导航要求优先。
- Edge 目标版本和升级策略纳入兼容矩阵，不假设浏览器永久不升级。

### 性能与稳定性

- 普通点击和切页反馈目标 ≤100 ms。
- 2D 可见状态更新保持 100–250 ms 级。
- 10 万级历史数据通过后端分页和前端虚拟化保持可操作。
- 初始生产 Bundle 不加载 Three.js。
- 隐藏页面不进行重型 2D/3D 重绘。
- 重复进入/退出 3D、路由切换和 SignalR 重连无持续内存、监听器、WebSocket 或 GPU 资源增长。
- 8/24/72 小时 Server + Edge 长稳属于系统级门禁；本仓库提供前端资源曲线和自动化场景，但不能替代目标机证据。

### 完成标准

- 所有适用于前端的 P0 Requirement 有对应代码与测试证据。
- RC3 22+ 页面能力和具体 Action 均有生产 Route/Query/Command 映射，或有经批准的废止记录。
- 页面无直接设备访问、无浏览器生产状态机、无全局高频轮询。
- SignalR 断线不继续显示 Live；恢复必经 Snapshot。
- HTTP 接收成功不显示为机械完成。
- 所有危险操作具备 disabledReason、确认、Reason、权限和再认证流程。
- 生产构建离线可用、同源、无 CDN、无 PWA Runtime Cache、无 Simulator。
- 前端完成不等于生产系统完成；仍需批准的 PRD/SAD、冻结 ICD、Server 集成、HIL、FAT、SAT、安全签署和客户验收。

## 5. 明确假设

- 新 PRD v2.0.0 是唯一业务语义候选基线；旧 v1.3.0 仅保留历史追踪价值。
- SAD v2.0.0 决定 ASP.NET Core + Vue、REST + SignalR、Edge Kiosk、同源 Loopback HTTPS 和前后端同包发布。
- Device Communication 文档只约束前端所消费的设备语义；协议 Driver 不进入本仓库。
- 生产事实、Simulation Adapter 和设备 Session 均属于 Server；前端 Contract Simulator 只用于 UI 开发与故障测试。
- PRD/SAD 未批准前可以完善计划、PoC 和 Contract 测试，但不得宣称 Production Candidate 需求已经冻结。
- 任何 SITE TBC 均不得用 RC3 演示 IP、端口、NodeId、重量、公差或路由值替代。