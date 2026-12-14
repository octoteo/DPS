# Work Item: 生产单据编辑与删除 (`production-order-edit-delete`)

- **Work Item ID**: `production-order-edit-delete`
- **状态 (Status)**: `In Progress`
- **分支规范**: `feat/production-order-edit-delete`
- **事实源与关联文档**:
  - [AGENTS.md 架构不变量](../../../AGENTS.md)
  - [系统架构设计 (SAD)](../../architecture/sad.md)
  - [产品需求规格说明书 (PRD)](../../product/prd.md)
  - [前端设计规范 (DESIGN.md)](../../../../DESIGN.md)

---

## 1. 目标与范围 (Goals & Scope)

### 1.1 业务目标

生产管理模块的单据台账当前为**只读视图**，不具备编辑与删除能力。现场存在两类真实诉求：

1. **录错需更正**：开单时选错托盘或选错成品，操作员无法自行修正，只能让错误单据长期挂在台账上，污染生产统计。
2. **废弃单需清理**：测试开单、误操作开单等无效单据无法移除，台账会持续累积无效数据。

本 Work Item 为生产管理补充完整的数据维护闭环。

### 1.2 变更能力

1. **编辑（`Pallet.UpdateOrder`）**
   - 托盘改绑到另一块启用状态的托盘
   - 成品物料变更，配方按 `ProductionRecipeGate` 重新解析
   - 备注字段（新增 `remark` 列）

2. **删除（`Pallet.DeleteOrder` / `Pallet.BatchDeleteOrders`）**
   - 单条与批量两种粒度
   - 软删除（状态置 `Deleted`，业务行保留）与物理删除（连带清除码放记录）两种语义
   - 任何状态均可删除，含在产 `Active` 单据

### 1.3 关键设计约束

| 约束 | 理由 | 实现要求 |
| :--- | :--- | :--- |
| **已码放单据禁止改托盘/成品** | 已放箱后改配方会使新旧垛型冲突，实物与记录脱节 | 领域层 `PalletCycleHasPlacements` 硬拒绝，仅允许改备注 |
| **删除在产单据必须联动复位工位** | `pallet_stations.current_cycle_id` 引用单据，仅删行会让工位永久卡在 `Active` 且无法再开单 | 同一事务内复位 `state='Empty'`、`current_cycle_id=NULL`、`state_version+1` |
| **物理删除必须先清码放记录** | `pallet_placements` 对 `pallet_cycles` 外键为 `onDelete=NO ACTION` | 先 `DELETE FROM pallet_placements`，再删主行 |
| **单据编号不可编辑** | `document_no` 是已归档的追溯标识与 MES 上报依据 | 字段只读 |
| **批量删除整批原子** | 避免半成功状态导致台账与实物不一致 | 先全量校验再统一提交，任一失败全部回滚 |

### 1.4 非目标 (Non-Goals)

- 不改变已码放单据的垛型或箱位坐标；
- 不允许编辑单据编号、业务日期、开单人工号等追溯字段；
- 不提供「撤销删除」的回收站还原流程（软删除仅用于追溯查询）；
- 不修改标签（`barcode_labels`）与单据的既有绑定语义。

---

## 2. 数据模型变更

### 2.1 `pallet_cycles` 表

新增 4 列：

| 列名 | 类型 | 说明 |
| :--- | :--- | :--- |
| `remark` | TEXT NULL | 操作员备注，≤512 字符 |
| `deleted_by` | TEXT NULL | 软删除执行人 |
| `delete_reason` | TEXT NULL | 软删除原因，≤512 字符 |
| `deleted_at` | TEXT NULL | 软删除时间 |

`status` 的 CHECK 约束新增 `Deleted` 值。SQLite 无法直接修改 CHECK，需重建表（迁移 `0052`）。

### 2.2 状态机

```mermaid
stateDiagram-v2
    [*] --> Active: Pallet.StartCycle
    Active --> Clearing: Pallet.RequestClear
    Clearing --> ForceEnded: Pallet.ConfirmCleared
    Active --> Completed: 码放满垛
    Completed --> ForceEnded: Pallet.ConfirmCleared
    Active --> Deleted: 软删除
    Clearing --> Deleted: 软删除
    Completed --> Deleted: 软删除
    ForceEnded --> Deleted: 软删除
    Terminated --> Deleted: 软删除
    Active --> [*]: 物理删除
    Completed --> [*]: 物理删除
```

---

## 3. 命令契约

| 命令 | 权限 | 风险 | 近期重认证 | 原因必填 | 版本必填 |
| :--- | :--- | :--- | :---: | :---: | :---: |
| `Pallet.UpdateOrder` | `Production.Control` | Elevated | 否 | 否 | 是 |
| `Pallet.DeleteOrder` | `Production.Control` | High | **是** | 是 | 是 |
| `Pallet.BatchDeleteOrders` | `Production.Control` | High | **是** | 是 | 否（每条自带） |

### 3.1 载荷

```csharp
PalletUpdateOrderIntent(
    Guid PalletCycleId,
    Guid? PalletId,                 // null = 不改
    string? FinishedMaterialCode,   // null = 不改
    string? Remark,                 // null = 不改
    bool ClearRemark);

PalletDeleteOrderIntent(Guid PalletCycleId, bool PhysicalDelete, string? Reason);

PalletBatchDeleteOrdersIntent(
    IReadOnlyList<PalletBatchDeleteOrderEntry> Orders,
    bool PhysicalDelete,
    string? Reason);
```

---

## 4. 台账可见性

- 默认查询**排除** `status='Deleted'` 的单据；
- 新增查询参数 `includeDeleted`（默认 `false`），供追溯场景查看；
- 生产统计（`ProductionOrderSummary`）不计入已删除单据。

---

## 5. 验收条件

| 编号 | 条件 |
| :--- | :--- |
| AC-01 | 未码放单据可改托盘，改后托盘快照与工位绑定一致 |
| AC-02 | 未码放单据可改成品，配方按新成品重算且 `TotalBoxes` 相应变化 |
| AC-03 | 已码放单据改托盘/成品被拒，返回含处置指引的简体中文提示 |
| AC-04 | 备注可写入、可清空，超过 512 字符被拒 |
| AC-05 | 软删除后状态为 `Deleted`，业务行保留，台账默认不显示 |
| AC-06 | 物理删除后单据行与码放记录均消失 |
| AC-07 | **物理删除在产单据后，引用工位复位为 `Empty` 且 `current_cycle_id IS NULL`，可立即重新开单** |
| AC-08 | 批量删除为原子操作，任一失败则全部回滚 |
| AC-09 | 删除命令强制要求近期重认证与填写原因 |
| AC-10 | 版本冲突时返回明确中文提示，不产生部分写入 |

---

## 6. 验证策略

| 层级 | 命令 |
| :--- | :--- |
| 领域 | `dotnet test backend\tests\Domec.DPS.Domain.Tests --filter PalletCycleEditDelete` |
| 持久 | `dotnet test backend\tests\Domec.DPS.Persistence.IntegrationTests --filter PalletCycleDelete` |
| 运行时 | `dotnet test backend\tests\Domec.DPS.Runtime.Tests --filter PalletOrder` |
| 契约 | `dotnet test backend\tests\Domec.DPS.Contract.Tests` |
| 前端 | `pnpm vitest run tests/component/production-views.spec.ts` |
| 构建门禁 | `powershell -NoProfile -File ./eng/verify.ps1 -Profile Build` |

因涉及数据库迁移，正式交付前需补 `-Profile Full`。
