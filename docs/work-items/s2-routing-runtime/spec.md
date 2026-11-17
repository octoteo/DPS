---
documentId: DPS-WI-S2-ROUTING-RUNTIME
title: S2 分流运行时（二次读码与 UPPER/LOWER 路由）
version: 1.0.0
status: Completed
canonical: false
---

# S2 分流运行时（二次读码与 UPPER/LOWER 路由）

> [!NOTE] 现场工业硬件协议演进说明 (Site Hardware Protocol Evolution)
> 本工作项早期规划与单机验证基于软件仿真器（`PlcHandshake.V1`）的 `RoutingReqSeq` 序列号握手协议。  
> 现场对接真实西门子 S7-1500 PLC（`CONVEYOR-01`，`Conveyor.V1`）时，分流工位通信已演进为输送线到位信号（`Station3022.ScanRequest` 上升沿）触发与路由结果写回。上位机不向真实输送线 PLC 发送任何 `RoutingReqSeq` / `ResultSeq` 序列号。

## 目标领域图

```mermaid
flowchart LR
    PLC[PLC RoutingReqSeq 到位\n+ 当前 Barcode] --> 校验[身份先验证]
    校验 --> CAM02副作用[device_outbox\nCAM-02 Trigger]
    CAM02副作用 --> CAM02[CAM-02 LastCode]
    CAM02 --> 一致性[PLC Barcode == CAM-02 Barcode]
    一致性 --> 策略[版本化路由策略\n+ 托盘层可用性]
    策略 --> 路由[UPPER / LOWER]
    路由 --> 回写[Route + Barcode + ResultSeq]
    PLC完成证据[PLC RoutingDoneSeq] --> 终态[BoxFlow.Routed]
```

| 中文概念 | Code / Contract | 不变量 |
|---|---|---|
| 分流身份 | PLC Barcode × CAM-02 Barcode | 不一致时不产生路由，不推进流程 |
| 路由决策 | `RouteDecision`（UPPER/LOWER） | 只来自版本化策略 + 层可用性，可测试、可追溯 |
| 域可用性 | 托盘层空位 | 按活动托盘周期配方快照的固定层结构判定，不受普通配方修改 |
| 固定映射 | UPPER=上层/Robot1，LOWER=下层/Robot2 | 硬编码于契约与测试，配方只能决定层内坐标 |
| 回写完整性 | Route + Barcode + ResultSeq 同组回写 | Seq 是提交标记；部分写入视为 Unknown |
| 物理完成 | `RoutingDoneSeq` 证据 | 回写成功 ≠ 分流完成；证据未到不提交 Routed |

## 范围

- 扩展 `BoxFlow` 聚合：`Weighed → Routing → Routed` 阶段、`Route` 决策字段、`RoutingReqSeq/RouteResultSeq/RoutedAt` 事实字段与对应阻断码。
- 新增版本化路由策略端口（`SITE-005`）：`RoutingPolicyV1 { PolicyVersion, Priority }`；双域可用时按优先级选择，策略 `Unconfigured` 或域可用性无法判定时 fail-closed，不输出路由。
- 域可用性基于活动托盘周期配方快照的固定层结构（Layer 1 = LOWER，Layer 2 = UPPER）：层仍有空位才可用；无活动周期时两域不可用。
- 扩展 PLC 握手逻辑点契约：`RoutingReqSeq/RoutingBarcode/RoutingDoneSeq/RoutingDoneRoute` 观察点与 `Response.RoutingRoute/RoutingBarcode/RoutingResultSeq` 回写点（先数据点、后 Seq 提交标记）。
- S2 只能由 PLC 到位事件触发（RTE-001）；CAM-02 结果只消费与本次触发关联的信号（RTE-002 孤儿读码不建立事实）。
- CAM-02 Barcode 必须命中 `Weighed` 阶段的活动 BoxFlow 且与 PLC Barcode 一致，否则拒绝并回写，不触发路由（RTE-002/004）。
- 路由决策与回写同事务提交；`Route + Barcode + RouteResultSeq` 一起返回 PLC（RTE-003/004）。
- 消费 PLC 物理完成证据后才提交 `Routed` 终态事实；证据路由与判定路由冲突时阻断（RTE-005）。
- Dispatch 超时/断线进入 `DispatchedButUnknown`，不自动重发（INS-008 同源语义）。
- 重启恢复：已称重流程重启后仍为 `Weighed`，等下次 S2 到位重放（Seq 游标幂等），不重复触发 CAM-02。
- 在 `0010` 后追加 Migration `0011`（box_flows 增列），不修改历史 Migration。
- Query/Realtime/契约同步：`BoxFlowStage`、`BoxFlowBlockReason`、`BoxFlowResponse.Route` 与 `BoxFlowChanged` 扩展。

## 非目标

- 抓取点交接、PickTask、`HeldByRobot` 由 R7 实现；`Routed` 是 R6 的稳定终态（供 R7 消费）。
- 路由优先级的现场确认属 `SITE-005`；PLC 点位/位宽/错误码 ICD 冻结属 `SITE-003`。
- 不修改 UPPER/LOWER 与 Robot1/Robot2/托盘区域的固定映射（RTE-007，由契约测试锁定）。
- 不把 Simulator Evidence 描述为 HIL、FAT、SAT、72h 或 Production Ready。

## 状态机

```mermaid
stateDiagram-v2
    state Routing {
        [*] --> Routing: S2 到位且身份一致
        Routing --> Routed: CAM-02 一致且路由提交且完成证据一致
        Routing --> Blocked: 不一致 / 读码失败 / 策略不可判定 / 证据冲突 / Unknown
        Routed --> [*]
    }
```

| 状态 | 事实证据 | 禁止推断 |
|---|---|---|
| `Routing` | 身份校验通过且 CAM-02 副作用已登记 outbox | 到位事件即可路由 |
| `Routed` | 路由决策、策略版本、回写序号与物理完成证据齐全 | 回写成功即分流完成 |
| `Blocked` | 阻断码（错配/失败/策略缺失/冲突/Unknown）与原始证据 | 自动重试或猜测路由 |

## 触发、幂等与失败语义

| 输入 | 幂等规则 | 失败语义（全部 fail-closed） |
|---|---|---|
| `RoutingReqSeq` 变化 | Seq ≤ 已处理游标忽略；同 Seq 只触发一次 CAM-02 | Barcode 未命中活动 BoxFlow 或阶段非 `Weighed` → 回写拒绝，不触发相机（RTE-002） |
| CAM-02 结果 | 只消费与本次触发关联的 Correlation | 空码、`Bad/Stale` → 回写读码失败，不路由 |
| 身份一致性 | PLC Barcode == CAM-02 Barcode == BoxFlow.Id | 任一不一致 → 回写 `IdentityMismatch`，不路由 |
| 路由决策 | 策略版本 + 层可用性输入一起落库 | 策略 `Unconfigured`、域不可用或歧义 → 阻断，不输出路由（RTE-003/007） |
| PLC 回写 | Result Seq 单调分配；数据点先于 Seq 点 | 任一子写失败 → `DispatchedButUnknown`，不自动重发 |
| `RoutingDoneSeq` 证据 | Done 游标幂等；证据路由必须等于判定路由 | 冲突 → `RouteCompletionConflict` 阻断；无在途判定 → 孤儿事件 |

## 验收矩阵

| ID | 条件 | Evidence |
|---|---|---|
| `WI-RTE-001` | 相同 `RoutingReqSeq` 重复上报不重复触发相机、不产生第二个业务效果 | Domain / Persistence Test |
| `WI-RTE-002` | CAM-02 Barcode 未命中活动 BoxFlow 或与 PLC Barcode 不一致时不路由并回写明确拒绝 | Domain / API Test |
| `WI-RTE-003` | 路由决策来自版本化策略 + 层可用性；决策与输入同事务落库 | Domain / Persistence Test |
| `WI-RTE-004` | `Route + Barcode + RouteResultSeq` 同组回写；部分写入视为 Unknown | Runtime / Dispatcher Test |
| `WI-RTE-005` | 未收到物理完成证据不提交 `Routed`；证据与判定冲突时阻断 | Domain / Persistence Test |
| `WI-RTE-006` | 策略 `Unconfigured`（SITE-005）或无可用层时 fail-closed 阻断 | Domain / Configuration Test |
| `WI-RTE-007` | Dispatch 超时/断线进入 `DispatchedButUnknown`，不自动重发 | Runtime / API Test |
| `WI-RTE-008` | UPPER=Layer2/LOWER=Layer1 固定映射由契约与测试锁定，配方不可修改 | Contract Test |
| `WI-RTE-009` | Query、Realtime、权限与兼容 Contract 同步（含 Gate Matrix / Traceability / Manifest） | Contract Test |
| `WI-RTE-010` | `0010` 原地升级到 `0011`，历史 checksum 不变 | Migration Test |

## 预期实现映射

| 边界 | 实现位置 |
|---|---|
| Public Contract | `Domec.DPS.Contracts/Production`、generated OpenAPI / Realtime Schema |
| Domain | `Domec.DPS.Domain/Production`（BoxFlow 路由阶段、RoutingPolicyV1） |
| Application | `Domec.DPS.Application/Production`（信号、仓储端口、策略端口） |
| Persistence | `Domec.DPS.Persistence.SqlSugar/Production`、Migration `0011` |
| PLC 逻辑点 | `Domec.DPS.Communication.Abstractions/Devices/PlcHandshakeProfile.cs` |
| Runtime | `Domec.DPS.Runtime/Commands/InspectionCommandExecutors.cs`、`Runtime/Inspection` |
| HTTP / Realtime | `Domec.DPS.Server/Endpoints/ProductionEndpoints.cs`、Realtime Publisher |
| HMI Projection | `frontend/src/modules/inspection`（Route 列；完整 HMI 收敛归 R10） |

## TBC 依赖

| TBC | 影响 | R6 行为 |
|---|---|---|
| `SITE-003` | PLC 点位、位宽、回绕、错误码 ICD 未冻结 | 逻辑点契约 + Simulator 语义验证；真实 Binding 不可激活 |
| `SITE-005` | S2 双域可用时的路由优先级未确认 | 策略 `Unconfigured` 时路由 fail-closed 阻断 |
| `SITE-004` | Barcode 唯一性与跨工位身份合同 | 以 BoxFlow 活动身份为唯一匹配依据 |
