---
documentId: DPS-WI-PALLET-MASTER-INTEGRATION
title: 托盘主数据接入与生产开单能力恢复
version: 1.0.0
status: InProgress
canonical: false
---

# 托盘主数据接入与生产开单能力恢复

## 1. 目标

将托盘规格从「配置文件硬编码」转为「读取托盘主数据」，并恢复生产管理的新建单据能力。

### 目标变化图

```mermaid
flowchart LR
    A["配置文件 1200×1000×2000<br/>1500kg（过时）"] --> B["托盘主数据 1400×1200<br/>码垛限高 2000<br/>3000kg（现场实测）"]
    C["自由文本成品编码<br/>586 项不可用"] --> D["下拉 11 项<br/>均有已发布配方"]
    E["isPalletPresent 无来源"] --> F["PLC 20 点自动回读"]
    G["开单需分别选托盘与工位"] --> H["工位绑定托盘<br/>选工位即带出"]
```

### 术语

| 中文概念 | Code / API 映射 | 本工作项定义 |
| :--- | :--- | :--- |
| 托盘可用承载区 | `pallets.length_mm` / `width_mm` | 1400 × 1200，非外廓尺寸 |
| 托盘本体厚度 | `pallets.height_mm` | 150，非码垛限高 |
| 码垛限高 | `pallets.max_stack_height_mm`（新增） | 2000，托盘 + 全部箱体总高上限 |
| 基准托盘规则 | `PalletBackedRecipeConstraintSource` | 方案 C：全部启用托盘规格必须一致，否则 fail-closed |
| 工位托盘绑定 | `pallet_stations.pallet_id` | 路线 A，一工位一托盘，UI 隐藏托盘选择 |

---

## 2. 范围

### 包含

1. `pallets` 新增 `max_stack_height_mm` 列与默认值
2. 删除测试用工位 `P01`
3. 20 个工位绑定对应托盘（`A101→A01` … `B110→B10`）
4. 新增 `PalletBackedRecipeConstraintSource`，配方几何改读托盘主数据（方案 C）
5. 移除 `appsettings` 中过时的 `PalletSpecification` 段
6. PLC 20 个「托盘感应」点位回读，自动同步 `is_pallet_present`
7. 新增「可开单成品」查询端点，前端改为下拉
8. 生产管理页移除托盘下拉（路线 A）

### 不包含

- 删除 `pallets` 表或 `Pallet` 领域实体（保留双实体）
- 修改 PLC 程序或点位地址
- 配方内容本身的调整（仅重新评估）
- MES 托盘上报逻辑变更

---

## 3. 关键决策与依据

### 决策 1：`max_stack_height_mm` 独立于 `height_mm`

`height_mm` 表示托盘本体厚度（现场实测 150mm），`max_stack_height_mm` 表示码垛总高上限（2000mm）。二者语义不同，不可合并。

**依据**：`RecipeCompiler.cs:57-58` 的 `NominalPalletLengthMm/WidthMm` 常量与 `PalletSpecificationSnapshot.MaximumHeightMm` 字段表明，配方编译需要的是「可用面积 + 总高上限 + 载重」，而非托盘厚度。

### 决策 2：基准托盘采用方案 C（全一致，否则 fail-closed）

**依据**：`IRecipeConstraintSource.ReadAsync(CancellationToken)` 接口无托盘参数，`recipe_versions` 表无托盘绑定字段。架构上所有配方共用一套全局托盘边界。方案 C 是对该事实的严格化表达，避免基准静默漂移。

### 决策 3：保留托盘实体，仅 UI 隐藏选择

**依据**：`PalletStationCommandExecutors.cs:99-105` 强制要求 `RequireActivePalletSnapshotAsync`；托盘编码参与 PLC 下发与 MES 上报。删除实体属破坏性契约变更，风险与收益不成比例。

### 决策 4：PLC 回读只判 true/false

**依据**：现场确认传感器为开关量。读失败时保持原值，避免通信抖动误清托盘状态。

---

## 4. 验收条件

| 编号 | 条件 | 验证方式 |
| :--- | :--- | :--- |
| AC-1 | `pallets.max_stack_height_mm` 存在且 20 条均为 2000 | SQL 查询 |
| AC-2 | 工位表仅 20 条（`P01` 已删） | SQL 查询 |
| AC-3 | 20 个工位 `pallet_id` 均非空且对应托盘存在 | SQL 关联查询 |
| AC-4 | 12 个配方 `eligibility_status` 不再因 SITE-009 为 `NotEvaluated` | 重启后端后查询配方接口 |
| AC-5 | `RCP-BASE-C`(1250, 1012.5) 在 1400×1200 内通过几何校验 | 配方编译结果 |
| AC-6 | 修改任一托盘规格不一致时，配方编译 fail-closed | 手工改库验证 |
| AC-7 | PLC 置位后对应工位 `is_pallet_present` 变 1 | 真实硬件或标记 BLOCKED_ENVIRONMENT |
| AC-8 | 成品下拉返回 11 项 | 接口调用 |
| AC-9 | 新建单据不再出现托盘下拉，选工位自动带出托盘 | UI 实测 |
| AC-10 | `./eng/verify.ps1 -Profile Build` 通过 | 命令执行 |

---

## 5. 约束与风险

| 风险 | 缓解 |
| :--- | :--- |
| DI 生命周期冲突：`IRecipeConstraintSource` 为 Singleton，`IPalletRepository` 为 Scoped | 在 `ReadAsync` 内用 `IServiceScopeFactory` 解析，或调整注册为 Scoped |
| 移除配置后配方全部 Unconfigured | 先建好新约束源并验证，再移除配置段 |
| 方案 C 误阻断 | 错误日志输出不一致的托盘编码与具体字段 |
| PLC 回读需真实硬件 | 无硬件时记 `BLOCKED_ENVIRONMENT`，不以模拟器宣称完成 |

---

## 6. 现场待确认

| 项 | 状态 |
| :--- | :--- |
| 托盘可用承载区 1400×1200 | 已由用户确认 |
| 托盘本体厚度 150mm | 已现场实测 |
| 托盘最大载重 3000kg | 已由用户给定 |
| 码垛限高 2000mm | 已由用户确认沿用原配置值 |
| PLC 20 点托盘感应 | 已由用户确认真实接线 |
