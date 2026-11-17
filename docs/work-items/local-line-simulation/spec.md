---
documentId: DPS-WI-LOCAL-LINE-SIMULATION
title: 本地模拟产线（PLC-01 握手状态机、设备账本装配与一键启动）
version: 1.0.0
status: Implemented
canonical: false
---

# 本地模拟产线（R13）

## 目标

> [!NOTE] 仿真专用协议定位
> 本模拟器基于 `PLC-01` 虚拟设备与 `PlcHandshake.V1` 序列号握手协议，专门用于在无真实 PLC 的离线单元测试与本地 CI 环境中驱动无人自动化跑箱。  
> 现场生产环境（`CONVEYOR-01`，`Conveyor.V1`）使用真实西门子 S7-1500 PLC 的电平到位信号（`ScanRequest`/`ScaleRequest`）与标志位四步握手，两者共存且职责隔离。

在开发/FAAT 环境用进程内模拟器完整替代现场设备，使产线**无人干预自动跑箱**：
PLC-01 握手状态机驱动 QrReqSeq→ScaleReqSeq→DoneSeq→RoutingReqSeq→RoutingDone→PickReqSeq→
PickAccepted→PickDone→PlaceAccepted→PlaceDone 全握手，DPS 编排 Worker 自动响应，
配方→批次→托盘周期种子后，N 箱自动从读码跑到码放，HMI 实时可见。

## 构件

### 1. PLC-01 握手状态机模拟器（新增）

- `PlcHandshakeSimulator`：OPC UA Server，暴露 `PlcHandshakeProfile` 全部握手点/响应点变量（Identifier=点位名，ns 按 CPU 配置）。
- 每箱状态机（观察 DPS 写回的响应变量 + 自增请求 seq）：
  `来箱 → QrReqSeq++ → 等待 QrResultSeq/Barcode 写回 → ScaleReqSeq++ + ScaleBarcode →
   等待 WeightResultSeq/WeightDecision → DoneSeq++ + DoneDecision=Continue →
   RoutingReqSeq++ + RoutingBarcode → 等待 RoutingRoute 写回 → RoutingDoneSeq++ + Route →
   PickReqSeq++ + PickBarcode + PickArea → 等待 WritePickTask → PickAcceptedSeq++ →
   PickDoneSeq++ + Ok → 等待 WritePlaceTask → PlaceAcceptedSeq++ → PlaceDoneSeq++ + Ok → 下一箱`。
- 循环 N 箱（可配置条码前缀/数量/延迟），支持 NG 场景注入（DoneDecision=Ng / PickDone=Fail）。
- 重量/条码按配方标称值合成（10kg ± 容差内），全部为**工程模拟值**并标注 Simulation。

### 2. 设备账本开发装配器（Server，仅非 Production）

- `SimulationLedgerBootstrapper`（HostedService，`!IsProduction` 且配置了 `DeviceSimulation:LedgerPath` 时）：
  从 JSON 装配 DeviceLedgerEntry/ConnectionProfile/BindingProfile 到 InMemory 源并触发 Runtime 激活。
- JSON 内容与 `PlcHandshakeProfile` + 相机/秤契约一一对应（PLC-01 OPC UA、CAM-01/02、SCALE-01、ROBOT-01/02）。
- 不含任何演示凭据；Production 构建不生效。

### 3. 一键启动

- `scripts/start-local-line.ps1`：起模拟器（`simulation.line.json`）→ 起 Server（Development + `OrchestrationEnabled=true` + LedgerPath）→ 种子管理员（Seeder）→ 种子配方/批次/周期（HTTP 命令）→ 输出 HMI 地址与验证点。

## 失败语义

- 模拟器全部为工程模拟值，不进入 TBC；真实 ICD/标定仍为 TBC。
- PLC-01 状态机只做握手推进，不产生任何业务判定（判定权在 DPS）。
- 装配器仅在 Development/FAAT 生效；Production ValidateOnly 不受影响。

## 实现进度（R13 已完成实现，待 Evidence）

已全部实现并经本地端到端验证（HTTP 种子 → PLC 握手自动跑箱 → 5 箱 Placed + NG 箱 RejectedNg）。

### 端到端实测结果（2026-08-31，本地产线栈）

- DPS000001/2/3 → `Placed`（Upper，策略 priority=Upper 先填 L2）；DPS000005/6 → `Placed`（Lower）；
- DPS000004（NG 注入箱，simNgEvery=4）→ `RejectedNg`：NG 注入点在**秤**（readStable 对命中周期条码返回 4× 标称重量），
  由 DPS 重量判定 fail-closed 阻断——判定权在 Server，不在模拟器；
- 全链：QR 触发 → CAM-01 读码 → 身份建立 → 称重（ReadStable+证据回读）→ 重量判定 → S1 完成证据 →
  S2 路由触发 → CAM-02 回读 → 路由提交 → 路由完成证据 → PickTask 写回 → PickAccepted/PickDone →
  PlaceTask 写回 → PlaceAccepted/PlaceDone → 原子码放（RecordPlacement）→ `Placed`。

### 实现要点（相对初版设计的关键修正）

1. **Runtime 投影基线可配置**（`RuntimeProjectionOptions`，默认 fail-closed Unknown/Maintenance/false）：
   投影原先硬编码 Maintenance，HTTP 门禁拒绝一切生产命令；本地产线经 env 显式放宽，
   生产部署不设置即保持 fail-closed。执行器内读投影走 `IRuntimeProjectionSnapshot`（不加闸）
   ——闸门不可重入，执行器在闸内再取闸会自我死锁（原 `RuntimeConsistencyGate` 语义保持不变）。
2. **配方现场约束可配置**（`ConfiguredRecipeConstraintSource`）：默认 Unconfigured（SITE-008/009 → NotEvaluated，
   不能投产）；本地产线经 `Recipes:SiteConstraints` 显式提供冻结值使配方 Eligible。
3. **相机读码改为主动轮询**（`PollQrCameraAsync`/`PollRoutingCameraAsync`，RequireFresh）：
   订阅推送在会话重连窗口丢帧导致身份链断裂；改为触发派发成功后主动 Fresh Read（等价真实相机取结果），
   15s 读不到放弃在途触发（fail-closed）。全部信号路径读取 `ReadMode.RequireFresh`
   ——默认 CacheOnly 会读到订阅缓存的上一箱旧值（跨箱串号）。
4. **触发操作类型化**（`Operation.Trigger` 请求 Unit→string 期望条码）：
   派发器把期望条码传给相机，相机回读校验身份；路由触发回显 PLC 条码（重触发幂等，NG 跳箱不串号）。
   载荷判别按"属性是否存在"（QrReqSeq 缺省 0 的 `>=0` 判别会把路由触发误判为 QR 触发）。
5. **PLC 握手剧本真握手化**：等待回写采用"差值"语义（快照发请求前回写序号，等其前进），
   启动期孤儿拒绝的旧回写不会误满足等待；路由/取箱区域读 DPS 写回的 committed route，不预判。
   剧本等第一个客户端会话建立后起跑（`--headless` 后台运行，等待无超时）。
6. **一键启动时序**：Server → Seeder → HTTP 种子（幂等，能力/物料/配方 3 阶段+发布/批次/P01 周期，
   首登改密 SEC-001，antiforgery 随 claims 重取，高风险命令 reauthenticate）→ 最后启动模拟器
   （剧本等会话起跑，箱流进入已就绪批次）。台账装配器先于 DeviceRuntimeHost 注册，
   首次激活即生效，不触发 ReloadAsync（避免 ColdSwitch 连接抖动丢序号）。
7. 台账：PLC-01（OpcUa 握手 35 点+5 写回操作）+ CAM-01/CAM-02/SCALE-01（CustomTcp，LineDelimitedJson，
   操作绑定对齐 Profile 要求的 Trigger/Reset/ChangeJob、Read/ReadStable/Zero/Tare/ClearTare）；
   ROBOT-01 直连属后续 Work Item（桁架握手聚合在 PLC 点位）。

### 剩余步骤

1. **Evidence**：clean commit 上执行 `eng/evidence.ps1 -WorkItemId local-line-simulation -Profile Full`，独立 Evidence commit。
2. TraceRead 投影抽查（`/api/v1/trace/{barcode}`）随 Evidence 一并留证。
