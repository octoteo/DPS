---
documentId: DPS-WI-RECIPE-ALTERNATING-LAYERS-ALL
title: 全部配方模板改成交替层错缝咬合与标签朝外重构
version: 1.0.0
status: Implemented
canonical: false
---

# 全部配方模板改成交替层错缝咬合与标签朝外重构

## 目标与范围

```mermaid
flowchart LR
  配方规格[16套配方模板规格] --> 交替层设计[Pattern A/B 错缝搭接]
  交替层设计 --> 物理校验[0碰撞 / 支撑率>=50% / 重心偏差<=20mm / 标签100%朝外]
  物理校验 -->|通过| 模板更新[recipe-templates.ts]
  模板更新 --> 种子升级[自动平滑升级发布 production.db]
  种子升级 --> 证据门禁[Canonical Full Verify 10通道 PASS]
```

- **第一性原理与工业刚需**：在真实工业物流与自动化码垛作业中，各层完全相同的柱状排布（单层重复）因缺乏层间剪切拉结力而极易发生坍垛。必须采用奇偶交替层（`Alternating`，奇数层 Pattern A，偶数层 Pattern B），通过跨缝咬合（Interlocking / Stretcher Bond）确保垛体刚度与运输稳定性。
- **全量重构范围**：将代码库与运行数据库中的全部 16 套配方模板（12 套基线配方 + 4 套工业示例）统一升级为交替层（`Alternating`）。
- **非目标**：更改现有包装纸箱物理尺寸、改变额定总箱数与垛层数、修改机器人末端轨迹规划。

## 决策与接口

| 边界 | 规则 |
|---|---|
| 层型规则 | 全部配方统一为 `Alternating`，奇数层采用 Pattern A，偶数层采用 Pattern B |
| 错缝咬合 | Pattern B 必须与 Pattern A 形成有效错缝，严禁贯通上下通缝 |
| 标签朝外 | 出厂贴标面保持 `Right`；外周纸箱标签在 Pattern A 与 Pattern B 中均必须 100% 朝向托盘外立面 |
| 层间支撑 | 上层任意纸箱在下层的支撑面积比例必须 $\ge 50\%$（实测达到 50%～100%） |
| 重心稳定性 | Pattern A 与 Pattern B 各层质心距离托盘中心 $(700, 600)\text{mm}$ 的偏离距离 $\le 20\text{mm}$（实测最大偏离仅 $0.3\text{mm}$） |
| 数据库升级 | 种子脚本检测到模板升级为交替层时，自动通过 `Recipe.CreateRevision` 平滑创建新修订并完成发布，保证现场数据一致性 |

## 16 套配方交替层分类矩阵

1. **大件风车十字咬合型（4套）**：`RCP-BASE-F`, `RCP-BASE-G`, `RCP-BASE-K`, `RCP-BASE-L`（693×455 规格，5箱/层）。Pattern B 采用托盘中心 180° 旋转，上下层横竖互锁，支撑率 93.8%，通缝消除率 100%。
2. **重载中大件砌砖互锁型（3套）**：`RCP-BASE-A`, `RCP-BASE-I`, `RCP-HEAVY-LOAD`（550×410 / 615×375 规格，6箱/层）。Pattern B 采用错缝砌砖滑动咬合，支撑率 80.0%～85.4%，通缝消除率 100%。
3. **长箱双列对开端部锁扣型（2套）**：`RCP-BASE-H`, `RCP-PINWHEEL-01`（500×240 规格，12箱/层）。Pattern B 采用列排布交替与端部锁扣反向咬合，支撑率 62.8%，通缝消除率 100%。
4. **高密重载交替型（1套）**：`RCP-BASE-C`（523×275 规格，10箱/层）。Pattern B 采用双列交替错位，支撑率 70.9%，通缝消除率 100%。
5. **3×3 正交交替型（1套）**：`RCP-BASE-J`（450×370 规格，9箱/层）。Pattern B 采用错缝正交互锁，支撑率 84.4%。
6. **现有交替型核验强化（5套）**：`RCP-BASE-B`, `RCP-BASE-D`, `RCP-BASE-E`, `RCP-STD-INTERLOCK`, `RCP-VOL-INTERLOCK`（420×285 / 540×360 规格）。全面核验 Pattern B 支撑率与标签朝外合规性。

## 验收与验证

| ID | 条件 | 验证依据 |
|---|---|---|
| WI-ALT-001 | 16 套配方模板 `layerRuleKind` 全部为 `Alternating` 且均具备完整 Pattern B | 单元测试与模板导出校验 |
| WI-ALT-002 | 全部 16 套配方 0 箱间碰撞，层间支撑率 $\ge 50\%$，重心偏离 $\le 20\text{mm}$ | 几何物理模拟测试脚本 |
| WI-ALT-003 | 外周所有箱位在 Pattern A 与 Pattern B 中均 100% 标签朝外 | 几何规则检测与单元测试 |
| WI-ALT-004 | 生产数据库 `production.db` 成功同步升级发布包含 Pattern B 的新版本 | 数据库版本与契约状态检查 |
| WI-ALT-005 | 仓库 Canonical Full Evidence 10 个通道全面 PASS | `eng/evidence.ps1 -Profile Full` |
