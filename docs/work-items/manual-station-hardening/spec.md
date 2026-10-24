# Work Item: 手动控制台生产级交付加固与工位换托闭环 (`manual-station-hardening`)

- **Work Item ID**: `manual-station-hardening`
- **状态 (Status)**: `Completed`
- **分支规范**: `fix/manual-station-hardening`
- **事实源与关联文档**:
  - [HMI 手动维护台工程规格](../../HMI-MANUAL-STATION-SPEC.md)
  - [四轴双区码垛机信号交互字典 V1.2](../../architecture/palletizer-signal-table-v1.2.md)
  - [核心业务架构与状态流转](../../architecture/core-business.md)
  - [AGENTS 工程规范](../../../AGENTS.md)
  - [DESIGN 权威设计规范](../../../DESIGN.md)

---

## 1. 目标与范围 (Goals & Scope)

### 1.1 业务与工程目标
1. **消除工位维护前端伪实现，闭环 Single Writer 真实契约**：
   - 在 `ManualView.vue` 中接入 `Pallet.RequestClear` 与 `Pallet.ConfirmCleared` 真实命令门禁；
   - 点击换托清托时，获取目标工位 `stateVersion`，提交带 `{ targetStateEvidence: true }` 的 `Pallet.RequestClear`，触发叉车安全避让与按钮绿灯；
   - 点击确认就位时，提交带 `{ goodFreshDeviceEvidence: true, targetStateEvidence: true }` 的 `Pallet.ConfirmCleared`，原子清零层箱计数并重回 `InService`。
2. **重构工位卡片生命周期呈现**：
   - 彻底废除 `PalletStationGrid.vue` 中无状态本地伪开关 `toggleOffline`；
   - 严格绑定真实 `PalletStationState`（`Active`/`Full` 显示换托清托，`Clearing` 显示确认就位，`Empty` 显示就绪，`Blocked` 显示受阻原因）。
3. **点动异步补刀闭锁（防弱网飞车）**：
   - 前端维护点动按压状态，当 `StartJog` 的异步响应返回时若操作员已抬手松开，自动补发一次 `StopJog`。
4. **就地一键示教标定基准**：
   - 在 `MotionAuxiliaryPanel.vue` 中新增【示教标定当前位】按钮与确认弹窗，调用 `Device.Calibrate`，消除 `currentActual` prop 告警。
5. **运动学与工位拓扑多态解耦**：
   - 在 Domain 层定义 `IKinematicsSolver` 与 `IPalletStationTopologyProvider` 接口，解耦具体直角四轴专机实现。
6. **自动化测试与权威验证通过**：
   - 补齐前端组件单测覆盖，通过官方全量验证套件 `powershell -NoProfile -File ./eng/verify.ps1 -Profile Full`。

### 1.2 非目标 (Non-Goals)
- 不改变现有的公共 API 契约与 Schema（保持零向后兼容破坏）；
- 不废弃既有离线自动化测试套件。

---

## 2. 验收标准与验证矩阵 (Acceptance Criteria)

1. [ManualView.vue](file:///d:/Dev/Domec/DPS/frontend/src/modules/manual/ManualView.vue) 正确挂载 `Pallet.RequestClear` 与 `Pallet.ConfirmCleared` 门禁，带乐观并发锁 `expectedVersion` 且包含正确门禁证据参数。
2. [PalletStationGrid.vue](file:///d:/Dev/Domec/DPS/frontend/src/modules/manual/PalletStationGrid.vue) 移除本地 `isOffline` 伪开关，所有卡片严格依照 `PalletStationState` 呈现按钮与状态标签。
3. [MotionAuxiliaryPanel.vue](file:///d:/Dev/Domec/DPS/frontend/src/modules/manual/MotionAuxiliaryPanel.vue) 支持示教标定事件发射，并修复 `currentActual` prop 默认值保护。
4. [IKinematicsSolver.cs](file:///d:/Dev/Domec/DPS/backend/src/Domec.DPS.Domain/Production/IKinematicsSolver.cs) 与 [IPalletStationTopologyProvider.cs](file:///d:/Dev/Domec/DPS/backend/src/Domec.DPS.Domain/Production/IPalletStationTopologyProvider.cs) 成功声明。
5. 前端单测 `manual-view.spec.ts` 增补测试全量 PASS，无 Vue Prop 告警。
6. 全量通过官方验证套件：`powershell -NoProfile -File ./eng/verify.ps1 -Profile Full`。
