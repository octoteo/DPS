# Work Item: 码垛机械手专用契约与设备管理点位维护 (`palletizer-robot-profile`)

- **Work Item ID**: `palletizer-robot-profile`
- **状态 (Status)**: `Verified`
- **分支规范**: `feat/palletizer-robot-profile`
- **事实源与关联文档**:
  - [统一设备通讯架构](../../architecture/device-communication.md)
  - [码垛机信号交互V1.2](../../码垛机信号交互V1.2.xlsx)
  - [产品需求规格说明书 (PRD)](../../product/prd.md)
  - [AGENTS 工程规范](../../../AGENTS.md)

---

## 1. 目标与范围 (Goals & Scope)

### 1.1 业务与工程目标
1. **码垛机械手专用领域契约声明 (`PalletizerRobot.V1`)**：
   - 在 `Domec.DPS.Communication.Abstractions/Devices/` 中新增 `PalletizerRobotProfile.cs`，ProfileId 标识为 `"PalletizerRobot.V1"`；
   - 依据《码垛机信号交互V1.2》权威定义，声明全量标准化设备点位：
     - **A区任务交互区 (`Task.A.*`)**：PC发送命令请求/命令号(5取料/15放料)、取料/预放/目标三组四轴空间坐标 (`Double`)、箱号 (`String`)、垛编号 (`String`)、目标层/箱数、总层/箱数、吸盘数(1~3)；PLC回复请求/命令号、回读三组空间坐标与业务参数防呆校验、任务状态(10取料完成/20放料完成/30取料失败)、15种底层错误码 (`Int32`)；
     - **B区任务交互区 (`Task.B.*`)**：与 A 区完全对称的双工位独立任务交互点位；
     - **上位机读写区 (`Watchdog.*`, `PalletStation.*`)**：1Hz 上位机在线心跳看门狗 (`Int32`)、1~20 号垛台状态矩阵（垛编号、垛状态、总层数、总箱数、当前层数、当前箱数）；
     - **PLC状态与报警区 (`Status.*`, `Position.*`, `Alarm.*`)**：机械手在线状态、运行状态、四轴实时坐标 (`ActualX/Y/Z/R`)、当前码垛编号与进度；A区/B区 各 100 位的停机报警数组 (`Boolean[]`) 与警告报警数组 (`Boolean[]`)；A区/B区 模态报警弹窗请求 (`Boolean`) 与确认/否定按钮双向闭环 (`Boolean`)；A区/B区 当前抓取箱号；
     - **物理IO与电气状态区 (`IO.A.Input.*`, `IO.B.Input.*`, `IO.A.Output.*`, `IO.B.Output.*`)**：A区与B区各 64 位电气物理输入与输出点位（急停、安全门、光栅、气压检测、工件到位、真空电磁阀、三色灯及报警蜂鸣器等），由前端 HMI 统一监视；
     - **运动控制参数区 (`Motion.*`)**：8 轴运动定位参数（X1/Y1/Z1/R1 与 X2/Y2/Z2/R2 各轴快速定位、慢速定位、加减速时间、当前位置与速度，共 72 个参数点位）；
     - **手动调试与示教变量区 (`Manual.*`)**：8 轴寸动点动（正转/反转/高速/低速）、原点回归、夹爪吸合/破真空、安全门复位等 48 个点位。
2. **标准 OPC UA 符号地址绑定 (`PalletizerRobot.V1.OpcUa`)**：
   - 通讯协议严格采用 OPC UA 工业标准；
   - 节点寻址直接绑定现场真实符号地址：`ns=2;s=<变量表名>.<变量名称>`（如 `ns=2;s=A区命令发送.PC发送命令请求`、`ns=2;s=A区输入IO.A区启动按钮`、`ns=2;s=参数变量.X1轴定位快速` 等，总计 494 个点位 100% 完整对应）；
   - 在通信运行时与台账中提供标准 BindingProfile 默认配置模板。
3. **前端设备管理与诊断元数据注册**：
   - 在 `DeviceEditorDialog.vue` 与 `DiagnosticsView.vue` 的 `KNOWN_PROFILE_POINT_METAS` 中全量注册 `PalletizerRobot.V1` 每一个点位的类型与权限映射；
   - 前端文案强制规范简体中文，严禁暴露内部技术版本号，支持操作员在“设备管理”中清晰预览四轴码垛机全部 494 个点位，并在“设备诊断”中监控实时坐标、物理IO与运动参数。
4. **仿真器与测试闭环**：
   - 在 `OpcUaDeviceSimulator` 中内置注册 `PalletizerRobot.V1` 点位节点，支持离线测试环境下的全点位动态生成与模拟；
   - 补齐契约单测与前端组件测试，并通过 Canonical Verify 验证。

### 1.2 非目标 (Non-Goals)
- 不废弃或修改既有的单区简单模型 `GantryRobot.V1`，保持向后兼容；
- 不修改现场既有的主产线 PLC 握手点位 `PlcHandshake.V1`；
- 本 Work Item 聚焦于码垛机械手专用 Profile 的建立、点位标准维护、前端呈现及仿真支持，不修改外部数据库迁移历史。

---

## 2. 验收标准与验证结论 (Acceptance Criteria & Verification)

1. `PalletizerRobotProfile.Descriptor` 成功声明全部 494 个点位，点位数据类型及读写模式与《码垛机信号交互V1.2》全部 4 个工作表严格一致：**PASS**
2. 契约单测 `PalletizerRobotProfileExposesDocumentedPointsAndNodeIds` 验证所有点位唯一性、类型与访问权限：**PASS (37/37 测试通过)**
3. 前端 `KNOWN_PROFILE_POINT_METAS` 包含 `PalletizerRobot.V1` 全部 494 个点位定义，组件单测验证码垛机点位预览与诊断元数据对齐：**PASS**
4. 后端模拟器测试 54/54 通过：**PASS**
5. 运行工程标准全量验证（`eng/verify.ps1 -Profile Full`）：**PASS**
