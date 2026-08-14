# Route / Query / Command Operation Gate Matrix

> 状态：Draft Implemented；Contract Freeze 仍取决于 PRD/SAD 批准和 SITE-001～016 签署。机器可校验的 Authoring Artifact 为 `contracts/operation-gate-matrix.json`。

## 1. 固定门禁顺序

```text
Authentication
→ Permission
→ Recent Reauthentication（High Risk）
→ Reason
→ OperatingMode
→ RuntimeState
→ ServiceReady
→ OperationalReady
→ Device Quality / Freshness
→ Target State / Interlock
→ ExpectedVersion
→ CommandId Idempotency
→ Audit Intent
→ Runtime Execution
```

- Vue Route、菜单和 `disabledReason` 只是 UX 投影；Server 每次 Query/Command 重新授权。
- `PlannedDisabled` 不是可执行占位实现。Query Client 和 Command Client 均在发网络请求前 fail-closed。
- 当前 `Active` Command 为 `System.Ping` 与 `Material.Save`；其余业务动作没有 Server Executor 前不得伪装为可用。
- `Bad`、`Unknown`、`Stale`、序列缺口、Release mismatch 或证据缺失时，危险动作保持阻断。
- `Device.StopJog` 采用 Safety Stop profile：不要求 Recent Reauthentication、Reason、OperationalReady 或 Live Projection；但仍必须由 Server、设备 Watchdog 和 PLC 安全逻辑保证停止优先。本条当前仍为 `PlannedDisabled`。

## 2. Route Gate

完整 28 条 Route 见机器矩阵。关键的原子权限决策如下：

| Route | Permission | OperationalReady=false | 当前实现 |
| --- | --- | --- | --- |
| `/overview`、`/layout` | `Production.Read` | 可访问 | Read Projection |
| `/materials` | `Material.Read` | 可访问 | Versioned Material Read/Command Projection |
| `/recipes` | `Recipe.Read` | 可访问 | Read Projection；Server Query 尚未激活 |
| `/pallets` | `Pallet.Read` | 可访问 | Read Projection / Contract Pending |
| `/batches` | `Batch.Read` | 可访问 | PlaceholderDisabled |
| `/reports` | `Report.Read` | 可访问 | Read Projection |
| `/audit` | `Audit.Read` | 可访问 | Command Audit Read Projection |
| `/devices` | `Device.Read` | 可访问 | Read Projection |
| `/manual` | `Device.Control` | 不可执行 | PlaceholderDisabled |
| `/diagnostics` | `Device.Debug` | 可访问 | Read Projection |
| `/system/system-info` | `System.Read` | 可访问 | Read Projection |
| `/system/capabilities`、`/system/backups`、`/system/upgrade` | `System.Read` | 可访问 | 页面可读，Action 另行授权 |
| `/system/recovery` | `Recovery.Resolve` | 可访问 | PlaceholderDisabled |

`Batch.Read`、`Report.Read` 与 `System.Read` 不再错误复用 `Production.Read` 或 `Device.Read`。页面读取权限与页面内写动作权限分离，例如 Capability 页面使用 `System.Read`，激活动作仍要求 `Capability.Activate`。

## 3. Query Gate

| QueryType | HTTP | Permission | 状态 | 规则 |
| --- | --- | --- | --- | --- |
| `Bootstrap` | `GET /api/v1/bootstrap` | Optional Session | Active | 匿名响应不得泄露内部诊断细节 |
| `RuntimeSnapshot` | `GET /api/v1/runtime/snapshot` | `Production.Read` | Active | OperationalReady=false 时仍可读 |
| `CommandStatus` | `GET /api/v1/commands/{commandId}` | Owner 或该 Command Permission | Active | Locked/首次改密 Session 禁止对账 |
| `CommandAuditHistory` | `GET /api/v1/audit/commands` | `Audit.Read` | Active | Server Pagination；列表排除 Payload 与原始 FailureDetail；OperationalReady=false 仍可读 |
| `RuntimeObservability` | `GET /api/v1/observability/runtime` | `Device.Read` | Active | Runtime/Delivery/DB/Process 只读诊断；排除路径、连接串、NodeId 与原始帧；OperationalReady=false 仍可读 |
| `MaterialList` | `GET /api/v1/materials` | `Material.Read` | Active | Server pagination；kind/status/search filter；OperationalReady=false 仍可读 |
| `RecipeList` | `GET /api/v1/recipes` | `Recipe.Read` | PlannedDisabled | Server endpoint 未实现，不发送请求 |

历史/大表 Query 激活时必须使用 Server Pagination；不得塞入 Runtime Snapshot。

## 4. Command Gate Profiles

| Profile | 代表 Command | 核心 Gate |
| --- | --- | --- |
| `StandardDiagnostic` | `System.Ping` | `System.Read`、Live、ServiceReady；不要求 OperationalReady |
| `StandardOperational` | Production Start/Pause | Permission、Live、Automatic、Ready、Operational、Target State |
| `ElevatedOperational` / `StatefulOperator` | Mode/Stop、Pallet/Batch | Reason、Mode/State、Operational、State Gate；版本化对象要求 ExpectedVersion |
| `ElevatedEngineering*` | Material/Recipe Draft、Connection Test、Backup Create | 工程 Mode/State、ServiceReady；Reason/ExpectedVersion 按动作启用 |
| `HighRiskEngineering` | Recipe Publish、Calibration Save、Capability Activate | Permission、Recent Reauth、Reason、ExpectedVersion、Manual、State Evidence |
| `HighRiskDevice` | StartJog、Home/Park、Controlled Write | High Risk 全门禁 + Good/Fresh + Target State/Interlock |
| `HighRiskMaintenance` | Restore、Upgrade、Rollback | Recent Reauth、Reason、ExpectedVersion、Manual/Maintenance、队列/包/回滚点证据 |
| `HighRiskRecovery` | Recovery Resolve | Recent Reauth、Reason、ExpectedVersion、Recovery State、本地/PLC 双侧证据 |
| `HighRiskAdmin` | User/Role/System 写操作 | Recent Reauth、Reason、Version（适用时）、Audit；不依赖 OperationalReady |
| `AlarmAction` | Alarm Acknowledge | Alarm Permission、Reason、活动状态证据 |
| `SafetyStop` | StopJog | 停止优先；不以 Reauth/Reason/OperationalReady 阻断 Stop 请求 |

Command 的完整 Permission、Risk、Mode、RuntimeState 和 Gate flags 见机器矩阵。High Risk profile 必须同时声明 `requiresRecentReauthentication=true` 与 `requiresReason=true`，并由 Contract Test 强制。

`Material.Save` 使用条件版本规则：Create 必须省略 `expectedVersion`；Update 必须携带当前 Server Version。Server 在接收前执行 payload、Code 唯一性和 Version preflight，并在 Executor 写入时再次执行数据库 CAS。Packaging Capability 未激活前，`EnabledForPalletizing=true` 明确 fail-closed。

## Capability Implementation Evidence (2026-08-13)

- Active Commands: `System.Ping`, `Material.Save`, `Capability.SaveDraft`, `Capability.Activate`.
- Active Query: `CapabilityOverview` at `GET /api/v1/system/capabilities`, authorized by `System.Read` and available while `OperationalReady=false`.
- `Capability.SaveDraft` requires `System.Configure`, Reason, target evidence and conditional Version semantics. Operational Profile must use the same `DimensionPolicy` and remain inside the Active Mechanical Envelope.
- `Capability.Activate` requires `Capability.Activate`, Recent Reauthentication, Reason, ExpectedVersion, Manual mode, an allowed RuntimeState, and no other Active Command. Acceptance and Executor execution both recheck authoritative evidence.
- SQLite migration `0005` provides Draft/Active/Superseded persistence, one Active profile per Scope, revision uniqueness and atomic supersede/activate.
- `Material.Save` enables palletizing only after Gate and Executor both validate Packaging dimensions against the current Active Operational Profile.
- CAP-006/CAP-007 remain pending until Recipe and ProductionPallet slices exist. The Query explicitly returns `recipeEligibilityIntegrationAvailable=false`; a zero count is not presented as completed revalidation.
- SITE-007 remains unsigned. No RC3 candidate dimensions are stored as production or Simulator defaults; Server OperatingMode is still `Unknown`, so real activation remains fail-closed.

## 5. Activation Gate

任一 `PlannedDisabled` Query/Command 变更为 `Active` 前必须同时具备：

1. C# public Contract、Server endpoint/Executor 与 Application gate；
2. 对应 Domain/Persistence/Device 语义，以及 Quality/Freshness/Interlock/ExpectedVersion 证据；
3. Vue Projection、Confirm/Reason/Reauthentication UX 与完整 Command lifecycle；
4. Direct API permission bypass、mode/state、idempotency、failure/Unknown 和 reconnect/reconcile 测试；
5. OpenAPI/Schema、ContractVersion、需求追踪矩阵与兼容策略同步；
6. 涉及现场点位、机械范围和互锁时，SITE Contract 已签署，不得用 RC3 演示值替代。
