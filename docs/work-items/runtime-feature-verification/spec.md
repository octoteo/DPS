---
documentId: DPS-WI-RUNTIME-FEATURE-VERIFICATION
title: 运行时全流程特性验证（Simulator 闭环、性能基线与 Crash/Fault Matrix 验收）
version: 1.0.0
status: InProgress
canonical: false
---

# 运行时全流程特性验证（Simulator 闭环、性能基线与 Crash/Fault Matrix 验收）

## 目标领域图

```mermaid
flowchart LR
    subgraph FullFlow["全流程信号级闭环（R11 新增）"]
        RCP[Recipe Publish] --> BAT[Batch Create/Start]
        BAT --> CYC[Pallet StartCycle]
        CYC --> QR[S1 QR 身份]
        QR --> WT[S1 称重判定]
        WT --> RT[S2 路由 UPPER/LOWER]
        RT --> PICK[Pick：Submitted→Executing→Done\nHeldByRobot]
        PICK --> PLACE[Place 前重规划\nPlaceAccepted/PlaceDone]
        PLACE --> PST[原子码放提交\n工位计数/层映射]
    end
    subgraph RecoveryLoop["恢复闭环（R11 新增）"]
        UNK[派发结果不可证明\nDispatchedButUnknown] --> RC[StartupReconcile\nOpen RecoveryCase]
        RC --> RES[Recovery.ResolveTask\n结论处置结案]
    end
    subgraph Matrix["Crash/Fault Matrix（系统 lane 既有）"]
        FT[FT-003/004/006/007/008]
    end
    subgraph Baseline["性能基线（R11 新增）"]
        PERF[逐箱端到端延迟\nP50/P95/P99 输出]
    end
    FullFlow --> Evidence[Evidence]
    RecoveryLoop --> Evidence
    Matrix --> Evidence
    Baseline --> Evidence
```

## 范围

### 1. 全流程信号级闭环测试（Simulator 全流程）

- 新增 `ProductionFullFlowTests`（Server.IntegrationTests）：以信号级命令（`Inspection.ProcessSignal`）驱动真实生产管道，串联
  Recipe Publish → Batch Create/Start → Pallet StartCycle → S1 身份 → S1 称重 → S2 路由 → Pick（Submitted→Executing→Done→HeldByRobot）
  → Place 前重规划 → PlaceDone 原子码放 → 工位计数与层映射断言。
- 两条路线均覆盖：UPPER→Robot1（固定层映射 Layer2）与 LOWER→Robot2（Layer1）。
- 保留失败语义断言：重复/错配信号 fail-closed、Place 后工位计数恰好一次、ConfirmCleared 在无 Good/Fresh PLC 清托证据时保持 fail-closed。
- 设备副作用经 device_outbox + 测试环境缺省设备 I/O 兜底：派发结果不可证明时命令进入 Unknown 且业务事实以 Server 为准（不重发、不猜测）。

### 2. 恢复闭环测试

- 派发不可证明 → 任务 Unknown → 启动对账生成 Open RecoveryCase → `Recovery.ResolveTask` 结论处置结案；
  断言恢复不删除原任务、Audit 或 Evidence。

### 3. 性能基线（工程值，不作现场承诺）

- 新增 `ProductionFlowPerformanceTests`：N 箱逐箱驱动 S1→S2→Pick→Place，统计逐箱端到端时延 P50/P95/P99，
  经 `ITestOutputHelper` 输出供分析；唯一 sanity 断言为 P99 < 10s（防挂死），不设硬性能门槛。
- 与 `PerformanceBenchmarkTests`（通信层）与 `PaginationPerformanceTests`（持久层）同一规则：模拟器数据不作为现场性能承诺，
  真实基线必须由 HIL/FAT 性能数据确认（架构文档 #61）。

### 4. Crash/Fault Matrix 验收映射

| 故障 | 场景 | 闭环判据 | 验证通道 |
|---|---|---|---|
| FT-003 | Server 进程 kill | 已提交命令不被执行两次 | verify-system |
| FT-004 | SQLite 只读/盘满 | OperationalReady=false fail-closed | verify-system |
| FT-006 | 设备超时/断连 | TimedOut/Unknown 语义 | verify-system |
| FT-007 | ReleaseId 不匹配 | VersionMismatch 阻断高风险 | verify-system |
| FT-008 | 升级中断 | 回滚证据可审计 | verify-system |

R11 将矩阵结果纳入 Evidence；不新增 FT 场景（矩阵范围由故障架构文档定义）。

### 5. 全流程验证发现的缺陷与修复（R11 实际交付）

| 缺陷 | 根因 | 修复 |
|---|---|---|
| PlaceDone 后 BoxFlow 永滞 `Placing` | `HandlePlaceDoneAsync` 未调用 `flow.MarkPlaced` | 成功路径同事务落库 Placed 终态 |
| PlaceDone 后 PlaceTask 永滞 `Executing` | 同一执行器未调用 `task.MarkDone`，机器人被永久占用（PLZ-003/004） | 成功路径任务进入 Done 终态 |
| 满托无法完成（第二箱码放 UNIQUE 冲突） | `ux_pallet_placements_cycle_placement` 与层间复用 pattern PlacementId 冲突 | Migration **0015**（追加式）撤销该唯一索引；码放身份以 `(cycle_id, global_sequence)` 为准 |
| Unknown Pick 任务经 `ConfirmedStillAtPickStation` 处置必然失败 | Domain `MarkFailed` 拒绝 Unknown 状态 | 允许 Unknown → Failed（仅恢复处置路径；Submitted 仍不可直接 Failed） |

### 6. 明确不做（失败语义与边界）

- **Simulator 不替代 HIL、FAT、SAT 或 72h 长稳 Evidence**；本 Work Item 的全部验证基于进程内模拟器/测试替身。
- 不宣称 Production Ready；Production TBC（`contracts/tbc-register.json`，26 项）未关闭时 Release 继续 fail-closed。
- 不修改既有 fail-closed 门禁与 Contract Schema 语义；Migration 仅追加 `0015`（撤销与配方层间复用语义冲突的 placement_id 唯一索引），不改写已发布迁移。

## 验收标准（可测试）

1. `ProductionFullFlowTests` 全流程闭环测试通过：两条路线（UPPER/LOWER）各自完成身份→称重→路由→抓取→码放，
   工位计数与层映射（Upper=Layer2、Lower=Layer1）与 Recipe 一致，码放恰好一次。
2. 派发不可证明路径：命令 Unknown、任务 Unknown、启动对账建案、ResolveTask 结案，原任务与 Audit 保留。
3. `ProductionFlowPerformanceTests` 通过并输出逐箱端到端延迟分位数（无硬性能断言）。
4. 既有 P0 测试与 Crash/Fault Matrix 全部通过（canonical verify 各 lane）。
5. `eng/evidence.ps1 -WorkItemId runtime-feature-verification -Profile Full` PASS，`testedCommit` 为 R11 实现 commit。
