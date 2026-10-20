# 端到端测试套件就绪发布声明 (TEST_READY.md)

- **发布者**: E2E 测试编写专家 (`teamwork_preview_test_writer`)
- **发布时间**: 2026-10-19T09:25:00Z
- **工程轨道**: 双轨并行端到端测试轨 (Dual Track: E2E Testing Track)
- **测试工程目录**: `tests/e2e/`
- **执行命令**: `powershell -NoProfile -File tests/e2e/Run-E2ETests.ps1 -Tier All -Configuration Release`
- **基线运行结果**: **全部通过 (87 / 87 Passed, ExitCode: 0, 耗时: 12.07s)**

---

## 1. 测试套件完整性清单 (Test Inventory Matrix)

测试套件严格遵循 4-Tier 方法学构建，包含 73 个核心测试方法（展开后为 87 个具体用例），100% 覆盖系统需求 R1~R6 与验收条件 AC1~AC6：

### Tier 1: 功能覆盖 (Feature Coverage, 30 Tests)

| # | 测试方法名 | 对应需求 | 对应验收 | 核心断言与覆盖行为 |
|---|------------|----------|----------|-------------------|
| 1 | `T1_R1_01_StationOriginRead` | R1 | AC1 | 查询 20 个托盘工位物理世界原点偏置 $(X_0, Y_0, Z_0, R_0)$ |
| 2 | `T1_R1_02_PickBaselineRead` | R1 | AC1 | 读取 A/B 双工区进料抓取点基准绝对坐标 $(X_{pick}, Y_{pick}, Z_{pick}, R_{pick})$ |
| 3 | `T1_R1_03_StationOriginUpdate` | R1 | AC1 | 通过受控命令保存标定并触发版本升级与审计记录 |
| 4 | `T1_R1_04_RecipeDecoupling` | R1 | AC1 | 验证配方仅维护局部相对坐标，绝对坐标由标定原点与相对坐标矢量叠加实时合成 |
| 5 | `T1_R1_05_TeachInCalibration` | R1 | AC1 | 示教当前点：将机械手当前四轴实时坐标精准覆写为指定工位标定 |
| 6 | `T1_R2_01_HoldToJogSafety` | R2 | AC2 | 验证 Hold-to-Jog 长按安全机制，松手即停，无死锁运行 |
| 7 | `T1_R2_02_StepJogIncremental` | R2 | AC2 | 验证 8 轴寸动步进控制（按指定微小 Step 距离如 1.0mm 增量运动） |
| 8 | `T1_R2_03_SetSuctionIndependentControl` | R2 | AC2 | 独立及组合控制吸盘 1/2/3 开启真空或破真空吹气 |
| 9 | `T1_R2_04_ManualMdiPositioning` | R2 | AC2 | MDI 多轴绝对定位到目标四轴坐标 |
| 10 | `T1_R2_05_SafeHomeAndPark` | R2 | AC2 | 安全回原点与回待料位（Z 轴优先安全抬升至 >=850mm 再平移） |
| 11 | `T1_R3_01_PickTriggerUpperRouting` | R3 | AC3 | 监听抓取到位信号（Upper），校验条码身份并分流至 Robot 1 (A区) |
| 12 | `T1_R3_02_PickTriggerLowerRouting` | R3 | AC3 | 监听抓取到位信号（Lower），校验条码身份并分流至 Robot 2 (B区) |
| 13 | `T1_R3_03_SuctionCupDecision` | R3 | AC3 | 根据物料外形几何尺寸与重量决策吸盘开启数量（1~3 个） |
| 14 | `T1_R3_04_KinematicsVectorOverlay` | R3 | AC3 | 计算绝对放料目标位坐标：$(X_0+X_{rel}, Y_0+Y_{rel}, Z_0+Z_{rel})$ |
| 15 | `T1_R3_05_PrePlaceSafeLiftAndShortestRotation` | R3 | AC3 | 预放位安全抬升 $\Delta Z_{safe} \ge 150mm$，R 轴 `[-180°, +180°]` 就近旋转 |
| 16 | `T1_R4_01_Cmd5PickTaskDispatchContract` | R4 | AC4 | 取料任务（Cmd 5）下发点位与 494 点位契约 100% 吻合 |
| 17 | `T1_R4_02_Cmd15PlaceTaskDispatchContract` | R4 | AC4 | 放料任务（Cmd 15）下发点位与 494 点位契约 100% 吻合 |
| 18 | `T1_R4_03_EchoVerificationMatchingPass` | R4 | AC4 | 19 项镜像参数 Echo 回读完全比对一致通过，允许任务推进 |
| 19 | `T1_R4_04_TaskStatusProgression` | R4 | AC4 | 监听 PLC TaskStatus 推进取料完成（10）与放料完成（20） |
| 20 | `T1_R4_05_ErrorCodeCapture` | R4 | AC4 | 捕获并解析 PLC 15 种底层错误码映射（100~1000） |
| 21 | `T1_R5_01_WatchdogHeartbeatIncrement` | R5 | AC5 | 1Hz 心跳调度服务持续写入递增心跳计数 |
| 22 | `T1_R5_02_PalletStationMatrixInitialization` | R5 | AC5 | 系统初始化时将 20 工位基线状态矩阵同步写入 PLC |
| 23 | `T1_R5_03_StationMatrixAdvanceOnPlaced` | R5 | AC5 | 单箱码放完成后工位当前箱数原子推进并同步 |
| 24 | `T1_R5_04_ForkliftRequestOfflineHandshake` | R5 | AC5 | 叉车换托安全离线交互：申请离线 ➔ 机械手避让 ➔ 允许离线 |
| 25 | `T1_R5_05_ForkliftStationConfirmResetCycle` | R5 | AC5 | 叉车换托后现场工位确认按钮按下，复位计数并开启新托盘周期 |
| 26 | `T1_R6_01_StopAlarmBitParsing` | R6 | AC5 | 解析 A/B 双区各 100 位停机报警（AlarmStop）布尔数组为规范中文 |
| 27 | `T1_R6_02_WarningAlarmBitParsing` | R6 | AC5 | 解析 A/B 双区各 100 位警告报警（AlarmWarn）布尔数组为规范中文 |
| 28 | `T1_R6_03_ModalDialogRequestSubscription` | R6 | AC5 | 监听 PLC DialogRequest 触发上位机全局最高优先级模态框 |
| 29 | `T1_R6_04_ModalDialogConfirmPulse` | R6 | AC5 | 点击【是（确认复位）】向 DialogConfirm 发送正向脉冲 |
| 30 | `T1_R6_05_ModalDialogDismissPulse` | R6 | AC5 | 点击【否（暂缓排查）】向 DialogDismiss 发送正向脉冲 |

---

### Tier 2: 边界与极端异常 (Boundary & Corner Cases, 30 Tests / 44 Inlines)

| # | 测试方法名 | 对应需求 | 边界与极值类型 |
|---|------------|----------|----------------|
| 31 | `T2_R1_01_InvalidStationId` (3 Inlines) | R1 | 非法工位编号（"A111", "C101", ""）拦截 |
| 32 | `T2_R1_02_CoordinateLimits` | R1 | 物理行程极端越界坐标（999999mm）拦截 |
| 33 | `T2_R1_03_OptimisticConcurrency` | R1 | 乐观锁并发冲突版本过期拦截 |
| 34 | `T2_R1_04_TamperProofSignature` | R1 | 持久化数据篡改与防伪签名失效检测 |
| 35 | `T2_R1_05_FloatingPointPrecisionLimits` | R1 | 0.001mm 亚毫米浮点数精度保持无损 |
| 36 | `T2_R2_01_EmergencyStopActive` | R2 | 急停激活期间全轴运动命令强制拦截 |
| 37 | `T2_R2_02_SafetyDoorOpen` | R2 | 安全门开启期间伺服使能切断与禁止运动 |
| 38 | `T2_R2_03_HoldJogTimeoutBrake` | R2 | 长按点动在丢包时超过 2000ms 强制超时刹车 |
| 39 | `T2_R2_04_SoftLimitBoundary` | R2 | 达到正向软限位时正向点动锁定，仅允许反向脱离 |
| 40 | `T2_R2_05_ConcurrentAxisJogConflict` | R2 | 同轴相反方向点动命令冲突排他保护 |
| 41 | `T2_R3_01_UnroutedBarcode` | R3 | 抓取到位信号携带未分流条码时拒绝创建任务 |
| 42 | `T2_R3_02_FullPalletNoAvailablePlacement` | R3 | 托盘已满无空闲箱位时放料决策安全挂起 |
| 43 | `T2_R3_03_RotationAngleBoundary180` (5 Inlines) | R3 | 180° 临界正交角归一化到 `[-180°, +180°]` 防缠绕 |
| 44 | `T2_R3_04_SuctionCupInvalidCount` (4 Inlines) | R3 | 0 杯或超过 3 杯非法吸盘数校验拦截 |
| 45 | `T2_R3_05_MinimumSafeLiftHeightEnforcement` (3 Inlines) | R3 | 预放位抬升低于 150mm 下限安全截断 |
| 46 | `T2_R4_01_EchoCoordinateSingleAxisMismatch` | R4 | 单轴 0.1mm 微小回读偏差严格拦截防呆 |
| 47 | `T2_R4_02_EchoBoxCodeMismatch` | R4 | 箱号回读不匹配安全拦截 |
| 48 | `T2_R4_03_ReplyCommandIdError25` | R4 | PLC 返回指令错误 25 状态机终止 |
| 49 | `T2_R4_04_UnderlyingErrorCode150` | R4 | 捕获底层 150 垛号错并映射为对应异常 |
| 50 | `T2_R4_05_DuplicateCommandRequestSuppression` | R4 | 在途任务期间重复 Request 信号幂等抑制 |
| 51 | `T2_R5_01_WatchdogHeartbeatWrapAround` | R5 | 心跳计数达到 32 位上限平滑回绕归零 |
| 52 | `T2_R5_02_StationArrayBoundaryLimits` (4 Inlines) | R5 | 读写 0 或 21 下标越界数组安全保护 |
| 53 | `T2_R5_03_OfflineRequestWithoutSafetyZone` | R5 | 机械手未进入安全避让区时拒绝允许叉车进入 |
| 54 | `T2_R5_04_ConfirmClearWithPhysicalPalletPresent` | R5 | 托盘在位感应存在时清托确认保持 fail-closed |
| 55 | `T2_R5_05_ConcurrentMultiStationOffline` | R5 | 多工位并发换托离线独立状态维护 |
| 56 | `T2_R6_01_AllBitsZeroClean` | R6 | 全 0 报警数组纯净态解析验证 |
| 57 | `T2_R6_02_BoundaryBits0And99Active` | R6 | 边界位第 0 位与第 99 位报警精准解析 |
| 58 | `T2_R6_03_AllBitsActiveStress` | R6 | 100 位报警全激活极端事故高压平稳处理 |
| 59 | `T2_R6_04_DuplicateDialogClickDebounce` | R6 | 操作员高频快速双击确认按钮防抖处理 |
| 60 | `T2_R6_05_DialogRequestTimeout` | R6 | 模态弹窗长时间无操作时保持不可遮挡置顶 |

---

### Tier 3: 跨功能组合交互 (Cross-Feature Pairwise, 8 Tests)

| # | 测试方法名 | 涉及功能 | 交叉联动行为验证 |
|---|------------|----------|-----------------|
| 61 | `T3_PAIR_01_R1_R3_CalibrationOriginShiftAffectsKinematics` | R1 + R3 | 工位标定原点偏置变更后，放料目标位与预放位自动基于新标定重算 |
| 62 | `T3_PAIR_02_R2_R1_ManualTeachInUpdatesCalibrationStore` | R2 + R1 | 手动维护台控制机械手示教当前点，持久化标定仓储并升级版本 |
| 63 | `T3_PAIR_03_R3_R4_PickPipelineToOpcUaEchoAndStatus` | R3 + R4 | 抓取到位触发流程 ➔ 下发 Cmd 5 ➔ Echo 回读比对 ➔ 推进 HeldByRobot 全链路 |
| 64 | `T3_PAIR_04_R4_R5_PlaceDoneUpdatesStationMatrixUnderHeartbeat` | R4 + R5 | 放料任务完成（20）联动 20 工位基线矩阵当前箱数递增，心跳同时自增 |
| 65 | `T3_PAIR_05_R2_R6_ManualJogAbortedByPlcStopAlarm` | R2 + R6 | 手动点动运行中突发 PLC 停机报警，点动立即被硬件回路强行截断 |
| 66 | `T3_PAIR_06_R5_R3_StationOfflineSuspendsKinematicsPlace` | R5 + R3 | 工位处于换托离线期间，放料重规划决策自动避开该离线工位 |
| 67 | `T3_PAIR_07_R4_R6_TaskHardwareFaultTriggersModalDialog` | R4 + R6 | 下发任务遭遇底层硬件故障（230 吸盘气压丧失），联动触发模态弹窗请求 |
| 68 | `T3_PAIR_08_R1_R2_MdiPositioningToCalibratedOrigin` | R1 + R2 | 读取工位标定原点坐标并执行 MDI 手动定位精确停靠 |

---

### Tier 4: 真实工况全流程场景 (Real-World Application Scenarios, 5 Tests)

| # | 测试方法名 | 场景名称 | 完整端到端工况描述 |
|---|------------|----------|-------------------|
| 69 | `T4_SCENARIO_01_DualZoneContinuousPalletizingCycle` | 双工区自主循环码垛 | Upper 箱体到位 ➔ Robot 1 抓取 ➔ Echo 校验 ➔ 取料完成 ➔ 放料重规划 ➔ Cmd 15 ➔ 放料完成 ➔ 工位计数推进；Lower 箱体到位 ➔ Robot 2 抓取 ➔ Echo 校验 ➔ 取料完成 ➔ 放料重规划 ➔ Cmd 15 ➔ 放料完成 ➔ 工位计数推进 |
| 70 | `T4_SCENARIO_02_FullPalletForkliftExchangeSafetyLoop` | 托盘码满换托安全闭环 | A101 码满 16 箱 ➔ PLC 申请离线 ➔ 上位机避让确认 ➔ 允许离线 ➔ 叉车移走满托/放入空托 ➔ 现场工位确认按钮 ➔ 计数复位 ➔ 开启新周期 |
| 71 | `T4_SCENARIO_03_SuctionFailureAndOperatorModalResolution` | 抓取气压故障模态排查 | 抓取中气压不足 ➔ PLC 报 230 错误与停机报警 ➔ 弹出模态框 ➔ 操作员人工排查后在 HMI 点击【确认复位】 ➔ 发送 DialogConfirm 脉冲 ➔ PLC 消除报警 ➔ 任务安全重试或恢复 |
| 72 | `T4_SCENARIO_04_MaintenanceTeachInAndResumeProduction` | 手动示教与生产切换 | 生产暂停切手动 ➔ 8 轴点动微调机械手位置至物理新标定点 ➔ 示教保存工位标定 ➔ 标定生效并记录审计日志 ➔ 切回自动生产模式 ➔ 后续箱体按照新标定基准精确叠放 |
| 73 | `T4_SCENARIO_05_ServerRestartBaselineResync` | 上位机重启基线重同步 | 正在码垛进行中 ➔ 模拟上位机重启/网络恢复 ➔ 启动 1Hz 看门狗心跳 ➔ 从持久化仓储加载所有 20 个工位当前状态 ➔ 全量将基线矩阵同步写入 PLC `PalletStation.Station[1..20]`，实现无缝连续生产 |

---

## 2. 执行与复核命令

```powershell
# 1. 执行全量 4-Tier 测试套件
powershell -NoProfile -File tests/e2e/Run-E2ETests.ps1 -Tier All -Configuration Release

# 2. 或直接通过 dotnet CLI 执行
dotnet test tests/e2e/Domec.DPS.Tests.E2E.csproj --configuration Release
```

---

## 3. 验收结论

全量 73 个测试方法（87 个执行用例）已全部就绪并成功执行通过。测试套件已具备独立运行、确定性断言与黑盒隔离能力，正式交付给编排者与实现轨道。
