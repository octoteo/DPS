# Work Item: 标定管理功能重构 (calibration-management-refactor)

## 1. 目标

重构 DPS 标定管理全链路（Domain、Runtime、Security、Frontend），解决实时机械手遥测假数据、二次重认证门禁阻断、前后端校验不一致、领域异常英文提示以及跨页面示教联动缺失等问题。

## 2. 范围

- **Backend Domain (`PalletStationCalibration`)**：
  - 统一物理安全包络边界常量（`X/Y ∈ [-10000, 10000] mm`、`Z ∈ [0, 10000] mm`、`R ∈ [-360, 360] °`）。
  - 全部 `DomainRuleException` 错误消息中文化并附带操作处置指引（遵守 `AGENTS.md` 第 16 条）。
- **Backend Runtime & Security**：
  - `CalibrationSaveCommandExecutor` 与 `SqlSugarPalletStationCalibrationRepository` 异常提示中文化。
  - `CalibrationSaveGateEvidenceProvider` 复用 `PalletStationCalibration` 边界常量，消除硬编码重复。
  - `DeviceCalibrateCommandExecutor` 复用统一领域校验与中文异常，保持 `OperationGateMatrixTests` 契约兼容。
- **Frontend (`CalibrationView.vue` & `ManualView.vue`)**：
  - 废除硬编码遥测坐标，对接 `ROBOT-01`（A 区）与 `ROBOT-02`（B 区）真实双机械手遥测并按区正交绑定一键示教。
  - 接入 `HighRiskConfirmDialog.vue` 与 `useSessionStore().hasRecentReauthentication()` 完成二次重认证闭环。
  - 增加客户端输入边界校验、待标定状态识别筛选与快捷跳转 `/manual?zone=&station=` 联动。
  - `ManualView.vue` 解析路由参数自动切换工区与示教目标，示教弹窗统一使用 `Calibration.Save`（携带真实 `version`）。

## 3. 非目标

- 不修改数据库表结构（`0026_pallet_station_calibrations.sql`）与运动学矢量叠加公式（`PalletKinematics.cs`）。
- 不在标定页内嵌机械手点动（Jog）控制面板，点动微调通过跳转 `/manual` 完成。

## 4. 验证策略

- 定向运行 `Domec.DPS.Domain.Tests`、`Domec.DPS.Runtime.Tests`、`Domec.DPS.Server.IntegrationTests`、`Domec.DPS.Contract.Tests` 中标定及设备命令相关测试。
- 运行前端 `calibration-view.spec.ts`、`manual-view.spec.ts`、`calibration-security-gate.spec.ts` 与 `pnpm --dir frontend typecheck`。
- 运行 `./eng/verify.ps1 -Profile Build` 确保全仓构建通过。

- 独立合入前执行 `eng/evidence.ps1 -Profile Full`。软件验证排除标记为 `RealHardware` 的现场用例。
