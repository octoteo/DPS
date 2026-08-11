# WPF 冻结映射

## 1. 总体实现原则

- WPF `View` 只负责视觉、输入和可访问性；
- `ViewModel` 管理页面状态、选择、过滤、命令可用性和导航；
- Application Use Case 执行业务事务；
- Domain 状态机维护生产事实与合法迁移；
- Communication 适配 OPC UA、Modbus TCP 和 Simulation；
- SQLite WAL 由单写者服务负责持久化；
- 高风险操作通过统一确认、权限和审计管道；
- UI 不根据“写入成功”推断设备动作完成。

## 2. 页面映射

| 原型页面 | WPF View | ViewModel | 核心服务/状态源 |
|---|---|---|---|
| 登录 | `LoginView` | `LoginViewModel` | `IAuthenticationService` |
| 首次改密 | `FirstPasswordChangeView` | `FirstPasswordChangeViewModel` | `IPasswordService` |
| 锁屏 | `LockScreenView` | `LockScreenViewModel` | `IWorkstationLockService` |
| 应用外壳 | `ShellWindow` | `ShellViewModel` | 导航、报警、会话、运行状态 |
| 总览 | `OverviewView` | `OverviewViewModel` | `IProductionSnapshotReader` |
| 产线布局 | `PlantLayoutView` | `PlantLayoutViewModel` | 2D场景模型、可选3D适配器 |
| 产品 | `ProductsView` | `ProductsViewModel` | `IProductApplicationService` |
| 配方 | `RecipesView` | `RecipeWorkspaceViewModel` | `IRecipeApplicationService`、校验器 |
| 批次 | `BatchesView` | `BatchesViewModel` | `IBatchApplicationService` |
| 托盘 | `PalletsView` | `PalletsViewModel` | `IPalletApplicationService` |
| 手动操作 | `ManualControlView` | `ManualControlViewModel` | `IDeviceCommandService`、安全快照 |
| 设备与通信 | `DeviceCommunicationView` | `DeviceCommunicationViewModel` | 设备、连接、逻辑点配置 |
| 设备诊断 | `DiagnosticsView` | `DiagnosticsViewModel` | `IDiagnosticsReader` |
| 通信可观测 | `CommunicationObservabilityView` | `CommunicationObservabilityViewModel` | 协议指标、订阅和监视点 |
| 报警 | `AlarmCenterView` | `AlarmCenterViewModel` | `IAlarmApplicationService` |
| 追溯 | `TraceabilityView` | `TraceabilityViewModel` | `ITraceabilityQueryService` |
| 报表 | `ProductionReportsView` | `ProductionReportsViewModel` | `IReportQueryService` |
| 日志 | `AuditLogsView` | `AuditLogsViewModel` | `ILogQueryService`、关联查询 |
| 个人中心 | `ProfileView` | `ProfileViewModel` | 用户资料、安全和会话服务 |
| 用户/角色/权限/菜单 | 对应管理 View | 对应 ViewModel | `IAuthorizationAdministrationService` |
| 系统设置 | `SystemSettingsView` | `SystemSettingsViewModel` | 版本化设置服务 |
| 标定 | `CalibrationView` | `CalibrationViewModel` | `ICalibrationApplicationService` |
| 备份 | `BackupRestoreView` | `BackupRestoreViewModel` | `IBackupService`、恢复编排器 |
| 升级 | `SoftwareUpgradeView` | `SoftwareUpgradeViewModel` | Updater IPC、包验证、迁移预览 |

## 3. 关键状态机

### PLC 请求

```text
Received
→ Validating
→ Accepted / Rejected
→ Reserved
→ Executing
→ Completed / TimedOut / Unknown
→ TraceRecorded / ReconciliationRequired
```

### 控制命令

```text
Requested
→ Validating
→ Sending
→ Sent
→ Accepted
→ Executing
→ Completed
```

终止或异常状态：`Rejected`、`TimedOut`、`Failed`、`Unknown`、`Cancelled`。

### 配方

```text
Draft
→ ReviewReady
→ Approved
→ Published
→ Disabled
```

已发布内容不可原地修改。所有变更创建新修订。

## 4. WPF 专项要求

- `PerMonitorV2` DPI 感知；
- 最小有效工作区约 `1024 × 640 DIP`；
- `DataGrid` 行列虚拟化和异步分页；
- `CollectionViewSource` 只处理小集合，日志由数据库分页；
- `Dispatcher` 只更新可见快照，不在 UI 线程轮询协议；
- 定时刷新使用合并/节流，避免每个点位独立通知风暴；
- 2D优先使用轻量 `DrawingVisual`/Canvas/SVG等价模型；
- 3D独立模块、延迟加载、失败时回退2D；
- 模态确认、Toast、抽屉和导航统一为可测试服务；
- 所有按钮 `CanExecute` 同时受权限、模式、互锁、质量和状态影响。

## 5. V2.6 外围设备 HMI 映射增量

| 原型能力 | 建议 WPF View / ViewModel | Application / Adapter |
|---|---|---|
| 二维码相机总览/实时数据 | `PeripheralDeviceHmiView` / `PeripheralDeviceHmiViewModel` | `ICameraDiagnosticAdapter` |
| 相机工程调试 | 同上 | `IPeripheralDebugSessionService` + 相机适配器 |
| 称重总览/实时数据 | `PeripheralDeviceHmiView` / `PeripheralDeviceHmiViewModel` | `IScaleDiagnosticAdapter` |
| 称重工程调试 | 同上 | `IPeripheralDebugSessionService` + 称重适配器 |
| 原始通信 | `RawFramesView` 或诊断页签 | `IRawFrameBuffer` |
| 设备事件 | 诊断事件页签 | `IDeviceEventQueryService` |

Presentation 仅依赖外围设备诊断抽象，不直接引用相机 SDK、Socket、串口或称重设备具体协议实现。
