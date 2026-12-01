---
documentId: DPS-WI-BARCODE-LABEL-REFACTOR
title: 条码标签管理功能重构与 BoxFlow 彻底剥离
version: 1.0.0
status: Completed
canonical: false
---

# 条码标签管理功能重构与 BoxFlow 彻底剥离

## 目标

从软件产品工程师视角彻底推倒重来，移除 `box_flows` 表与 `BoxFlow` 领域模型，建立独立完整的 **条码标签管理（Barcode Label Management）** 体系：
1. **领域与持久化重构**：删除 `BoxFlow` 及 `box_flows` 表，建立 `BarcodeLabel` 与 `barcode_labels` 表（去除 `lot_number`、`line_code`、托盘字段及早期虚拟 PLC 6 个 Seq 游标，保留并突出 `WeightKg` 实际重量），坚持**纸箱条码一物一码**。
2. **多源建档接入**：
   - **MES 工单条码查询适配器**：在 `IMesIntegrationClient` 中定义标准工单条码查询契约与配置项，支持按工单号拉取（`Label.SyncFromMes`），未配置或离线时受控降级。
   - **Excel 批量导入与通用导入导出模块**：前端构建通用导入导出公共模块，支持模板下载、列表导出、前端解析校验预览（覆盖列表全部可用字段，兼容两列快捷导入），确认后通过 `Label.BatchImport` Single Writer 批量落库。
   - **产线扫码与人工建档**：CAM-01 扫码时优先查询 `barcode_labels` 继承已建档的物料与工单事实；未命中则自动建档并异步向 MES 补齐。
3. **产线防重与幂等**：真实输送线模式下基于 80ms 消抖 + 四步电平握手 + `Barcode` 一物一码唯一键 + 状态机守卫 + 乐观锁 `Version` 实现严格幂等。
4. **前端与契约重构**：移除 `/api/v1/box-flows*` 及 `BoxFlowChanged`，统一为 `/api/v1/labels` 分页查询与 `BarcodeLabelChanged` 实时事件；重构 `LabelsView.vue` 并同步适配关联页面与全量契约测试。

## 门禁语义（与 operation-gate-matrix 一致）

| 命令/查询 | 类型 | 权限 | 风险 | Reauth | ExpectedVersion | targetStateEvidence | 运行时状态 | 分页 |
|---|---|---|---|---|---|---|---|---|
| Label.Create | Command | Inspection.Write | Normal | 否 | 否 | 否 | 全部 | N/A |
| Label.Update | Command | Inspection.Write | Normal | 否 | 否 | 是 | 全部 | N/A |
| Label.BindMaterial | Command | Inspection.Write | Normal | 否 | 否 | 是 | 全部 | N/A |
| Label.Remove | Command | Inspection.Write | Elevated | 否 | 否 | 是 | 全部 | N/A |
| Label.BatchImport | Command | Inspection.Write | Normal | 否 | 否 | 否 | 全部 | N/A |
| Label.SyncFromMes | Command | Inspection.Write | Normal | 否 | 否 | 否 | 全部 | N/A |
| LabelList | Query | Inspection.Read | Low | 否 | 否 | 否 | 全部 | Server |
| LabelDetail | Query | Inspection.Read | Low | 否 | 否 | 否 | 全部 | None |

## 核心业务规则

- **一物一码**：`barcode` 为全局唯一主键，严禁对 `InProgress`、`Completed`、`Ng`、`Voided` 状态条码重复激活或篡改。
- **重复导入覆盖边界**：Excel 导入或 MES 同步遇到已存在条码时，仅当原标签处于 `Created` 或 `Pending` 状态允许覆盖更新；其他状态一律跳过并反馈冲突明细。
- **机械手安全守卫**：处于 `Picking`、`HeldByRobot`、`Placing` 阶段的标签严禁编辑、换绑或作废。

## 验收矩阵

| 验证项 | 级别 | 预期结果 |
|---|---|---|
| BarcodeLabel 状态机与一物一码 | Domain Tests | 状态流转、重量更新、机械手守卫、一物一码冲突拦截全部通过 |
| Excel 批量导入与 MES 工单查询 | Runtime Tests | 批量 Upsert 幂等、冲突跳过正确；MES 未配置/离线受控降级 |
| 数据库迁移与仓储 | Persistence Tests | `0043` 迁移后 `box_flows` 表彻底移除，`barcode_labels` 读写与多维分页正常 |
| 契约与 Schema 一致性 | Contract / Frontend | `pnpm check:contract-drift` 零漂移，OpenAPI 与 Realtime Schema 同步更新 |
| 官方全量验证门禁 | Full Profile | `./eng/verify.ps1 -Profile Full` 100% 通过 |
