# Work Item: 码垛机器人心跳类型对齐与单点写入安全门禁补齐 (`watchdog-type-and-writepoint-gate`)

- **Work Item ID**: `watchdog-type-and-writepoint-gate`
- **状态 (Status)**: `Completed`
- **分支规范**: `fix/watchdog-type-and-writepoint-gate`
- **事实源与关联文档**:
  - [四轴双区码垛机信号交互字典 V1.2](../../architecture/palletizer-signal-table-v1.2.md)
  - [单 PLC 双机械手正交分区 ADR-0010](../../adr/0010-single-plc-dual-robot-partitioning.md)
  - [操作门禁矩阵 contracts/operation-gate-matrix.json](../../../contracts/operation-gate-matrix.json)
  - [AGENTS 工程规范](../../../AGENTS.md)

---

## 1. 目标与范围 (Goals & Scope)

### 1.1 业务与工程目标
1. **消除上位机在线心跳看门狗 `BadTypeMismatch` 协议拒绝**：
   - 根据《码垛机信号交互V1.2》与 C# `PalletizerRobotProfile`，`Watchdog.Heartbeat`（`ns=3;s="上位机读写变量"."上位机在线状态"`）在 PLC 主控端及领域模型中物理数据类型均为 `Int32` (PLC DInt)；
   - 历史迁移 0030/0031 在 `device_ledger` 的 `binding_profile` 中误配为 `Int16`，导致 OPC UA 驱动写入时序列化为 16 位整数 Variant，引发对端 PLC/仿真器强类型拒绝（`BadTypeMismatch` / `0x80740000`）；
   - 新增安全增量迁移 `0040_align_palletizer_robot_watchdog_heartbeat_datatype.sql`，修正 `device_ledger` 与 `device_config_assets` 中 `ROBOT-01` 与 `ROBOT-02` 的 `Watchdog.Heartbeat` 数据类型为 `Int32`；
   - 更新 `BusinessDatabaseMigrator.cs`，将 `CurrentVersion` 推进至 `"0040"` 并保持幂等与校验和兼容。
2. **闭环手动控制台单点受控写入门禁，消除 `The target device does not have Good Quality and Freshness evidence.` 错误**：
   - 在 `backend/src/Domec.DPS.Server/Security/DeviceControlGateEvidenceProviders.cs` 中实现 `DeviceWritePointGateEvidenceProvider`，继承 `DeviceControlGateEvidenceProviderBase`；
   - 校验参数合法性（设备编号 `deviceId`、逻辑点位 `pointKey`/`logicalKey` 有效且非空），校验通过后返回有效目标证据 `CommandTargetGateEvidence.NotRequired`（即 `GoodFreshDeviceEvidence = true, TargetStateEvidence = true`）；
   - 在 `backend/src/Domec.DPS.Server/Program.cs` 的 DI 容器中注册该 Provider，解除 `CommandTargetGateEvidenceCatalog` 找不到 Provider 触发的 Fail-Closed 熔断。
3. **完善自动化测试与证据闭环**：
   - 在 `DeviceControlGateSecurityChallengeTests.cs` 中新增对 `Device.WritePoint` 的门禁拦截与 Provider 校验挑战测试；
   - 对齐持久化集成测试中关于 Schema 版本的断言（0039 -> 0040）；
   - 运行官方标准验证脚本 `powershell -NoProfile -File ./eng/verify.ps1 -Profile Full` 确认全部通过。

### 1.2 非目标 (Non-Goals)
- 不破坏现有历史迁移（0001..0039）的 SQL 与校验和；
- 不修改前端 HMI 契约（前端已正确发起 `Device.WritePoint` 并携带操作原因与点位数据）。

---

## 2. 验收标准与验证矩阵 (Acceptance Criteria)

1. [0040_align_palletizer_robot_watchdog_heartbeat_datatype.sql](file:///d:/Dev/Domec/DPS/backend/src/Domec.DPS.Persistence.SqlSugar/Migrations/0040_align_palletizer_robot_watchdog_heartbeat_datatype.sql) 成功创建并在 `BusinessDatabaseMigrator.cs` 中注册，将 `CurrentVersion` 推进到 `0040`。
2. 执行迁移后，`ROBOT-01` 与 `ROBOT-02` 的 `Watchdog.Heartbeat` 点位数据类型更新为 `Int32`，`OpcUaDriver.Compile` 产出的 `ExpectedBuiltInType` 对应为 `BuiltInType.Int32`，心跳脉冲写入不再返回 `BadTypeMismatch`。
3. [DeviceControlGateEvidenceProviders.cs](file:///d:/Dev/Domec/DPS/backend/src/Domec.DPS.Server/Security/DeviceControlGateEvidenceProviders.cs) 中新增 `DeviceWritePointGateEvidenceProvider`，且在 [Program.cs](file:///d:/Dev/Domec/DPS/backend/src/Domec.DPS.Server/Program.cs) 中完成 DI 注入。
4. 在手动控制台 A 区数字量 I/O 面板提交写入“A区绿灯”时，服务端命令安全门禁能够正确通过，不再触发 `The target device does not have Good Quality and Freshness evidence.`。
5. 运行 `DeviceControlGateSecurityChallengeTests`、`SchemaMismatchTests` 及 `RobotDeviceLedgerPointsTests` 均绿灯 PASS。
6. 全量通过官方验证套件：`powershell -NoProfile -File ./eng/verify.ps1 -Profile Full`。
