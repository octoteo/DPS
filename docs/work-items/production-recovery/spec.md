---
documentId: DPS-WI-PRODUCTION-RECOVERY
title: 生产恢复运行时（RecoveryCase 与对账处置）
version: 1.0.0
status: InProgress
canonical: false
---

# 生产恢复运行时（RecoveryCase 与对账处置）

## 目标领域图

```mermaid
flowchart LR
    扫描[启动对账扫描\nStartupReconcileWorker] -->|Unknown 任务 / HeldByRobot 停滞 / Blocked 流程| Case[RecoveryCase Open]
    操作员[操作员处置] -->|Recovery.ResolveTask\n+ 结论 + 原因| 处置[Single Writer 处置]
    处置 -->|ConfirmedStillAtPickStation| 回Routed[PickTask → Cancelled\nBoxFlow → Routed]
    处置 -->|ConfirmedHeldByRobot| 重建[PickTask → Done\nBoxFlow → HeldByRobot\n重规划新 PlaceTask]
    处置 -->|ConfirmedPlaced| 原子码放[PlaceTask → Done\n原子码放提交]
    处置 --> Case结案[RecoveryCase → Resolved\n保留原任务与审计]
```

| 中文概念 | Code / Contract | 不变量 |
|---|---|---|
| 恢复案例 | `RecoveryCase` | 只新增不删除；结案保留原任务、Audit 与 Evidence |
| 触发来源 | Unknown 任务、`HeldByRobot` 停滞、`Blocked` 流程 | 启动扫描幂等：同一目标不重复建 Open 案例 |
| 对账结论 | 三结论枚举 | 与 core-business 待恢复转移一一对应，禁止自动结论 |
| 原任务 | Unknown → Done/Cancelled | 只经对账结论迁移并形成新事件，不改写历史 |
| 处置授权 | `Recovery.Resolve` + High Risk 门禁 | reason + 最近重认证 + Manual 模式 + Recovery/Maintenance 状态 |

## 范围

- 新增 `RecoveryCase` Domain 聚合：`Open → Resolved / Cancelled`；记录目标类型（PickTask/PlaceTask/BoxFlow）、目标 ID、原因码、结论与处置审计；不可删除、不可改写已结案字段。
- 新增启动对账扫描（`StartupReconcileWorker`，数据库初始化后运行一次）：扫描 Unknown Pick/Place 任务、`HeldByRobot`/`Placing` 停滞流程（其任务已终结或缺失）、`Blocked` BoxFlow，幂等创建 Open `RecoveryCase`（同一目标同一原因不重复建案）。
- 新增 Command `Recovery.ResolveTask`（用户通道，经既有门禁）：payload 携带 caseId、结论与可选位置信息；结论仅三种：
  - `ConfirmedStillAtPickStation`：Pick 任务 Unknown → Cancelled，BoxFlow 回 `Routed`（等待重新抓取）；
  - `ConfirmedHeldByRobot`：Pick 任务 Unknown → Done，BoxFlow 置 `HeldByRobot` 并立即重规划创建新 PlaceTask（复用 R7 重规划）；
  - `ConfirmedPlaced`：Place 任务 Unknown → Done 并执行 R7 原子码放提交（payload 提供工位与 GlobalSequence，服务端校验工位存在与位置合法）。
- 结论与任务/流程状态不匹配时 fail-closed 拒绝（如对 Pick 任务给出 `ConfirmedPlaced`）；结案后 `RecoveryCase → Resolved` 并保留处置审计。
- 新增 Query `/api/v1/recovery-cases`（权限 `Recovery.Resolve`）与 Realtime `RecoveryCaseChanged` 事件。
- Migration `0013`：`recovery_cases` 表；`0012` 后追加，不改历史。
- 未终结任务与停滞流程在案例结案前保持原状；新冲突命令由既有门禁与状态机阻断。

## 非目标

- 设备级自动对账（读取 PLC 实际任务状态比对）依赖 `SITE-003` ICD 冻结；R8 的对账结论由操作员依据现场事实给出。
- 备份/恢复（BAK-*）与升级回滚不在本工作项。
- 恢复 HMI 收敛归 R10；R8 只交付 Query API 与 Realtime 投影。
- 不把 Simulator Evidence 描述为 HIL、FAT、SAT、72h 或 Production Ready。

## 状态机

```mermaid
stateDiagram-v2
    state RecoveryCase {
        [*] --> Open: 启动扫描 / 无自动结论
        Open --> Resolved: 结论处置成功
        Open --> Cancelled: 目标已自然终结
        Resolved --> [*]
        Cancelled --> [*]
    }
```

| 状态 | 事实证据 | 禁止推断 |
|---|---|---|
| `Open` | 目标处于 Unknown/停滞/Blocked 且尚无同因 Open 案例 | 自动选择结论 |
| `Resolved` | 结论、处置审计、任务/流程新事实同事务落库 | 改写已结案内容 |
| `Cancelled` | 目标已自然终结（任务 Done/Failed、流程 Placed） | 删除案例 |

## 处置语义

| 结论 | 适用目标 | 任务结果 | 流程结果 | 附带动作 |
|---|---|---|---|---|
| `ConfirmedStillAtPickStation` | Unknown PickTask | → Cancelled | BoxFlow → `Routed` | 登记恢复事件 |
| `ConfirmedHeldByRobot` | Unknown PickTask / HeldByRobot 停滞 | Pick → Done（如 Unknown） | BoxFlow → `HeldByRobot` → `Placing` | 重规划并创建新 PlaceTask（写 PLC 派发） |
| `ConfirmedPlaced` | Unknown PlaceTask | → Done | BoxFlow → `Placed` | 原子码放提交（工位计数 + 位置 + 游标） |

全部结论：`RecoveryCase → Resolved`、处置审计（操作员、原因、结论、时间）与 Realtime 事件同一事务；结论与目标不匹配时 fail-closed 拒绝且案例保持 `Open`。

## 验收矩阵

| ID | 条件 | Evidence |
|---|---|---|
| `WI-RCV-001` | 启动扫描对 Unknown 任务 / HeldByRobot 停滞 / Blocked 流程幂等建案，不重复 | Persistence / API Test |
| `WI-RCV-002` | `Recovery.ResolveTask` 要求 `Recovery.Resolve` 权限、reason、最近重认证、Manual 模式与 Recovery/Maintenance 状态 | Contract / API Test |
| `WI-RCV-003` | `ConfirmedStillAtPickStation` 将 Pick 任务置 Cancelled、流程回 Routed，原任务保留 | Domain / Persistence Test |
| `WI-RCV-004` | `ConfirmedHeldByRobot` 将 Pick 任务置 Done、流程回 HeldByRobot 并重规划新 PlaceTask | Domain / API Test |
| `WI-RCV-005` | `ConfirmedPlaced` 执行原子码放且重复结案不重复计数 | Persistence / API Test |
| `WI-RCV-006` | 结论与目标不匹配时 fail-closed 拒绝，案例保持 Open | Domain / API Test |
| `WI-RCV-007` | 案例结案后不可改写；原任务与审计保留 | Persistence Test |
| `WI-RCV-008` | Query、Realtime、契约同步（Gate Matrix / Traceability / Manifest） | Contract Test |
| `WI-RCV-009` | `0012` 原地升级到 `0013`，历史 checksum 不变 | Migration Test |

## 预期实现映射

| 边界 | 实现位置 |
|---|---|
| Domain | `Domec.DPS.Domain/Production`（RecoveryCase） |
| Application | `Domec.DPS.Application/Production`（RecoveryCase、意图、仓储端口） |
| Persistence | `Domec.DPS.Persistence.SqlSugar/Production`、Migration `0013` |
| Runtime | `Domec.DPS.Runtime/Commands/RecoveryCommandExecutors.cs`、`Runtime/Inspection`（启动扫描） |
| HTTP / Realtime | `Domec.DPS.Server/Endpoints/ProductionEndpoints.cs`、Realtime Publisher |
| 契约 | Contracts/Production、Gate Matrix、Traceability、Manifest |

## TBC 依赖

| TBC | 影响 | R8 行为 |
|---|---|---|
| `SITE-003` | PLC 任务状态对账 ICD 未冻结 | 对账结论由操作员给出；设备自动对账不在范围 |
| `SITE-019` | 恢复处置权限矩阵 | 沿用 `Recovery.Resolve` 原子权限与 High Risk 门禁 |
