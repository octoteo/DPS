---
documentId: production-pallet-orders
title: 生产管理托盘码垛单据与托盘主数据联动
status: Active
---

# 生产管理托盘码垛单据与托盘主数据联动

## 操作与验收

| 场景 | 操作与预期 |
| --- | --- |
| 通用单据编号引擎 | 通过 `IDocumentNumberGenerator` 与 `document_number_sequences` 在 Single Writer 事务内按单据类型与日期周期原子生成唯一单据编号（如 `PRD-20261207-0001`）。 |
| 关联托盘开工 | 在「生产管理」新建码垛单据或工位开工时，必须从「托盘管理」选中一个启用状态（`Active`）的托盘，否则拒绝开工。单据固化托盘编码、名称、尺寸（长×宽×高）与最大载重快照。 |
| 自动线扫码开单 | S2 / PickDone 自动调度开启新托盘周期时，自动读取目标工位绑定的默认启用托盘生成带正式单据编号的生产单据并记入当天台账。 |
| 每日单据台账留存 | 「生产管理」默认展示码垛单据台账，支持按业务日期（默认当天）、状态、托盘与关键字筛选。托盘满垛并清线离位后，单据转为已完工/提前结垛永久保留，不删除。 |
| 托盘删除保护 | 托盘管理删除托盘时，按 `pallet_id` 精确校验 `pallet_stations` 与 `pallet_cycles` 引用，存在关联则阻止删除（`PalletReferencedByProduction`）。 |

## 约束

- 保留已发布迁移 `0048` 原样，新增 `0049_production_orders_and_pallet_binding.sql` 为历史 `pallet_cycles` 回填唯一 `document_no` 与 `business_date`。
- 物理工位（`pallet_stations`）继续承载西门子 PLC 槽位与「标定管理」坐标索引，不改变标定管理机制。
- 同步更新 `contracts/operation-gate-matrix.json`、`openapi.json`、`pallet-station-changed.schema.json`、`traceability.json` 与前端 `api-types.ts`、`schemas.ts`。
- 前端界面严格遵守 `DESIGN.md`：单据编号、托盘编码与尺寸使用 `--dps-font-mono`，表单控件统一 `36px` 高度与 `min-width: 0`，禁止暴露内部 `Version`。

## 验证

涉及数据库迁移、API 契约与跨层调度，交付前在隔离干净工作区运行 `eng/evidence.ps1` 完成软件验证并生成 `evidence.json`，并通过 Playwright 无头浏览器验证 `1024×768` 与 `1280×800` 视口布局无横向滚动条与变形。
