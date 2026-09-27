---
documentId: DPS-WI-MATERIAL-DOMAIN
title: 纯粹物料管理主数据与生命周期安全删除机制 (API 3.0.0-candidate)
version: 1.0.0
status: Completed
canonical: false
---

# 纯粹物料管理主数据与生命周期安全删除机制

## 目标

落实经深度架构复审冻结的纯粹物料管理（Work Item: `material-domain`）：
1. **纯粹主数据边界**：仅维护实体自身规格参数与状态（`Code`, `Name`, `Spec`, `Kind`, `UnitOfMeasure`, `LengthMm`, `WidthMm`, `HeightMm`, `TareWeightKg`, `Barcode`, `Gtin`, `EnabledForPalletizing`, `Notes`, `Status`），不引入 `BarcodeRuleId` 与 `StorageType`；
2. **包装自重严格语义**：`TareWeightKg` 仅用于 `Packaging` 且仅作为空箱自重，成品物料（`FinishedGoods`）严禁配置；
3. **API 3.0.0-candidate 契约 Major 升级与 Bootstrap 双版本独立解耦**：状态机加严（禁止逆向回退至 NeedsMapping、在编/停用锁定编码）遵循版本策略升级 API 契约至 `3.0.0-candidate`（Realtime 维持 `2.1.0-candidate`），HMI 分别比对；
4. **Presence Tracking 规格型号安全防丢值**：服务端通过原始 JSON Payload 判定 `spec` 属性是否存在，缺席更新保留现有值，显式 null 置空，显式字符串更新，防止客户端元数据伪造；
5. **多表事实引用检查与物理删除双重防线**：`Material.Delete` 门禁与 Single Writer 执行器联合拦截，仅允许删除处于 `NeedsMapping` 草稿态且无业务引用的物料；
6. **配方反向引用稳定分页与详情响应**：实现 `/api/v1/materials/{id}` 详情与 `/api/v1/materials/{id}/recipe-usages` 分页查询（`pageSize` 钳位 `[1, 100]`，排序 `ORDER BY rv.code ASC, rv.revision DESC, rv.recipe_version_id ASC`）；
7. **停用能力解耦与配方失效联动**：停用物料（`Active -> Inactive`）跳过能力校验，但联动使关联配方失效（`NeedsRevalidation`）；
8. **前端四阶段状态机与数据字典集成**：迁移 `0021` 注册封闭字典 `MaterialStatus`（在役、草稿、已停用），全面接入 `DictSelect` / `DictTag`；界面收敛移除 `Barcode/GTIN`、`码垛资格`、`生产批次引用` 与内部 `Version` 展示，纯化简体中文工业文案。

## 门禁语义（与 operation-gate-matrix 一致）

| 命令/查询 | 类型 | 权限 | 风险 | Reauth | ExpectedVersion | targetStateEvidence | 运行时状态 | 分页 |
|---|---|---|---|---|---|---|---|---|
| Material.Save | Command | Material.Edit | Normal | 否 | 更新时是 | 是 | Ready/Paused/Maintenance | N/A |
| Material.Delete | Command | Material.Edit | Elevated | 否 | 强制必填 | 是（NeedsMapping且无引用） | Ready/Paused/Maintenance | N/A |
| MaterialDetail | Query | Material.Read | Low | 否 | 否 | 否 | 全部 | None |
| MaterialRecipeUsages | Query | Material.Read | Low | 否 | 否 | 否 | 全部 | Server |

## 核心业务规则

- **编码不可变**：处于 `Active` 或 `Inactive` 状态的物料，编码 `Code` 严禁修改（`MaterialCodeImmutable`）；处于 `NeedsMapping`（草稿态）允许修改编码；
- **状态流转单向加严**：一旦进入 `Active` 或 `Inactive`，严禁逆向退回 `NeedsMapping`（`InvalidStatusTransition`）；
- **删除草稿安全防线**：仅允许物理删除处于 `NeedsMapping` 状态的物料（`OnlyDraftMaterialCanBeDeleted`）；若存在配方引用拒绝（`MaterialReferencedByRecipe`）；若存在批次或托盘周期引用拒绝（`MaterialReferencedByProduction`）；
- **能力校验解耦**：仅当目标状态为 `Active` 且 `EnabledForPalletizing == true` 时强制校验 Packaging Capability；停用物料或草稿物料保存时跳过能力校验；
- **配方联动失效**：物料参数变更或停用时，必须通过 `SqlSugarMaterialRepository.SaveAndInvalidateRecipesAsync` 触发关联已发布配方版本进入 `NeedsRevalidation`。

## 验收矩阵

| 验证项 | 级别 | 预期结果 |
|---|---|---|
| 领域状态机与编码防呆 | Domain Tests | 草稿可改编码，在役/停用锁定编码；逆向退回 NeedsMapping 抛异常；成品配自重抛异常 |
| 规格型号 Presence Tracking | Integration Tests | 缺席保留现存规格；显式 null 置空；客户端伪造 specSpecified 被无视 |
| 停用物料能力校验放行与配方失效 | Integration Tests | 能力过期下仍可停用物料；停用成功后关联配方变为 NeedsRevalidation |
| Material.Delete 物理删除双重拦截 | Integration Tests | 仅 NeedsMapping 且无引用可删；在役/停用拒绝；有配方/批次/托盘引用拒绝；并发版本冲突回滚 |
| 反向引用多列稳定排序与钳位 | Integration Tests | pageSize 超过 100 钳位；多列排序结果稳定 |
| Bootstrap 双版本独立解耦 | Frontend Tests | 独立校验 API 3.0.0 与 Realtime 2.1.0；测试夹具对齐；版本不符触发 VersionMismatch |
| 前端四阶段操作与错误分流 | Frontend Tests | 各状态操作按钮受控呈现；表单提交失败不关闭弹窗、不丢失输入 |
| 官方全量门禁与 Evidence | Full Profile | `eng/evidence.ps1 -Profile Full -WorkItemId material-domain` 100% 通过并生成 evidence.json |
