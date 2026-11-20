# Work Item: 急停常闭极性对齐与 Z 轴安全坐标重构 (`estop-polarity-and-z-axis-kinematics`)

- **Work Item ID**: `estop-polarity-and-z-axis-kinematics`
- **状态 (Status)**: `Completed`
- **分支规范**: `fix/estop-polarity-and-z-axis-kinematics`
- **事实源与关联文档**:
  - [四轴双区码垛机信号交互字典 V1.2](../../architecture/palletizer-signal-table-v1.2.md)
  - [操作门禁矩阵 contracts/operation-gate-matrix.json](../../../contracts/operation-gate-matrix.json)
  - [AGENTS 工程规范](../../../AGENTS.md)
  - [现场急停与 Z 轴物理事实确认 plan.md](file:///C:/Users/Administrator/.gemini/antigravity/brain/742ee171-2713-43a0-bd78-288f0661483b/plan.md)

---

## 1. 目标与范围 (Goals & Scope)

### 1.1 业务与工程目标
1. **急停常闭安全逻辑反转**：
   - 现场急停物理回路为常闭触点（NC），PLC 在正常状态持续发出 `ON` (true / 1)；当急停被拍下或回路断开时发出 `OFF` (false / 0)；
   - 修正 `DeviceWriteChannel.IsEmergencyStopActiveAsync`，当 PLC 信号为 `false` 时才判定急停动作断开，消除正常状态下的急停误报与控制闭锁；
   - 通信异常与点位读取失败时维持 Fail-Closed 防御原则（默认视为急停触发）。
2. **垂直升降轴 (Z 轴) 物理坐标系重构**：
   - 最高点机械原点标定为 `0.00 mm`，向下移动位移为正数；
   - 重构 `HomeAsync` 与 `ParkAsync`，在回原点与待料位停泊时将 Z 轴向上安全抬升至最高点 `0.00 mm`，到位并稳定后方可执行水平与旋转平移；
   - 消除此前向地面俯冲 850mm 的安全隐患。
3. **低位工件防撞干涉门限与系统参数在线配置**：
   - 新增增量数据库迁移 `0041_adjust_z_axis_kinematic_safety_configs.sql`，更新 `system_configs` 中的四项运动学安全参数；
   - `kinematics.z.lowInterferenceThreshold` 调整为 `1000mm`（下降深度超过 1000mm 触发互锁）；
   - `kinematics.z.safeElevation` 与 `kinematics.z.standbyElevation` 调整为 `0mm`；
   - 更新 `BusinessDatabaseMigrator.cs` 将版本推进至 `0041`。
4. **前端 HMI 界面与状态机联动**：
   - `ManualSafetyBanner.vue` 判定逻辑改为 `actualZ > lowZThreshold`，更新文案与滞环缓冲；
   - `ManualView.vue` 与仿真服务对齐默认坐标与安全配置；
   - 全量测试套件通过。

---

## 2. 验收标准与验证矩阵 (Acceptance Criteria)

1. `IsEmergencyStopActiveAsync` 在 PLC 信号为 `true` 时返回 `false`（正常），在为 `false` 时返回 `true`（急停），异常时返回 `true`。
2. 处于低位时调用 `HomeAsync` 或 `ParkAsync`，机械手首先向上提至最高点（`0mm`），物理到位判据满足后才平移 X/Y/R。
3. 数据库增量迁移 `0041` 正确执行，系统版本推进至 `0041`。
4. 前端界面在机械手处于 0~1000mm 时显示绿色“标高安全”；超过 1000mm 时触发橙色“低位工件防撞干涉互锁已触发”。
5. 全量通过官方验证套件：`powershell -NoProfile -File ./eng/verify.ps1 -Profile Full`。
