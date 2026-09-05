---
documentId: DPS-WI-PRODUCTION-READINESS-HARDENING
title: 正式交付阻断项硬化
version: 1.0.0
status: InProgress
canonical: false
---

# 正式交付阻断项硬化

## 目标与边界

本 Work Item 修复代码审查中可以由工程闭环的正式交付阻断项；不伪造或替代现场事实、HIL、FAT、SAT 与 72h 长稳证据。

```mermaid
flowchart LR
    Session[dps_session_id 会话事实] --> Command[Command Contract]
    Command --> Lease[ControlLease TerminalTrust]
    Device[设备副作用] --> Outcome[可区分派发结果]
    Contract[Schema / OpenAPI] --> Gate[Fail-closed Release Gate]
    Gate --> Package[可追溯 Production Package]
```

## 决策

| 领域 | 当前缺陷 | 修复约束 |
|---|---|---|
| TerminalTrust | HTTP TraceIdentifier 被误作 TerminalId | CorrelationId 与 Server-issued Session TerminalId 分离；TerminalId 随 Command 持久化 |
| SideEffect | 未派发/拒绝/失败统一写成 DispatchedButUnknown | 按 Contract 区分 NotDispatched、DispatchedButUnknown、ProtocolRejected、RemoteRejected、RemoteFailed、Succeeded |
| Protocol | 空字符串 Trigger 对无参 OPC UA Method 生成伪参数 | Binding 明确决定 Method 参数；协议切换测试必须通过 |
| Device activation | Modbus 缺 unitId 时猜测 1 | 未配置现场值时 fail-closed，不生成生产默认值 |
| Production boundary | Simulator 类型进入 Server Release assembly | Production publish/build 输出不得包含 Simulator 装配代码 |
| Contract gate | `[MISSING]` 不计入 drift | 缺失 path/type/field 与 drift 同样失败 |
| Release integrity | 脏工作树、非自动漏洞扫描、UNKNOWN license 可通过 | ProductionCandidate 必须 clean、绑定 commit，并对未执行扫描 fail-closed |
| Fault test | FT-006 Skipped 被聚合成 Pass | Skipped 不得转译为 Pass；设备超时必须真实经过 Device I/O |
| Capability completeness | `draft`/`PlannedDisabled` 与缺失 upgrade/rollback 仍可形成 PASS | Production Release 必须在 TBC 前先阻断未冻结或未实现的声明能力；FT-008 不得用 initialize 中断代替升级回滚 |
| Secrets | 本地固定管理员密码触发 secret gate | 密码必须由调用方显式或随机提供，不保留固定 fallback |
| Windows ACL | 验证脚本仍检查旧库名 `dps.db` | 目标机 ACL Gate 必须检查 canonical `production.db` 与 `identity.db` |
| Manual Backup | 仅有底层 Generator 与依赖外部 sqlite3 的演练脚本 | Updater 提供排他锁、双库 `VACUUM INTO`、integrity、Manifest、不覆盖输出与独立 `verify-backup` 的离线命令 |
| Offline Restore | 脚本直接覆盖双库，进程中断时 Server 可打开半恢复状态 | Restore 前自动备份；Journal 未清除时 Runtime fail-closed；异常自动回滚，硬中断由 `recover-restore` 收敛 |
| Restore readiness | PLC/设备对账为 Warning 时仍计算 `OperationalReady=true` | 软件完整性只允许 `ServiceReady=true`；任何待对账 Warning 都保持 `OperationalReady=false` |
| Upgrade package trust | SHA256 Manifest 未被受信签名锚定，且缺少 ProductId/来源版本兼容校验 | PE Authenticode 后生成最终 Manifest；用外置固定证书验证 detached CMS；Updater fail-closed 校验包身份与兼容性 |
| Program upgrade transaction | 无真实程序目录切换、Migration rollback 或 Upgrade crash recovery | 外部 Updater + DataRoot/InstallRoot 双锁；排空检查；pre-upgrade backup；durable Journal；程序/双库/配置协调回滚 |
| Reconnect failure accounting | backoff 期间重复暴露同一失败，可能耗尽重试预算并要求第二次人工授权 | 每个物理连接尝试只通知一次失败；新 Acquire 等待下一次尝试；logical lease 在每轮会话结束时释放 |
| Capability inventory accuracy | `/system/roles` 已有受权读取 API 与真实 Projection，却仍标记 PlaceholderDisabled | Route 标记为 ReadProjection；角色权限写入 `Role.SavePermissions` 继续独立保持 PlannedDisabled |
| Canonical Command inventory | 后续工作项新增了批次、托盘与恢复 canonical Command，但早期原型别名仍作为 PlannedDisabled 重复存在 | 只保留已实现且由 PRD/Work Item 定义的 `Batch.Create/Start/Complete`、`Pallet.StartCycle/RequestClear/ConfirmCleared`、`Recovery.ResolveTask`；删除从未成为 wire Contract 的旧别名 |
| Windows ACL effective access | `Everyone Deny` 会覆盖 Service Account/SYSTEM Allow，导致 SQLite/WAL 无法写入 | DataRoot 与 Data Protection Keys 关闭继承，仅保留 Service Account、Administrators、SYSTEM Allow；验证按 SID 检查严格 allow-list |
| Upgrade commit ordering | Journal 在最终 receipt/audit 前删除会丢失 startup fail-closed 标记 | 程序、数据、receipt/audit 全部耐久化后才删除 Journal；失败/恢复路径同样先记录终态审计 |
| Device dispatch boundary | Dispatch Journal 已提交后的所有本地异常被统一归类为已派发但结果未知 | 显式建模入队前拒绝证据；无前序物理派发时为 NotDispatched，多步写回已有前序写入时仍为 DispatchedButUnknown |
| User disable | 用户投影显示禁用动作，但无可执行 Contract，不能满足 SEC-013 | `User.Disable` 经 User.Manage、近期再认证、原因与目标状态门禁；identity transaction 单向禁用并撤销全部 Session，提交后中断目标 SignalR 连接 |

## Migration 与兼容策略

- `production.db` 追加 Migration `0016`：`command_records.terminal_id TEXT NULL`。
- 旧 Command 的 TerminalId 为 `NULL`；非 TerminalTrust Command 兼容该值。
- ControlLease/RemoteControl Command 在没有 Server-issued TerminalId 时 fail-closed 为 `TerminalTrustRejected`。
- 不改写既有 Migration checksum，不复制活动 WAL。

## 验收矩阵

| ID | 验收条件 | Evidence |
|---|---|---|
| WI-PRH-001 | Acquire/Heartbeat/Release 跨 HTTP 请求使用同一 Session TerminalId | Server Integration Test |
| WI-PRH-002 | 同一用户另一 Session 不能续约或释放原 Lease | Server Integration Test |
| WI-PRH-003 | SideEffect 六类结果可区分且无派发失败不进入 Unknown | Runtime Test |
| WI-PRH-004 | CustomTcp→OPC UA Trigger 协议切换测试通过 | Communication Integration Test |
| WI-PRH-005 | 未配置 Modbus unitId 时激活或连接失败 | Communication/Server Test |
| WI-PRH-006 | Production binary/package 不含 Simulator | Architecture/Package Test |
| WI-PRH-007 | OpenAPI `[MISSING]`、无自动漏洞扫描、脏工作树均阻断 | Gate Test |
| WI-PRH-008 | FT-006 的 Skipped/未经过 Device I/O 不能汇总为 Pass | System Test |
| WI-PRH-009 | canonical Full 在 clean implementation commit 上通过 | `eng/evidence.ps1` |
| WI-PRH-010 | `draft`、`PlaceholderDisabled`、`PlannedDisabled` 或缺失真实 upgrade/rollback 时 Production Release 失败 | Release/System Gate Test |
| WI-PRH-011 | ACL 验证检查 `production.db`；离线 Manual Backup 生成可验证双库快照且锁冲突/已有输出 fail-closed | Contract/Updater Integration Test |
| WI-PRH-012 | 离线 Restore 同时替换双库与配置；保留 pre-restore backup；Journal 阻断 Runtime；`recover-restore` 可从中断收敛 | Updater/Server Integration Test |
| WI-PRH-013 | Restore 软件校验通过但 PLC/设备对账未完成时，`ServiceReady=true` 且 `OperationalReady=false` | Persistence/Updater Test |
| WI-PRH-014 | 错签、重写 Manifest、Hash 篡改、错误 ProductId、来源版本不兼容或包内自带 Trust Anchor 均被拒绝 | Updater/Contract Test |
| WI-PRH-015 | upgrade/rollback 双向演练通过；活动 Runtime work 先阻断；upgrade/rollback durable switch 后硬杀均可恢复程序、双库、配置与 receipt | Updater Integration / FT-008 |
| WI-PRH-016 | 一次物理建连失败不因 backoff 被同一 Logical Device 重复计数；授权重试无需二次人工授权 | Communication Runtime Test / Backend Full |
| WI-PRH-017 | `/system/roles` Route 与已实现的 SystemRoles Query 一致为 ReadProjection，且不误放行未实现的 Role.SavePermissions | Frontend/Contract Test / Production Capability Gate |
| WI-PRH-018 | Gate Matrix 与 frontend 不再把批次、托盘、恢复的早期原型别名计作另一套待实现能力；canonical Command 仍由 Server Catalog 精确校验 | Frontend/Contract Test / Traceability Review |
| WI-PRH-019 | Windows ACL 无 Everyone Deny 覆盖服务账户；DataRoot/DP Keys 关闭继承且只包含三个授权 SID | PowerShell Parser / Deployment ACL Test |
| WI-PRH-020 | Upgrade/Rollback 只在最终 receipt/audit 耐久化后清除 Journal，中断时继续阻断 Server startup | Updater Integration / FT-008 |
| WI-PRH-021 | 无效 payload、未知绑定、停止态与首个 I/O 队列满是 NotDispatched；多步写回已有前序写入则为 DispatchedButUnknown | Runtime Test |
| WI-PRH-022 | 本地产线模拟脚本每次只启动一个 Server 进程 | PowerShell Parser / Local Simulation Smoke Test |
| WI-PRH-023 | `User.Disable` 禁止自禁用，高风险门禁后禁用目标并撤销全部旧 Session；HMI 不伪装新增/编辑/重置密码能力 | Server Integration / OpenAPI / Frontend Component Test |

## Release 限制

即使本 Work Item 软件验证完成，只要 `contracts/tbc-register.json` 仍有 `BlocksProduction` 项，Release 必须保持 `BLOCKED_TBC`。不得宣称 Production Ready。

当前自动许可证清单确认 `Oscar.Data.SqlClient 4.0.4` 是发布 Runtime 的传递依赖，但其 NuGet metadata 未声明 license。该外部事实登记为 `ENV-SUPPLY-CHAIN-001`；不得以推测 license 或忽略 UNKNOWN 的方式绕过。
