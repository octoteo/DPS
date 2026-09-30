# Work Item: 设备管理、通信观测与设备诊断全链路重构 (`device-master-data`)

- **Work Item ID**: `device-master-data`
- **状态 (Status)**: `Draft` (待实施)
- **分支规范**: `feat/device-master-data`
- **事实源与关联文档**:
  - [系统架构文档 (SAD)](../../architecture/sad.md)
  - [设备通信架构文档](../../architecture/device-communication.md)
  - [产品需求规格说明书 (PRD)](../../product/prd.md)
  - [AGENTS 工程规范](../../../AGENTS.md)

---

## 1. 目标与范围 (Goals & Scope)

### 1.1 业务与工程目标
1. **全面数据字典化**：
   - 增加迁移 `0023`，新增 6 个设备领域系统字典（`DeviceType` 可扩展，`DeviceProtocol`、`DeviceCriticality`、`DeviceEnabledStatus`、`DeviceRuntimeState`、`DeviceDataQuality` 封闭）；
   - 实现草稿（`device_ledger`）与不可变活动配置资产（`device_config_assets`）的双重字典引用保护，删除字典项时在事务内强一致拦截；活动资产损坏时 fail-closed 拦截。
2. **预置 6 台现场真实物理设备**：
   - 预置 2 台码垛机器人（`ROBOT-01`、`ROBOT-02`，OPC UA）、1 条输送线（`CONVEYOR-01`，OPC UA）、2 台二维码相机（`CAM-01`、`CAM-02`，CustomTcp）、1 台称重机（`SCALE-01`，CustomTcp）；
   - 初始均为停用草稿（`enabled = 0, active_revision = NULL`），连接地址填入 `TODO_SITE_CONFIRMATION`，严禁未配置真实生效地址进入生产运行图；
   - 保持底层仿真与单测所依赖的 `PlcHandshake.V1`（包含 5 个操作与 `long` 序号点）及 `Conveyor.V1` 独立共存、零改动。
3. **现场确认与生效地址门禁（确定边界）**：
   - 统一校验驱动实际生效的 OPC UA 地址（`endpointUrl` 优先于 `Host/Port`）并执行 Host/Port 强一致性校验；
   - **现场签署边界锁定**：本 Work Item 不实现生产现场点表签署凭据流；生产环境下 Modbus 激活统一阻断（标记为 `BLOCKED_TBC`，返回错误码 `SitePointTableNotConfirmed`）；软件范围完成 Modbus 结构化配置、表单生成、编译与 Simulator 闭环验证；
   - 寄存器地址 `100/101/102` 与常量 `[1]/[2]/[3]` 仅作为 Simulator 示例，生产环境不自动填充直接生效参数。
4. **带持久化阶段标记的两阶段确定性激活协议（崩溃与重启一致性闭环）**：
   - 严格遵循“保存草稿 $\neq$ 改变运行”原则：保存停用草稿不立即停止设备，激活生效并重载运行图才正式生效；
   - **两阶段持久化切换与崩溃自愈**：
     - 迁移 `0023` 在 `device_ledger` 增加 `staged_revision`、`staged_sha256` 与 `staged_activation_id`（阶段标记）；
     - `active_revision` 与 `configuration_sha256` 永远严格绑定、成对更新，绝不产生“旧版本、新指纹”；
     - 阶段 1 (Staging)：写入快照资产并持久化 `staged_*` 字段，`active_revision` 保持上一生效版本不变；
     - 阶段 2 (Probing & Reloader)：`IDeviceCatalogReloader` 返回包含成功标志与目标版本号的明确结果 `CatalogReloadResult`（消除候选失败不抛异常漏洞）；
     - 阶段 3 (Commit)：仅当重载且发布新图成功后，才 CAS 提交将 `active_revision` 更新为 `staged_revision` 并清空 `staged_*`；若重载失败或等待取消，立即清空 `staged_*` 退出；
     - **崩溃自愈**：Host 启动时先扫描并清理未 Commit 的 `staged_*` 阶段标记，直接从未改变的 `active_revision` 加载，确保任何时刻进程崩溃均恢复最后成功配置。
5. **细粒度失鲜判定与无损整机聚合机制**：
   - 细粒度证据收集：在通信底层维护按扫描组/点位的 `LastSuccessfulReadAt` 及连接活跃度；
   - OPC UA DataChange 规范对齐：以原始通知为 `Good` 为前提，会话存活期间不变值持续有效（`Fresh`），不因无数据变化误报陈旧；
   - Modbus 统一按扫描组超期容限 `StaleToleranceIntervalMs = Math.Max(pollIntervalMs * 4, 5000)` 判定；
   - CustomTcp 状态点依据长连接心跳与接收活跃度判定，超期判定为 `Stale`（不伪造断线）；
   - 整机聚合严格遵循无损优先级 `Bad > Stale > Uncertain > Unknown > Good`，不吞没 `Uncertain` / `Unknown`。
6. **前端独立 `DeviceHealthStore` 与单请求在途轮询**：
   - 设备健康数据独立保存在 `useDeviceHealthStore`，严禁业务页面与定时器调用 `runtimeStore.replaceSnapshot()` 破坏 SignalR 游标；
   - 绑定 `SessionStore` 会话生命周期（登录/权限启动，登出/锁屏/撤销权限立即停止并失效代次）；
   - 采用独立定时器维护 15 秒过期机制，最后一次成功拉取后若时间流逝超过 15 秒自动变为不可用；
   - 采用 Single Flight（完成后调度下一次）模式，结合 `AbortController` 隔离慢速迟到响应。
7. **可观测与写审计受控查询落地**：
   - 新增 `IDeviceWriteAuditReader` 查询端口，按设备过滤、硬上限 50 条、以 `(requested_at_utc DESC, audit_id DESC)` 稳定排序；
   - 迁移 `0023` 补充复合索引 `ix_device_write_audit_device_requested_id`；
   - 前端 `/devices`、`/observability`、`/diagnostics` 三大页面重构，保持规范简体中文，前端零内部 `Version` 数字暴露。

### 1.2 非目标 (Non-Goals)
- 不改动 `InspectionCommandExecutors`、`RecoveryCommandExecutors` 与仿真链路对底层 `PLC-01` 及 `PlcHandshake.V1` 的编排依赖；
- 不在前端展示内部并发锁版本、实体版本号或快照版本号（业务配方 revision 除外）；
- 不在缺少现场硬件与签署点表的情况下将 Modbus 物理设备投入生产激活；
- 不将网络故障/浏览器离线误报为物理设备故障。

---

## 2. 行为语义与架构决策 (Behavioral Semantics & Key Decisions)

### 2.1 现场确认门禁与配置依据绑定
1. **真实生效地址校验**：
   - 提取 `DeviceLedgerCommandHelpers.ValidateEffectiveEndpoint`：
     - `Host` 必须非空且 `Port` 在 `1..65535` 范围；
     - 启用（`LedgerSave` 且 `Enabled = true`）或激活（`LedgerActivate` 无条件）时，`Host` 包含 `"TODO_SITE_CONFIRMATION"` 则返回 `409 Conflict (DeviceEndpointNotConfigured)`；
     - 若协议为 `OpcUa` 且包含 `extraOptions.endpointUrl`，校验其合法性及与 `Host/Port` 的强一致性；不一致且含占位符返回 `DeviceEndpointNotConfigured`，数值冲突返回 `ConnectionEndpointMismatch`。
2. **Modbus 生产 TBC 阻断与 Simulator 边界**：
   - 本 Work Item 不实现生产点表签署上传凭据流，现场物理设备若配置为 `ModbusTcp`，激活请求在 Gate 和 Executor 中统一阻断并标记为 `BLOCKED_TBC`（错误码 `SitePointTableNotConfirmed`）；
   - 寄存器地址 `100/101/102` 与控制常量字（启动 `[1]`、停止 `[2]`、复位 `[3]`）仅作为 Simulator 示例，生产环境不自动填充直接生效参数。

### 2.2 四阶段确定性激活协议与受控恢复 (Four-Phase Durable Activation & Recovery)
为彻底杜绝进程任意时刻崩溃、候选探测失败不抛异常、调用方取消导致脑裂、指针与指纹撕裂以及未决策配置被误生效的问题，设备激活严格采用“准备候选 → 持久化决策 → 发布运行图 → 完成确认”四阶段状态机：

#### 1. 核心概念与终态定义
- `revision`：最新草稿版本号。
- `active_revision + configuration_sha256`：已经持久化决定采用的配置及 SHA256 指纹。
- **Runtime 当前配置**：已经实际发布的运行图；切换期间允许暂时落后于持久化决策，但此时业务必须受控暂停，严禁继续使用不一致配置。
- **命令成功条件**：持久化决策、运行图和完成记录三者完全一致。HTTP `202` 仍然只代表受理。

#### 2. 数据结构与候选身份
在 `device_ledger` 表中持久化保存候选元组与明确的阶段字段：
- `staged_revision: int?`
- `staged_sha256: string?`
- `staged_activation_id: string?`
- `activation_phase: string`（枚举取值：`None` / `Prepared` / `CommitDecided`，默认 `None`）

**核心约束**：
- 当 `activation_phase == 'None'` 时，三个 `staged_*` 字段必须全为 `NULL`；
- 当 `activation_phase` 为 `Prepared` 或 `CommitDecided` 时，三个 `staged_*` 字段必须全部完整有效；
- **排他性区间**：同一时间全局只允许一个运行图激活流程进入“准备至完成”区间，通过应用层激活锁/状态门禁防范交叉激活，严禁仅序列化调用方的等待；
- 所有持久化修改必须经过 Single Writer 串行管道；
- **候选与结果全量身份携带**：候选载荷与阶段结果必须显式携带完整元组 `CandidateActivationIdentity(string DeviceId, string ActivationId, int CandidateRevision, string ConfigurationSha256)`，严禁仅凭 `nextRevision` 判断激活是否属于本次请求。

#### 3. 阶段 1：准备候选（Prepared）
1. 执行器在 Single Writer 事务中通过 CAS 保存版本为 `candidateRevision` 的不可变配置资产（`device_config_assets`）并写入阶段记录：
   ```sql
   UPDATE device_ledger SET
       revision = @candidateRevision,
       staged_revision = @candidateRevision,
       staged_sha256 = @candidateSha256,
       staged_activation_id = @activationId,
       activation_phase = 'Prepared',
       updated_at_utc = @now
   WHERE device_id = @deviceId 
     AND revision = @expectedVersion 
     AND activation_phase = 'None';
   ```
   **不变量保证**：此时 `active_revision` 与 `configuration_sha256` 保持上一生效版本完全不变！
2. Host 提供专门的候选加载入口 `LoadCandidateAsync(activationIdentity, cancellationToken)`：
   - 目标设备读取本次 `activationId` 对应的候选资产；
   - 其余非激活设备严格读取已提交的活动配置（`active_revision`）；
   - 严格校验 revision、指纹与候选身份 `activationId`；
   - 严禁继续使用纯 `LoadActiveAsync` 冒充候选加载，严禁顺带读取其他未提交草稿或候选；
3. 准备阶段在沙箱中完成配置编译、格式验证和允许执行的连通性探测：
   - **绝对红线**：严禁调用 `_registry.Activate`，严禁派发任何生产写操作；
   - 若底层协议不允许新旧连接并存（如排他性 TCP 端口或单会话设备），准备阶段不强行创建第二条生产连接，将实际接管延迟到受控切换阶段，并将连接失败纳入发布恢复处理；
4. **准备失败或决策前取消处理**：
   - 释放已分配的候选沙箱资源；
   - 仅清理匹配本次 `activationId` 且仍处于 `Prepared` 状态的阶段记录（置 `activation_phase = 'None'` 并清空 `staged_*`）；
   - 保持原旧活动配置与运行图继续正常工作；
   - 若阶段记录清理失败，必须保留可恢复记录并报告失败，严禁假定清理成功。

#### 4. 阶段 2：持久化决策（CommitDecided）
候选准备完全成功后，执行持久化决策：
1. **建立业务切换门禁**：对受本次 ColdSwitch 影响的业务（如该设备关联的物料搬送、点位读取或操作派发）建立切换门禁，暂停接收新的相关操作请求，并按既有协调机制等待在途操作排空或超时收敛；
2. **CAS 持久化决策**：在 Single Writer 事务中核对候选身份、预期版本与阶段状态，原子更新：
   ```sql
   UPDATE device_ledger SET
       active_revision = staged_revision,
       configuration_sha256 = staged_sha256,
       activation_phase = 'CommitDecided',
       updated_at_utc = @now
   WHERE device_id = @deviceId 
     AND staged_activation_id = @activationId 
     AND activation_phase = 'Prepared';
   ```
   **关键恢复保证**：**此时暂不清空 `staged_*`！** 它们是运行图发布尚未完成确认前的核心恢复依据与指纹证据。
3. **事务异常处理**：若决策事务明确失败，放弃候选并解除业务门禁，恢复旧运行状态；若事务结果不确定（如连接超时或崩溃），必须先按 `activationId` 读回确认数据库实际状态，严禁在未确认前直接回滚或清理。

#### 5. 阶段 3：发布运行图（ColdSwitch & Publish）与 阶段 4：完成确认（CommitConfirmed）
持久化决策提交成功后，由 Host 接管后续发布与确认流程：
1. Host 执行受控 `ColdSwitch`，停止旧图相关通道，建立新驱动并发布匹配该 `activationId` 与指纹的新运行图（更新 `_registry.Activate`）；
2. 确认实际运行图已成功生效且与持久化配置指纹一致；
3. 通过 Single Writer 原子清空阶段记录并标记完成：
   ```sql
   UPDATE device_ledger SET
       staged_revision = NULL,
       staged_sha256 = NULL,
       staged_activation_id = NULL,
       activation_phase = 'None',
       updated_at_utc = @now
   WHERE device_id = @deviceId 
     AND staged_activation_id = @activationId 
     AND activation_phase = 'CommitDecided';
   ```
4. 记录命令执行成功，按现有命令机制更新审计状态；
5. 解除业务切换门禁，恢复正常业务接收。

#### 6. 确定性取消语义
执行器与 Host 之间的取消边界严格固定如下，杜绝脑裂：
- **持久化决策前取消**：可以终止流程，释放候选资源，将处于 `Prepared` 状态的记录清理回 `None`，旧配置完整保留；
- **持久化决策后取消**：**仅停止调用方 HTTP 等待！** Host 后台接管流程绝不终止，必须继续推进运行图发布与完成确认；
- **发布后、完成确认前取消**：必须保持恢复信息，继续完成确认；严禁当作失败清空。
- **发布或完成确认失败处理**：
  - 完整保留 `CommitDecided` 及候选身份 `staged_*`；
  - 保持受影响业务受控暂停；
  - 触发自动恢复重试；重试耗尽无法完成时明确上报系统告警 `DeviceActivationRecoveryPending`；
  - **严禁恢复旧指针后让新图继续运行，严禁提前返回成功**。

#### 7. 启动恢复状态机 (Startup Recovery)
系统或 Host 启动时，在允许生产业务执行之前，必须先按数据库中的持久化状态进行分流恢复：

| 持久化状态 (`activation_phase`) | 恢复动作与安全保障 |
|---|---|
| **`None`** | 正常状态。直接加载 `active_revision` 对应的不可变资产并建立运行图。 |
| **`Prepared`** | 决策前崩溃。放弃未决候选，清理阶段记录（清空 `staged_*` 并置为 `None`），重新加载旧 `active_revision` 配置建立运行图。 |
| **`CommitDecided`** | 决策后崩溃。按已持久化提交的新配置（`staged_revision` / `active_revision`）重建运行图，探测发布成功后执行完成确认（清空 `staged_*` 并置为 `None`）。 |
| **配置资产缺失 / 指纹错误 / 重建失败** | 灾难性状态。保持受影响业务门禁，明确报告恢复失败并阻断生产（`DeviceActivationRecoveryFailed`），**严禁静默降级或吞噬异常**。 |

**确定性一致性原则**：
> **决策前崩溃恢复旧配置；决策后崩溃恢复新配置。恢复完成前严禁受影响业务执行。**

### 2.3 `DeviceHealthStore` 独立生命周期与单请求轮询
1. **会话与权限生命周期**：
   - 仅在登录成功且拥有 `Permissions.DeviceRead` 权限后启动轮询；
   - 登出、会话失效、工作站锁定或权限撤销时，立即调用 `stopPolling()`，清空缓存，并递增代次 `requestEpoch++` 使在途请求失效；
   - **响应式过期时钟**：在 Store 中维护 `isStale = ref(false)` 与单次超时句柄 `staleTimer`；每次成功更新 `lastPolledAt` 时，清空旧句柄并启动 `staleTimer = setTimeout(() => { isStale.value = true }, 15000)`；停止轮询或清空时重置定时器。确保最后一次成功拉取后无任何新响应、推进 15 秒后界面自动变为不可用；
   - 明确区分“DPS 无法取得设备状态”（HTTP/网络中断）与“设备故障”（运行时健康上报 Faulted）；
   - 监听 `bootstrap.serverEpoch`，若 Server Epoch 改变，立即清空旧设备快照并重新请求。
2. **Single Flight 递归调度与 Abort 绑定**：
   - 轮询采用“完成后调度下一次（`setTimeout`）”机制，避免请求重叠与由于耗时超期造成的自淘汰；
   - 请求设置 10 秒超时；传递真实 `AbortController.signal`，切换设备或卸载组件时立即调用 `abort()` 并递增代次。

### 2.4 基于协议本质的细粒度失鲜评估决策表
在 `DeviceHealthAndFreshnessEvaluator` 中落实决策表（优先级：`断线/无样本 > 超期扫描 > 协议质量 > 正常 Fresh`）：

| 场景 | 连接与运行态 | 协议通道类型 | 点位判定结果 | 整机聚合结果 |
|---|---|---|---|---|
| **无样本 / 缺必需点位** | 任意 | 任意 | `Quality = Unknown, Freshness = Unknown` | `Quality = Unknown, Freshness = Unknown` |
| **设备断线 / 重连 / 故障** | `Reconnecting` / `Faulted` / `Stopped` | 任意 | `Quality = Stale, Freshness = Stale` | `Quality = Bad, Freshness = Stale` |
| **设备连接握手中** | `Connecting` / `Synchronizing` | 任意 | 缓存点位 `Stale`，新点位 `Unknown` | `Quality = Uncertain, Freshness = Unknown` |
| **旧连接纪元残余数据** | `entry.Epoch != currentEpoch` | 任意 | `Quality = Stale, Freshness = Stale` | `Quality = Stale, Freshness = Stale` |
| **OPC UA 会话存活且数值未变** | `Ready` / `Degraded`，KeepAlive 正常 | DataChange 订阅 | 原始质量为 `Good` 则保持 **`Good, Fresh`**；若原始为 `Uncertain/Bad` 则保持原始质量与 `Fresh` | 取各点位最差质量，不误报 Stale |
| **Modbus 正常周期扫描** | `Ready`，扫描间隔正常 | 周期轮询 | `Quality = Good, Freshness = Fresh` | `Quality = Good, Freshness = Fresh` |
| **Modbus 扫描停止** | `Ready`，组最后读取时间超期 | 周期轮询 | `Quality = Stale, Freshness = Stale`（不伪造断线） | `Quality = Stale, Freshness = Stale` |
| **CustomTcp 状态点** | `Ready`，长连接心跳/数据正常 | 报文驱动 | `Quality = Good, Freshness = Fresh` | `Quality = Good, Freshness = Fresh` |
| **CustomTcp 报文停止** | `Ready`，超过超时容限 (10s) | 报文驱动 | `Quality = Stale, Freshness = Stale`（不伪造断线） | `Quality = Stale, Freshness = Stale` |
| **按需触发结果点位** | `Ready`，未产生新触发 | 触发事件 | 维持正常历史值与时间戳，`Fresh` | 不计入周期新鲜度缺失 |
| **点位存在 Uncertain/Unknown** | `Ready` | 任意 | 点位如实返回 `Uncertain` / `Unknown` | **整机保留 `Uncertain` / `Unknown`**（不被覆为 Good） |

---

## 3. 保存与激活门禁校验规则表 (Gate & Executor Rules)

| 校验维度 | Gate 预检行为 (HTTP 响应) | Executor 执行器行为 (命令终态) | 规则与例外说明 |
|---|---|---|---|
| **基础格式** | 格式错误返回 `400 ValidationProblem` | JSON 反序列化异常返回 `InvalidDeviceLedgerPayload` 失败 | 设备编码 1..32 位大写字母/数字/-/_；名称非空 1..64 字符 |
| **ExpectedVersion** | 新建传版本返回 `409`，更新缺版本返回 `409`，版本冲突返回 `409` | 版本不符返回 `DeviceVersionConflict` 失败 | 新建必须为 null；更新必须严格等于当前 `draft.Revision` |
| **生效地址** | 启用态或激活时含 `TODO_SITE_CONFIRMATION` 返回 `409 (DeviceEndpointNotConfigured)` | 含占位符返回 `DeviceEndpointNotConfigured` 失败 | 仅草稿停用态（`Enabled=false`）允许保留占位符 |
| **OPC UA 地址一致性** | 格式错误返回 `400`；Host/Port 与 `endpointUrl` 冲突返回 `409 (ConnectionEndpointMismatch)` | 校验失败返回对应领域错误码失败 | 必须为合法的 `opc.tcp://` URI 且主机与端口一致 |
| **字典有效性** | 类型不在字典中返回 `409 (InvalidDeviceType)` | 校验失败返回 `InvalidDeviceType` 失败 | **例外**：编辑已有设备且置为 `Enabled=false` 且未改类型时，允许保留已停用类型以支持设备下线 |
| **激活资格复核** | `draft.DeviceType` 已被停用返回 `409 (InvalidDeviceType)` | 执行前复核字典项启用态，失败返回 `InvalidDeviceType` | 防止草稿保存后字典项被停用仍被激活进生产 |
| **Modbus 生产 TBC** | 物理设备未签署点表返回 `409 (SitePointTableNotConfirmed)` | 校验失败返回 `SitePointTableNotConfirmed` 失败 | 物理设备在生产环境下阻断激活，仅 Simulator 放行 |
| **Binding 编译校验** | Profile 点位/操作双向匹配错误返回 `409 (DeviceBindingCompilationFailed)` | 编译干跑失败返回 `DeviceBindingCompilationFailed` 失败 | 校验类型映射、寄存器布局与 Modbus `WriteValues` 非空 |

---

## 4. 公开契约与 API 规格 (Public Contracts & APIs)

### 4.1 契约命名红线
- 严禁公开 Contract Record 属性名包含 `nodeId`、`payload`、`connectionString`、`databasePath`。

### 4.2 响应 DTO 定义与契约兼容保证
1. **通信全局观测与看板兼容保证**：
   - 为避免破坏既有公开契约二进制兼容与 OpenAPI 序列化测试，既有 `GET /api/v1/observability/runtime` 的 `ObservabilityResponse` 保持公开契约稳定；
   - 设备健康与失鲜列表通过 `RuntimeSnapshotResponse.Devices` 由 `PlatformEndpoints.GetSnapshotAsync` 填充注入，前端通过 `DeviceHealthStore` 聚合呈现与 15 秒响应式失鲜管理；
   - 诊断端点专用写审计条目定义：
   ```csharp
   public sealed record DeviceWriteAuditItem(
       string AuditId,
       string DeviceId,
       string OperationKind,
       string LogicalKey,
       string ValueSummary,
       string ResultTransportStatus,
       string? ProtocolStatus,
       DateTimeOffset RequestedAtUtc,
       long DurationMs);
   ```
2. **Profile 目录响应 (`GET /api/v1/devices/profiles`)**：
   ```csharp
   public sealed record DeviceProfileCatalogResponse(
       IReadOnlyList<DeviceProfileMetadataDto> Profiles);

   public sealed record DeviceProfileMetadataDto(
       string ProfileId,
       string ProfileVersion,
       string DisplayName,
       string DefaultDeviceType,
       string RecommendedProtocol,
       IReadOnlyList<string> SupportedProtocols,
       IReadOnlyList<DevicePointMetadataDto> Points,
       IReadOnlyList<DeviceOperationMetadataDto> Operations);

   public sealed record DevicePointMetadataDto(
       string Key,
       string DisplayName,
       string AccessMode,
       string ValueType,
       string DefaultOpcUaTarget,
       string DefaultTcpSource,
       string DefaultModbusArea,
       ushort DefaultModbusAddress,
       string DefaultModbusDataType,
       string DefaultModbusWordOrder);

   public sealed record DeviceOperationMetadataDto(
       string Key,
       string DisplayName,
       string RequestType,
       string ResponseType,
       string DefaultOpcUaTarget,
       bool DefaultUseRequestAsInput,
       string DefaultTcpCommand,
       IReadOnlyList<ushort> DefaultModbusWriteSequence,
       IReadOnlyList<ushort> DefaultModbusWriteValues);
   ```
3. **设备诊断响应 (`GET /api/v1/devices/{deviceId}/diagnostics`)**：
   - 设备不存在返回 `404 NotFound`（`ProblemDetails`）；
   ```csharp
   public sealed record DeviceDiagnosticsResponse(
       string DeviceId,
       string Name,
       string DeviceType,
       string DeviceProfile,
       string Protocol,
       bool Enabled,
       string Criticality,
       bool HasActiveConfiguration,
       bool HasPendingDraft,
       string? ConfigurationSha256,
       string RuntimeState,
       DataQuality Quality,
       FreshnessState Freshness,
       long ConnectionEpoch,
       int QueueDepth,
       int SubscriberCount,
       long DroppedNotificationCount,
       DateTimeOffset? ConnectedSince,
       string? SanitizedLastError,
       DateTimeOffset CapturedAt,
       IReadOnlyList<DeviceDiagnosticPointDto> Points,
       IReadOnlyList<DeviceWriteAuditItemDto> RecentWriteAudits);

   public sealed record DeviceDiagnosticPointDto(
       string Key,
       string DisplayName,
       string AccessMode,
       string ValueType,
       string? CurrentValue,
       DataQuality Quality,
       FreshnessState Freshness,
       DateTimeOffset? SourceTimestamp,
       DateTimeOffset? ReceivedAt);

   public sealed record DeviceWriteAuditItemDto(
       string AuditId,
       string DeviceId,
       string LogicalKey,
       string OperationKind,
       string ValueSummary,
       string Protocol,
       string CommandId,
       string? User,
       DateTimeOffset RequestedAtUtc,
       DateTimeOffset CompletedAtUtc,
       int DurationMs,
       string ResultTransportStatus,
       string? ProtocolStatus);
   ```

---

## 5. 前端架构与表单规格 (Frontend Architecture)

1. **`useDeviceHealthStore` 独立投影与响应式时钟**：
   - 存储：`devices`、`summary`、`lastPolledAt`、`loading`、`error`、`isStale` (响应式 Ref)；
   - 轮询逻辑：采用 Single Flight 模式，成功拉取 `/api/v1/observability/runtime` 摘要更新 Store；绝不调用 `runtimeStore.replaceSnapshot()`；
   - 响应式过期：成功拉取后启动 `staleTimer = setTimeout(() => { isStale.value = true }, 15000)`；
   - 绑定 `SessionStore`：用户登录后启动，登出、锁屏或权限撤销时停止，取消在途请求并清理数据。
2. **`/devices` 与 `DeviceEditorDialog.vue`**：
   - 全局统计卡片基于服务端返回的 `Total` 计数，不依赖当前页条数；
   - 自定义类型允许显式选择 Profile；编辑现有 JSON 时保留未在 UI 展示的额外合法字段（如 `securityPolicyUri`、`wordOrder` 等）；无法无损编辑时明确提示；
   - 表单支持 OPC UA 地址自动同步、Modbus 完整支持 `Float64`、`WordOrder` 与必填 `WriteValues`；未签署点表提示生产 TBC 边界。
3. **`/observability` 与 `ObservabilityView.vue`**：
   - 消费 `useDeviceHealthStore().summary`，保留既有测试断言要素（`production.db`、`identity.db`、`model.serverEpoch`、`model.disabledReasons`、`model.realtimeDelivery.disabledReason`、`formatMiB`），移除内部版本展示。
4. **`/diagnostics` 与 `DiagnosticsView.vue`**：
   - 设备导航支持服务端搜索或分页遍历拉取设备树，绝不静默漏设备；
   - 递归 `setTimeout` 单请求在途轮询（2000ms），传递 `AbortController`；
   - 切换设备立即清空旧设备视图，终止并失效旧请求；请求失败明确标记旧值失效。

---

## 6. 全量自动化验收矩阵 (Acceptance Test Matrix)

| 验收分类 | 测试入口 / 命令 | 关键验证场景与断言 |
|---|---|---|
| **1. 迁移与升级** | `dotnet test backend/tests/Domec.DPS.Server.IntegrationTests/Domec.DPS.Server.IntegrationTests.csproj --filter "FullyQualifiedName~ObservabilityTests|FullyQualifiedName~SchemaMismatchTests"` | 1) 验证 `SchemaVersion == "0023"`；<br>2) 真实 `0022 -> 0023` 升级测试：已有同名设备/字典不被覆盖，不重置 Revision；<br>3) 预置 6 台设备初始为 `enabled = 0, active_revision = NULL`，不自动进入运行图；<br>4) 迁移失败事务回滚测试。 |
| **2. 门禁与现场确认** | `dotnet test backend/tests/Domec.DPS.Server.IntegrationTests/Domec.DPS.Server.IntegrationTests.csproj --filter "FullyQualifiedName~DeviceLedgerApiTests"` | 1) `Host = "TODO_SITE_CONFIRMATION"` 时保存(启用态)与激活被拒绝 (409)；<br>2) `Host = "127.0.0.1"` 但 `endpointUrl` 残留占位符被拒绝 (409)；<br>3) `Host` 与 `endpointUrl` 不一致被拒绝 (409)；<br>4) 生产环境无确认依据的 Modbus 激活被拒绝 (`SitePointTableNotConfirmed` / `BLOCKED_TBC`)；<br>5) 合法且一致的配置放行（版本递增）。 |
| **3. 四阶段激活协议确定性屏障与故障注入 (11 场景)** | `dotnet test backend/tests/Domec.DPS.Server.IntegrationTests/Domec.DPS.Server.IntegrationTests.csproj --filter "FullyQualifiedName~DeviceLedgerApiTests"` | **全部使用确定性屏障或故障注入验证（绝不只传入预先取消的 token）**：<br>1) **保存草稿**：当前运行配置与连接图完全不变；<br>2) **候选加载**：`LoadCandidateAsync` 确实读取新资产，其他设备保持已提交配置；<br>3) **编译与探测失败**：旧配置继续有效，未发布新运行图（`activation_phase` 清理为 `None`）；<br>4) **决策前在途取消**：候选沙箱资源释放，阶段标记清理为 `None`，旧配置保留；<br>5) **决策事务失败或结果不确定**：事务失败与读回确认路径正确，不误清理阶段记录；<br>6) **决策后在途取消**：调用方取消仅退出 HTTP 等待，后台 Host 继续完成发布与确认，不撤销决策；<br>7) **发布失败**：保留 `CommitDecided` 恢复记录，业务切换门禁不解除；<br>8) **发布后完成记录写入失败**：不误报成功，触发恢复后能够正确完成确认；<br>9) **真实进程终止并重启**：注入进程退出信号模拟崩溃，重启后严格按 `Prepared`（恢复旧配置）与 `CommitDecided`（恢复新配置并完成确认）分支恢复；恢复完成前受影响业务门禁持续生效；<br>10) **重复及并发激活**：排他性区间生效，防范交叉发布，严禁将其他激活结果当作本次成功；<br>11) **所有成功路径**：数据库 `active_revision`、`configuration_sha256` 与实际运行图完全一致。 |
| **4. 双重字典引用保护** | `dotnet test backend/tests/Domec.DPS.Server.IntegrationTests/Domec.DPS.Server.IntegrationTests.csproj --filter "FullyQualifiedName~DeviceLedgerApiTests"` | 1) 设备以自定义类型激活后，草稿修改为其他类型（未激活），删除旧类型被拦截 (`DictItemReferencedByDevice`)；<br>2) 新草稿激活后再次删除旧类型成功；<br>3) 草稿保存后若类型被停用，调用激活被拒绝 (`InvalidDeviceType`)；<br>4) 活动快照损坏时 fail-closed 拦截删除。 |
| **5. 存活与失鲜判定** | `dotnet test backend/tests/Domec.DPS.Server.IntegrationTests/Domec.DPS.Server.IntegrationTests.csproj --filter "FullyQualifiedName~ObservabilityTests"` | 1) **OPC UA 不变值保持 Fresh**：连接正常、KeepAlive 正常下，原始质量为 Good 的数值 30 秒不变，持续显示 `Ready` 且 `Good · Fresh`；<br>2) **扫描超时断言**：Modbus 超过容限未成功扫描，点位判定为 `Stale`，整机判定为 `Stale`（不伪造 Reconnecting）；<br>3) **连接断开断言**：底层连接断开，状态翻转为 `Reconnecting`，点位判定为 `Quality = Stale, Freshness = Stale`，整机判定为 `Quality = Bad, Freshness = Stale`；<br>4) **整机无损聚合**：单点出现 `Uncertain` 或 `Unknown` 时整机忠实呈现，不盲目兜底为 `Good`。 |
| **6. 前端 Store 与单请求轮询** | `npm --prefix frontend run test:unit` | 1) 快照请求在途时收到实时事件 101，游标不被回退；<br>2) 慢请求（耗时 3s > 轮询周期 2s）正常完成渲染，不产生请求堆叠与连续丢弃；<br>3) 切换设备立即清空旧设备视图并调用 abort 丢弃迟到响应；<br>4) 登出、锁屏、无权限时停止轮询并清空缓存；<br>5) 跨 `serverEpoch` 缓存立即失效；<br>6) **15秒过期测试**：最后一次成功后无新响应，推进时间 15 秒，`isStale` 自动变为 true，界面自动变为不可用。 |
| **7. 审计查询与稳定排序** | `dotnet test backend/tests/Domec.DPS.Server.IntegrationTests/Domec.DPS.Server.IntegrationTests.csproj --filter "FullyQualifiedName~DeviceLedgerApiTests"` | 1) 写入目标设备 65 条记录及干扰记录，断言仅返回目标设备记录；<br>2) 默认返回 20 条，传 50 返回 50 条，传 51 返回 400；<br>3) 相同时间戳记录严格按 `audit_id DESC` 稳定排序；<br>4) 设备不存在返回 404；脱敏剥离 IP/端口/凭证。 |
| **8. UI 与中文纪律** | `npm --prefix frontend run test:unit` | 1) 界面无任何内部 Version / Revision 数字暴露；<br>2) 所有新增错误码全中文化；<br>3) 双语 i18n 键名 100% 对称。 |

---

## 7. 契约同步与正式交付清单 (Sync & Release Checklist)

1. **[MODIFY] [`contracts/operation-gate-matrix.json`](file:///d:/Dev/Domec/DPS/contracts/operation-gate-matrix.json)**：
   - 在 `queryPolicies` 中新增 `DeviceProfileCatalog`（`GET /api/v1/devices/profiles`, `Device.Read`）与 `DeviceDiagnostics`（`GET /api/v1/devices/{deviceId}/diagnostics`, `Device.Debug`）。
2. **[MODIFY] [`contracts/traceability.json`](file:///d:/Dev/Domec/DPS/contracts/traceability.json)** 与 [`contracts/generated/openapi.json`](file:///d:/Dev/Domec/DPS/contracts/generated/openapi.json)：同步更新契约映射与 OpenAPI。
3. **[MODIFY] 前端契约与类型**：`query-access.ts`、`query-client.ts`、`api-types.ts`、`schemas.ts`、`domain.ts`。
4. **[MODIFY] 前端模拟器**：`create-simulator-services.ts` 预置 6 台设备台账与诊断模拟数据。
5. **正式 Canonical Evidence 交付**：
   - 在任务分支 `feat/device-master-data` 完成全部实现提交；
   - 保持工作区干净（clean testedCommit），运行全量 canonical verify：
     ```powershell
     powershell -NoProfile -File ./eng/evidence.ps1 -WorkItemId device-master-data -Profile Full
     ```
   - 生成 `docs/work-items/device-master-data/evidence.json`；
   - 提交纯粹的 Evidence Commit：`docs(devices): 记录 device-master-data 的验证证据`；
   - 推送分支并发起 Pull Request。
