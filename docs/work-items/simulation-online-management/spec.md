---
documentId: DPS-WI-SIMULATION-ONLINE-MANAGEMENT
title: 虚拟设备在线管理、安全控制与仿真保真度加固
version: 1.0.0
status: Implemented
canonical: false
---

# 虚拟设备在线管理、安全控制与仿真保真度加固

## 1. 目标与背景

DPS 工业产线模拟系统（`Domec.DPS.Simulation`）为开发、联调与 FAAT 提供多协议设备仿真能力（OPC UA、Modbus TCP、Custom TCP）。在前期迭代中引入了轻量 HTTP 控制通道与开发态工况遥控台，但在多实例并发、故障注入真实性、节点类型系统及 CORS 边界上存在偏离。
本 Work Item 聚焦于消除审查发现的 4 项 P1 与 1 项 P2 缺陷，确保协议事实与遥控状态强一致，并补齐真实 OPC UA 客户端集成测试。

## 2. 变更范围与核心决策

### 2.1 [P1] 严格点位类型系统与未配置状态保护
- **第一性原理**：OPC UA 属于强类型工业总线，严禁仅凭字符串包含关系（如 `done`、`ng`、`code`）臆测节点 DataType。
- **决策**：
  1. 彻底移除 `InferTypeAndDefault` 猜测逻辑。
  2. 节点类型仅允许从明确的点位声明（`Variables`、预置契约如 `GantryRobotPreset`、`PlcHandshakeVariables`）或带类型的创建请求（带有效 CLR 初值的配置或调用）取得。
  3. 类型无法确定时，保留**未配置状态**（Unconfigured），抛出明确异常，绝不在地址空间隐式自动挂载假类型节点。
  4. 客户端读取未声明点位返回 `BadNodeIdUnknown`，不在 `GetManagerHandle` 盲目隐式建点。
  5. 补充真实 OPC UA 客户端首次读取后再写入的回归测试。

### 2.2 [P1] Custom TCP 持续停止与真实离线保真度
- **第一性原理**：设备处于停机/停止工况时，协议层必须表现为无法通信（持续拒绝新连接/立即断开并停止主动推送），遥控台 DTO 的 `Running=false` 必须与协议事实强一致。
- **决策**：
  1. 明确区分 `disconnect`（单次断开现有连接）与 `stop`（持续停止）。
  2. `CustomTcpDeviceSimulator` 引入持续停止状态与 `Stop()` / `Resume()` 接口，停止时终止现有会话，并在握手循环与连接接收阶段拒绝接入，停止数据推送。
  3. `SimulationHost.GetStatusDto` 的 `Running` 状态直通底层模拟器运行态事实，消除基于故障标签的虚假模拟。

### 2.3 [P1] OPC UA 握手剧本真实延迟注入
- **第一性原理**：故障注入必须产生真实、可测量的系统响应差异，不能以空操作或状态标记谎报成功。
- **决策**：
  1. `OpcUaDeviceSimulator` 实现 `InjectDelay(TimeSpan)` 与 `ClearDelay()`，并在 GantryRobot 剧本（`Request.Seq` 到 `Execution.DoneSeq`）和 PLC 握手等待步中真实延迟。
  2. `SimulationHost.InjectFaultAsync` 支持 `delay` / `latency`，将毫秒参数注入到模拟器实例，恢复时彻底清除。
  3. 延迟行为具备可测量的时间下限保障。

### 2.4 [P1] Smoke 测试隔离与控制端口动态防护
- **第一性原理**：测试不得依赖固定端口，避免多实例污染或修改其他正在运行的服务。
- **决策**：
  1. `SimulationHttpServer.StartAsync()` 严禁吞掉端口绑定异常，启动失败坚决向上传播。
  2. `Run-DeviceSimulationSmoke.ps1` 为子进程分配独立的随机 HTTP 端口，通过命令行 `--http-port` 显式传递。
  3. Smoke 脚本核对 `/api/sim/status` 返回的设备端口与本次运行配置严格一致，防止连接到串行实例。

### 2.5 [P2] HTTP 控制通道 CORS 来源白名单严格收紧
- **第一性原理**：模拟控制通道仅允许可信的本地前端开发环境与自身控制台跨域访问，不能对任意本地高位端口开放。
- **决策**：
  1. `SimulationHttpServer.IsAllowedDevOrigin` 严格校验 HTTP/HTTPS scheme。
  2. 端口仅严格允许 5173（Vite Dev）、4173（Vite Preview）以及实际启动的控制台端口 `_port`。
  3. 彻底删除 `uri.Port > 1024` 的宽松规则。
  4. 补充非白名单本地 Origin（如 `http://localhost:9999`）的拒绝测试（403 Forbidden）。

### 2.6 真实客户端集成与方法回归测试
- 引入真实 OPC UA Client 测试：覆盖典型类型（UInt32、Double、String、Boolean）点位的首次读取与写入、未配置点位的访问拒绝、MonitoredItem 数据变更订阅推送，以及 `Command.Reset` 等 PLC Method 调用回归。

## 3. 非目标 (Non-Goals)
- 本 Work Item 不改变 `Domec.DPS.Domain` 的任何业务逻辑。
- 本 Work Item 不将模拟器代码打包入生产环境镜像（符合 AGENTS.md 规则 7）。

## 4. 验收标准
1. 隔离探针测试脚本全部断言通过，无任何类型推导错误、离线穿透、延迟失效或 CORS 逃逸。
2. `backend/tests/Domec.DPS.Simulation.Tests` 全部单测与真实 OPC UA 客户端集成测试通过（19 passed）。
3. `Run-DeviceSimulationSmoke.ps1` 在独立随机端口下端到端执行通过（6 台虚拟设备多协议探针 + HTTP 控制 API 全项 PASS）。
4. 依据 AGENTS.md 规则 4，完成本工作项适用层级规范验证（`-Profile Full`，含前后端全量编译、生产包构建、单元测试、集成测试、E2E 与系统测试全套闭环），生成完整 evidence。

