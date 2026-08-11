# DPS HTML 原型生产级 Vue 项目拆分方案

> 目标版本：DPS V2.7.0-RC3 原型 → Production Vue HMI  
> 部署目标：Windows 工控一体机  
> 前端定位：工业 HMI / 生产工作站  
> 核心要求：工业级工程化、1:1 复刻 HTML 原型、完整预留后端与实时通信接口

---

## 1. 改造目标

本次改造不是重新设计 UI，而是将现有单文件 HTML 原型进行**工程化重构**。

最终要求同时满足：

1. **HTML 原型视觉和交互 1:1 还原**
2. **Vue 3 + TypeScript 工业级工程化**
3. **彻底移除单文件中的全局 State、字符串模板 Renderer 和全局 Action Dispatcher**
4. **业务状态、UI 状态、通信状态分离**
5. **前端不直接连接 PLC / OPC UA**
6. **REST、WebSocket、Command API 全部预留**
7. **当前无后端时仍可使用 Mock Runtime 完整运行**
8. **未来接入 Windows Local Runtime 时原则上不修改页面**
9. **2D 为默认生产模式，3D 作为可关闭、可懒加载的增强功能**
10. **工程结构适合“单 Agent 开发工程师 + Coding Agent”持续维护**

现有原型已经包含实时、作业、设备、报警、记录、系统等完整模块，并定义了总览、布局、物料、配方、批次、托盘、手动、设备通信、诊断、通信观测、报警、追溯、报表、日志、用户、角色、授权、菜单、设置、标定、备份、升级等页面，应全部保留。

---

# 2. 核心架构原则

正式项目采用：

```text
┌────────────────────────────────────────────┐
│                 Vue HMI                    │
│                                            │
│ Views                                      │
│   ↓                                        │
│ Feature Components                         │
│   ↓                                        │
│ Domain Stores / Composables                │
│   ↓                                        │
│ Application Services                       │
│   ↓                                        │
│ API / Realtime / Command Interfaces        │
└────────────────────┬───────────────────────┘
                     │
              HTTP / WebSocket
                     │
┌────────────────────▼───────────────────────┐
│          DPS Local Runtime Service         │
│                                            │
│ Authentication                             │
│ Device Manager                             │
│ OPC UA Client Manager                      │
│ Subscription Manager                       │
│ LogicalPoint Engine                        │
│ Alarm Engine                               │
│ Command Engine                             │
│ Recipe / Batch / Pallet Service            │
│ Historian / Audit                          │
└────────────────────┬───────────────────────┘
                     │ OPC UA
          ┌──────────┼──────────┐
          ▼          ▼          ▼
        PLC 01     PLC 02     PLC 10
```

必须建立一条硬性边界：

```text
Vue → 不允许 → OPC UA
Vue → 不允许 → PLC
Vue → 不允许 → 直接持有设备 Session

Vue
 ↓
REST / WebSocket / Command API
 ↓
Local Runtime
 ↓
LogicalPoint
 ↓
OPC UA Adapter
 ↓
PLC
```

这一点与当前 HTML 原型已经形成的方向一致：原型明确提出业务层使用 LogicalPoint，协议适配层负责绑定 OPC UA NodeId 或现场地址，并且 UI 不直接持有设备连接或写入会话。

---

# 3. 推荐技术栈

```text
Vue 3
TypeScript
Vite

Vue Router
Pinia

ECharts
Three.js

REST
WebSocket

Vitest
Playwright

ESLint
Prettier
Stylelint

pnpm
```

原则上不引入重量级全局 UI 框架重写现有视觉。

可以使用第三方库解决：

```text
日期
Schema 校验
国际化
图表
3D
虚拟列表
工具函数
```

但 DPS 的：

```text
Button
Input
Select
Card
StatusTag
Led
AlarmBanner
IndustrialTable
Drawer
Dialog
CommandButton
DeviceStatus
JogControl
```

应逐渐沉淀为自己的工业组件，而不是让 Element Plus 等组件库决定产品视觉。

---

# 4. 项目目录

推荐使用 Feature + Domain 的目录方式，而不是传统：

```text
components/
views/
utils/
api/
```

全部堆在一起。

正式结构：

```text
dps-hmi/
│
├─ public/
│  ├─ assets/
│  │  ├─ domec-app.ico
│  │  ├─ domec-app-icon.png
│  │  ├─ domec-logo-red.png
│  │  ├─ domec-avatar-light.png
│  │  └─ domec-avatar-dark.png
│  └─ models/
│     └─ ...
│
├─ src/
│  │
│  ├─ app/
│  │  ├─ App.vue
│  │  ├─ bootstrap.ts
│  │  ├─ router/
│  │  │  ├─ index.ts
│  │  │  ├─ routes.ts
│  │  │  └─ guards.ts
│  │  ├─ providers/
│  │  └─ error-handler/
│  │
│  ├─ layouts/
│  │  ├─ WorkstationLayout.vue
│  │  ├─ LoginLayout.vue
│  │  └─ components/
│  │     ├─ TitleBar.vue
│  │     ├─ AlarmBanner.vue
│  │     ├─ SideBar.vue
│  │     ├─ StatusBar.vue
│  │     ├─ UserMenu.vue
│  │     └─ TaskBar.vue
│  │
│  ├─ features/
│  │  ├─ overview/
│  │  ├─ layout/
│  │  ├─ material/
│  │  ├─ recipe/
│  │  ├─ batch/
│  │  ├─ pallet/
│  │  ├─ manual/
│  │  ├─ device/
│  │  ├─ diagnostics/
│  │  ├─ observability/
│  │  ├─ alarm/
│  │  ├─ trace/
│  │  ├─ report/
│  │  ├─ audit/
│  │  ├─ user/
│  │  ├─ role/
│  │  ├─ permission/
│  │  ├─ menu/
│  │  ├─ setting/
│  │  ├─ calibration/
│  │  ├─ backup/
│  │  ├─ upgrade/
│  │  └─ profile/
│  │
│  ├─ domain/
│  │  ├─ device/
│  │  ├─ production/
│  │  ├─ alarm/
│  │  ├─ recipe/
│  │  ├─ pallet/
│  │  ├─ command/
│  │  └─ logical-point/
│  │
│  ├─ stores/
│  │  ├─ session.store.ts
│  │  ├─ workstation.store.ts
│  │  ├─ realtime.store.ts
│  │  ├─ alarm.store.ts
│  │  └─ settings.store.ts
│  │
│  ├─ services/
│  │  ├─ auth.service.ts
│  │  ├─ production.service.ts
│  │  ├─ command.service.ts
│  │  └─ realtime.service.ts
│  │
│  ├─ infrastructure/
│  │  ├─ http/
│  │  │  ├─ http-client.ts
│  │  │  └─ http-error.ts
│  │  ├─ realtime/
│  │  │  ├─ realtime-client.ts
│  │  │  ├─ websocket-client.ts
│  │  │  └─ event-router.ts
│  │  └─ api/
│  │     ├─ auth.api.ts
│  │     ├─ device.api.ts
│  │     ├─ alarm.api.ts
│  │     ├─ recipe.api.ts
│  │     ├─ production.api.ts
│  │     ├─ command.api.ts
│  │     └─ settings.api.ts
│  │
│  ├─ contracts/
│  │  ├─ auth.ts
│  │  ├─ device.ts
│  │  ├─ realtime.ts
│  │  ├─ command.ts
│  │  ├─ alarm.ts
│  │  └─ recipe.ts
│  │
│  ├─ shared/
│  │  ├─ components/
│  │  ├─ composables/
│  │  ├─ directives/
│  │  ├─ utils/
│  │  ├─ types/
│  │  └─ constants/
│  │
│  ├─ design-system/
│  │  ├─ components/
│  │  ├─ tokens/
│  │  └─ icons/
│  │
│  ├─ twin/
│  │  ├─ shared/
│  │  ├─ twin2d/
│  │  └─ twin3d/
│  │
│  ├─ mocks/
│  │  ├─ data/
│  │  ├─ mock-api/
│  │  ├─ mock-realtime/
│  │  └─ scenarios/
│  │
│  ├─ i18n/
│  │  ├─ zh-CN.ts
│  │  └─ en-US.ts
│  │
│  └─ styles/
│     ├─ reset.css
│     ├─ tokens.css
│     ├─ base.css
│     ├─ workstation.css
│     ├─ themes.css
│     ├─ density.css
│     └─ prototype-compat.css
│
├─ tests/
│  ├─ unit/
│  ├─ integration/
│  ├─ visual/
│  └─ e2e/
│
├─ docs/
│  ├─ architecture/
│  ├─ api/
│  ├─ agent/
│  └─ adr/
│
├─ .env.development
├─ .env.production
├─ vite.config.ts
├─ tsconfig.json
└─ package.json
```

---

# 5. HTML 原型 → Vue 页面映射

当前 Renderer 不改变业务含义，只改变实现方式。

| 原型 Page Key | Vue Route | Vue 页面 |
|---|---|---|
| `overview` | `/overview` | `OverviewView.vue` |
| `layout` | `/layout` | `LayoutView.vue` |
| `products` | `/materials` | `MaterialView.vue` |
| `recipes` | `/recipes` | `RecipeView.vue` |
| `batches` | `/batches` | `BatchView.vue` |
| `pallets` | `/pallets` | `PalletView.vue` |
| `manual` | `/manual` | `ManualView.vue` |
| `assets` | `/devices` | `DeviceView.vue` |
| `diagnostics` | `/diagnostics` | `DiagnosticsView.vue` |
| `observability` | `/observability` | `ObservabilityView.vue` |
| `alarm` | `/alarms` | `AlarmView.vue` |
| `trace` | `/trace` | `TraceView.vue` |
| `reports` | `/reports` | `ReportView.vue` |
| `audit` | `/audit` | `AuditView.vue` |
| `users` | `/system/users` | `UserView.vue` |
| `roles` | `/system/roles` | `RoleView.vue` |
| `permissions` | `/system/permissions` | `PermissionView.vue` |
| `menus` | `/system/menus` | `MenuView.vue` |
| `settings` | `/system/settings` | `SettingsView.vue` |
| `calibration` | `/system/calibration` | `CalibrationView.vue` |
| `backups` | `/system/backups` | `BackupView.vue` |
| `upgrade` | `/system/upgrade` | `UpgradeView.vue` |
| `profile` | `/profile` | `ProfileView.vue` |

原型已经建立三级角色等级并据此限制菜单，包括操作员、工程师、管理员。对应的授权页面还包含查看、新增、修改、删除、导出、确认、下发等操作权限，这部分应进入正式 RBAC 模型，而不能只做菜单隐藏。

---

# 6. 1:1 复刻策略

## 6.1 第一阶段禁止“优化设计”

重构第一目标是：

> 改代码结构，不改产品。

因此第一轮 Vue 重构：

```text
颜色不改
尺寸不改
间距不改
圆角不改
字体不改
布局不改
交互不改
文案不改
图标不改
响应式规则不改
```

原型已经建立完整的工业 UI Token，包括背景、Surface、文字、Border、Primary、Accent、Success、Warning、Info、Shadow、Mono/Sans/Display Font 等变量。

这些变量直接迁移为：

```css
/* styles/tokens.css */

:root {
  --dps-bg: #e9e5dc;
  --dps-desktop: #d8d4cb;

  --dps-surface: #fffdf8;
  --dps-surface-2: #f7f4ec;
  --dps-surface-3: #f1ead9;

  --dps-text: #2b2620;
  --dps-muted: #81796c;

  --dps-primary: #b8860b;
  --dps-accent: #c8000f;

  --dps-success: #2f855a;
  --dps-warning: #dd6b20;
  --dps-info: #3178b8;
}
```

第一阶段甚至可以暂时保留原来的 CSS Class 名：

```text
.app-window
.titlebar
.alarm-banner
.shell
.sidebar
.workspace
.statusbar
.card
.data-table
.recipe-workspace-v25
...
```

等视觉回归测试全部通过以后，再考虑是否语义化重命名。

---

# 7. Shell 拆分

原来的：

```html
<main class="app-window">
```

拆成：

```vue
<WorkstationLayout>
  <TitleBar />

  <AlarmBanner />

  <div class="shell">
    <SideBar />

    <main class="workspace">
      <RouterView />
    </main>
  </div>

  <StatusBar />

  <GlobalDialogHost />
  <GlobalDrawerHost />
  <ToastHost />
</WorkstationLayout>
```

原型中的标题栏已经同时承担：

```text
Logo
系统名称
版本号
Theme
Language
Density
生产服务状态
当前用户
窗口按钮
```

这一结构应完整保留。

---

# 8. Design System

建议建立 DPS 自己的工业组件。

```text
DpsButton
DpsIconButton
DpsInput
DpsSelect
DpsTextarea

DpsCard
DpsPanel
DpsDrawer
DpsDialog

DpsTable
DpsStatusTag
DpsLed
DpsKpi

DpsToolbar
DpsFilterBar
DpsPager

DpsAlarmBanner
DpsDeviceState
DpsQualityIndicator

DpsCommandButton
DpsJogButton

DpsEmptyState
DpsLoadingState
DpsErrorState
```

特别需要单独实现：

```text
DpsCommandButton
```

而不是普通：

```html
<button>
```

它负责统一处理：

```text
权限
运行模式
二次确认
Pending
Accepted
Executing
Completed
Rejected
Timeout
审计
```

这样页面永远不负责工业命令生命周期。

---

# 9. State 拆分

当前原型大量数据集中于单个：

```js
const state = {}
```

正式项目严禁继续使用 Mega Store。

建议划分：

```text
sessionStore
    登录用户
    Role
    Permission
    Session

workstationStore
    Theme
    Language
    Density
    3D Enabled
    3D Quality

productionStore
    当前模式
    当前批次
    生产状态
    产量
    节拍

deviceStore
    设备状态摘要

alarmStore
    Active Alarm
    Ack State

realtimeStore
    LogicalPoint
    Data Quality
    Last Update
    Connection State

uiStore
    Drawer
    Dialog
    Toast
```

不要：

```ts
const useGlobalStore = defineStore(...)
```

保存整个 DPS。

---

# 10. 数据模型

禁止 UI 直接绑定后端 DTO。

必须区分：

```text
Transport DTO
      ↓
Mapper
      ↓
Domain Model
      ↓
Store
      ↓
ViewModel
      ↓
Vue Component
```

例如：

```ts
export interface DeviceDto {
  code: string
  name: string
  state: string
  primaryProtocol?: string
  ip?: string
}
```

转换：

```ts
export interface Device {
  id: DeviceId
  code: string
  name: string
  status: DeviceStatus
  connection: DeviceConnectionState
}
```

这样未来后端字段调整不会污染整个 Vue 项目。

---

# 11. LogicalPoint 模型

LogicalPoint 应成为实时数据绑定的最核心抽象。

建议：

```ts
export type DataQuality =
  | 'GOOD'
  | 'UNCERTAIN'
  | 'BAD'
  | 'STALE'

export interface LogicalPoint<T = unknown> {
  key: string

  value: T

  quality: DataQuality

  sourceTimestamp: string
  serverTimestamp: string

  writable: boolean
}
```

示例：

```text
RobotA.Position.X
RobotA.Position.Y
RobotA.Position.Z

RobotA.State
RobotA.Alarm

PLC01.AutoMode
PLC01.Heartbeat

Pallet.L01.Present
Pallet.L01.CompletedCount
```

页面只知道：

```text
RobotA.Position.X
```

不知道：

```text
ns=4;s=Robot.Axis.X
```

这也是现有原型“统一通信抽象”的设计方向。

---

# 12. REST API 预留

建立统一 Base URL：

```env
VITE_API_BASE_URL=http://127.0.0.1:xxxx/api
VITE_WS_URL=ws://127.0.0.1:xxxx/ws
```

建议 API：

```text
/api/v1/auth
/api/v1/users
/api/v1/roles
/api/v1/permissions

/api/v1/devices
/api/v1/connections
/api/v1/logical-points

/api/v1/materials
/api/v1/recipes
/api/v1/batches
/api/v1/pallets

/api/v1/alarms
/api/v1/traces
/api/v1/reports
/api/v1/audits

/api/v1/settings
/api/v1/calibrations
/api/v1/backups
/api/v1/upgrades

/api/v1/commands
/api/v1/diagnostics
```

前端不应该直接：

```ts
fetch('/api/v1/devices')
```

而应该：

```ts
deviceService.list()
```

进一步：

```text
View
 ↓
DeviceService
 ↓
DeviceRepository
 ↓
DeviceApi
 ↓
HttpClient
```

---

# 13. API Interface

定义接口而不是直接绑定 HTTP。

```ts
export interface DeviceRepository {
  list(): Promise<Device[]>

  get(id: string): Promise<Device>

  getPoints(id: string): Promise<LogicalPoint[]>

  getConnections(id: string): Promise<DeviceConnection[]>
}
```

生产环境：

```ts
class HttpDeviceRepository implements DeviceRepository {}
```

Mock 环境：

```ts
class MockDeviceRepository implements DeviceRepository {}
```

这样：

```text
HTML 原型 Mock
        ↓
Vue Mock Runtime
        ↓
真实 Runtime
```

切换时页面完全不需要修改。

---

# 14. Mock Runtime

这是整个迁移方案中非常重要的一层。

不要迁移过程中把原型数据全部删除。

应把原来的：

```text
accounts
products
recipes
batches
pallets
robots
devices
alarms
scheduler
sim
```

迁移至：

```text
src/mocks/data/
```

例如：

```text
mock-users.ts
mock-devices.ts
mock-materials.ts
mock-recipes.ts
mock-pallets.ts
mock-alarms.ts
mock-scheduler.ts
```

原型已有 deterministic production simulation 和 scheduler/command lifecycle，因此可以继续保留为开发模拟场景，而不是让正式 Vue 页面塞 `setInterval()` 产生假数据。

Mock 应实现和生产 Runtime 完全相同的接口：

```text
DEV

Vue
 ↓
MockApi
MockRealtimeGateway
MockCommandGateway


PRODUCTION

Vue
 ↓
HttpApi
WebSocketGateway
CommandApi
```

---

# 15. Realtime WebSocket

REST 负责：

```text
CRUD
历史
配置
查询
命令请求
```

WebSocket 负责：

```text
LogicalPoint Update
Device State
Alarm
Batch Update
Pallet Update
Production Event
Command State
Connection Health
```

推荐统一消息 Envelope：

```ts
export interface RealtimeEnvelope<T = unknown> {
  type: string
  seq: number
  timestamp: string
  data: T
}
```

例如：

```json
{
  "type": "logical-point.changed",
  "seq": 184991,
  "timestamp": "2026-08-10T21:20:15.128+08:00",
  "data": {
    "key": "RobotA.Position.X",
    "value": 1250.32,
    "quality": "GOOD"
  }
}
```

EventRouter：

```text
WebSocket
   ↓
RealtimeClient
   ↓
EventRouter
   ├─ logical-point.changed
   ├─ alarm.changed
   ├─ pallet.changed
   ├─ device.changed
   └─ command.changed
         ↓
       Store
```

页面组件不监听原始 WebSocket。

---

# 16. Command API

工业控制命令和普通 CRUD 必须分开。

禁止：

```text
点击按钮
 ↓
直接写变量
 ↓
假设成功
```

使用：

```text
UI
 ↓
CommandService
 ↓
POST /commands
 ↓
Runtime Validation
 ↓
LogicalPoint / PLC
 ↓
Accepted
 ↓
Executing
 ↓
Completed
```

建议命令：

```ts
export interface CommandRequest<T = unknown> {
  type: string
  target: string
  payload: T

  operatorId: string

  correlationId: string
}
```

结果：

```ts
export type CommandState =
  | 'Requested'
  | 'Accepted'
  | 'Executing'
  | 'Completed'
  | 'Rejected'
  | 'Timeout'
  | 'Cancelled'
```

这与现有原型已经存在的 Command/Scheduler 生命周期设计保持一致。

---

# 17. 手动控制页面特别规范

Manual 页面属于高风险页面。

组件：

```text
ManualView
 ├─ ModePanel
 ├─ RobotAJogPanel
 ├─ RobotBJogPanel
 ├─ PositionReadout
 ├─ JogSpeed
 ├─ IOStatusPanel
 └─ CommandFeedback
```

Jog 禁止使用普通 Click。

应该：

```text
PointerDown
    ↓
StartJog Command

PointerUp
PointerCancel
PointerLeave
WindowBlur
    ↓
StopJog Command
```

StopJog 必须设计成失败优先处理。

前端仅负责发出意图：

```text
Jog +X
```

是否允许执行必须由 Runtime 再次判断：

```text
用户权限
手动模式
安全门
急停
Servo Ready
轴状态
设备状态
```

前端权限永远不能作为最终安全边界。

---

# 18. 登录、安全与权限

原型已经包含：

```text
登录
失败锁定
首次登录修改密码
锁定工作站
解锁
注销
密码恢复流程
```

其中首次登录要求修改密码，锁屏要求使用当前用户密码解锁。

正式 Vue 拆为：

```text
features/auth/
 ├─ LoginView.vue
 ├─ FirstLoginPasswordView.vue
 ├─ LockScreen.vue
 ├─ useSession.ts
 └─ auth.service.ts
```

路由 Guard：

```text
Unauthenticated
    ↓
/login

FirstLogin
    ↓
/change-password

Authenticated
    ↓
检查 Route Permission
```

Route Meta：

```ts
{
  path: '/manual',

  meta: {
    permission: 'manual.view',
    minRole: 'engineer'
  }
}
```

按钮还要：

```vue
<PermissionGuard permission="manual.jog">
  <DpsCommandButton />
</PermissionGuard>
```

---

# 19. 2D Twin

2D 不应继续散落在页面 Template 中。

建立：

```text
twin/
  shared/
    plant-model.ts

  twin2d/
    Plant2D.vue
    renderers/
```

核心原则：

```text
一个 PlantModel
      │
      ├──── 2D
      │
      └──── 3D
```

不要建立：

```text
2D State

和

3D State
```

两个真相源。

例如：

```ts
interface PlantObject {
  id: string

  type:
    | 'robot'
    | 'pallet'
    | 'conveyor'
    | 'camera'
    | 'scale'

  position: Vec3

  rotation: Vec3

  state: EquipmentState
}
```

2D 和 3D 同时消费它。

---

# 20. 3D Twin

3D 使用：

```text
Three.js
```

但必须单独 Chunk。

目录：

```text
src/twin/twin3d/
 ├─ index.ts
 ├─ Twin3D.vue
 ├─ engine/
 │  ├─ renderer.ts
 │  ├─ scene.ts
 │  ├─ camera.ts
 │  ├─ controls.ts
 │  └─ lifecycle.ts
 ├─ objects/
 ├─ materials/
 └─ model/
```

调用：

```ts
if (settings.enable3D) {
  const twin = await import('@/twin/twin3d')

  await twin.mount()
}
```

初次启动：

```text
不下载 Three.js Chunk
不加载 GLB
不创建 WebGL Context
不运行 requestAnimationFrame
```

打开 3D 后：

```text
Capability Check
 ↓
Lazy Import
 ↓
Load Assets
 ↓
Create Renderer
 ↓
Start Render Loop
```

关闭 3D：

```text
cancelAnimationFrame
dispose geometry
dispose material
dispose texture
dispose renderer
remove canvas
release reference
```

原型本身已经将上线行为定义为默认 2D，只有开启 3D 后布局和配方页面才创建 WebGL Renderer。

此外，原型当前的 3D Loop 已经通过大约 80ms 的帧间隔主动限帧，以保持工业集成显卡下的前端响应性。

正式版本继续采用：

```text
LOW
15 FPS

MEDIUM
20~25 FPS

HIGH
30 FPS
```

不需要追求游戏级 60 FPS。

---

# 21. Theme / Language / Density

原型已经存在：

```text
Light
Dark
System

zh-CN
en-US

Compact
Standard
Comfortable
```

且标题栏直接允许切换。

正式实现：

```text
settingsStore
 ↓
document.documentElement.dataset
```

例如：

```html
<html
  data-theme="dark"
  data-density="compact"
>
```

语言不再使用原型中的 Text Walker 动态替换，而改成标准 i18n key：

```vue
<h1>{{ t('overview.title') }}</h1>
```

原型中已经存在大量中英文对照内容，因此迁移过程中优先复用现有翻译，而不是重新翻译。

---

# 22. Alarm Architecture

拆：

```text
alarm/
 ├─ AlarmView.vue
 ├─ ActiveAlarmList.vue
 ├─ AlarmDetailDrawer.vue
 ├─ alarm.store.ts
 ├─ alarm.service.ts
 └─ alarm.types.ts
```

状态：

```text
Active
Acknowledged
Recovered
Closed
```

事件：

```text
alarm.created
alarm.updated
alarm.acknowledged
alarm.recovered
```

顶部：

```text
AlarmBanner
```

只读取：

```text
alarmStore.activeCritical
```

不要单独维护第二套报警数组。

---

# 23. Device & Communication

现有设备页的设计方向应保留：

```text
Device
Connection
LogicalPoint
Protocol Mapping
```

彼此独立。

原型已经明确设备主数据、通信连接、设备-连接关系、逻辑点和协议映射在数据层分离。

正式 Domain：

```text
Device

DeviceConnection

LogicalPoint

PointMapping
```

例如：

```ts
interface OpcUaConnection {
  id: string

  endpoint: string

  securityMode: string
  securityPolicy: string

  sessionTimeout: number
  publishingInterval: number

  keepAliveCount: number
  lifetimeCount: number
}
```

前端仅配置这些参数。

连接的真正建立、重连、证书校验等由 Local Runtime 执行。

---

# 24. Observability

通信可观测性不能只是一个页面。

Runtime 应提供：

```text
Connection State
Latency
Reconnect Count
Last Message
Subscription State
Publishing Interval
Stale Point Count
Bad Quality Count
Request Success Rate
```

Vue 只负责显示。

建议实时模型：

```ts
interface ConnectionHealth {
  id: string

  connected: boolean

  latencyMs: number

  reconnects: number

  stalePoints: number

  badPoints: number

  lastUpdate: string
}
```

---

# 25. Recipe Editor

Recipe 属于独立 Feature。

```text
recipe/
 ├─ RecipeView.vue
 ├─ RecipeLibrary.vue
 ├─ RecipeMetadata.vue
 ├─ RecipeToolbar.vue
 ├─ RecipeLayerBar.vue
 ├─ RecipeCanvas2D.vue
 ├─ RecipePreview3D.vue
 ├─ RecipeInspector.vue
 ├─ RecipeValidation.vue
 ├─ recipe.store.ts
 └─ recipe.service.ts
```

必须继续保持：

```text
左：Recipe Library

中：2D Editor

右：Inspector / Preview
```

不重新布局。

3D Preview 与 Layout 3D 共用 Twin Engine，但使用不同 Scene Adapter。

---

# 26. 数据质量

工业 HMI 不能只有：

```text
有值 / 没值
```

统一：

```text
GOOD
UNCERTAIN
BAD
STALE
UNKNOWN
```

UI 行为：

```text
GOOD
正常显示

UNCERTAIN
Warning Style

BAD
Danger Style

STALE
灰化 + Stale 标识

UNKNOWN
显示 —
```

绝对禁止：

```text
通信断了
↓
继续显示上一个值
↓
操作员以为这是实时值
```

---

# 27. 错误处理

统一错误分类：

```text
NETWORK_ERROR

AUTH_ERROR

PERMISSION_ERROR

VALIDATION_ERROR

COMMAND_REJECTED

COMMAND_TIMEOUT

RUNTIME_UNAVAILABLE

REALTIME_DISCONNECTED

UNKNOWN_ERROR
```

页面禁止直接：

```ts
catch (e) {
  alert(e)
}
```

所有异常通过：

```text
ApplicationError
 ↓
GlobalErrorHandler
 ↓
Toast / Dialog / Alarm / Log
```

---

# 28. 工业级前端规范

TypeScript：

```text
strict = true
```

禁止：

```text
any

//@ts-ignore

大量 as unknown as
```

生产代码禁止：

```text
document.querySelector

innerHTML

onclick=

全局 mutable state

随意 setInterval

组件直接 fetch

组件直接 WebSocket

组件直接 Command

页面里出现 OPC UA NodeId
```

允许这些底层行为的目录只能是：

```text
infrastructure/
twin/
```

---

# 29. Module Boundary

需要 ESLint 强制限制 Feature 跨层依赖。

允许：

```text
feature
 ↓
domain
 ↓
service
 ↓
infrastructure
```

禁止：

```text
recipe
 ↓
manual internals

alarm
 ↓
OPC UA

3d
 ↓
Device API

View
 ↓
HttpClient
```

这样 Coding Agent 即使大量自动生成代码，也不容易把架构写散。

---

# 30. Agent 开发约束

建议增加：

```text
AGENTS.md
```

内容至少包含：

```text
1. 不允许修改工业安全边界。

2. UI 不允许直接接触 OPC UA。

3. UI 不允许直接写 PLC。

4. 所有命令必须经过 CommandService。

5. 所有后端通信必须经过 Repository/API。

6. 所有实时数据必须经过 RealtimeGateway。

7. 不允许未经批准修改 Design Token。

8. UI 重构必须通过 Visual Regression。

9. 新 Feature 不允许向其他 Feature 私有目录导入。

10. 业务 DTO 必须定义类型。

11. Mock 与 Production 必须实现相同 Contract。

12. 修改 Domain Contract 必须同步测试。
```

并建议维护：

```text
docs/architecture/
docs/adr/
```

Agent 在修改架构前先读取这些文件。

---

# 31. 测试体系

## Unit

测试：

```text
Mapper
Domain Rule
Store
Recipe Validation
Permission
Command State
Data Quality
```

## Component

测试：

```text
AlarmBanner
JogControl
RecipeEditor
DeviceTree
CommandButton
```

## Integration

测试：

```text
Mock API
 ↓
Service
 ↓
Store
 ↓
Vue
```

## E2E

必须覆盖：

```text
登录

首次改密

锁屏 / 解锁

角色权限

报警确认

设备查看

Recipe 编辑

Batch

Manual 模式

Command 生命周期

3D 开关

通信断开

Runtime 重连
```

---

# 32. 视觉回归测试

要满足“1:1 复刻”，必须建立 Screenshot Baseline。

建议至少：

```text
1920 × 1080

1600 × 900

1366 × 768

1280 × 720
```

对所有核心页面生成：

```text
Light

Dark
```

截图。

动态元素：

```text
Clock
Animation
Realtime Value
3D Animation
```

测试时冻结。

迁移规则：

> Vue 页面 Screenshot 与 HTML 原型基线存在明显视觉差异即判失败。

不能依靠：

> “肉眼看起来差不多。”

---

# 33. 迁移顺序

建议严格按以下顺序执行，而不是让 Agent 一次性重写 1700+ 行 HTML。

### Phase 0 — Freeze

冻结：

```text
HTML 原型
Assets
截图
功能清单
交互清单
```

HTML 原型永远保留为：

```text
/reference/prototype/
```

---

### Phase 1 — Infrastructure

创建：

```text
Vue
TypeScript
Vite
Router
Pinia
Lint
Test
```

完成：

```text
tokens.css
theme
density
i18n
router
error handler
```

---

### Phase 2 — Workstation Shell

迁移：

```text
Desktop
Window
TitleBar
AlarmBanner
Sidebar
Workspace
StatusBar
Drawer
Modal
Toast
Login
LockScreen
```

要求：

```text
视觉 1:1
```

---

### Phase 3 — Read-Only Pages

先迁移：

```text
Overview
Alarm
Trace
Reports
Audit
Observability
```

这类页面风险低。

---

### Phase 4 — Device Domain

迁移：

```text
Devices
Connections
LogicalPoints
Mappings
Diagnostics
```

同时完成 API Contract。

---

### Phase 5 — Production Domain

迁移：

```text
Materials
Recipes
Batches
Pallets
```

---

### Phase 6 — Control Domain

最后迁移：

```text
Manual
Calibration
Command
```

因为这些涉及控制语义。

---

### Phase 7 — 2D

将生产布局统一到：

```text
PlantModel
 ↓
Twin2D
```

---

### Phase 8 — 3D

实现：

```text
lazy loading
capability detection
quality profile
resource dispose
frame cap
```

---

### Phase 9 — Real Runtime

将：

```text
MockRepository
MockRealtimeGateway
```

替换为：

```text
HttpRepository
WebSocketGateway
```

页面原则上：

```text
0 修改
```

---

# 34. 最终运行形态

## 开发环境

```text
Vue HMI
   │
   ├─ Mock REST
   ├─ Mock WebSocket
   ├─ Mock Command
   └─ Scenario Simulator
```

可完全脱离 PLC 开发。

---

## 集成环境

```text
Vue HMI
   │
   ▼
DPS Runtime
   │
   ├─ Simulator
   └─ Mock PLC
```

---

## 生产环境

```text
Windows 工控一体机

┌────────────────────────────┐
│ Chromium / WebView         │
│                            │
│ Vue HMI                    │
└─────────────┬──────────────┘
              │ localhost
              ▼
┌────────────────────────────┐
│ DPS Local Runtime          │
│                            │
│ OPC UA                     │
│ Database                   │
│ Historian                  │
│ Alarm                      │
│ Command                    │
│ Audit                      │
└─────────────┬──────────────┘
              │
              ▼
          PLC × ~10
```

---

# 35. Definition of Done

HTML → Vue 重构只有达到以下条件才算完成：

| 项目 | 验收标准 |
|---|---|
| 页面 | 原型所有页面均已迁移 |
| UI | 与原型 Screenshot 基线一致 |
| Assets | 原品牌资产全部复用 |
| Theme | Light / Dark / System |
| Density | Compact / Standard / Comfortable |
| i18n | 中文 / English |
| Login | 登录 / 首次改密 / Lock / Logout |
| RBAC | Route + Action Permission |
| State | 无 Mega Global State |
| API | 页面无直接 HTTP |
| Realtime | 页面无直接 WebSocket |
| OPC UA | 前端不存在 OPC UA Client |
| Commands | 全部经过 CommandService |
| Mock | 无 Runtime 可完整运行 |
| 2D | 默认可完整生产使用 |
| 3D | 可完全关闭和卸载 |
| Tests | Unit + Integration + E2E |
| Visual | Visual Regression |
| TypeScript | strict |
| Architecture | Module Boundary 自动检查 |
| Agent | 存在 AGENTS.md 和 ADR |

---

# 36. 最重要的迁移原则

最终不是把：

```text
1700 行 HTML
```

改成：

```text
1700 行 Vue
```

而应该完成：

```text
HTML Prototype
      ↓
Visual Contract
      +
Interaction Contract
      +
Mock Business Contract
      ↓
Vue Production Architecture
```

需要保留的是：

```text
视觉
交互
业务概念
状态语义
工业工作站体验
```

需要丢弃的是：

```text
innerHTML Renderer
全局 mutable state
巨型 handleAction
DOM query
模拟数据与页面耦合
页面直接修改业务状态
大量 setInterval
单文件 CSS / JS / HTML
```

---

# 37. 推荐的最终架构基线

```text
                    ┌─────────────────┐
                    │   Vue Router    │
                    └────────┬────────┘
                             │
                    ┌────────▼────────┐
                    │     Views       │
                    └────────┬────────┘
                             │
                    ┌────────▼────────┐
                    │    Features     │
                    └────────┬────────┘
                             │
              ┌──────────────▼──────────────┐
              │ Domain Store / Application │
              └──────────────┬──────────────┘
                             │
             ┌───────────────┴────────────────┐
             │                                │
      ┌──────▼──────┐                  ┌──────▼──────┐
      │ Repository  │                  │ Realtime    │
      └──────┬──────┘                  │ Gateway     │
             │                         └──────┬──────┘
      ┌──────▼──────┐                        │
      │ HTTP Client │                  ┌──────▼──────┐
      └──────┬──────┘                  │ WebSocket   │
             │                         └──────┬──────┘
             └───────────────┬────────────────┘
                             │
                    ┌────────▼────────┐
                    │  Local Runtime  │
                    └────────┬────────┘
                             │
                ┌────────────▼────────────┐
                │ LogicalPoint / Command │
                └────────────┬────────────┘
                             │
                    ┌────────▼────────┐
                    │ OPC UA Adapter  │
                    └────────┬────────┘
                             │
                      PLC / Equipment
```

这套结构应作为 DPS Vue 重构的架构基线。

**HTML 原型负责定义“产品长什么样、怎么操作”；Vue 重构负责把它变成可以稳定运行和演进多年的工业软件。**