# DPS v2.2.0 底层框架与完整生产闭环重构计划

## Summary

- 以 PRD/SAD v2.2.0、Communication v1.2.0 和配方引擎 PRD v1.1.0 为目标事实源，增量改造现有健康骨架，不创建平行框架。
- 范围覆盖 C1～C9：Communication 收敛、Recipe P0、Batch P0、S1/S2、Pick/Held/Replan/Place、Pallet/Clear/Cancel/Reset、Recovery，以及 ManagedRemote/TerminalTrust/ControlLease。
- 当前证据：Recipe、生产业务和远程控制尚未实现；Communication 为 `ImplementedNeedsRefactor`。诊断环境下后端 671 tests PASS、2 skipped，前端 100 tests PASS；正式门禁被缺少 SDK 10.0.302 和 stale `pnpm-lock.yaml` 阻断。

## Implementation Changes

### 1. 基线治理与交付切片

- 校验并保留 `v1.1.0.zip`，归档 `v1.0.1`，派生 `DPS_Coding_Agent_Implementation_Pack_v1.1.1`：加入配方子 PRD、修订 recipe spec、Source Priority、TBC 和 traceability；`90-implementation-status.md` 明确为可变文件并从静态哈希清单排除。
- 安装精确 SDK 10.0.302，不修改 `global.json`；使用 pnpm 10.26.1 更新并提交 lockfile，恢复 frozen install。
- 建立 `eng/bootstrap.ps1`、`verify*.ps1`、`check-tbc.ps1`、`evidence.ps1`，保留根目录脚本作为兼容入口。
- 每个切片建立 `.trae/specs/<slice>/{spec,tasks,checklist}.md`，依次提交：
  1. `rebaseline-v220-agent-pack-v111`
  2. `converge-communication-v120`
  3. `production-runtime-foundation`
  4. `recipe-engine-p0`
  5. `batch-and-pallet-cycle`
  6. `s1-qr-scale`
  7. `s2-routing`
  8. `pick-place-pallet-controls`
  9. `recovery-reconciliation`
  10. `multi-terminal-control`
- 每个切片完成独立实现 commit、全量回归、Evidence 和文档同步；不修改或勾选现有治理签署项。

### 2. C1 Communication v1.2 收敛

- 将连接、重连、物理 Session、ConnectionEpoch 和共享调度从 `DeviceRuntime` 移入 `ConnectionRuntime`；多个 PLC Logical Device 按 `ConnectionProfileId` 共享一个 OPC UA Session。
- `DeviceRuntime` 只拥有逻辑绑定、设备状态和 connection reference；所有物理 I/O 进入共享 `ConnectionScheduler`，保留有界队列、优先级、公平调度和审计。
- 扩展 `IDeviceIo` 为同步/异步同源的 Read/Write/Observe/Invoke；新增 `DeviceIoOptions`、`ReadMode`、质量/最大数据年龄、Deadline、ExpectedEpoch、Backpressure 和 `SyncCallContextGuard`。
- 引入不可变 `ActiveRuntimeGraphSnapshot`，原子包含 Ledger、Device/Connection/Binding/Timing/Security Profile、Driver/Codec、ErrorMapping 和预期 PLC ContractVersion；支持 `ParallelProbe`、`ColdSwitch` 与失败保留旧 Snapshot。
- Architecture tests 强制：Driver 不引用业务层、DeviceRuntime 不建物理连接、共享连接只有一个 Session、旧 Epoch 更新被拒绝。该改动按 GitNexus 当前结果视为 HIGH risk，优先覆盖 `DeviceRuntimeHost` 和现有 Runtime tests。

### 3. C2～C7 Production、Recipe 与设备闭环

- 在 Domain 中实现显式聚合和 transition：`RecipeVersion`、`Batch`、`BoxFlow`、`InspectionTransaction`、`RoutingTransaction`、`PickTask`、`PlacePlan`、`PlaceTask`、`PalletStation/PalletCycle`、`ControlCommand`、`RecoveryCase`；保持 `BoxFlowId=Barcode`、Robot 固定服务域和终态不可逆。
- 把现有 Command 队列演进为有界、分 lane、单消费者的 Production Single Writer；HMI Command、PLC evidence、设备 dispatch outcome、Lease lifecycle 都经同一写入仲裁。网络 I/O 只由独立 Side-effect Outbox Worker 执行，结果重新入队，事务内禁止等待网络。
- 从 Schema 0006 继续追加版本化迁移，建立 Recipe/PublishedPlacement、Pallet、Batch、生产事实、Inbox、Side-effect Outbox、Trace/Alarm/Audit、ErrorMapping/RuntimeGraph、Terminal/Lease 表族；数据库约束覆盖 Seq 幂等、payload hash 冲突、单 Robot 活动链、单 Station 活动 Cycle、重复 Done 和 Place exactly-once。
- Recipe P0 使用 `Draft → ReviewReady → Approved → Published → Disabled`：
  - 标准托盘固定为版本化 1400×1200、基准角 A、底面中心和局部毫米坐标；
  - `LayerPattern` 保存 XY、QuarterTurn、顺序、微调和目标外侧；发布时生成不可变整托箱位表、依赖快照和 canonical content hash；
  - 自动排布使用确定性的有限 row-band/grid 搜索，先过滤边界、重叠、间隙、旋转、标签和能力硬约束，再按箱数、支撑、重心、利用率、规则性及 canonical pose 排序；
  - AutoLayout 作为持久化 job，候选绑定 draft input hash；选择候选仍走 ExpectedVersion Command；
  - 支撑率、重心、入口标签方向等未冻结规则返回 `NotEvaluated`，可发布设计版本但生产资格为 `NeedsRevalidation/BlockedByTBC`。
- Batch P0 唯一绑定 FinishedMaterial 和 Published RecipeVersion；BoxFlow 创建时冻结 Batch/Recipe/Material 快照，Batch 变化不修改在途箱和现有 PalletCycle。
- PLC logical contract 统一实现 Snapshot + Commit、独立 Request/Accepted/Done Seq、`ISequencePolicy`、ErrorMapping 和 DoneAck port；Simulator 提供明确的 ContractVersion、Seq wrap/restart、丢失/重复/延迟响应、机器人持箱和托盘状态。
- 业务顺序固定为 QR → Scale/NG → S2 → PickPoint → Pick → HeldByRobot → Replan → Place：
  - S1/S2 只由 PLC 到位和 Barcode 证据驱动；
  - Place 使用 PublishedPlacementPlan 的下一行，加当前 Calibration 和 ApproachPolicy 形成 Target/Approach pose；
  - Place 下发前重新检查 Station StateVersion；
  - 只有匹配 Done + SQLite 原子提交才能完成 BoxFlow、推进 Cycle/Station、追加 Trace 和生成 Ack/Projection；
  - Clear、Cancel、Reset、FaultReset 均为独立 ControlCommand，不直接篡改原任务。

### 4. C8～C9 Recovery 与多终端控制

- 启动按 DB/Schema → ActiveRuntimeGraph → Connection/Device 同步 → PLC ContractVersion → 未完成事实扫描 → W1～W5 对账 → OperationalReady 执行。
- `PendingDispatch` 仅在证明确未发送时可重发同 Seq/同 payload；Dispatch 后 Timeout/Cancellation、Seq 歧义、持箱不明、ErrorMapping 不匹配均进入 `Unknown + RecoveryCase`。
- HMI Terminal 使用 Server 管理的稳定 `TerminalId` 和独立 HttpOnly/Secure terminal credential；不信任 Header、IP 或 SignalR ConnectionId。ManagedRemote 通过一次性 enrollment 流程登记，再由 LocalSupervisory 审批 Trust。
- `ControlLease` 绑定 User、Terminal、Session、Target 和 LeaseVersion；同一 Target 最多一个 Active/Revoking Owner。Heartbeat 使用单调时钟，数据库只持久化受控汇总与生命周期事件。
- ForceTakeover 必须先令旧 Lease `Revoking`、阻止旧帧并证明持续动作已停止，再创建新 Lease；停止结果 Unknown 时目标进入 RecoveryRequired，新 Lease 不授予。
- ManagedRemote 未满足 HTTPS、受信 HMI 网络、终端注册或 PLC Watchdog/Dead-man 时保持 fail-closed；一次性 Command 在客户端断线后仍由 Server 追踪，不被误标 Cancelled。

## Public Contracts

- API/Realtime 提升到 `2.1.0-candidate`，保留 `/api/v1` 和既有公共 CommandState；通过新增任务 evidence/stage 投影表达 PLC Dispatch/Accepted/Done，不破坏已冻结状态枚举。
- Query 增加 Production overview、Recipe/detail/history/diff/placements/validation、Batch、BoxFlow/Trace、Pick/Place、PalletStation、RecoveryCase、Terminal 和 Lease 投影。
- 所有副作用继续经统一 Command endpoint；新增 `Recipe.*`、`Batch.*`、`Pallet.Clear`、`Task.Cancel/Reset`、`Fault.Reset`、`Terminal.*`、`ControlLease.*`、`RemoteControl.*` command types。
- SignalR 增加 Recipe、Batch、BoxFlow、Task、PalletStation、Recovery、Terminal、Lease、ControlOwner、RemotePolicy 和 Alarm events；Snapshot 必须包含相同投影。客户端对未知兼容 minor event 记录指标并忽略，Epoch/Seq 缺口仍强制 Bootstrap/Snapshot。
- 前端完成六步 Recipe Editor、2D 层型编辑/自动排布/整托预览、Batch、生产总览、任务/托盘/Recovery、Terminal 管理和 LocalSupervisory/ManagedRemote 控制中心；页面仅使用 typed service ports。

## Test Plan and Acceptance

- Communication：共享 PLC Session、sync/async 等价、ReadMode、ContextGuard、Epoch、原子激活、回滚、协议切换和三协议故障注入。
- Recipe：四方向几何、边界/重叠/间隙、标签外向、支撑/重心、自动排布确定性、层规则展开、hash、不可变发布、资格重算、0°/90°及逆变换 Golden tests、HMI E2E。
- Production：INS/RTE/PLZ/ROB/BAT 全部 P0；同 Seq 异 payload、重复 Done 100 次、Place transaction rollback、清托冲突、持箱禁止重 Pick、Batch/Recipe 不匹配。
- Recovery：W1～W5、server/PLC restart、network partition、lost Accepted/Done、stale Epoch、Seq wrap、HeldByRobot、人工 resolution 审计。
- Remote：RC-001～RC-015，包括并发 Acquire、stale Lease、错误终端、Wi-Fi/浏览器断线、Revoke、ForceTakeover、Unknown stop、Remote SuperAdmin 拒绝、Terminal downgrade 和审计关联。
- 每个切片运行 `eng/verify.ps1`：locked restore、0-warning build、全部 backend/frontend tests、Architecture/Contract/Migration/Simulator/Playwright、TBC scan、production packaging 和 Evidence bundle。
- 软件与 Simulator gate 全绿后可标记 `Verified`；真实 NodeId、Seq 规则、标定、标签入口方向、机械阈值、Watchdog、网络隔离及 HIL/FAT/SAT/72h 分别保持 `BLOCKED_TBC` 或 `BLOCKED_ENVIRONMENT`，不得伪造 ProductionReady。

## Assumptions

- P1 的 3D、Recipe import/export、混合 SKU、隔板、离线可达性模型不纳入本轮。
- Simulator-only 策略可使用显式 `LowestStationId`、测试 Seq/Timeout/Calibration/Watchdog；这些值不得进入 Production 配置。
- 当前已知 1400×1200 和坐标语义可以作为版本 1 主数据；P01～P20 世界标定仍保持 Unconfigured。
- 旧文档删除和新正式文档加入属于本次基线更新；其他用户现有工作树改动不被覆盖。