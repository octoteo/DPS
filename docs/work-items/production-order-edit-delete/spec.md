# Work Item: 生产单据编辑与删除 (`production-order-edit-delete`)

- **Work Item ID**: `production-order-edit-delete`
- **状态 (Status)**: `InReview`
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
   - 托盘归属与工位当前绑定保持一致（不得改绑到其他托盘）
   - 成品物料变更，配方按 `ProductionRecipeGate` 重新解析
   - 备注字段（新增 `remark` 列）

2. **删除（`Pallet.DeleteOrder` / `Pallet.BatchDeleteOrders`）**
   - 单条与批量两种粒度
   - 软删除（状态置 `Deleted`，业务行保留）与物理删除（连带清除码放记录）两种语义
   - 无在途放料纸箱且无未完成放料任务时，任何状态均可删除，含在产 `Active` 单据

### 1.3 关键设计约束

| 约束 | 理由 | 实现要求 |
| :--- | :--- | :--- |
| **已码放单据禁止改托盘/成品** | 已放箱后改配方会使新旧垛型冲突，实物与记录脱节 | 领域层 `PalletCycleHasPlacements` 硬拒绝，仅允许改备注 |
| **单据托盘必须服从工位当前绑定** | 路线 A 下工位绑定托盘是唯一权威，任意改绑会让单据与工位实物托盘漂移 | 执行器与门禁证据均校验当前工位及绑定托盘；前端只展示绑定托盘，不允许改选其他托盘 |
| **删除在产单据必须联动复位工位** | `pallet_stations.current_cycle_id` 引用单据，仅删行会让工位永久卡在 `Active` 且无法再开单 | 同一事务内复位 `state='Empty'`、`current_cycle_id=NULL`、`state_version+1` |
| **在产单据仍有在途作业时禁止删除** | 工位复位后机械手任务会失去目标或与在途纸箱冲突 | 删除前核对在途纸箱预占及未完成放料任务，存在时拒绝并给出中文处置指引 |
| **物理删除必须先清码放记录** | `pallet_placements` 对 `pallet_cycles` 外键为 `onDelete=NO ACTION` | 先 `DELETE FROM pallet_placements`，再删主行 |
| **单据编号不可编辑** | `document_no` 是已归档的追溯标识与 MES 上报依据 | 字段只读 |
| **批量删除整批原子** | 避免半成功状态导致台账与实物不一致 | 先全量校验再统一提交，任一失败全部回滚 |
| **已发布配方保持不可变** | 直接改写已发布快照并保留旧 `contentHash` 会破坏追溯一致性 | 物料导入不得直接改写已发布配方；存量不一致须经受控修订、重新编译与发布修复 |
| **0052 迁移保障存量码放数据** | 迁移在事务内执行，关闭外键不会生效，直接删父表会失败 | 参照 0048 先备份子表、重建父子表后恢复数据，并覆盖带历史码放记录的升级回归 |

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
| `Pallet.UpdateOrder` | `Pallet.Change` | Elevated | 否 | 否 | 是 |
| `Pallet.DeleteOrder` | `Pallet.Change` | High | **是** | 是 | 是 |
| `Pallet.BatchDeleteOrders` | `Pallet.Change` | High | **是** | 是 | 否（每条自带） |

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

高风险确认弹窗的提交按钮必须阻止原生表单重复提交，一次点击只能触发一次
`confirm` 事件；父页面必须通过 `externalBusy` / `externalError` 传入执行中状态
与错误信息，避免首次命令仍在执行时被重复或误关闭。

---

## 4. 台账可见性

- 默认查询**排除** `status='Deleted'` 的单据；
- 新增查询参数 `includeDeleted`（默认 `false`），供追溯场景查看；
- 生产统计（`ProductionOrderSummary`）不计入已删除单据。

---

## 5. 验收条件

| 编号 | 条件 |
| :--- | :--- |
| AC-01 | 未码放单据仅可使用工位当前绑定且启用状态的托盘；试图改绑其他托盘被拒并返回中文提示，前端不提供其他托盘选项 |
| AC-02 | 未码放单据可改成品，配方按新成品重算且 `TotalBoxes` 相应变化 |
| AC-03 | 已码放单据改托盘/成品被拒，返回含处置指引的简体中文提示 |
| AC-04 | 备注可写入、可清空，超过 512 字符被拒 |
| AC-05 | 软删除后状态为 `Deleted`，业务行保留，台账默认不显示 |
| AC-06 | 物理删除后单据行与码放记录均消失 |
| AC-07 | **物理删除在产单据后，引用工位复位为 `Empty` 且 `current_cycle_id IS NULL`，可立即重新开单** |
| AC-08 | 批量删除为原子操作，任一失败则全部回滚 |
| AC-09 | 删除命令强制要求近期重认证与填写原因 |
| AC-10 | 版本冲突时返回明确中文提示，不产生部分写入 |
| AC-11 | 批量软删除混入已删除单据时整批取消，不静默跳过，不产生部分写入 |
| AC-12 | 删除在产单据时若仍有在途放料纸箱预占或未完成放料任务则被拒；历史已完成单据不被当前工位的新周期误伤 |
| AC-13 | 编辑、删除成功后写入对应 Outbox 变更事件；仅实际承载被删周期的工位才同步矩阵投影与叉车生命周期 |
| AC-14 | 0052 迁移在事务内、外键开启时，对已有生产单据及码放记录的数据库成功升级并保留全部数据 |
| AC-15 | 已发布配方不因物料导入被直接改写 JSON 或保留失配旧哈希；旧版导入造成的存量失配可通过受控修订重新编译发布修复 |
| AC-16 | `verify-frontend.ps1` 默认只验证构建产物，不修改 `backend/src/Domec.DPS.Server/wwwroot`；需要同步时显式传入 `-SyncWwwroot` |
| AC-17 | 被门禁或执行器拒绝的删除不再消耗实时事件序号；Outbox 写入失败时编辑内容与批量删除/工位复位全部回滚并保留中文错误提示 |
| AC-18 | 高风险确认弹窗单次点击仅触发一次确认；执行中正确禁用按钮并展示外部错误，不因首次命令收尾而关闭新打开的确认弹窗 |

---

## 6. 验证策略

| 层级 | 命令 |
| :--- | :--- |
| 领域 | `dotnet test backend\tests\Domec.DPS.Domain.Tests --filter PalletCycleEditDelete` |
| 持久 | `dotnet test backend\tests\Domec.DPS.Persistence.IntegrationTests --filter "PalletCycleDelete|ProductionOrderMigration"` |
| 运行时 | `dotnet test backend\tests\Domec.DPS.Runtime.Tests --filter PalletOrder` |
| 契约 | `dotnet test backend\tests\Domec.DPS.Contract.Tests` |
| 前端 | `pnpm --dir frontend exec vitest run tests/unit/command-gates.spec.ts` 及相关组件测 |
| 构建门禁 | `powershell -NoProfile -File ./eng/verify.ps1 -Profile Build` |

因涉及数据库迁移，正式交付前需补 `-Profile Full`。

## 第五轮复审验收

- 首箱已预占或放料任务未结束时，门禁和执行器拒绝更换成品、托盘，允许修改备注。工位锁定时仅允许锁定成品。
- 成品变更提交后同步当前工位的配方编码、总层数与总箱数，事务失败不触发同步。
- 修复中断且只有未发布的新修订时，重试必须明确阻断并保留人工修订。验证使用隔离数据库注入发布失败。
- 本候选包含迁移、契约及恢复行为，执行 Full Evidence，不涉及现场操作。
