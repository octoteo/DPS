---
documentId: DPS-WI-PALLET-MASTER-DATA
title: 纯托盘基础资料管理与数据字典集成 (Pallet Master Data)
version: 1.0.0
status: Implemented
canonical: false
---

# 纯托盘基础资料管理与数据字典集成

## 目标

落实经多轮架构与业务审阅冻结的纯托盘基础资料管理模块（Work Item: `pallet-master-data`）：

1. **纯粹基础资料边界**：在独立主数据表 `pallets` 中维护托盘编码（`Code`）、名称（`Name`）、所属区域（`Area`）、长宽高尺寸（`LengthMm`、`WidthMm`、`HeightMm`）、最大载重（`MaxLoadKg`）、状态（`Status`）与备注（`Notes`），不掺杂运行态控制、配方绑定或坐标标定参数。
2. **与现有运行态工位的清晰隔离**：保留后端既有运行态表（`pallet_stations`、`pallet_cycles`、`pallet_placements`、`place_tasks`）与运行态接口（`/api/v1/pallet-stations`、`Pallet.StartCycle`、`Pallet.RequestClear`、`Pallet.ConfirmCleared`）；前端 `/pallets` 路由（`PalletsView.vue`）整体替换为纯基础资料管理页面。
3. **严守不猜测生产值原则**：数据库迁移 `0022` 预置 `A01～A10`、`B01～B10` 共 20 条初始记录，仅初始化编码、名称与区域，尺寸与最大载重置为 `NULL`，初始状态设为 `Inactive`（停用）；前后端双重强制要求补齐有效正数尺寸与最大载重后方可切换为 `Active`（启用）。
4. **数据字典正向强校验与反向引用保护**：
   - 注册封闭系统字典 `PalletStatus`（`Active` 启用、`Inactive` 停用）与可扩展系统字典 `PalletArea`（内置核心项 `A`、`B`）；
   - `Pallet.Save` 强校验 `Area` 存在于 `PalletArea` 字典，且新建、变更区域或启用托盘时目标区域必须处于启用态（`is_enabled = 1`），同时允许区域停用后既有托盘保留原区域执行停用；
   - `DictData.Delete` 在单写者事务内校验 `pallets.area` 反向引用，已被托盘引用的区域字典项禁止删除（`DictItemReferencedByPallet`）。
5. **乐观锁并发控制、编码不可变与删除引用复核**：
   - `Pallet.Save` 以 `palletId` 区分新建（禁止携带 `expectedVersion`）与更新（强制携带 `expectedVersion`）；
   - 托盘编码创建后由后端强制不可修改（`PalletCodeImmutable`）；
   - `Pallet.Delete` 仅允许删除 `Inactive` 状态托盘，并在同一数据库事务内复核 `pallet_stations`、`pallet_cycles`、`place_tasks` 引用（`PalletReferencedByProduction`）。
6. **前端终态对账与纯中文失败反馈**：
   - 前端筛选器使用 `<DictSelect clearable>` 提供空值“全部区域 / 全部状态”选项；
   - 表单不设手填“变更原因”输入框，由系统命令与审计机制记录操作事实；
   - 命令提交后等待终态 `Completed`，所有失败码映射为纯正简体中文提示，不向界面暴露内部 `Version` 或英文错误码。

## 门禁语义（与 `operation-gate-matrix.json` 一致）

| 命令/查询 | 类型 | 权限 | 风险 | Reauth | Reason | ExpectedVersion | targetStateEvidence | 运行时状态 | 分页 |
|---|---|---|---|---|---|---|---|---|---|
| `PalletList` | Query | `Pallet.Read` | Low | 否 | 否 | 否 | 否 | 全部 | Server |
| `PalletDetail` | Query | `Pallet.Read` | Low | 否 | 否 | 否 | 否 | 全部 | None |
| `Pallet.Save` | Command | `Pallet.Change` | Elevated | 否 | 否 | 更新时必填 | 是 | Ready/Paused/Maintenance | N/A |
| `Pallet.Delete` | Command | `Pallet.Change` | Elevated | 否 | 否 | 强制必填 | 是（停用且无引用） | Ready/Paused/Maintenance | N/A |

## 核心业务规则

- **编码规范化与不可变**：编码去除首尾空格后 `1..32` 字符（仅允许字母、数字、`_`、`-`），统一转大写存储并建立唯一索引（`DuplicatePalletCode`）；创建后严禁修改编码（`PalletCodeImmutable`）。
- **启用规格完整性**：当 `Status == Active` 时，`LengthMm`（`100..5000`）、`WidthMm`（`100..5000`）、`HeightMm`（`10..1000`）、`MaxLoadKg`（`1..10000`）必须全部非空且在有效范围内（`PalletSpecificationIncomplete`）；`Status == Inactive` 时允许留空（若填写则必须在有效范围内）。
- **删除保护**：仅 `Inactive` 状态托盘可删除（`ActivePalletCannotBeDeleted`）；事务内检查 `pallet_stations`（非 Empty 或存在活动周期）、`pallet_cycles`、`place_tasks` 引用，存在引用则拒绝删除（`PalletReferencedByProduction`）。
- **字典联动保护**：`PalletArea` 扩展字典项被托盘引用时，禁止物理删除（`DictItemReferencedByPallet`）。

## 验收矩阵

| 验证项 | 级别 | 预期结果 |
|---|---|---|
| 领域实体与启用规格校验 | Domain Tests | 编码规范化、编码不可变、未补齐尺寸/载重禁止启用、尺寸范围越界拦截 |
| 迁移 `0022` 与 20 条初始种子 | Persistence Tests | `A01～B10` 共 20 条初始记录状态为 `Inactive`、规格为 `NULL`；字典种子完整 |
| 保存、并发、引用删除与字典保护 | Server Integration Tests | 重复编码、过期版本、启用态删除、生产引用删除、非法/停用区域、删除被引用区域字典项均被拦截 |
| 契约与 OpenAPI 一致性 | Contract Tests | `operation-gate-matrix.json`、`openapi.json`、`api-types.ts` 与前后端门禁零漂移 |
| 前端列表、表单与中文错误映射 | Frontend Unit/Component Tests | 字典筛选 `clearable`、表单校验、失败提示纯中文化且不关闭弹窗、无 `Version` 暴露 |
| 官方全量门禁与 Evidence | Full Profile | `eng/evidence.ps1 -WorkItemId pallet-master-data -Profile Full` 通过并生成 `evidence.json` |
