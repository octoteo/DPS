---
documentId: DPS-WI-PICK-PLACE-RUNTIME
title: 取箱与放箱运行时（独立任务序列与原子码放）
version: 1.0.0
status: InProgress
canonical: false
---

# 取箱与放箱运行时（独立任务序列与原子码放）

## 目标领域图

```mermaid
flowchart LR
    PLC[PLC PickReqSeq 到位\n+ Barcode + Area] --> 校验[命中 Routed BoxFlow\n+ ROB 区域映射校验]
    校验 --> PickTask[PickTask Submitted\n+ 写 PLC 任务]
    PLCAccepted[PLC PickAcceptedSeq] --> Executing[任务 Executing]
    PLCPickDone[PLC PickDoneSeq + Result] --> Held[PickTask Done\nBoxFlow → HeldByRobot]
    Held --> 重规划[Place 前重规划\n最新托盘占用 + 区域]
    重规划 --> PlaceTask[PlaceTask Submitted\nStationId + Placement + Seq]
    PLCPlaceDone[PLC PlaceDoneSeq + Result] --> 原子提交[PlaceTask Done\n+ 托盘计数 + 位置占用\n+ BoxFlow → Placed 同事务]
```

| 中文概念 | Code / Contract | 不变量 |
|---|---|---|
| 取箱任务 | `PickTask` | 独立 RequestSeq、状态、错误与审计（PLZ-002） |
| 放箱任务 | `PlaceTask` | 独立于 PickTask，可单独恢复（PLZ-002） |
| 持箱 | `HeldByRobot` | Pick Done 后进入；Place 结束前该 Robot 不可开始下一 Pick（PLZ-004） |
| 重规划 | Place 前重新选择 | 基于 Pick 期间最新的工位状态与占用（PLZ-005） |
| PLC 目标 | 只发送 `PalletStationId` + 位置 | 不发送内部 `PalletCycleId`（PLZ-006） |
| 原子码放 | Place Done 提交边界 | 任务、托盘计数、位置占用、单箱状态同一事务；Done 重复不重复计数（PLZ-007） |
| 区域映射 | Robot1=上层/Layer2，Robot2=下层/Layer1 | 越域请求拒绝，配方不可修改（ROB-001/002） |

## 范围

- 新增 `PickTask`、`PlaceTask` Domain 聚合：`Planned → Submitted → Executing → Done / Failed / Unknown`；Accepted 后本地进入 Executing（PLZ-003）；Unknown 只能由 Dispatch 失败或恢复产生，不自动重发等价任务（PLZ-008）。
- 扩展 `BoxFlow`：`Routed → Picking → HeldByRobot → Placing → Placed` 阶段与对应阻断码。
- 新信号：`PickRequest`（到位 + Barcode + 区域）、`PickAccepted`、`PickDone`（证据 + Result）、`PlaceAccepted`、`PlaceDone`；全部 Seq 游标幂等。
- `PickRequest` 校验：Barcode 命中 `Routed` BoxFlow、区域与 `Route` 固定映射一致（ROB-001/002）、该 Robot 无未终结任务（PLZ-004）；失败回写拒绝，不创建任务。
- Pick Done（Result=Ok）→ `PickTask.Done` + BoxFlow `HeldByRobot` → 立即 Place 前重规划：遍历 Active 工位当前周期，按 Robot 区域层选取第一个未占用 `PalletPlacement`；Pick 期间清托/满托的工位天然被排除（PLZ-005）。
- 重规划成功 → `PlaceTask` 创建并写 PLC（`PalletStationId` + `PlacementId` + 层区域 + TaskSeq，PLZ-006）；无可用目标 → BoxFlow 停留 `HeldByRobot` 并登记事件，等待恢复重试，不猜测。
- Place Done（Result=Ok）→ 单一原子事务提交：`PlaceTask.Done` + `PalletStation.RecordPlacement`（计数、位置占用、满托）+ BoxFlow `Placed` + 游标推进 + Realtime 事件（PLZ-007，复用 R4 预留的 `CommitPlacement` 边界）。
- 任务写 PLC 走 `device_outbox`；Timeout/断线 → `DispatchedButUnknown`，任务停留原状态等待 R8 对账，不自动重发（PLZ-008）。
- 扩展 PLC 握手逻辑点：Pick/Place 的 Req/Accepted/Done 序列点与任务回写点。
- Migration `0012`：`pick_tasks`、`place_tasks` 表与 Seq 游标；`0011` 后追加，不改历史。
- Query/Realtime/契约同步：任务投影、`BoxFlowStage` 扩展。

## 非目标

- 对账（Reconciling）与 Unknown 的人工/自动恢复由 R8 实现；R7 只保证 Unknown 状态被诚实记录且不自动重试。
- `TerminalTrust`/`RemoteControlPolicy`/`ControlLease` 属 R9；Robot 任务仍由系统编排触发。
- 全线 HMI 收敛归 R10；本工作项只扩展既有 S1/S2 投影。
- PLC 点位/位宽/错误码 ICD 冻结属 `SITE-003`；Robot Reachability 属 `SITE-006`。
- 不把 Simulator Evidence 描述为 HIL、FAT、SAT、72h 或 Production Ready。

## 状态机

```mermaid
stateDiagram-v2
    state PickTask {
        [*] --> Planned
        Planned --> Submitted: 写 PLC 任务
        Submitted --> Executing: PLC AcceptedSeq
        Executing --> Done: PickDoneSeq + Ok
        Executing --> Failed: PickDoneSeq + Fail
        Submitted --> Unknown: Dispatch 不可证明
    }
    state PlaceTask {
        [*] --> Planned
        Planned --> Submitted: 写 PLC 任务
        Submitted --> Executing: PLC PlaceAcceptedSeq
        Executing --> Done: PlaceDoneSeq + Ok（原子码放）
        Executing --> Failed: PlaceDoneSeq + Fail
        Submitted --> Unknown: Dispatch 不可证明
    }
```

## 触发、幂等与失败语义

| 输入 | 幂等规则 | 失败语义（全部 fail-closed） |
|---|---|---|
| `PickReqSeq` | Seq 游标；同 Seq 只创建一次任务 | 未命中 Routed 流程 / 区域越域 / Robot 忙 → 回写拒绝，不创建任务 |
| `PickAcceptedSeq` | 与 Submitted 任务匹配 | 无匹配任务 → 孤儿事件 |
| `PickDoneSeq` | Done 游标；重复不重复推进 | Result=Fail → `PickTask.Failed` + 流程阻断；无匹配任务 → 孤儿事件 |
| 重规划 | 每次基于最新工位状态 | 无可用工位/位置 → 停留 `HeldByRobot` + 事件，不猜测 |
| `PlaceAcceptedSeq` | 与 Submitted 任务匹配 | 无匹配任务 → 孤儿事件 |
| `PlaceDoneSeq` | Done 游标；重复不重复计数 | Result=Fail → `PlaceTask.Failed` + 流程阻断；无匹配 → 孤儿事件 |
| 任务 Dispatch | `device_outbox` + Journal | Timeout/断线 → 任务停留 Submitted + 命令 Unknown（PLZ-008） |

## 验收矩阵

| ID | 条件 | Evidence |
|---|---|---|
| `WI-PLZ-001` | 抓取点 Barcode 未命中 Routed 流程时不创建任务并回写拒绝 | Domain / API Test |
| `WI-PLZ-002` | Pick/Place 任务状态、序号与审计完全独立 | Domain / Persistence Test |
| `WI-PLZ-003` | PLC Accepted 后任务进入 Executing | Domain / Persistence Test |
| `WI-PLZ-004` | Pick Done 后进入 HeldByRobot；同 Robot 未终结任务期间新 Pick 被拒绝 | Domain / API Test |
| `WI-PLZ-005` | Place 目标基于最新占用重新规划；清托工位被排除 | Domain / Persistence Test |
| `WI-PLZ-006` | 对 PLC 只发送 `PalletStationId` 与位置，不含 `PalletCycleId` | Contract / Dispatcher Test |
| `WI-PLZ-007` | Place Done 在单事务内推进任务、托盘计数、位置占用与单箱状态；重复 Done 不重复计数 | Persistence / API Test |
| `WI-PLZ-008` | Dispatch 不可证明时任务停留原状态进入 Unknown，不自动重发等价任务 | Runtime / API Test |
| `WI-ROB-001` | Upper 区域请求只能由 Robot1 承接且只放置 Layer2；Lower 同理 | Domain Test |
| `WI-BOX-001` | 全链路以 Barcode 关联；跨工位不一致时阻断 | Contract Test |
| `WI-PLZ-009` | Query、Realtime、契约同步（Gate Matrix / Traceability / Manifest） | Contract Test |
| `WI-PLZ-010` | `0011` 原地升级到 `0012`，历史 checksum 不变 | Migration Test |

## 预期实现映射

| 边界 | 实现位置 |
|---|---|
| Domain | `Domec.DPS.Domain/Production`（PickTask/PlaceTask/BoxFlow 扩展） |
| Application | `Domec.DPS.Application/Production`（信号、任务仓储端口） |
| Persistence | `Domec.DPS.Persistence.SqlSugar/Production`、Migration `0012` |
| Runtime | `Domec.DPS.Runtime/Commands/InspectionCommandExecutors.cs`、`Runtime/Inspection` |
| PLC 逻辑点 | `Domec.DPS.Communication.Abstractions/Devices/PlcHandshakeProfile.cs` |
| HTTP / Realtime | `Domec.DPS.Server/Endpoints/ProductionEndpoints.cs`、Realtime Publisher |
| HMI Projection | `frontend/src/modules/inspection`（任务/持箱状态列；HMI 收敛归 R10） |

## TBC 依赖

| TBC | 影响 | R7 行为 |
|---|---|---|
| `SITE-003` | PLC 任务握手 ICD 未冻结 | 逻辑点契约 + Simulator 语义验证；真实 Binding 不可激活 |
| `SITE-006` | Robot 可达矩阵未确认 | 固定 ROB-001/002 区域映射，不引入可达推断 |
| `SITE-004` | Barcode 身份合同 | 以活动 BoxFlow 身份为唯一匹配依据 |
