---
documentId: DPS-WI-RECIPE-ENGINE
title: 配方引擎与不可变生产快照
version: 1.0.0
status: Completed
canonical: false
---

# 配方引擎与不可变生产快照

## 目标领域图

```mermaid
flowchart LR
    物料[成品与包装物料修订] --> 草稿[RecipeVersion Draft]
    能力[Active Operational Capability] --> 草稿
    草稿 --> 排布[确定性 LayerPattern 候选]
    草稿 --> 校验[几何 / 标签 / 能力校验]
    排布 --> 校验
    校验 --> 发布[原子发布]
    发布 --> 快照[ExpandedPalletLayout + Dependency Snapshot + Hash]
    快照 --> 资格[ProductionEligibility]
    资格 --> 周期[后续 PalletCycle 精确绑定]
```

| 中文概念 | Code / Contract | 不变量 |
|---|---|---|
| 配方版本 | `RecipeVersion` | 已发布版本不可原地修改或删除 |
| 层型 | `LayerPattern` | 层内顺序唯一、连续，箱位使用托盘局部坐标 |
| 层规则 | `LayerRule` | 单层重复与奇偶层交替可确定性展开 |
| 整托箱位表 | `ExpandedPalletLayout` | 发布时冻结；生产 Runtime 不调用自动排布 |
| 生产资格 | `ProductionEligibility` | 与内容生命周期分离；TBC 未关闭时 fail-closed |
| 内容哈希 | `contentHash` | 对 canonical payload 计算 SHA-256，相同输入必得相同结果 |

## 范围

- 新增配方 Domain、确定性布局生成器、全量发布校验和不可变发布快照。
- 包装尺寸只读取 `Material`；发布冻结成品/包装物料版本与包装尺寸。
- 发布冻结 Active Operational Capability 的 ID、Revision、Version 与校验规则版本。
- `Recipe.SaveDraft`、`Recipe.CreateRevision`、`Recipe.Publish` 全部通过既有 Command Runtime 与 Production Single Writer。
- 新增 `/api/v1/recipes` 列表、`/api/v1/recipes/{id}` 详情和设计期布局候选 Query。
- 新增 `RecipeVersionChanged` Realtime Event，并同步 OpenAPI、Realtime Schema、前端类型、Gate Matrix、Manifest 与 Traceability。
- 交付纯 2D 的配方编辑、候选选择、层规则、整托预览、校验结果与发布操作。
- 在 `0007` 后追加 Migration `0008`，不修改历史 Migration。

## 非目标

- 本工作项不创建 `Batch`、`PalletCycle`、`PlaceTask` 或工位世界坐标；这些由 R4/R7 实现。
- 不猜测 `SITE-008`、`SITE-009` 的抓具、标签、支撑率、重心、有效区域、载荷或最大高度生产值。
- 1400×1200 仅是 nominal 标准托盘画布；在 `SITE-009` 未关闭时不得把 nominal 边界解释为已签署生产有效区域。
- Simulator 与软件测试不替代 HIL、FAT、SAT 或 72h Evidence。

## 生命周期与命令

```mermaid
stateDiagram-v2
    [*] --> Draft
    Draft --> ReviewReady: Recipe.SaveDraft
    ReviewReady --> Draft: Recipe.SaveDraft
    ReviewReady --> Approved: Recipe.SaveDraft
    Approved --> Draft: Recipe.SaveDraft
    Approved --> Published: Recipe.Publish
    Published --> Draft: Recipe.CreateRevision
    Published --> NeedsRevalidation: 依赖变化
    Published --> Disabled: 停止新周期使用
```

| Command | 并发与授权 | 结果 |
|---|---|---|
| `Recipe.SaveDraft` | 新建不带 `expectedVersion`；更新必须带当前版本 | 保存可编辑内容并重新计算派生值与 Validation |
| `Recipe.CreateRevision` | 当前已发布版本与 `expectedVersion` 必须匹配 | 复制为新 `Draft`，历史版本不变 |
| `Recipe.Publish` | `Approved`、近期再认证、原因、当前版本和目标状态证据 | 原子冻结依赖、展开表、资格、Hash 与 Realtime Outbox |

## 发布与资格规则

| 校验域 | 发布 | 生产资格 |
|---|---|---|
| 物料不存在、类型错误、停用或包装尺寸无效 | 阻断 | `Ineligible` |
| Active Operational Capability 缺失或包装尺寸超限 | 阻断 | `Ineligible` |
| 层规则引用缺失、顺序不连续、箱位重叠或 nominal 托盘越界 | 阻断 | `Ineligible` |
| `SITE-008` 抓具、标签、支撑和重心约束未冻结 | 允许形成历史发布快照 | `NotEvaluated`，禁止新生产周期 |
| `SITE-009` 有效区域、高度和载荷未冻结 | 允许形成 nominal 设计快照 | `NotEvaluated`，禁止新生产周期 |
| 所有发布门禁与现场规则均通过 | 允许 | `Eligible` |

## 确定性规则

- 只接受 0°、90°、180°、270°；矩形占用尺寸由旋转确定。
- Grid 与 Orthogonal 候选使用 decimal 毫米、固定遍历顺序和稳定 Tie-breaker。
- Pattern、Placement、LayerRule、Dependency Snapshot 与规则版本先 canonical 排序，再计算 UTF-8 SHA-256。
- 相同输入、相同规则版本与相同依赖版本必须产生相同候选顺序、展开表和 Hash。
- 生产读取接口只返回已冻结 `ExpandedPalletLayout`，不得引用设计期布局生成器。

## 验收矩阵

| ID | 条件 | Evidence |
|---|---|---|
| `WI-RCP-001` | 配方绑定明确成品/包装物料版本，包装尺寸无第二份可编辑输入 | Domain / API Contract Test |
| `WI-RCP-002` | 单层重复与奇偶层交替展开为连续、稳定的整托顺序 | Domain Determinism Test |
| `WI-RCP-003` | 越界、重叠、旋转、层内顺序与 Capability 负向样例逐项阻断 | Domain Validation Test |
| `WI-RCP-004` | 相同输入跨重复执行产生相同候选、展开表与 SHA-256 | Determinism Test |
| `WI-RCP-005` | 发布事务原子冻结依赖、规则、布局、资格、Hash 与 Realtime Outbox | Persistence Integration Test |
| `WI-RCP-006` | 已发布版本不可修改；创建修订不改变历史内容与 Hash | Domain / Persistence Test |
| `WI-RCP-007` | Recipe Query、Command、Realtime、权限与兼容 Contract 同步且 fail-closed | Contract / Authorization Test |
| `WI-RCP-008` | 2D HMI 可完成编辑、候选选择、规则、校验、预览与发布，不依赖 3D | Component / Integration / E2E Test |
| `WI-RCP-009` | `0007` 原地升级到 `0008`，历史 checksum 不变 | Migration Test |
| `WI-RCP-010` | `SITE-008/009` 未关闭时发布快照可审计但生产资格不是 `Eligible` | TBC / Release Gate Test |

## 预期实现映射

| 边界 | 实现位置 |
|---|---|
| Public Contract | `Domec.DPS.Contracts/Recipes`、generated OpenAPI / Realtime Schema |
| Domain | `Domec.DPS.Domain/Recipes` |
| Application | `Domec.DPS.Application/Recipes` |
| Persistence | `Domec.DPS.Persistence.SqlSugar/Recipes`、Migration `0008` |
| Command Runtime | `Domec.DPS.Runtime/Commands/Recipe*CommandExecutor.cs` |
| HTTP / Realtime | `Domec.DPS.Server/Endpoints/RecipeEndpoints.cs`、Realtime Publisher |
| HMI | `frontend/src/modules/recipes` |
