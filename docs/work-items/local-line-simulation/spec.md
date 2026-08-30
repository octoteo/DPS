---
documentId: DPS-WI-LOCAL-LINE-SIMULATION
title: 本地模拟产线（PLC-01 握手状态机、设备账本装配与一键启动）
version: 1.0.0
status: InProgress
canonical: false
---

# 本地模拟产线（R13）

## 目标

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

## 实现进度与剩余步骤（R13 进行中）

已完成（`5062b9c`）：
- `OpcUaDeviceSimulator.PlcHandshakeVariables()`：36 个握手/响应变量预置。
- `PlcHandshakeScriptLoopAsync`：每箱状态机（QrReqSeq→…→PlaceDoneSeq，NG 注入 `simNgEvery`，跑箱数 `simBoxCount`）。
- `SimulationHost` 按 `Preset=PlcHandshake` 装配（`Script/Variables/BoxCount/NgEvery`）。

剩余步骤（下一轮直接执行）：
1. **`SimulationLedgerBootstrapper`**（Server，Development-only，配置 `DeviceSimulation:Enabled/LedgerPath`）：
   - 精确复刻 `backend/tests/Domec.DPS.Communication.IntegrationTests/CommunicationTestHost.cs` L140–430 的台账/绑定/连接/时序构建（PLC-01 握手绑定 36 点：点绑定 `PointBindingEntry.OpcUa("ns=2;s=<key>")`，操作绑定 `OperationBindingEntry.OpcUa(nodeId, writeStrategy:"ns=2;s=Response.QrResultSeq;ns=2;s=Response.QrBarcode;ns=2;s=Response.QrRejectReason")` 按序写回；相机/秤/机器人对照测试宿主同款）。
   - OPC UA 客户端信任：复刻 `TrustOpcUaSimulatorCertificate`（把模拟器 own/certs 拷入客户端 trusted）。
   - 装配后调用 `IDeviceCatalogReloader` 触发在线激活（registration 晚于 DeviceRuntimeHost 亦可重载）。
2. **`start-local-line.ps1`**：起 `Domec.DPS.Simulation`（`simulation.line.json`：PLC-01[PlcHandshake,48420]+CAM-01[CodeReader]+SCALE-01[Scale]+CAM-02[CodeReader]+ROBOT-01/02[GantryRobot]）→ 起 Server（Development、`OrchestrationEnabled=true`、`DeviceSimulation:Enabled=true`）→ Seeder 种管理员 → HTTP 种配方/批次/周期。
3. **验收**：≥3 箱自动到 `Placed`；`TraceRead` 投影可查；NG 注入箱 Blocked。

