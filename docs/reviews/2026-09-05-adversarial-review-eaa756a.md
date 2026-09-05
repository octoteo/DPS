# 对抗式审查报告：生产就绪加固变更（commit `eaa756a`）

| 项目 | 内容 |
| --- | --- |
| 审查对象 | `eaa756a` "生产就绪加固 WIP 收编（NotDispatched 派发语义 / IdentityAdmin / ACL allow-list）+ 检测测试适配" |
| 变更规模 | 26 文件，+651 / -199 |
| 审查方式 | 对抗式审查：三路并行源码深挖（派发边界 / ACL 安全 / Identity 契约），全部结论锚定 file:line，主线复核证据与治理文件 |
| 审查日期 | 2026-09-05 |
| 总体判定 | **REQUEST CHANGES** — CRITICAL 0 / HIGH 3 / MEDIUM 1 / LOW 8 |
| 关联规范 | WI-PRH-019 / WI-PRH-021 / WI-PRH-023、COM-ADR-041、`contracts/traceability.json` |

## 一页结论

本次加固的核心设计经对抗验证成立：派发边界的状态分类可证明、ACL 严格白名单不可被绕过、`User.Disable` 全要素在服务端落地。阻断项不在设计而在三个具体缺陷：确定性 `NotDispatched` 进入无界重试回路（H-1）、Production 报错指引走不通的恢复路径（H-2）、高风险命令缺少与风险匹配的 P0 测试（H-3）。

```mermaid
flowchart LR
    subgraph CHANGE["变更范围 eaa756a（26 文件）"]
        A["设备派发边界<br/>DeviceCommandNotDispatchedException<br/>DispatchEvidence 证据跟踪"]
        B["Windows ACL 加固<br/>严格 SID 白名单"]
        C["User.Disable 命令契约<br/>会话撤销与断连"]
        D["契约同步与前端<br/>openapi / api-types / UsersView"]
    end
    subgraph REVIEW["对抗式审查（三路并行源码深挖）"]
        R1["派发边界审查<br/>队列准入与异常分类追溯"]
        R2["ACL 安全审查<br/>安装与校验端到端走查"]
        R3["Identity 契约审查<br/>门禁链与测试覆盖核查"]
    end
    A --> R1
    B --> R2
    C --> R3
    D --> R3
    R1 --> V["判定 REQUEST CHANGES<br/>0 CRITICAL / 3 HIGH / 1 MEDIUM / 8 LOW"]
    R2 --> V
    R3 --> V
```

## 发现汇总

| 级别 | 编号 | 域 | 位置 | 问题摘要 |
| --- | --- | --- | --- | --- |
| HIGH | H-1 | 设备派发 | `SqlSugarProductionSideEffectStore.cs:230` | 确定性 `NotDispatched` 回置 `Pending` 无界重试，命令永久停在 `Executing` |
| HIGH | H-2 | ACL | `Program.cs:365` | Production fail-closed 报错指引的 Migrate 旁路在 Production 不可达 |
| HIGH | H-3 | Identity | `UserAdminCommandTests.cs` | P0 拒绝路径零覆盖，验证范围与高风险命令不匹配 |
| MEDIUM | M-1 | ACL | `DataRootAclValidator.cs:407` | `NTAccount.Translate` 未防护，本地化 Windows 启动前崩溃 |
| LOW | L-1～L-10 | 三域 | 见各节 | 见下文分域明细 |

## 域一：设备派发边界（WI-PRH-021 / COM-ADR-041）

### 派发结果分类逻辑

新语义的目标：只有"入队前的显式拒绝证据"可标记 `NotDispatched`；多步写回一旦已有任一前序物理派发，后续入队前失败必须整体归为 `DispatchedButUnknown` 并进入对账。实际决策流如下，经全链路追溯验证与规范文本一致。

```mermaid
flowchart TD
    S["DispatchAsync 受理副作用派发"] --> P{"payload JSON 可解析？"}
    P -- "否，JsonException" --> ND1["NotDispatched<br/>InvalidSideEffectPayload"]
    P -- "是" --> OP{"OperationKey 受支持？"}
    OP -- "否" --> ND2["NotDispatched<br/>UnsupportedOperationKey"]
    OP -- "是" --> IO["执行第 N 步设备 I/O<br/>经 WriteDeviceAsync / InvokeDeviceAsync 包装"]
    IO --> R{"I/O 结果？"}
    R -- "返回传输终态" --> OB["evidence.Observe<br/>状态非 Queued 即记物理派发证据"]
    OB --> T{"终态判定"}
    T -- "ProtocolSucceeded" --> MORE{"还有后续步骤？"}
    MORE -- "是" --> IO
    MORE -- "否" --> OK["Succeeded"]
    T -- "拒绝 / 失败 / 未知" --> FT["FromTransport<br/>按既有映射出终态结果"]
    R -- "DeviceCommandNotDispatchedException<br/>入队前确定性拒绝" --> EV{"已有前序物理派发证据？"}
    EV -- "否" --> ND3["NotDispatched<br/>ConfigurationError / Disconnected"]
    EV -- "是" --> DBU["DispatchedButUnknown<br/>进入对账，禁止自动重放"]
    R -- "DeviceQueueCapacityExceededException<br/>入队等待超时" --> EVQ{"已有前序证据？"}
    EVQ -- "否" --> ND4["NotDispatched<br/>DeviceQueueCapacityExceeded"]
    EVQ -- "是" --> DBU
    R -- "其他异常（执行期等）" --> ESC["逃逸至 Worker<br/>catch(Exception) 归为 DispatchedButUnknown"]
```

### H-1 缺陷：确定性失败进入无界重试回路

分类本身正确，问题在下游消费。outbox 状态机对 `NotDispatched` 一律回置 `Pending`，而确定性失败类别（无效 payload、未知绑定、不支持操作键）重试一万次仍是 `NotDispatched`，构成无界回路。

```mermaid
stateDiagram-v2
    [*] --> Pending: outbox 行入队
    Pending --> Dispatching: TryClaimPending（AttemptCount 递增且无上限）
    Dispatching --> Completed: Succeeded / DispatchedButUnknown 等终态
    Dispatching --> Pending: NotDispatched（store 回置 Pending）
    note right of Pending
        H-1 缺陷回路
        InvalidSideEffectPayload、UnsupportedOperationKey、
        未知绑定属永久性失败，仍被回置 Pending；
        claim、NotDispatched、Pending 无限循环；
        journal、inbox、audit 每个轮询周期各增一行；
        命令因 NotDispatched 不参与状态迁移，永久停在 Executing
    end note
```

证据链：

| 步骤 | 位置 | 事实 |
| --- | --- | --- |
| 1 | `DeviceIoSideEffectDispatcher.cs:48,154,314` | 确定性类别产出 `NotDispatched` 结果 |
| 2 | `DeviceSideEffectDispatchWorker.cs:55-61` | Worker 记录结果后仅 `DelayAsync` 继续轮询 |
| 3 | `SqlSugarProductionSideEffectStore.cs:230` | `NotDispatched` 使 outbox 行回置 `Pending` |
| 4 | `SqlSugarProductionSideEffectStore.cs:103` | `TryClaimPendingAsync` 无 `AttemptCount` 上限 |
| 5 | `ProductionCoordinator.cs:323` | `NotDispatched` 不参与命令状态迁移，命令停留 `Executing` |

违反 COM-ADR-040（重试必须有次数与总 Deadline 上限）。修复方向：对确定性 ProtocolCode（`InvalidSideEffectPayload`、`UnsupportedOperationKey`、`ConfigurationError` 类）转命令 `Failed` 终态，或为 `TryClaimPendingAsync` 增加尝试上限；瞬态类别（队列满、停止态）保留可重试。

### 域一其余发现

| 编号 | 位置 | 问题 | 建议 |
| --- | --- | --- | --- |
| L-1 | `DeviceIoSideEffectDispatcher.cs:31` | `DeviceId` 构造与空 `PayloadJson` 的入队前失败逃过类型化 catch，落为 `DispatchedButUnknown`（当前不可达） | 入口处校验并折叠为 `NotDispatched` |
| L-2 | `DeviceRuntime.cs:267,776` | 停止态异常携带 `FaultKind.Disconnected`，与执行期映射构成未来重构的误分类隐患 | 加防护注释或携带区分标记 |
| L-3 | `DeviceIoSideEffectDispatcher.cs:248` | 结果工厂用 `UtcNow`，Worker 用注入 `TimeProvider` | 统一时间源 |

### 已证伪的攻击面（设计成立证据）

| 攻击假设 | 结论 | 关键证据 |
| --- | --- | --- |
| `Queued` 状态被前序写入返回，导致误判 `NotDispatched` | 不可达 | 传输状态沿 `DeviceRuntime.ExecuteCommandAsync` 只会返回终态集合，生产代码无 `Queued` 出口 |
| 队列准入超时与实际入队竞态 | 不存在 | `DeviceCommandQueue.EnqueueAsync` 的超时转换严格先于 `TryWrite` |
| 去 sealed 后既有 catch 误吞新异常类型 | 无回归 | 全部 17 处 `catch(DeviceIoException)` 站点核查，新异常构造点均在队列准入之前 |
| 逃逸异常丢失派发记录 | 无损 | Worker `catch(Exception)` 归为 `DispatchedButUnknown` 并完整落库 |
| 证据跟踪被绕过 | 无绕过 | 域内设备 I/O 全部经两个证据包装器 |

## 域二：Windows ACL 加固（WI-PRH-019）

### 校验流程

新设计弃用 `Everyone` 写 Deny（其覆盖 Allow 导致 SQLite/WAL 无法写入），改为关闭继承加严格 SID 白名单，校验 fail-closed。流程与两个缺陷位置如下。

```mermaid
flowchart TD
    V["对 DataRoot 与 data-protection-keys 各执行"] --> A1{"继承已关闭<br/>AreAccessRulesProtected"}
    A1 -- "否" --> E1["违规 InheritanceEnabled"]
    A1 -- "是" --> A2{"服务账户 SID<br/>FullControl Allow"}
    A2 -- "缺失" --> E2["违规 ServiceAccountMissingFullControl<br/>L：身份解析为空时静默跳过"]
    A2 -- "存在" --> A3{"Administrators 与 SYSTEM<br/>FullControl Allow"}
    A3 -- "缺失" --> E3["违规 MissingFullControl"]
    A3 -- "存在" --> A4{"HasOnlyAllowedEntries<br/>每条规则：非继承 且 Allow 且 SID 在白名单"}
    A4 -- "存在继承 / Deny / 白名单外 SID" --> E4["违规 AllowListViolation"]
    A4 -- "全部通过" --> G{"汇总：有任何违规？"}
    E1 --> G
    E2 --> G
    E3 --> G
    E4 --> G
    G -- "是 且 Production" --> STOP["启动中止 fail-closed<br/>H-2：文案指引的 Migrate 旁路<br/>被 Program.cs 158-160 禁止"]
    G -- "是 且 非 Production" --> FIX["Maintenance 旁路可用"]
    G -- "否" --> GO["启动继续"]
    V -.-> W["M-1：内置组名 Translate 未防护<br/>本地化系统在出结论前抛 IdentityNotMappedException"]
```

### H-2 与 M-1

**H-2**：`Program.cs:365` 的新报错指导运维"设置 `DatabaseStartup:Mode=Migrate` 绕过修复"，但 `Program.cs:158-160` 强制 Production 仅允许 `ValidateOnly`，且该校验先于 ACL 校验执行。生产停机现场按提示操作必然二次启动失败。ACL 门本身仍是 fail-closed，缺陷仅在这一句文案；`DataRootAclValidator.cs:40-41` 的注释同样与实现矛盾，需一并修正。

**M-1**：`DataRootAclValidator.cs:407` 对内置组名的 `Translate` 无保护。本地化 Windows 上组名解析失败时抛 `IdentityNotMappedException`，服务器在任何环境都无法启动且无结构化诊断。安装脚本自身都为此写了预检（`Install-DpsAcl.ps1:268-276`），C# 校验器应改用 `WellKnownSidType.BuiltinAdministratorsSid` 等与区域无关的知名 SID。

### 域二其余发现

| 编号 | 位置 | 问题 | 建议 |
| --- | --- | --- | --- |
| L-4 | `DataRootAclValidator.cs:139` | 身份解析为空时静默跳过服务账户 FullControl 检查 | 将空身份记为违规，防御纵深 |
| L-5 | `DataRootAclValidator.cs:351` | 目录 Owner 读取但未校验 | 校验 Owner SID 在白名单内 |
| L-6 | `DataRootAclValidator.cs:368` | 必需 ACE 未要求 CI/OI 继承标志，手搓 ACL 可假 PASS | FullControl 检查附加继承标志 |
| L-7 | `Test-DpsAcl.ps1:300` | DPK 继承违规类别未镜像 C# 的独立类别；两个死函数遗留 | 补镜像、删死代码 |
| L-8 | `Install-DpsAcl.ps1:140` | 死函数 `Set-DirectoryAcl` 会重新开启继承，属危险遗留 | 删除 |
| L-9 | `Program.cs:232` | 锁文件先于 ACL 校验打开，`UnauthorizedAccessException` 未翻译 | 顺序或异常翻译择一处理 |

### 已证伪的攻击面

| 攻击假设 | 结论 |
| --- | --- |
| 非继承的 `BUILTIN\Users` FullControl 可通过校验 | 被拒：SID 不在白名单，`HasOnlyAllowedEntries` 命中即违规 |
| 安装脚本产出的 ACL 无法通过校验器 | green path 端到端走查通过：三条 Allow、继承关闭、SID 与进程身份对齐 |
| 仓库残留依赖 Everyone Deny 的逻辑 | 无残留，契约测试已断言新设计 |
| 安装脚本在 PS 5.1 StrictMode 下崩溃 | `Set-StrictDirectoryAcl` 定义先于调用、空集合已包裹，无 StrictMode 隐患 |

## 域三：User.Disable 命令契约（WI-PRH-023）

### 命令时序与门禁链

全部 WI-PRH-023 要素在服务端落地且位置正确：自禁用双层拦截、高风险重认证门、原因门、目标态门、单向禁用、全量撤会话、提交后断连。HTTP 202 仅表示已受理，前端对账到终态才显示成功，符合架构不变量第 2 条。

```mermaid
sequenceDiagram
    participant U as HMI 用户管理视图
    participant CC as 前端 CommandClient 门禁
    participant EP as CommandEndpoints
    participant GW as 服务端门禁链
    participant SW as ProductionCoordinator 单写者
    participant EX as UserDisableCommandExecutor
    participant DB as identity.db
    participant HUB as RuntimeHub 连接

    U->>CC: 打开禁用对话框，录入原因并完成重认证
    CC->>CC: Prepare 校验 User.Manage、Live 投影、目标态证据
    CC->>EP: 提交 User.Disable 命令
    EP->>GW: 权限策略、近期重认证、原因非空、目标态证据
    GW-->>EP: 任一门禁失败即 403、400、409，命令不被受理
    EP->>SW: 受理入队，HTTP 202 仅表示已受理
    SW->>EX: 排队执行
    EX->>EX: 自禁用检查，失败则 409 SelfDisableNotAllowed
    EX->>DB: 单向 IsDisabled 置真，同事务撤销全部未吊销会话（含已过期）
    EX->>HUB: 提交后 AbortSession 中断目标用户连接
    SW-->>EP: 命令终态落库
    U->>EP: 对账轮询命令状态
    EP-->>U: 仅 Completed 显示成功，否则展示 failureCode 与 Detail
```

### H-3 测试覆盖缺口

`UserAdminCommandTests.cs` 仅含 2 个用例（重认证缺失 403、正常禁用成功）。以下 fail-closed 路径均无测试锁定，属 P0 级缺口。

| 缺失用例 | 对应行为 | 行为位置 |
| --- | --- | --- |
| 无 `User.Manage` 声明的调用者 | 403 PermissionDenied | `CommandEndpoints.cs:80-96` |
| 缺失或空白原因 | 400 CommandReasonRequired | `CommandGatePolicy.cs:178-186` |
| 对已禁用用户重复禁用 | 409 UserAlreadyDisabled（单向语义） | `UserDisableGateEvidenceProvider.cs:52-55` |
| 撤销含已过期会话（本次变更的准确行为） | 过期会话行 `RevokedAt` 被置值 | `IdentityAdminCommandExecutors.cs:64-68` |
| 提交后断连效果 | 目标用户 SignalR 连接被中止 | `IdentityAdminCommandExecutors.cs:78-81` |

### 域三其余发现

| 编号 | 位置 | 问题 | 建议 |
| --- | --- | --- | --- |
| L-10 | `IdentityAdminCommandExecutors.cs:59` | 注释声称的人工重试收敛在设计下不可达，实际靠原子事务、验证器与 Reaper 收敛 | 修正注释 |
| L-11 | `IdentityAdminCommandExecutors.cs:64` | 撤销已过期会话使审计无法区分自然过期与管理撤销 | 审计需区分则跳过过期行或加标记 |

### 已证伪的攻击面

| 攻击假设 | 结论 |
| --- | --- |
| 门禁仅存在于 UI | 服务端三层：Prepare 门禁、CommandClient、端点策略与目标态证据 |
| 被撤销会话仍可认证 | 验证路径按 `RevokedAt` 与用户禁用双重拒绝，Reaper 每 15 秒兜底断连 |
| 契约文件被手工编辑导致漂移 | `openapi.json` 与 `api-types.ts` 为生成器输出，schema 位置与命名一致 |
| 测试工厂 `UseSetting` 掩盖生产启动缺陷 | 值与生产引导导出的绝对路径一致，未改变环境门禁语义 |
| traceability 引用了不存在的文件 | `UserDisableGateEvidenceProvider.cs` 真实存在于磁盘 |

## 交付状态与文档门禁

审查期间变更被收编为提交 `eaa756a`，并在 clean 工作区重跑 canonical verify。此前 `evidence.json` 记录的 backend FAIL 为 `Server.IntegrationTests` 测试宿主中止（trx 内 120 个结果、0 个断言失败），已由本提交的测试适配修复；当前唯一红项是 documents lane。

```mermaid
flowchart LR
    A["实现提交 eaa756a"] --> B["clean 工作区 canonical verify"]
    B --> L1["bootstrap：PASS"]
    B --> L2["backend Full：PASS<br/>宿主中止已修复"]
    B --> L3["frontend Full：PASS"]
    B --> L4["check-docs：FAIL 共 9 项"]
    L4 --> X["阻断 Evidence 提交<br/>evidence.json 保持未暂存"]
    L1 --> N["documents 转绿后执行<br/>独立 Evidence commit"]
    L2 --> N
    L3 --> N
```

9 项文档错误：

| 位置 | 错误 |
| --- | --- |
| `docs/architecture/device-communication.md:243` | 本次新增的 COM-ADR-041 段落 268 字符，超出 240 上限，需拆段 |
| `AGENTS.md`、`CLAUDE.md` | 含被检查器禁止的退役基础设施引用（代理索引指令块） |
| `.claude/skills/` 下 6 个文件 | 同类退役基础设施引用 |

裁决建议：保留代理索引工作流则需在检查器加白名单并完成准入评审；否则移除 `AGENTS.md`、`CLAUDE.md` 中的指令块与 `.claude/skills` 目录。两者取其一，不能维持"一边强制使用、一边禁止引用"的矛盾状态。

## 修复路线

```mermaid
flowchart TD
    S1["1 修复 H-1<br/>确定性 NotDispatched 设终止归宿"] --> S2["2 修复 H-2 报错文案<br/>并以 WellKnownSidType 落实 M-1"]
    S2 --> S3["3 补齐 H-3 的五个 P0 拒绝路径用例"]
    S3 --> S4["4 拆分第 243 行段落<br/>并裁决索引指令块去留"]
    S4 --> S5["5 clean 提交重跑 canonical verify"]
    S5 --> S6["6 独立 Evidence commit 引用 testedCommit"]
```

| 顺序 | 事项 | 优先级 | 完成判据 |
| --- | --- | --- | --- |
| 1 | H-1：确定性类别转命令 `Failed` 或加尝试上限 | P0 | 永久性失败类别不再回置 `Pending`，命令有终态 |
| 2 | H-2 文案 + M-1 知名 SID | P0 | Production 报错可执行；本地化系统给出结构化违规 |
| 3 | H-3 五个 P0 用例 | P0 | 上表缺口全部有测试锁定 |
| 4 | LOW 各项 | P2 | 择机随同工作项处理 |
| 5 | 文档门禁 9 项清零 | P0 | `check-docs` 通过，canonical verify 全绿 |
| 6 | Evidence commit | P0 | `testedCommit` 指向修复后提交，状态 PASS |

## 附录：审查覆盖清单

| 域 | 已核查项 |
| --- | --- |
| 设备派发 | 传输状态枚举与全部产出点、队列准入实现、异常构造点全量分类（4 类转换 + 其余保留基类）、`catch(DeviceIoException)` 全部 17 处、Worker 与恢复服务的上游归类、结果工厂字段一致性、4 个新测试与 Stub 时序保真度 |
| ACL | 校验器全文、安装与测试脚本全文、StrictMode 隐患、安装到校验 green path 逐规则走查、Everyone Deny 残留依赖全库搜索、契约测试断言 |
| Identity | 执行器与门禁目录全文、会话验证与 Reaper 链路、202 语义与同类命令对比、契约三处同步、测试工厂配置优先级、前端门禁与对账语义、新测试文件覆盖矩阵 |
| 治理 | canonical verify 日志与 trx 结果、`evidence.json` 状态流转、文档检查器规则全文、提交时序核查 |
