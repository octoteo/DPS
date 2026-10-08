---
documentId: DPS-WI-SIMULATION-ONLINE-MANAGEMENT
title: 虚拟设备在线管理、安全控制与仿真保真度加固
version: 1.0.0
status: Implemented
canonical: false
---

# 虚拟设备在线管理、安全控制与仿真保真度加固

## 1. 目标与背景

DPS 工业产线模拟系统（`Domec.DPS.Simulation`）为开发、联调与 FAAT 提供多协议设备仿真能力（OPC UA、Modbus TCP、Custom TCP）。
本 Work Item 聚焦于消除审查发现的全部 P1 与 P2 缺陷，确保协议事实与遥控状态强一致，完成真实客户端与行为矩阵验证。

## 2. 变更范围与核心决策

### 2.1 [P1] 严格点位类型系统、保真转换与未配置状态保护
1. 彻底移除 `InferTypeAndDefault` 猜测逻辑；节点类型仅从明确的点位声明取得。
2. 贯通“类型声明 → 配置解析 → HTTP 请求 → 协议赋值”全链路：
   - 节点声明的 DataType 不可篡改；写入非法类型时坚决拒绝并保留旧值，不改变节点类型。
   - 标量与条码保真：字符串条码（如 `001234`）保留前导零，禁止按数字解析丢失精度。
   - 配置负数解析（如 `Position.X=-10`）禁止强转 UInt32，避免 `OverflowException`。
3. 客户端读取未声明点位返回 `BadNodeIdUnknown`。

### 2.2 [P1] 跨协议持续停止与真实离线保真度
1. 区分 `disconnect`（瞬时断线）与 `stop`（持续停机）。
2. `CustomTcpDeviceSimulator` 与 `ModbusSlaveSimulator` 均实现持续停止与接入控制：
   - 停机态下立即断开所有现有连接并关闭/拒绝新接入连接，停止主动推送；
   - `SimulationHost.GetStatusDto` 的 `Running` 状态直通底层模拟器事实。

### 2.3 [P1] OPC UA 剧本生命周期、串行控制与真实延迟注入
1. 独立的启动生命周期：每次启动创建独立 CancellationTokenSource，停止时取消并严格等待旧剧本任务退出，杜绝孤儿剧本存活。
2. 控制操作串行化：按设备对停止、恢复、重启和设值执行串行锁保护，消除并发重启时的端口竞争冲突。
3. 动态延迟注入：GantryRobot 剧本与 PLC 握手剧本（`PlcHandshakeScriptLoopAsync`）动态读取当前注入延迟，消除启动期固定延迟导致的在线注入失效。

### 2.4 [P2] 故障标签状态化（当前工况替代历史追加）
1. 故障标签按分类替换参数（例如同类 `delay` 注入时替换旧值），反映真实当前工况。
2. 恢复操作清除对应分类或全部，保证状态快照与控制操作一致。

### 2.5 [P2] HTTP 服务与前端失败处理
1. 严格请求校验：拒绝空请求、非法 JSON 与畸形结构（返回 400 Bad Request），消除畸形请求恢复全部设备的副作用。
2. 前端“一键恢复”汇总检查：检查每台设备的恢复响应，明确展示全部成功、部分失败（含具体设备名和原因）或全部失败。
3. 按协议声明前端能力：仅 OPC UA 展示“重启”，并提供规范中文标签映射与点位类型选择支持。

### 2.6 [P2] 进程生命周期与 Smoke 正常退出验证
1. `Program.cs` 无论是否重定向 stdin 均支持命令读取；接收 `quit` 或输入结束时正常优雅停机（ExitCode=0）。
2. Smoke 测试断言进程正常退出（ExitCode == 0），非正常退出或强杀判为失败。

## 3. 非目标 (Non-Goals)
- 本 Work Item 不改变 `Domec.DPS.Domain` 的任何业务逻辑。
- 本 Work Item 不将模拟器代码打包入生产环境镜像（符合 AGENTS.md 规则 7）。

## 4. 验收标准
1. 隔离复现用例全部转为 PASS（含孤儿剧本清除、并发重启无端口冲突、Modbus停机拒绝连接、类型不可篡改、条码前导零保留、负数配置、非法恢复拒绝、故障标签替换、PLC在线延迟实测生效、Smoke正常退出）。
2. 单元与集成测试全部通过，覆盖三协议停止与恢复、连续和并发重启、类型与条码保真、非法请求无副作用、恢复失败提示、故障参数替换和正常退出。
3. `Run-DeviceSimulationSmoke.ps1` 在独立随机端口下端到端执行通过且验证退出码为 0。
4. 依据 AGENTS.md 规则 4，完成本工作项适用层级规范验证（`-Profile Full`），生成完整 evidence。

