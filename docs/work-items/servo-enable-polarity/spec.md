# Work Item: 伺服动力使能常开物理反逻辑对齐 (`servo-enable-polarity`)

- **Work Item ID**: `servo-enable-polarity`
- **状态 (Status)**: `Completed`
- **分支规范**: `fix/servo-enable-polarity`
- **事实源与关联文档**:
  - [四轴双区码垛机信号交互字典 V1.2](../../architecture/palletizer-signal-table-v1.2.md)
  - [AGENTS 工程规范](../../../AGENTS.md)
  - [现场西门子 S7-1500 PLC (192.168.105.20:4840) 真机点位实测]

---

## 1. 目标与背景描述 (Goal Description)

### 1.1 现场物理缺陷排查事实
在工控现场一体机控制台上，操作员观察到：
1. 码垛机器人（ROBOT-01/二层A区 与 ROBOT-02/一层B区）在处于物理在线且通电准备完毕的正常工况下，HMI 手动控制台界面顶部伺服动力开关呈灰色“伺服主回路未使能”，点动与示教操作被安全门禁判定为锁死（`canJog = false`）；
2. 经直连现场西门子 S7-1500 PLC (`opc.tcp://192.168.105.20:4840`) 真实 OPC UA 点位读取检验：
   - 正常开机作业状态下，`ns=3;s="A区轴使能按钮"` 的物理真实值为 `False` (0)；
   - 现场西门子 PLC 内部运动控制功能块采用反逻辑驱动伺服动力使能（0 为常开动力使能接通，1 为切断去使能）；
   - 上位机此前直接将 PLC 读取的原始布尔值透传为 `ServoEnabled`，导致正常物理使能状态被错误研判为未使能，点动操作全部遭到闭锁阻断；
   - 执行 `Device.SetAxisEnable` 写入时同样存在极性相反，上位机发送开启使能反而向 PLC 写入 `True` (1)，导致现场伺服动力被意外切断。

### 1.2 修复范围
1. **遥测读取与状态机研判极性对齐 (`DeviceEndpoints.cs`)**：
   - 读取 PLC 点位 `A区轴使能按钮` / `B区轴使能按钮` 时反转判定：`isServoEnabled = Quality == Good && !enableVal.Value`；
   - 严格遵循 Fail-Closed 工业安全原则：点位读取异常或 Bad 质量时坚决判定为未使能；
   - 联动修正 `inMotion` 判定，保证运动中状态与真实使能对齐。
2. **命令执行写入极性对齐 (`DeviceCommandExecutors.cs`)**：
   - `DeviceSetAxisEnableCommandExecutor` 向 PLC 写入时实施物理反逻辑转换：`bool plcValue = !enabled`；
   - 开启使能（`enabled = true`）向 PLC 写入 `False` (0)；切断使能（`enabled = false`）向 PLC 写入 `True` (1)。
3. **测试套件与信号字典更新**：
   - 更新集成测试与单元测试断言，确保 CI/CD 自动化防护不回归；
   - 更新信号字典 V1.2 说明。

---

## 2. 验收标准与验证矩阵 (Acceptance Criteria)

1. 当 PLC `A区轴使能按钮` 测点为 `False` (0) 且质量良好时，遥测 API `/api/v1/devices/Robot1/telemetry` 返回 `ServoEnabled: true`；
2. 当 PLC `A区轴使能按钮` 测点为 `True` (1) 或通信质量为 `Bad` 时，遥测 API 返回 `ServoEnabled: false`；
3. 执行 `Device.SetAxisEnable` 请求 `enabled: true`，PLC 底层点位被写入 `false`；请求 `enabled: false`，PLC 底层点位被写入 `true`；
4. 全量运行并通过官方全量验证：`powershell -NoProfile -File ./eng/verify.ps1 -Profile Full`。
