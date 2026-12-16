---
documentId: DPS-WI-SITE-PACKAGING-CONSTRAINTS-SYNC
title: 现场最新包装规格与托盘承载约束同步
version: 1.0.0
status: InProgress
canonical: false
---

# 现场最新包装规格与托盘承载约束同步

## 目标

以 2026-12-16 用户提供的现场“基本信息”图片为最新依据，修正项目中残留的旧托盘限高、载荷、纸箱尺寸与单箱重量阈值。正式 A01 托盘、Operational Capability、工艺基准系统参数、前后端校验、模板和文档须保持一致。

## 现场确认数据

| 项目 | 确认值 | 约束边界 |
|---|---|---|
| 最大纸箱 | 长 693×宽 455×高 525 mm | 5 层瓦楞纸，Active Operational 上限 |
| 最小纸箱 | 长 440×宽 330×高 155 mm | 5 层瓦楞纸，Active Operational 下限 |
| 绿色尺寸 | 长 420×宽 240×高 155 mm | 用户确认只是参考样箱，不作下限或特例 |
| 单箱最大重量 | 29 kg | 配方 `NominalPackedUnitWeightKg ≤ 29` |
| 封胶带宽度 | 60 mm | 现场包装工艺参考，不参与托盘几何计算 |
| 捆扎带 | 宽 13 mm、厚 0.7 mm | 现场包装工艺参考，不参与托盘几何计算 |
| 托盘外形 | 长 1400×宽 1200×高 150 mm | A01 主数据与配方基准 |
| 码垛最高 | 2125 mm，不含托盘 | `maxStackHeightMm=2125`；含托盘物理高度 2275 mm |
| 托盘最大载重 | 3000 kg | 沿用已确认值；图片未给出总载重 |

## 关键决策

1. 配方编译的箱体 Z 坐标从托盘上表面起算，`TotalHeightMm = LayerCount × HeightMm`，因此图片的 2125 mm 直接作为托盘 `maxStackHeightMm`，不得加 150 mm 或录成 2275 mm。
2. Active Operational Capability 采用 `NormalizedHorizontalSides`：长边 440～693 mm、短边 330～455 mm、高 155～525 mm。机械能力单独保留，不把运行准入范围混同为机械极限。
3. B、C、H 历史基线样箱低于最新最小纸箱范围，不再提供给新配方模板；已发布版本保留不可变历史快照，不删除数据。
4. 单箱 29 kg 上限进入配方编译，超过时以 `CartonNominalWeightExceedsSiteLimit` 阻断。前沿容差沿用前端提示与后端阻断，边界值 29 kg、2125 mm 允许。
5. 图片没有托盘总载重、纸箱材料层数字段或胶带、捆扎带业务字段；不推测扩展这些数据。3000 kg 沿用既有确认，胶带与捆扎带仅记录在规格文档。

## 实施范围

- 后端：`RecipeSiteConstraints` 增加可选 `MaximumCartonWeightKg`，真实约束源从 `Recipes:SiteConstraints` 读取并默认 29；配方编译增加超重阻断和回归测试。
- 前端：几何默认上限改为 2125 mm、3000 kg，单箱 29 kg 进入工艺基准与版面分析警告；设置页默认值同步；B、C、H 模板标为历史并排除新建列表。
- 配置：开发、生产示例、安装器和部署工具加入 `MaximumCartonWeightKg=29`。
- 正式数据：A01 码垛限高改 2125；发布 Operational Capability 新修订；补建托盘基准与单箱重量系统参数。
- 文档：更新 canonical 纸箱规范与托盘主数据工作项，记录图片原始数值和未建模的包装工艺参考。

## 验收

1. 定向领域、运行时、前端类型与组件测试通过，覆盖 29 kg 与 29.001 kg、2125 mm 默认值及历史模板集合。
2. `eng/verify.ps1 -Profile Build` 通过；生产部署后正式健康、版本同态、schema 不变。
3. 正式 Bootstrap 仍 Healthy；A01 回读 1400×1200×150、限高 2125、载重 3000 且 Active；A101 PLC 观测在线。
4. 正式 Operational Capability 新修订 Active，旧修订 Superseded；系统参数回读为最新值。
5. 现有超出新范围的历史物料与已发布配方不静默删除或改写；在交付说明中列出受影响数量与后续处置边界。
