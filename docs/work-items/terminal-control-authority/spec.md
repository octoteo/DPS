---
documentId: DPS-WI-TERMINAL-CONTROL-AUTHORITY
title: 终端控制权运行时（TerminalTrust、RemoteControlPolicy 与 ControlLease）
version: 1.0.0
status: InProgress
canonical: false
---

# 终端控制权运行时（TerminalTrust、RemoteControlPolicy 与 ControlLease）

## 目标领域图

```mermaid
flowchart LR
    登录[登录成功] --> 会话[Session 即 Server 签发\nTerminalId 登记]
    会话 --> 申请[ControlLease.Acquire\n+ reason]
    策略[RemoteControlPolicy\nEnabled/Disabled] -->|Enabled 才可授予| 申请
    申请 -->|空闲| Held[Lease Held\n单一 Owner]
    申请 -->|已 Held| 拒绝[明确拒绝]
    Held --> 心跳[ControlLease.Heartbeat\nDead-man 续约]
    心跳 -->|超时| 过期[Lease Expired\nOwner 命令被拒]
    Held --> 释放[ControlLease.Release]
    超级[授权管理员] -->|ForceTakeover\n先阻断旧 Owner| 接管[旧 Owner 命令被拒\n新 Lease 授予]
```

| 中文概念 | Code / Contract | 不变量 |
|---|---|---|
| 终端信任 | Session 级 TerminalId（Server 签发） | Server 端登记；客户端 payload 自报 TerminalId 一律拒绝（SEC-017） |
| 控制租约 | `ControlLease` | 同一目标同一时刻至多一个 Owner（MTHMI-004） |
| Dead-man | 心跳超时惰性判定 | 超时未续约 → Lease 过期，Owner 命令被拒 |
| 远程控制策略 | `RemoteControlPolicy` Enabled/Disabled | Disabled 时一切新 Acquire 被拒（MTHMI-007） |
| 强制接管 | `ControlLease.ForceTakeover` | 先阻断旧 Owner 新命令，再授予新 Lease（MTHMI-009） |
| 审计 | 控制权全事件入 Audit | Acquire/Release/过期/接管/策略变更均可追溯（MTHMI-010） |

## 范围

- 新增 `ControlLease` Domain 聚合：`Held → Released / Expired / TakenOver`；Owner 为 Server 已认证用户 + 其会话终端；`LastHeartbeatAt` 记录 Dead-man 时点；过期由读时惰性判定（`LastHeartbeatAt + HeartbeatTimeout <= now`），无定时器漂移。
- **TerminalId 权威来源**：HTTP 命令端点从认证会话 claim（`dps_session_id`，identity.db 持久化登记）提取，注入服务端权威字段；客户端 payload 中的 TerminalId 字段若与服务端不一致或存在伪造即拒绝——满足 SEC-017/MTHMI-003（无有效会话即 401/403）。
- 新增 5 个 Command（全部经既有 Single Writer 管道与门禁）：
  - `ControlLease.Acquire`（High + reason）：`RemoteControlPolicy.Enabled` 且目标无有效 Lease 时授予；
  - `ControlLease.Heartbeat`：仅 Owner 可续约，刷新 Dead-man 时点；
  - `ControlLease.Release`：仅 Owner 可释放；
  - `ControlLease.ForceTakeover`（High + reason + 最近重认证）：先阻断旧 Owner（旧 Owner 后续 Acquire/Heartbeat/控制命令被拒），再授予新 Lease；
  - `RemoteControl.SetEnabled`（High + reason + 最近重认证）：全局开关，Disabled 时新 Acquire 被拒，已 Held 的 Lease 保持至自然到期或 Release。
- 新增 `control_leases` 与 `remote_control_policy` 持久化（Migration `0014`，`0013` 后追加）；租约与策略状态进 production.db（identity.db 仅承载 Identity 与 Session 级 TerminalId 登记——跨层不变量 9）。
- Dead-man 超时阈值由工程配置提供（`ControlLease:HeartbeatTimeoutSeconds`），不硬编码生产数值（NFR-RC-002 留待 HIL 冻结）。
- 新增 Query `/api/v1/control-lease`（当前 Lease/Owner/过期时刻/策略）与 Realtime `ControlLeaseChanged`、`RemoteControlPolicyChanged` 事件（MTHMI-011/NFR-RC-001 的 Server 版本化投影基础，HMI 呈现归 R10）。
- Lease 校验作为目标证据接入门禁 evidence 管道：Owner 不匹配或 Lease 过期时目标证据不满足（为 R10/R11 的设备控制命令挂接预留）。

## 非目标

- 持续动作（Jog 等）的设备副作用与安全收敛由设备 Runtime 与安全边界承担；R9 只管控制权状态机。
- HMI 呈现（ControlOwner/Lease 状态显示）归 R10。
- HIL 测量与 MaxAge/Timeout/PLC Watchdog 冻结属 `ENV-HIL-001`/`SITE-003`。
- 不把 Simulator Evidence 描述为 HIL、FAT、SAT、72h 或 Production Ready。

## 状态机

```mermaid
stateDiagram-v2
    state ControlLease {
        [*] --> Held: Acquire（Enabled + 无有效 Lease）
        Held --> Held: Heartbeat（仅 Owner）
        Held --> Released: Release（仅 Owner）
        Held --> Expired: 心跳超时（惰性判定）
        Held --> TakenOver: ForceTakeover（先阻断旧 Owner）
        Expired --> Held: 新 Acquire
        Released --> [*]
        Expired --> [*]
        TakenOver --> [*]
    }
```

| 状态 | 事实证据 | 禁止推断 |
|---|---|---|
| `Held` | Acquire 事实 + 未过期心跳 | 授予即持续有效 |
| `Expired` | `LastHeartbeatAt + Timeout <= now` | 超时后仍接受 Owner 命令 |
| `TakenOver` | ForceTakeover 审计 + 新 Owner | 旧 Owner 并行有效 |

## 验收矩阵

| ID | 条件 | Evidence |
|---|---|---|
| `WI-TCA-001` | 双终端同时 Acquire 同一目标只有一个 Owner，另一个被明确拒绝 | API Test |
| `WI-TCA-002` | 仅 Owner 可 Heartbeat/Release；非 Owner 操作被拒 | API Test |
| `WI-TCA-003` | 心跳超时后 Lease 惰性过期，Owner 命令被拒 | Domain / API Test |
| `WI-TCA-004` | ForceTakeover 先阻断旧 Owner（旧 Owner Heartbeat/命令被拒），再授予新 Lease | API Test |
| `WI-TCA-005` | `RemoteControl.SetEnabled(false)` 后新 Acquire 被拒；Disabled 时已 Held Lease 保持至到期 | API Test |
| `WI-TCA-006` | 客户端 payload 自报 TerminalId 与服务端会话标识不一致时被拒绝 | API Test |
| `WI-TCA-007` | 控制权事件（Acquire/Heartbeat/Release/Takeover/策略）全部形成命令审计 | API Test |
| `WI-TCA-008` | Query/Realtime/契约同步（Gate Matrix / Traceability / Manifest） | Contract Test |
| `WI-TCA-009` | `0013` 原地升级到 `0014`，历史 checksum 不变 | Migration Test |

## 预期实现映射

| 边界 | 实现位置 |
|---|---|
| Domain | `Domec.DPS.Domain/Production`（ControlLease、RemoteControlPolicy 状态） |
| Application | `Domec.DPS.Application/Production`（意图、仓储端口） |
| Persistence | `Domec.DPS.Persistence.SqlSugar/Production`、Migration `0014` |
| Command Runtime | `Domec.DPS.Runtime/Commands/ControlLeaseCommandExecutors.cs` |
| HTTP / Realtime | `Domec.DPS.Server/Endpoints/ProductionEndpoints.cs`、Realtime Publisher |
| 契约 | Contracts/Production、Gate Matrix、Traceability、Manifest |

## TBC 依赖

| TBC | 影响 | R9 行为 |
|---|---|---|
| `ENV-HIL-001` | Lease 时延预算未测量冻结 | 心跳超时用工程配置值，不宣称生产数值 |
| `SITE-003` | PLC Watchdog ICD 未冻结 | 不派发设备侧 Watchdog 写入 |
| `SITE-019` | 控制权权限矩阵现场确认 | 沿用原子权限模型，不做角色推断 |
