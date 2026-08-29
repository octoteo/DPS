---
documentId: DPS-WI-BATCH-PALLET-RUNTIME
title: 批次与托盘周期运行时
version: 1.0.0
status: InProgress
canonical: false
---

# 批次与托盘周期运行时

## 目标领域图

```mermaid
flowchart LR
    发布配方[Published Eligible RecipeVersion] --> 批次[Batch]
    发布配方 --> 周期[PalletCycle]
    批次 --> 周期
    工位[PalletStationId] --> 周期
    周期 --> 占位[PalletPlacement]
    占位 --> 满托[Full]
    满托 --> 清托[Clearing]
    清托 --> 空工位[Empty]
```

| 中文概念 | Code / Contract | 不变量 |
|---|---|---|
| 批次 | `Batch` | 绑定精确的已发布配方版本、成品物料快照和计划数量 |
| 托盘工位 | `PalletStation` | `PalletStationId` 是 PLC 与 DPS 唯一共享的托盘目标身份 |
| 托盘周期 | `PalletCycle` | 只在 DPS 内部追溯，绑定精确配方版本且周期内不可漂移 |
| 托盘占位 | `PalletPlacement` | 一个 GlobalSequence 最多成功占用一次 |
| 工位版本 | `StateVersion` | 每次运行事实变化单调递增，旧规划必须被识别为过期 |

## 范围

- 新增 Batch、PalletStation、PalletCycle 和 PalletPlacement Domain 与状态机。
- 新增 `Batch.Create / Start / Complete` 与 `Pallet.StartCycle / RequestClear / ConfirmCleared` Command。
- 新周期只绑定 `Published + Eligible` 的不可变 RecipeVersion publication；绑定后保存 RecipeVersion、RecipeId、Revision、ContentHash、FinishedMaterial 和整托容量快照。
- 若存在 Active Batch，新 PalletCycle 必须绑定该 Batch，且精确 RecipeVersion 与 FinishedMaterial 均一致。
- P01～P20 只登记固定工位身份；不推断 `SITE-006` 的 Robot 可达关系、标定或互锁证据。
- 新增 Batch、PalletStation/PalletCycle Query Projection 和 `BatchChanged`、`PalletStationChanged` Realtime Event。
- 在 `0008` 后追加 Migration `0009`，不修改历史 Migration。
- 为 R7 预留原子 `CommitPlacement` 持久化边界；R4 先验证工位版本、位置唯一性、计数和满托状态机。

## 非目标

- 本工作项不创建 BoxFlow、PickTask、PlaceTask，不派发 PLC I/O；这些由 R5–R7 实现。
- 强制清托的设备副作用结果和 RecoveryCase 由 R7/R8 接入；R4 只保存请求、确认和审计事实。
- `Pallet.ConfirmCleared` 的 wire Contract 与事实提交边界在 R4 建立，但在可信 Good/Fresh PLC 清托证据接入前由 Server/HMI fail-closed；客户端自报布尔值或结果文本不能构成设备证据。
- 不猜测 `SITE-006` Robot Reachability Matrix 或 `SITE-009` 托盘有效区域、载荷和高度。
- 不把 Simulator Evidence 描述为 HIL、FAT、SAT、72h 或 Production Ready。

## 状态机

```mermaid
stateDiagram-v2
    state Batch {
        [*] --> Planned
        Planned --> Active: Batch.Start
        Active --> Completed: 达到计划量或批准结束
        Planned --> Cancelled: 批次取消
    }
    state PalletStation {
        [*] --> Empty
        Empty --> Active: Pallet.StartCycle
        Active --> Full: 达到配方容量
        Active --> Clearing: Pallet.RequestClear
        Full --> Clearing: Pallet.RequestClear
        Clearing --> Empty: Pallet.ConfirmCleared
        Active --> Reconciling: 对账开始
        Reconciling --> Active: 对账一致
        Reconciling --> Blocked: 无法确认物理托盘
    }
```

## 命令与并发

| Command | 版本规则 | 结果 |
|---|---|---|
| `Batch.Create` | 创建时不带 `expectedVersion` | 保存 Planned Batch 与配方/成品快照 |
| `Batch.Start` | 必须匹配 Batch.Version | 同一时刻最多一个 Active Batch |
| `Batch.Complete` | 必须匹配 Batch.Version，原因必填 | 结束批次，不改变执行中 PalletCycle 的配方 |
| `Pallet.StartCycle` | 必须匹配 PalletStation.StateVersion | Empty 工位创建新 PalletCycle 并绑定精确发布快照 |
| `Pallet.RequestClear` | 必须匹配 PalletStation.StateVersion，原因必填 | Active/Full 进入 Clearing，保留当前周期与实际数量 |
| `Pallet.ConfirmCleared` | 必须匹配 PalletStation.StateVersion 且有物理确认 | 结束当前周期并返回 Empty；不删除历史 |

## 验收矩阵

| ID | 条件 | Evidence |
|---|---|---|
| `WI-BATPAL-001` | Batch 保存 FinishedMaterial、计划/实际、状态、时间、来源和 RecipeVersion 快照 | Domain / Persistence / Contract Test |
| `WI-BATPAL-002` | 同一时刻最多一个 Active Batch，竞争启动只有一个成功 | Persistence Concurrency Test |
| `WI-BATPAL-003` | 活动批次与新周期的 RecipeVersion/FinishedMaterial 不一致时 fail-closed | Domain / API Integration Test |
| `WI-BATPAL-004` | PalletStationId 唯一，PalletCycleId 不出现在 PLC Contract | Contract / Architecture Test |
| `WI-BATPAL-005` | 工位 StateVersion 单调递增，旧版本写入失败 | Domain / Persistence Concurrency Test |
| `WI-BATPAL-006` | 周期绑定 Published + Eligible RecipeVersion 的 frozen publication 和 ContentHash | Domain / Persistence Test |
| `WI-BATPAL-007` | 重复位置不重复计数，达到容量后进入 Full 并拒绝继续放置 | Domain / Persistence Test |
| `WI-BATPAL-008` | 强制清托保存原因、用户、实际数量和确认结果，历史周期不删除 | Persistence / API Test |
| `WI-BATPAL-009` | Query、Command、Realtime、权限和兼容 Contract 同步 | Contract / Authorization Test |
| `WI-BATPAL-010` | `0008` 原地升级到 `0009`，历史 checksum 不变 | Migration Test |
| `WI-BATPAL-011` | 客户端自报清托结果不能通过 Good/Fresh Device Evidence Gate | API Integration / HMI Component Test |

## 预期实现映射

| 边界 | 实现位置 |
|---|---|
| Public Contract | `Domec.DPS.Contracts/Production`、generated OpenAPI / Realtime Schema |
| Domain | `Domec.DPS.Domain/Production` |
| Application | `Domec.DPS.Application/Production` |
| Persistence | `Domec.DPS.Persistence.SqlSugar/Production`、Migration `0009` |
| Command Runtime | `Domec.DPS.Runtime/Commands/BatchPalletCommandExecutors.cs` |
| HTTP / Realtime | `Domec.DPS.Server/Endpoints/ProductionEndpoints.cs`、Realtime Publisher |
| HMI Projection | `frontend/src/modules/pallets`；完整生产 HMI 收敛仍归 R10 |
