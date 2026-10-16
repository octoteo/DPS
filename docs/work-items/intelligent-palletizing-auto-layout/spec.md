---
documentId: DPS-WI-INTELLIGENT-PALLETIZING-AUTO-LAYOUT
title: 码垛通用智能自动布局引擎重构与物料切换自适应交互
version: 1.0.0
status: Implemented
canonical: false
---

# 码垛通用智能自动布局引擎重构与物料切换自适应交互

## 目标与范围

```mermaid
flowchart LR
  缺陷识别[识别旧箱数强绑架与静态引擎脆性] --> 领域重构[建立 ILayoutTopologyStrategy 算子池]
  领域重构 --> 模式扩充[新增对角风车与四方风车算法]
  模式扩充 --> 容灾保底[构建 Fallback Guarantee 绝对保底链]
  容灾保底 --> 契约增强[自描述中文工艺名与多维指标]
  契约增强 --> 交互自适应[物料切换防呆横幅与无锁死求解]
  交互自适应 --> 验证交付[单元测试 / 契约检查 / Full Evidence PASS]
```

- **第一性原理与工业痛点**：
  1. 码垛智能排布的本质是**根据托盘承载边界与纸箱三维物理尺寸，自动求解并推荐最优拓扑与理论最大装载箱数**。原系统盲目将已有配方的旧图层箱数强制绑定给新规格，导致小箱切换为大箱（如 `550×410`）时引发 400 异常拦截卡死。
  2. 原后端排布逻辑为紧耦合的静态类，无法灵活扩展工业通用的风车互锁（Pinwheel）算法，缺乏容灾降级保障。
  3. 贯彻高可用（HA）与高扩展（Extensibility）设计哲学：
     - **领域层**：建立策略化通用排布引擎 `PalletLayoutEngine`，开放 `ILayoutTopologyStrategy` 算子池，扩充对角风车（Diagonal Pinwheel）与四象限风车（FourQuadrantPinwheel），引入保底容灾降级链（只要尺寸合法 100% 保证有解）；
     - **契约层**：扩展自描述元数据（中文工艺名、拓扑族系、利用率、偏心距），消除前端硬编码映射；
     - **交互层**：彻底解除传参旧箱数锁死，增加纸箱规格变更碰撞防呆横幅与一键排布联动，提供纯中文候选卡片。
- **重构范围**：
  - `backend/src/Domec.DPS.Domain/Recipes/Layout/`（全新策略体系与编排引擎）
  - `backend/src/Domec.DPS.Domain/Recipes/RecipeCompiler.cs`（委托 Facade 兼容）
  - `backend/src/Domec.DPS.Contracts/Recipes/RecipeContracts.cs`（自描述契约）
  - `backend/src/Domec.DPS.Server/Endpoints/RecipeEndpoints.cs`（接口降级容灾）
  - `frontend/src/contracts/domain.ts` 与 `schemas.ts`（前端契约模型）
  - `frontend/src/modules/recipes/RecipesView.vue`（物料联动与传参解耦）
  - `frontend/src/modules/recipes/components/RecipeInspectorPanel.vue`（中文候选与多维指标）
  - `frontend/src/simulator/create-simulator-services.ts`（仿真器逻辑对齐）
  - `backend/tests/` 与 `frontend/tests/`（全套单元测试）
- **非目标**：修改机器人运动学路径规划轨迹、变更托盘物理基准尺寸。

## 决策与接口

| 边界 | 规则 |
|---|---|
| 引擎架构 | 采用策略模式（Strategy Pattern），所有拓扑实现 `ILayoutTopologyStrategy`，通过 `PalletLayoutEngine` 统一调度与物理防穿透检验 |
| 容灾保底 | 构建 `Fallback Guarantee` 降级链：若指定目标或严格互锁无解，自动降级为理论最大物理容量方案并附带诊断提示，严禁抛出 400 ValidationProblem 中断操作 |
| 交互传参 | 点击“智能自动布局”时默认不传 `targetBoxesPerLayer`，以求解托盘最大装载量为默认行为；支持在面板中可选微调目标箱数 |
| 物料防呆 | 切换包装纸箱导致当前坐标干涉/越界时，顶部弹出防呆横幅，提供“一键应用推荐排布”快速恢复通道 |
| 规范文案 | 候选方案完全由后端输出自描述中文工艺名（如“对角风车互锁”、“纵向二分正交”），严禁在界面直接暴露内部英文枚举代号 |

## 验收与验证

| ID | 条件 | 验证依据 |
|---|---|---|
| WI-PAL-001 | 切换大纸箱规格（如 `550×410`）时，自动布局秒级成功求解出 6 箱合法候选（含对角风车与正交方案），绝不报 400 校验异常 | 领域单测与接口测试 |
| WI-PAL-002 | 所有算子生成的候选 100% 满足 0 碰撞、0 越界、指定标签面 100% 朝外 | 物理几何单测 |
| WI-PAL-003 | 指定超标目标箱数（如 100 箱）时，系统自动优雅降级为最大可能方案并带有诊断记录，保证 100% 可用性 | 容灾降级单测 |
| WI-PAL-004 | 前端界面在物料变更发生几何冲突时展示防呆横幅，候选方案卡片展示规范中文与利用率指标 | 组件测试与 E2E 验证 |
| WI-PAL-005 | Canonical Full 10 通道验证全量 PASS | `eng/evidence.ps1 -Profile Full` |
