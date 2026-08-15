# ADR-0008：设备通信层技术选型（OPC UA SDK / Modbus MBAP 自实现 / Custom TCP Codec）

- 状态：Accepted（Engineering Baseline）
- 日期：2026-08-15
- 适用范围：`Domec.DPS.Communication.*`（L4 Protocol Driver 层）与 `Domec.DPS.Simulation`

## Context

设备通信架构 v1.0（`dps-device-communication-architecture-v1.0.md`）要求首期支持三类协议：PLC 走 OPC UA、输送线走 Modbus TCP、读码器/电子秤走 Custom TCP（Line-Delimited JSON）。Driver 层必须统一满足：超时/断线语义（TimedOut/Unknown 绝不隐式成功）、Connection Epoch、受控重连、故障隔离与协议替换零上层修改（COM-ADR-006）。需要对三协议分别作出 SDK/自实现的选型决策。

## Decision

### 1. OPC UA：采用 OPC Foundation 官方 `OPCFoundation.NetStandard.Opc.Ua`

- 版本 `1.5.378.156`（Central Package Management 锁定）。
- Session/KeepAlive/SDK 原生 Reconnect/Subscription 由 SDK 承担；`OpcUaConnection` 只做统一契约适配（Read/Write/Method → `ProtocolOperationResult`、StatusCode → `DeviceQuality` 映射、SourceTimestamp 透传）。
- 证书安全（文档 #46）：客户端绝不自动信任未知服务端证书；信任动作必须由运维显式放置（测试中由 `TrustOpcUaSimulatorCertificate` 模拟）；Endpoint 选择强制 SecurityPolicy 校验。
- 模拟器（`Domec.DPS.Simulation/OpcUa`）基于同一 SDK 的 Server 侧实现，避免双栈行为漂移。

**评估结论**：自实现 OPC UA 二进制栈（含 SecureChannel/证书/订阅）成本与风险不可接受；商业 SDK（如 UA-.NET-Legacy 衍生产品）引入授权与审计负担。官方 SDK 是参考实现且 MIT/EPL 双许可（RIA/EULA 需在 SBOM 中登记），为工程上唯一合理选择。

### 2. Modbus TCP：自实现 MBAP（不引入 NModbus 等第三方库）

- 自实现范围：7 字节 MBAP 头编解码、Function Code 01/02/03/04/05/06/0F/10、Exception 响应解析、TransactionId 配对的请求调度器（发送侧信号量串行化）、超时放弃事务与孤儿响应丢弃、`ModbusValueCodec`（Bool/UInt16/Int16/UInt32/Int32/UInt64/Int64/Float32/Float64 + 字序）与 `ModbusReadPlanner`（连续地址合并轮询）。
- **评估结论**：NModbus4 等主流开源库维护停滞、异步模型与统一超时/Epoch 契约适配成本高；Modbus TCP 协议面小（无握手/加密/会话），自实现约 1k 行即达到全语义控制，且故障注入（异常码/静默丢请求）与协议状态透传（ExceptionCode → ProtocolStatus）可直接测试。自实现为本项目更优解。

### 3. Custom TCP：自建 Transport/Framing/Codec 框架

- `TcpSession`（连接/KeepAlive/重连报告/SocketHealth）+ `FrameBuffer`（粘包/半包/超长帧 FailFast）+ `ICustomTcpCodec` 扩展点 + 请求关联（自增 id 配对、迟到/重复响应孤儿丢弃）。
- 通用 `LineDelimitedJsonCodec` 首期内置；厂商专用 Codec（如 Cognex DMCC）保持 `TODO_SITE_CONFIRMATION` 不实现（现场协议文档未签署前不猜测命令语义）。

## Consequences

- 协议语义（超时/Unknown/Epoch/质量）在三协议上由同一 Runtime 契约约束，Driver 差异不外泄到 Application 层（`DeviceInvokeResult`/`DeviceWriteResult` 无协议字段，由 Contract Test 断言）。
- MBAP 自实现与 Custom TCP 框架的协议正确性由单测（帧编解码/异常帧/截断帧）+ 对模拟器的集成测试（含粘包/半包/重复/迟到响应注入）覆盖；OPC UA 安全与重连行为依赖 SDK 版本，升级需回归 certificate/reconnect 测试集。
- 新增协议 = 新 `IProtocolDriver` 实现 + Binding Schema，不改 Application/Runtime（可扩展性目标达成）；但协议能力上限受 `ProtocolCapabilities` 声明约束（如 Modbus 无订阅，Observe 走受控轮询）。
- 生产事实与诊断：协议状态文本（ExceptionCode、设备 error 帧）经 `ProtocolStatus` 透传，不解析进 Domain。

## Verification

- `Domec.DPS.Communication.Modbus.Tests`：MBAP 帧编解码（含非法/截断帧）、ValueCodec 全类型/字序、ReadPlanner 合并。
- `Domec.DPS.Communication.Tcp.Tests`：分帧（粘包/半包/连续帧）、LineDelimitedJsonCodec、请求关联与超时。
- `Domec.DPS.Communication.OpcUa.Tests` + `Domec.DPS.Communication.IntegrationTests`：连接/证书拒绝/订阅/Read/Write/Reconnect/Session 重建；Protocol Switching（CustomTcp↔OpcUa、ModbusTcp↔CustomTcp）、故障注入矩阵（FT-006 可自动化子集）、性能基准（RTT/DataAge/QueueDelay/Reconnect 分位数）。
- HIL/target hardware 验证仍为 `SITE Blocked`，本 ADR 仅覆盖工程基线证据。
