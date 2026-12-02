---
documentId: DPS-WI-MATERIAL-BOM-MANAGEMENT
title: 标准头-体物料清单（Material BOM）管理与产线自动解析闭环
version: 1.0.0
status: Implemented
canonical: false
---

# 标准头-体物料清单（Material BOM）管理与产线自动解析闭环

## 目标

承接已完成重构的条码标签管理体系（`BarcodeLabel` / `0043` 迁移），建设标准“头-体（Header-Detail）”反向装箱物料清单模块，打通“基础物料 -> 装箱 BOM -> 纸箱单配方 -> 条码标签与 S1/S2 产线实时过站”的自动化数据闭环：

1. **标准头-体（装箱方案模板）模型与产线唯一性不变量**：
   - `MaterialBomHeader`（`material_bom_headers`）代表一套标准装箱方案，包含包装物料（纸箱）、装箱数量（`PackQuantity`）、单箱标称毛重（`NominalGrossWeightKg`）与单箱标称净重（`NominalNetWeightKg`）；同一款纸箱可建立多套不同装箱规格的 BOM 方案，物理长宽高与空箱皮重严格引用 `materials` 主档；
   - `MaterialBomItem`（`material_bom_items`）维护适用该 BOM 方案的成品物料多对一归属关系及启用状态，实现多成品共享同一装箱方案与参数同步维护；
   - 数据库级部分唯一索引 `ux_material_bom_items_active_fg` 兜底“同一成品同一时刻最多归属 1 条启用明细”。
2. **纸箱单配方非破坏性桥接**：保留既有 `recipe_versions` 与 `RecipeVersionResponse` 契约，通过 `PackagingMaterialId` 精确检索已发布纸箱配方，并修复 `LabelMaterialResolver` 与 `MesEnrichmentWorker` 的成品查配方断点。
3. **产线防死锁运行策略**：
   - 纯条码（`FinishedMaterialCode` 为空）维持 `Pending` 非阻塞放行与 MES 异步富化；
   - 已知成品但缺有效 BOM 或缺纸箱配方时，安全降级放行（`Recipe = null`），S2 自动导向 `Manual` 人工码垛旁路防堵线，并在界面醒目标示引导维护；
   - S1 称重基准按 `标签自身 GrossWeightKg > BOM 方案标称毛重 > 配方标称重量` 优先级解析。
4. **停用物料约束与双模式删除**：
   - 关联 `Inactive` 物料的 BOM 允许保留或导入为停用态，禁止设为启用（`is_enabled = 1`）；
   - BOM 头部与明细均提供单条与批量删除，支持“软停用（释放唯一占用）”与“物理删除”双模式及引用防护。
5. **独立权限**：新增 `Bom.Read` 与 `Bom.Edit` 原子权限。

## 门禁语义（与 `operation-gate-matrix.json` 一致）

| 命令/查询 | 类型 | 权限 | 风险 | Reauth | Reason | ExpectedVersion | targetStateEvidence | 运行时状态 | 分页 |
|---|---|---|---|---|---|---|---|---|---|
| `BomList` | Query | `Bom.Read` | Low | 否 | 否 | 否 | 否 | 全部 | Server |
| `BomDetail` | Query | `Bom.Read` | Low | 否 | 否 | 否 | 否 | 全部 | None |
| `BomUnboundFinishedMaterials` | Query | `Bom.Read` | Low | 否 | 否 | 否 | 否 | 全部 | Server |
| `BomResolve` | Query | `Bom.Read` 或 `Inspection.Read` | Low | 否 | 否 | 否 | 否 | 全部 | None |
| `Bom.CreateHeader` | Command | `Bom.Edit` | Elevated | 否 | 否 | 否 | 是 | Ready/Paused/Maintenance | N/A |
| `Bom.UpdateHeader` | Command | `Bom.Edit` | Elevated | 否 | 否 | 是 | 是 | Ready/Paused/Maintenance | N/A |
| `Bom.DeleteHeader` | Command | `Bom.Edit` | Elevated | 否 | 否 | 是 | 是 | Ready/Paused/Maintenance | N/A |
| `Bom.BatchDeleteHeaders` | Command | `Bom.Edit` | Elevated | 否 | 否 | 否 | 否 | Ready/Paused/Maintenance | N/A |
| `Bom.AddItem` | Command | `Bom.Edit` | Elevated | 否 | 否 | 否 | 是 | Ready/Paused/Maintenance | N/A |
| `Bom.UpdateItem` | Command | `Bom.Edit` | Elevated | 否 | 否 | 是 | 是 | Ready/Paused/Maintenance | N/A |
| `Bom.RemoveItem` | Command | `Bom.Edit` | Elevated | 否 | 否 | 是 | 是 | Ready/Paused/Maintenance | N/A |
| `Bom.BatchRemoveItems` | Command | `Bom.Edit` | Elevated | 否 | 否 | 否 | 否 | Ready/Paused/Maintenance | N/A |
| `Bom.BatchImport` | Command | `Bom.Edit` | Elevated | 否 | 否 | 否 | 否 | Ready/Paused/Maintenance | N/A |

## 验收矩阵

| 验证项 | 级别 | 预期结果 |
|---|---|---|
| BOM 头-体聚合与停用物料约束 | Domain Tests | 分类防错、重量精度校验、`Inactive` 禁启用全部通过 |
| 迁移 `0045` 与部分唯一索引 | Persistence Tests | Schema `0045` 升级通过，支持单纸箱多方案建头，同成品跨方案启用冲突被物理拦截，仓储读写与批量删改正常 |
| 单写者命令、权限门禁与产线联动 | Runtime / Server Tests | `Bom.Read` / `Bom.Edit` 鉴权隔离，物料删除 BOM 引用拦截，S1/S2 自动解析与 `Manual` 旁路通过 |
| 契约、OpenAPI 与 Realtime 闭环 | Contract / Frontend | `BomChanged`、`operation-gate-matrix.json`、`openapi.json`、`check:contract-drift` 零漂移 |
| 双栏前端、批量删除与视口盒模型 | Frontend / Playwright | `/boms` 主从双栏、`ExcelImportModal` 错误阻断、`/labels` 联动在 `1024×768` 无溢出无 `Version` 泄露 |
| 官方全量验证门禁 | Full Profile | `eng/evidence.ps1` 全量 PASS 并生成 `evidence.json` |
