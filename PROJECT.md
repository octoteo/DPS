# Project: PalletizerRobot.V1 软硬件联调闭环

## Architecture
- **系统核心**: 四轴双工区码垛机器人（PalletizerRobot.V1）控制系统闭环。
- **分层边界与数据流**:
  1. `Domain`: `Domec.DPS.Domain` 维持对基础设施与驱动的零依赖，拥有标定聚合 `PalletStationCalibration`、工位 `PalletStation`、任务模型 `PickTask`/`PlaceTask`（四轴空间坐标与吸盘数）、箱体流转 `BoxFlow`。
  2. `Persistence`: SqlSugar 仓储与实体，最新数据库迁移 `0026_pallet_station_calibrations`。
  3. `Communication`: 统一抽象层声明 494 个标准现场点位及西门子 S7-1500 `ns=3;s=...` 符号节点，包含 A/B 双区 88 点任务交互、上位机 7 点读写区、PLC 23 点状态报警区（A/B 双区正交分区）及 376 点 HMI 读写区。
  4. `Runtime`: 包含标定服务、命令网关与执行器（7 个受控设备命令）、`InspectionOrchestrationWorker` 运动学决策、`DeviceIoSideEffectDispatcher` 专机任务下发与 Echo 镜像回读防呆校验、1Hz 看门狗、20 工位基线状态同步器、PLC 报警订阅与模态弹窗双向脉冲闭环。
  5. `Frontend`: Vue 3 + Pinia + TypeScript，严格遵守 `DESIGN.md`（浅色工控暖灰基线 `--dps-desktop: #e8e2d5`、36px/46px 盒模型高度阶梯、盒模型隔离防溢出、纯正规范简体中文、杜绝版本号外露），实现 A/B 双工区手动维护台 `ManualView.vue`、标定维护台 `CalibrationView.vue`、全局 PLC 模态报警弹窗与报警中心。
  6. `E2E Testing`: 独立黑盒测试套件（Tier 1~4），发布 `TEST_READY.md`。

## Feature Inventory
| # | Feature | Description | Milestone | Source |
|---|---------|-------------|-----------|--------|
| 1 | 工位与抓取点标定领域模型 | `PalletStationCalibration` 聚合与值对象，维护 20 工位原点 $(X_0, Y_0, Z_0)$ 及 A/B 抓取点基准 $(X_{pick}, Y_{pick}, Z_{pick}, R_{pick})$，与配方解耦，支持版本追溯 | M1 | ORIGINAL_REQUEST R1, spec_miner |
| 2 | 标定数据库迁移与仓储 | SqlSugar 迁移脚本 `0026_pallet_station_calibrations` 及 `IPalletStationCalibrationRepository` 仓储实现 | M1 | explorer_backend, ORIGINAL_REQUEST R1 |
| 3 | 标定管理 API 与保存命令 | `/api/v1/calibration` 查询端点与 `Calibration.Save` 命令执行器，网关权限策略激活 | M1 | explorer_backend, contracts |
| 4 | 任务模型空间坐标扩展 | `PickTask` 扩展四轴坐标与吸盘数；`PlaceTask` 扩展预放/目标四轴坐标与吸盘数 | M1 | explorer_backend, ORIGINAL_REQUEST R3 |
| 5 | 命令网关矩阵扩展与对齐 | `operation-gate-matrix.json` 激活 `Device.StartJog/StopJog/Home/Park`，新增 `Device.SetSuction/ManualPosition/Calibrate`，前后端门禁与契约测试对齐 | M2 | explorer_frontend, ORIGINAL_REQUEST R2 |
| 6 | 7 个受控设备命令执行器 | 后端实现 StartJog, StopJog, SetSuction, ManualPosition, Home, Park, Calibrate 命令执行器并接入 OPC UA 写通道与安全门禁 | M2 | explorer_backend, explorer_frontend, R2 |
| 7 | 运动学矢量叠加与抬升决策 | 配方相对坐标叠加工位标定原点计算绝对目标位，计算预放位安全抬升 $\Delta Z_{safe}$，R 轴 `[-180°, +180°]` 最短就近旋转 | M3 | ORIGINAL_REQUEST R3, spec_miner |
| 8 | 运行时流程与任务分流触发 | `InspectionOrchestrationWorker` 订阅到位信号，条码与双区校验（Upper->Robot 1, Lower->Robot 2），生成 PickTask 并驱动流程，HeldByRobot 放料重规划 | M3 | ORIGINAL_REQUEST R3, core-business.md |
| 9 | PalletizerRobot.V1 专用任务下发 | `DeviceIoSideEffectDispatcher` 对接 494 点位契约，Cmd 5 取料与 Cmd 15 放料参数写入并置位 Request | M3 | ORIGINAL_REQUEST R4, spec_miner |
| 10 | 严格镜像参数回读防呆校验 (Echo) | 监听 PLC `ReplyRequest`，逐项严格比对 19 项回读参数与原发送参数，不一致时拦截并报警 | M3 | ORIGINAL_REQUEST R4, spec_miner |
| 11 | 任务状态机推进与 ErrorCode 映射 | 监听 PLC `TaskStatus` (10/20/30) 驱动任务完成/失败，映射 15 种底层错误码，动作完成后复位 Request 信号 | M3 | ORIGINAL_REQUEST R4, spec_miner |
| 12 | 1Hz 在线心跳看门狗服务 | 后台调度服务每秒向 `Watchdog.Heartbeat` 写入递增心跳计数，实现断线/僵死互锁 | M4 | ORIGINAL_REQUEST R5, spec_miner |
| 13 | 20 工位基线状态矩阵同步器 | 工位初始化、状态迁移、码放完成及换托时，将 6 类状态同步写入 `PalletStation.Station[1..20]` 数组 | M4 | ORIGINAL_REQUEST R5, spec_miner |
| 14 | 叉车换托安全离线交互流程 | 申请离线 ➔ 机械手避让 ➔ 允许离线 ➔ 叉车换托 ➔ 现场工位确认按钮 ➔ 复位层箱计数与开启新托盘周期 | M4 | ORIGINAL_REQUEST R5, spec_miner |
| 15 | 双区 100 位报警数组订阅解析 | 实时订阅并解析 A/B 双区各 100 位停机报警（AlarmStop）与 100 位警告报警（AlarmWarn）布尔数组，提供多语言与规范中文映射 | M5 | ORIGINAL_REQUEST R6, spec_miner |
| 16 | PLC 模态报警弹窗双向闭环 | 监听 `DialogRequest`，HMI 弹出全局最高优先级模态框，操作员点击【是/否】分别向 `DialogConfirm`/`DialogDismiss` 触发脉冲并复位 | M5 | ORIGINAL_REQUEST R6, spec_miner |
| 17 | 报警中心与界面纯正中文化 | `AlarmBanner.vue` 与 `AlarmsView.vue` 消除英文硬编码，严格遵循纯正规范简体中文规范 | M5 | explorer_frontend, AGENTS.md |
| 18 | HMI 手动调试控制台重构 | 重构 `ManualView.vue`：A/B 双工区切换、8 轴 Hold-to-Jog 长按防呆、寸动步进、吸盘气动控制、20 工位维护、实时坐标 LCD 与限位条、MDI 定位、急停/安全门联锁 | M6 | ORIGINAL_REQUEST R2, hmi-manual-station.html |
| 19 | HMI 标定管理台重构 | 重构 `CalibrationView.vue`：20 工位原点偏置表单、A/B 抓取点绝对坐标配置、实时坐标“示教当前点”读取与保存、版本追溯 | M6 | ORIGINAL_REQUEST R1, R2, hmi-manual-station.html |
| 20 | E2E 需求驱动黑盒测试套件 | 覆盖 R1~R6 的 Tier 1 (功能)、Tier 2 (边界)、Tier 3 (交叉)、Tier 4 (真实工况) 黑盒测试套件及发布 `TEST_READY.md` | E2E | Dual Track, AGENTS.md |
| 21 | 全系统闭环验证与加固 | Phase 1 通过 100% E2E 测试；Phase 2 对抗性白盒漏洞挖掘与覆盖率加固（Tier 5） | Final | Dual Track, AGENTS.md |

## Milestones
| # | Name | Scope | Dependencies | Status |
|---|------|-------|-------------|--------|
| M1 | 标定管理服务与领域数据基础 | Feature 1, 2, 3, 4 | none | DONE |
| M2 | 受控控制命令网关与后端执行器 | Feature 5, 6 | M1 | DONE |
| M3 | 取放料运动学决策与专机任务握手闭环 | Feature 7, 8, 9, 10, 11 | M1, M2 | DONE |
| M4 | 1Hz 看门狗与 20 工位基线状态矩阵同步 | Feature 12, 13, 14 | M1 | DONE |
| M5 | PLC 报警中心解析与模态弹窗双向确认闭环 | Feature 15, 16, 17 | M2 | DONE |
| M6 | 前端 HMI 手动维护台与标定台重构 | Feature 18, 19 | M1, M2, M5 | DONE |
| E2E | 需求驱动 E2E 黑盒测试套件 (Dual Track) | Feature 20 (Tiers 1~4) | none (parallel) | DONE |
| Final | 全系统集成验收与对抗性加固 | Feature 21 (100% E2E + Tier 5 Hardening) | M1~M6, E2E | IN_PROGRESS |

## Interface Contracts
### CalibrationService ↔ Kinematics / Runtime
- `IPalletStationCalibrationRepository.GetByStationAsync(stationId)`: 返回工位原点偏置 $(X_0, Y_0, Z_0, R_0)$。
- `IPalletStationCalibrationRepository.GetPickBaselineAsync(area)`: 返回 A/B 区进料抓取点基准绝对坐标 $(X_{pick}, Y_{pick}, Z_{pick}, R_{pick})$。
- `CalculateTargetCoordinates(Vector3 origin, Vector3 relativePlacement, decimal safeDeltaZ, decimal recipeRotation)`: 返回 `(PrePlaceCoord, TargetCoord)`。

### Command Gate & Matrix ↔ Device IO
- `operation-gate-matrix.json`: 声明 `Device.StartJog`, `Device.StopJog`, `Device.SetSuction`, `Device.ManualPosition`, `Device.Home`, `Device.Park`, `Device.Calibrate`。
- `CommandTypes`: 对应后端常量。
- `ICommandExecutor`: 校验 OperatingMode (`Manual`), 安全回路（急停/安全门），通过 `IDeviceWriteChannel` 写入 OPC UA 节点。

### Runtime ↔ PalletizerRobot.V1 OPC UA
- **Cmd 5 (取料)**: 写入 `Task.A/B.CommandId = 5`, `PickCoordX/Y/Z/R`, `BoxCode`, `SuctionCups`，置位 `Request = true`。
- **Cmd 15 (放料)**: 写入 `Task.A/B.CommandId = 15`, `PrePlaceCoordX/Y/Z/R`, `TargetCoordX/Y/Z/R`, `BoxCode`, `PalletCode`, `TargetLayer`, `TargetBox`, `TotalLayers`, `TotalBoxes`, `SuctionCups`，置位 `Request = true`。
- **Echo 比对**: 监听 `ReplyRequest = true`，比对发送与回读参数。一致进入 Executing；不一致置位防呆报警。
- **完成与复位**: `TaskStatus = 10` (取料完成) / `20` (放料完成) / `30` (取料失败)；处理后复位 `Request = false`。

### Watchdog & Station Matrix ↔ OPC UA
- 周期 1000ms 递增写入 `Watchdog.Heartbeat` (`ns=3;s="上位机读写变量"."上位机在线状态"`)。
- 工位状态变更写入 `PalletStation.Codes`, `Statuses`, `TotalLayers`, `TotalBoxes`, `CurrentLayers`, `CurrentBoxes` 数组。

### Alarm Center ↔ Frontend Modal Dialog
- 订阅 `Alarm.A/B.StopAlarms[0..99]`, `Alarm.A/B.WarningAlarms[0..99]`。
- 监听 `Alarm.A/B.Dialog` (`DialogRequest`)，通过 SignalR 推送 `PlcDialogRequestEvent`。
- HMI 响应点击发送 `Device.AcknowledgePlcDialog(area, confirmed)`，向 `ConfirmBtn` 或 `CancelBtn` 写入脉冲（置 true 经延时置 false）。

## Code Layout
- `backend/src/Domec.DPS.Domain/Production/`: `PalletStationCalibration.cs`, 扩展 `PalletStation.cs`, `RobotTasks.cs`
- `backend/src/Domec.DPS.Persistence.SqlSugar/Migrations/`: `0026_pallet_station_calibrations.sql`
- `backend/src/Domec.DPS.Persistence.SqlSugar/Repositories/`: `PalletStationCalibrationRepository.cs`
- `backend/src/Domec.DPS.Application/Commands/`: 7 个设备控制命令与标定命令模型与验证器
- `backend/src/Domec.DPS.Runtime/Commands/`: 7 个受控命令执行器实现
- `backend/src/Domec.DPS.Runtime/Kinematics/`: 坐标叠加与安全抬升算法
- `backend/src/Domec.DPS.Runtime/Devices/`: 专机下发器、Echo 防呆拦截、看门狗服务、20 工位同步器、报警解析服务
- `contracts/operation-gate-matrix.json`: 网关矩阵定义
- `frontend/src/security/command-gates.ts`: 前端命令门禁
- `frontend/src/modules/manual/`: `ManualView.vue` 及手动台组件
- `frontend/src/modules/system/`: `CalibrationView.vue`
- `frontend/src/components/`: `PlcAlarmModal.vue`, `AlarmBanner.vue`
- `frontend/tests/e2e/`: `palletizer-manual-station.spec.ts`, `palletizer-e2e.spec.ts`
- `tests/e2e/`: 端到端黑盒测试套件 (Dual Track)
