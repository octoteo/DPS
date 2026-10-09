---
documentId: DPS-WI-SIMULATION-ONLINE-MANAGEMENT
title: 虚拟设备在线管理、安全控制与仿真保真度加固
version: 1.5.0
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

### 2.7 [v1.1.0] 设值/质量注入与重启并发安全（P1 修复）
1. `OpcUaDeviceSimulator` 新增门控设值入口 `TrySetVariableAsync`：在 `_controlGate` 内原子完成点位存在性检查、类型换算与写入，与停止/重启/延迟注入串行化，消除重启窗口期的竞态。
2. 质量注入（`InjectQuality` / `InjectQualityForAll`）模拟器包装器纳入同一控制门；未启动时抛出 `InvalidOperationException`，由 HTTP 层转为 400，不再产生 500。
3. 恢复（resume）与故障注入按设备粒度 try/catch 白名单（`InvalidOperationException` 等），单设备失败不阻断其余设备，也不误写故障标签。
4. 剧本内部仍直接写已声明点位（不经控制门），由剧本 CTS 取消与排空机制保证与重启的顺序性。

### 2.8 [v1.1.0] 新点位严格类型契约（P1 修复）
1. 移除 `SimulationNodeManager.SetVariable` 对未知点位的自动创建：未声明点位写入一律抛出 `InvalidOperationException`，服务端地址空间不再按请求内容自动推断建点。
2. 新点位仅能通过显式类型声明创建：HTTP `set` 请求必须携带可解析的 `dataType`（`BuiltInType` 名称，大小写不敏感）；`Variant` 或缺失视为无效，返回 400 与明确错误信息。
3. 已声明点位按节点类型强校验（`FormatException` 同样转为 400），与既有条码保真行为一致。
4. 前端移除“自动推断”选项：设值前必须显式选择点位数据类型，新点位按所选类型挂载。

### 2.9 [v1.1.0] 一次性 TCP 故障状态语义（P2 修复）
1. 一次性 TCP 故障（`garbage` / `duplicate` / `split` / `sticky` / `noreply`）注入后不写入持久故障标签集合 `_activeFaults`。
2. 状态查询在查询时刻合并模拟器当前已武装（已注入未消费）的一次性故障 kind，呈现“待触发”工况；消费或清除后自然消失。

### 2.10 [v1.2.0] 设备时序配置契约保真与未编辑字段留存（P1 修复）
1. `DeviceEditorDialog.vue` 保留原 `timingProfile` 中全部未编辑字段，通过展开原始对象确保不会由于界面表单未覆盖而意外丢失参数。
2. 完整映射契约六字段（`publishingIntervalMs`, `samplingIntervalMs`, `pollIntervalMs`, `requestTimeoutMs`, `reconnectMinMs`, `reconnectMaxMs`），将旧拼写 `publishIntervalMs` 修正为规范契约字段 `publishingIntervalMs`。
3. `DeviceDetailDrawer.vue` 同步对齐六字段时序参数解析与纯中文展示。

### 2.11 [v1.2.0] 生产诊断视窗事实保真与假调试移除（P1/P2 修复）
1. `DiagnosticsView.vue` 彻底移除未接入真实 Command 链的虚假写入调试模态框与表格入口，防止误导现场操作。
2. 探针功能语义正名为“刷新诊断”，如实反映快照查询耗时，杜绝将 Server 查询误标为底层硬件握手 RTT。
3. 点位类型与权限严格从设备 Profile 获取，Modbus 按声明类型展示（未声明安全回退只读），CustomTcp 物理地址正名自 `source`。

### 2.12 [v1.2.0] 恢复操作控制门保护与真实结果汇总结算（P1 修复）
1. `SimulationHost.ResumeFaultAsync` 收集各设备真实恢复执行结果；若存在设备恢复失败（如底层异常或不存在），返回 400 且明确列出失败明细，不再盲目返回成功。
2. `OpcUaDeviceSimulator.ResumeAsync` 在 `_controlGate` 保护内原子清除延迟与拉起/恢复 Good 质量，消除排队停止与恢复的竞态条件。

### 2.13 [v1.2.0] 新点位标量类型白名单与严格枚举校验（P1 修复）
1. 限定新点位支持类型为 13 种基础标量类型（`Boolean`, `SByte`, `Byte`, `Int16`, `UInt16`, `Int32`, `UInt32`, `Int64`, `UInt64`, `Float`, `Double`, `String`, `DateTime`）。
2. `Enum.IsDefined(declaredType)` 拒绝未定义数字枚举值（如 999）及不支持复杂类型（`Null`, `Guid`, `ByteString` 等），`ConvertAndValidate` 未匹配类型抛出 `NotSupportedException`，返回 400 且拒绝隐式建点。

### 2.14 [v1.2.0] CustomTcp 故障别名归一化与消费后无残留（P2 修复）
1. `SimulationHost.NormalizeFaultKind` 对 CustomTcp 故障别名（`bad` -> `garbage`, `timeout` -> `noreply`, `latency` -> `delay`）进行归一化处理。
2. 一次性故障别名不再被持久写入 `_activeFaults`，在消费后自然清除。

### 2.15 [v1.2.0] 命令行参数解析健壮性与自定义 HTTP 端口启动（P2 修复）
1. `Program.ResolveConfigPath` 识别并跳过 `--http-port` 的数值参数，避免其被误判为配置文件路径；在缺少 `simulation.json` 时自动平滑回退到自带的 `simulation.sample.json`。
2. 补充自定义端口进程启动自动化测试。

### 2.16 [v1.3.0] 时序配置协议默认值与空值契约保真（P1/P2 修复）
1. `DeviceEditorDialog.vue` 未配置时序参数时保持 `timingProfile: null`，杜绝改名等单字段修改操作强加 100ms/50ms 破坏 OPC UA 协议默认 500ms/500ms 语义。
2. 表单清空输入时转换为 null 并彻底移除键名，杜绝保存为空字符串 `""` 导致后端 `int?` 反序列化失败（400）。
3. 点位元数据推断增强，对已知点位精准展示只读/布尔等物理属性，杜绝将只读布尔显示为 UInt16 读写。

### 2.17 [v1.3.0] 诊断视窗设备切换防数据覆盖与代次隔离（P2 修复）
1. `DiagnosticsView.vue` 将手动“刷新诊断”纳入请求代次（`pollGeneration`）与当前设备 ID 校验范围。
2. 切换设备后严格丢弃旧设备的手动刷新延迟响应，防止慢响应覆盖新选中设备的诊断数据。

### 2.18 [v1.3.0] 台账视图状态筛选分页前置（P2 修复）
1. `DevicesView.vue` 在配置状态筛选（`activationFilter`）激活时，拉取匹配集合并在前端切片分页前完成过滤。
2. 总计卡片和数据条目按真实匹配数量呈现，彻底解决跨页草稿导致第 1 页为空且保留未筛选总数的缺陷。

### 2.19 [v1.3.0] 模拟器停机排空与延迟写入取消（P2 修复）
1. `ModbusSlaveSimulator` 与 `CustomTcpDeviceSimulator` 停机时取消进行中的延迟写等待并排空请求。
2. 停机状态下直接丢弃或拒绝写入，杜绝停机后因延迟残留将设备数据暗中改写。

### 2.20 [v1.3.0] OPC UA 保留标识符保护与方法调用保真（P2 修复）
1. 保留标识符清单拦截：`Device`、`Command.Reset` 等核心系统节点禁止作为变量覆盖或建点。
2. 确保配置与建点不破坏 Object 与 Method 结构，保留真实的 `Command.Reset` 方法调用能力。

### 2.21 [v1.3.0] 停机设备故障注入校验与参数溢出安全防御（P2 修复）
1. `SimulationHost` 对已停机设备拒绝注入非离线故障（返回 400 并提示已停机），杜绝虚假成功与误增故障标签。
2. `/api/sim/fault` 全面捕获参数溢出与格式异常（如异常码 100 溢出、延时 2147483648 溢出），返回规范 400 Bad Request，消除 500 内部异常。
3. 内置独立控制台按协议能力动态呈现控制动作（非 OPC UA 协议隐藏必然失败的“重启”按钮），并真实输出操作反馈。

### 2.22 [v1.4.0] 诊断刷新重置、停机设值拒绝、代次隔离旧写、NodeId大小写与点位元数据保真（P2 修复与全量闭环）
1. **诊断视图切换重置与按钮可用性**（P2-1）：`DiagnosticsView.vue` 在设备切换监听器及 `refreshDiagnostics` 调用的 `finally` 块中无条件清空 `refreshing` 状态，彻底解决 A 正在刷新时切换到 B 导致 B 刷新按钮持续禁用的缺陷。
2. **TCP/Modbus 停机设值严格拦截**（P2-2）：`CustomTcpDeviceSimulator.TrySetPointValue` 与 `SimulationHost.TrySetValue` 增加停机检查，设备未运行时明确返回失败并由 HTTP 层返回 400 Bad Request，杜绝向停机设备写值被丢弃却汇报 200 成功的假成功现象。
3. **延迟请求代次隔离与跨停机生命周期防护**（P2-3）：`ModbusSlaveSimulator` 与 `CustomTcpDeviceSimulator` 引入 `_lifecycleEpoch` 代次机制，请求进入时记录代次，延迟唤醒与实际执行前严格比对代次（停机递增代次）；`Resume()` 仅在 `_stopCts.IsCancellationRequested` 时重建 CTS，彻底消除“延迟写 99 → 恢复 → 停止 → 恢复 → 写入新值 7”后旧写仍跨越停机生命周期将新值覆盖为 99 的缺陷。
4. **OPC UA NodeId 大小写区分与配置合并保真**（P2-4）：`OpcUaDeviceSimulator.ResolveVariables` 将去重集合比较器修正为 `StringComparer.Ordinal`，严格遵循 OPC UA 规范区分 NodeId 大小写，合法共存的不同节点（如 `Sensor` 与 `sensor`）不再被静默去重丢弃。
5. **点位元数据 Profile 准确读取与猜测逻辑彻底移除**（P2-5）：`DeviceEditorDialog.vue` 建立完整的 Profile 点位元数据映射（准确覆盖 `PlcHandshake.V1` 等全部已知 Profile），`Inspection.ScaleBarcode` 准确展示为 `String / 只读`，`Response.QrBarcode` 准确展示为 `String / 仅写`，`Custom.UnknownField` 等未定义点位展示为“未指定”；彻底移除按名称前缀盲目推断类型与读写权限的 `inferFallbackPointMeta` 函数。`DiagnosticsView.vue` 同步对齐 `WriteOnly`（仅写）权限语义映射。
6. **时序配置无用字段移除**（P2-6）：`DeviceEditorDialog.vue` 彻底移除未接入底层的“通知队列深度”（`queueSize`）输入控件与 payload 写入逻辑，严格对齐 `TimingProfile` 六字段契约。
7. **设备台账全局统计指标无截断汇总**（既存问题）：`DevicesView.vue` `refreshMetrics` 改用 `fetchAllMatchingDevices`，突破 200 台分页限制，准确汇总全量设备指标。

### 2.23 [v1.5.0] 并发生命周期原子性加固、点位锁同步与刷新锁隔离
1. **停止与恢复并发生命周期原子一致性**（P2-1）：`ModbusSlaveSimulator` 与 `CustomTcpDeviceSimulator` 将 `_running`、`_lifecycleEpoch` 与 `_stopCts` 状态更新完全封装于同一原子边界（`_runGate` 锁）内部，杜绝停止与恢复并发交错时出现 `Running == true` 却 `_stopCts.IsCancellationRequested == true` 的矛盾状态。
2. **点位锁同步与请求生命周期同步校验**（P2-2）：`CustomTcpDeviceSimulator` 将 `TrySetPointValue` 的停机检查移入 `_scriptGate` 锁内，在持有锁时校验 `!_running`，避免等待锁期间停机被绕过；真实协议写（`WriteCommand`）在获取 `_scriptGate` 锁后原子校验 `!_running || _lifecycleEpoch != requestEpoch`，失败直接返回 `DeviceStopped` 错误帧且绝不写入，彻底消除旧协议写等待锁期间经历停机恢复而覆盖新值的缺陷。
3. **前端手动刷新代次隔离与刷新锁保护**（P2-3）：`DiagnosticsView.vue` 引入 `manualRefreshSeq` 手动刷新代次，在切换设备时递增该代次；在 `refreshDiagnostics` 成功、失败及 `finally` 阶段，仅当 `seq === manualRefreshSeq && generation === pollGeneration && selectedDeviceId.value === targetDeviceId` 时方可提交数据或释放 `refreshing = false`，彻底消除旧设备延迟完成意外解锁新设备正在进行的手动刷新锁、导致新设备并发重入被覆盖的缺陷。
4. **点位元数据 Profile 定义完全对齐**（P2-4）：`DeviceEditorDialog.vue` 将 `BarcodeScanner.V1` 修正为真实 ProfileId `CodeReader.V1`（准确识别条码 String 与时间戳 DateTime）；`DeviceEditorDialog.vue` 与 `DiagnosticsView.vue` 将 `PlcHandshake.V1` 全部 15 个序号点位类型修正为 `Int64`（完全对齐后端 `long` 契约），消除 `UInt32` 误标。

## 3. 非目标 (Non-Goals)
- 本 Work Item 不改变 `Domec.DPS.Domain` 的任何业务逻辑。
- 本 Work Item 不将模拟器代码打包入生产环境镜像（符合 AGENTS.md 规则 7）。

## 4. 验收标准
1. 隔离复现用例全部转为 PASS（含孤儿剧本清除、并发重启无端口冲突、Modbus停机拒绝连接与延迟写取消、类型不可篡改、条码前导零保留、负数配置、非法恢复拒绝、故障标签替换、PLC在线延迟实测生效、Smoke正常退出、保留节点防护、停机注入拒绝、参数溢出防御）。
2. 单元与集成测试全部通过，覆盖三协议停止与恢复、连续和并发重启、延迟写取消与停机保护、保留节点与方法调用、类型与条码保真、非法请求无副作用、恢复失败提示、故障参数替换和正常退出。
3. 前端组件测试全部通过，覆盖时序 null 保留、时序清空防空字符串、诊断代次防旧响应覆盖、分页前筛选总数保真。
4. `Run-DeviceSimulationSmoke.ps1` 在独立随机端口下端到端执行通过且验证退出码为 0。
5. 依据 AGENTS.md 规则 4，完成本工作项适用层级规范验证（`-Profile Full`），生成完整 evidence。

5. [v1.1.0] 设值与并发重启循环无 500 / 无未声明点位误建；新点位无 `dataType` 或非法 `dataType`（含 `Variant`）返回 400；已声明点位不带 `dataType` 设值成功；停机态设值返回 400“模拟器尚未启动”；一次性故障注入后状态查询呈现待触发、消费后消失。
6. [v1.2.0] 设备时序配置契约字段完整保留与准确映射；诊断页面无虚假调试写入入口且文案严格保真；恢复操作在控制门内原子执行且按真实结果汇总；新点位严格拒绝非法类型（999/Null/Guid/ByteString）；CustomTcp 故障别名消费后不残留；`Program` 支持独立 `--http-port` 正常启动。
7. [v1.4.0] 诊断视图切换设备无条件重置刷新按钮可用性；停机状态向 TCP/Modbus 设值返回 400 并明确提示停机；旧写跨越停机生命周期（延迟写-恢复-停止-恢复-新值）被代次严格作废且保留新值；OPC UA `Sensor` 与 `sensor` 大小写不同节点均可成功挂载与独立读取；PLC 握手点位元数据展示准确（条码 String/只读，响应条码 String/仅写，未知点位显示未指定）；时序配置表单与 payload 均不包含 `queueSize`；全局设备指标分页前置准确统计全量设备。
8. [v1.5.0] 停止与恢复高频并发下运行状态与取消令牌始终原子一致；CustomTcp 设值线程等待点位锁期间停机能被正确拦截并返回 400，旧协议写在等待锁期间经历停机恢复无法覆盖新值；前序设备的手动刷新完成绝不解锁新设备正在进行的刷新锁，旧响应不会覆盖新设备数据；`CodeReader.V1` 与 `PlcHandshake.V1` 点位元数据在编辑器与诊断页中准确呈现（`CodeReader` 展示 String/DateTime，`PlcHandshake` 序号展示 Int64）。


