---
documentId: DPS-WI-PALLET-MASTER-INTEGRATION
title: 托盘主数据接入与生产开单能力恢复
version: 1.0.0
status: InReview
canonical: false
---

# 托盘主数据接入与生产开单能力恢复

## 1. 目标

将托盘规格从「配置文件硬编码」转为「读取托盘主数据」，并恢复生产管理的新建单据能力。

### 目标变化图

```mermaid
flowchart LR
    A["配置文件 1200×1000×2000<br/>1500kg（过时）"] --> B["托盘主数据 1400×1200×150<br/>码垛限高 2125（不含托盘）<br/>3000kg（现场确认）"]
    C["自由文本成品编码<br/>586 项不可用"] --> D["可搜索下拉 428 项<br/>均满足真实开单链路"]
    E["isPalletPresent 无来源"] --> F["PLC 20 点自动回读"]
    G["开单需分别选托盘与工位"] --> H["工位绑定托盘<br/>选工位即带出"]
```

### 术语

| 中文概念 | Code / API 映射 | 本工作项定义 |
| :--- | :--- | :--- |
| 托盘可用承载区 | `pallets.length_mm` / `width_mm` | 1400 × 1200，非外廓尺寸 |
| 托盘本体厚度 | `pallets.height_mm` | 150，非码垛限高 |
| 码垛限高 | `pallets.max_stack_height_mm`（新增） | 2125，不含托盘的箱体码垛高度上限；含托盘物理高度 2275 |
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
7. 新增「可开单成品」查询端点，前端改为可搜索下拉
8. 生产管理页移除托盘下拉（路线 A）

### 不包含

- 删除 `pallets` 表或 `Pallet` 领域实体（保留双实体）
- 修改 PLC 程序或点位地址
- 配方内容本身的调整（仅重新评估）
- MES 托盘上报逻辑变更

---

## 3. 关键决策与依据

### 决策 1：`max_stack_height_mm` 独立于 `height_mm`

`height_mm` 表示托盘本体厚度（现场实测 150mm），`max_stack_height_mm` 表示不含托盘的箱体码垛高度上限（最新现场图片确认 2125mm）。二者语义不同，不可合并。

**依据**：`RecipeCompiler.cs:57-58` 的 `NominalPalletLengthMm/WidthMm` 常量与 `PalletSpecificationSnapshot.MaximumHeightMm` 字段表明，配方编译需要的是「可用面积 + 总高上限 + 载重」，而非托盘厚度。

### 决策 2：基准托盘采用方案 C（全一致，否则 fail-closed）

**依据**：`IRecipeConstraintSource.ReadAsync(CancellationToken)` 接口无托盘参数，`recipe_versions` 表无托盘绑定字段。架构上所有配方共用一套全局托盘边界。方案 C 是对该事实的严格化表达，避免基准静默漂移。

### 决策 3：保留托盘实体，仅 UI 隐藏选择

**依据**：`PalletStationCommandExecutors.cs:99-105` 强制要求 `RequireActivePalletSnapshotAsync`；托盘编码参与 PLC 下发与 MES 上报。删除实体属破坏性契约变更，风险与收益不成比例。

### 决策 4：PLC 回读只判 true/false

**依据**：现场确认传感器为开关量。读失败时保持原值，避免通信抖动误清托盘状态。

### 决策 5：可开单成品的判定口径以开单链路为准（不是配方声明成品）

实测 `Pallet.StartCycle` 的真实判定链路为：成品编码 → 生效 BOM → BOM 包装物料 → 按包装物料查已发布配方 → 用 BOM 包装尺寸做几何匹配。整条链路**从不校验 `recipe_versions.finished_material_id`**。

因此「可开单成品」必须按 **BOM 包装物料 → 已发布配方** 判定：

| 口径 | 结果 | 评价 |
| :--- | ---: | :--- |
| 配方声明成品（`recipe_versions.finished_material_id`） | 11 项 | 把 417 个本来能开单的成品挡在外面 |
| 真实开单链路（BOM 包装物料 → 已发布配方） | **428 项** | 与开工命令同源，下拉里每一项都能开单成功 |

**依据**：配方的业务粒度是「包装规格（纸箱）」而非「成品」。同一个纸箱规格 + 同一套码垛配方可承载多个不同成品（如纸箱 5100000548 对应 90 个成品）。若按 11 项做下拉，会重现本次要修复的「无法开单」问题。

### 决策 6：428 项采用可搜索下拉而非原生 select

**依据**：原生 `<select>` 在工控触摸屏上难以快速定位；自由文本输入又会引入不存在的编码。`SearchableSelect` 只允许选中候选、支持键盘操作与模糊过滤，且不引入外部依赖。

### 决策 7（审查后新增）：候选查询与开工共用同一套配方准入规则

审查指出：原实现只按 SQL `MIN(r.code)` 判定，而开工还要做几何匹配、最优配方选择与箱规严格一致校验，两者不一致会造成「下拉选得到、提交被拒」与「显示的配方编码与实际采用的不同」。

**修复**：提取 `ProductionRecipeGate.TryResolve` 作为单一事实来源，候选查询与开工命令均调用它：

```mermaid
flowchart TD
    A["成品编码"] --> B["生效 BOM"]
    B --> C["ProductionRecipeGate.TryResolve"]
    C --> D{"几何匹配 + 最优选择 + 箱规严格相等"}
    D -->|"通过"| E["可开单候选（含真实配方编码）"]
    D -->|"不通过"| F["不列入候选 / 开工拒绝并给出中文原因"]
    E --> G["开工命令同样调用 C"]
```

候选查询因此改为两阶段：SQL 粗筛（生效 BOM + 存在已发布配方）→ 内存精判（复用共享规则）。

### 决策 8（审查后新增）：工位绑定的托盘是唯一权威来源

审查指出：后端优先采用客户端提交的 `palletId`，可绕过工位绑定；前端切换工位时还会保留上一个工位的托盘。

**修复**：
- 后端：以 `station.Configuration.PalletId` 为唯一权威；未绑定则拒绝（`PalletStationPalletBindingRequired`），显式提交不一致则拒绝（`PalletStationPalletBindingMismatch`）。
- 前端：取消「取第一个启用托盘」兜底；切换工位时无条件跟随绑定（未绑定即清空）；未绑定但已就绪的工位不在候选中，并明确列出工位号提示操作员。
- 迁移：20 组绑定纳入 `0056` 迁移，不再依赖手工脚本（否则其他环境仅跑迁移会出现「20 个工位全部无法开工」）。

### 决策 9（第二轮审查后新增）：清线操作必须以「工位当前周期 = 查看的单据」为前提

审查指出（P1-04）：工位编号在时间上会被多个托盘周期复用（A101 完成单据 001 → 换托盘 → A101 生产单据 002）。
原实现仅按 `palletStationId` 匹配工位，查看历史单据 001 时会解析到工位当前状态（属于 002）并展示「申请出垛清线」；
操作员点击后就会以工位最新 `stateVersion` 对单据 002 发起清线，造成现场实物与单据错位。

**修复（三道防线）：**
1. 显示层：新增 `orderDetailStationIsCurrentCycle`，仅当 `station.currentCycle.palletCycleId === orderDetail.palletCycleId` 时展示清线按钮。
2. 提示层：历史单据展示「该单据所属托盘周期已结束，仅可查看」中文原因，而非静默隐藏按钮。
3. 提交层：`openConfirmation` 刷新工位后、`clearPallet` 提交前，均再次比对 `palletCycleId`；不一致则直接取消并报错。

为何不能只依赖 `stateVersion`：版本号只能区分「同一对象的旧版本」，无法区分「已换成另一个托盘周期」，
两者都会表现为版本不匹配或（刷新后）版本匹配，因此必须显式比对周期身份。

### 决策 10（第四轮审查后新增）：物料导入不再原地改写已发布配方

审查指出（P1-04）：`rifeng_material_importer.py` 直接修改已发布配方的 `definition_json`、
`publication_json` 及依赖快照，同时保留旧 `contentHash`，破坏已发布配方的不可变性与生产追溯一致性；
且旧版导入已把关系列改成真实物料、但 JSON 仍指旧物料时，重跑脚本无法进入修复分支。

**修复：**
- 导入脚本只维护物料主数据并生成 `<数据库路径>.recipe-repair-plan.json`，不再对 `recipe_versions` 执行任何 UPDATE；
- 新增离线工具 `backend/tools/RecipeDependencyRepair`：停止后端 Server 后，先演练、再显式 `--apply`；
  工具只读取已发布源版本，通过新增修订、真实 `IRecipeCompilationService` 重编译、
  经仓储乐观锁与 outbox 原子发布新版本，不手写 `contentHash`、不改写已发布源行；
- 检测同时覆盖关系列、定义 JSON、发布快照、行哈希列及用真实编译器复算的哈希，
  因此可识别“关系列已更新但 JSON 仍错误”与“JSON 已改但哈希仍是旧的”两类存量脏数据；
- 历史已发布版本保持不可变，自动修复仅作用于每个配方族最新已发布版本；非 Published 或存在较新修订时提示人工处理。

### 决策 11（第四轮审查后新增）：普通验证不修改后端静态资源

审查指出（P2）：`verify-frontend.ps1` 自动同步并清理 `backend/src/Domec.DPS.Server/wwwroot`，
导致只读验证改变工作区与运行资产。

**修复：** `verify-frontend.ps1` 默认仅执行类型检查、测试与构建，不改写 `wwwroot`；
需要本地联调同步时显式加 `-SyncWwwroot`，或单独执行 `eng/sync-frontend-to-wwwroot.ps1`。

---

## 4. 验收条件

| 编号 | 条件 | 验证方式 | 状态 |
| :--- | :--- | :--- | :--- |
| AC-1 | `pallets.max_stack_height_mm` 存在，启用托盘按最新现场基准为 2125 | SQL 查询 | PASS |
| AC-2 | 工位表仅 20 条（`P01` 已删） | SQL 查询 | PASS |
| AC-3 | 20 个工位 `pallet_id` 均非空且对应托盘存在 | SQL 关联查询 | PASS |
| AC-4 | 12 个配方 `eligibility_status` 不再因 SITE-009 为 `NotEvaluated` | 重启后端后查询配方接口 | BLOCKED（接口 401，未猜测凭据；方案 C 规则已由 `PalletBackedRecipeConstraintSourceTests` 10 项直接实例化真实类型覆盖） |
| AC-5 | `RCP-BASE-C`(1250, 1012.5) 在 1400×1200 内通过几何校验 | 配方编译结果 | 随 AC-4 一同 BLOCKED（几何校验逻辑本身由 Domain 测试覆盖） |
| AC-6 | 修改任一托盘规格不一致时，配方编译 fail-closed | 手工改库验证 | 已由 `PalletBaselineRuleTests` 5 项覆盖（无直改库，避免污染现场数据） |
| AC-7 | PLC 置位后对应工位 `is_pallet_present` 变 1 | 真实硬件 | **BLOCKED_ENVIRONMENT**（无真实 PLC，未以模拟器宣称完成） |
| AC-8 | 成品下拉返回 **428 项**（口径与 `Pallet.StartCycle` 同源） | SQL 交叉核对 | **PASS（口径已同源）**。候选查询现与开工共用 `ProductionRecipeGate`（几何匹配 + 多候选优选 + 箱规严格相等），不再用 `MIN(r.code)` 粗判；428 为同源改造前在现场库上的实测值，该值本身依赖现场数据，需在升级后的现场库上用 `GET /api/v1/materials/orderable-finished-materials` 复核；`SqlSugarMaterialBomRepositoryTests` 已覆盖「几何不匹配 / 多候选 / 箱规不一致」被排除的规则 |
| AC-9 | 新建单据不再出现托盘下拉，选工位自动带出托盘 | UI 实测 | PASS（4 视口 E2E） |
| AC-10 | 成品下拉支持输入编码或名称模糊过滤 | UI 实测 | PASS（组件测 7 项 + E2E） |
| AC-11 | `./eng/verify.ps1 -Profile Build` 通过 | 命令执行 | PASS（`VERIFY_STATUS=PASS`） |
| AC-12 | 审查 P1-01：托盘限高前后端契约闭合 | 真实 `PalletSchema` 校验 + 单测 | PASS（`pallet-contract.spec.ts` 4 项） |
| AC-13 | 审查 P1-02：工位绑定托盘为开单唯一权威来源 | 后端拒绝 + 前端无兜底 + 迁移 0056 | PASS（`PalletStationPalletBindingRequired` / `PalletStationPalletBindingMismatch`） |
| AC-14 | 审查 P1-03：候选查询与开单共用 `ProductionRecipeGate` | 同源类型调用 | PASS（单测 + Server 集成测试） |
| AC-15 | `./eng/verify.ps1 -Profile Full` 通过 | 命令执行 | PASS（`VERIFY_STATUS=PASS`，13m24s，10 条 lane 全绿） |
| AC-16 | 审查 P1-04：历史单据不得操作当前生产托盘周期 | 组件测 + 提交前二次校验 | PASS（`production-cycle-ownership.spec.ts` 2 项：历史单据不显示清线按钮并给出只读原因；当前单据保留清线） |
| AC-17 | 审查 P2-01：停用托盘不进入开单候选 | 仓储集成测 | PASS（`InactivePalletBoundToStationIsNotExposedAsActiveBinding`：binding 置空但 `PalletId` 绑定保留） |
| AC-18 | 审查 P2-02：未绑定提示优先于「无就绪工位」 | 组件渲染 | PASS（提示顺序调整，指引改为「联系系统管理员在设备台账中绑定」） |
| AC-19 | 审查 P1-04：导入不改写已发布配方；旧版导入造成的两类存量失配可通过受控修订、真实重编译与发布修复 | Python 导入回归 + SQLite/真实编译器/仓储回归 | PASS（导入后所有 `recipe_versions` 行逐列不变；工具 3 项新增测试与既有配方仓储测试共 6 项通过；真实现场库修复需离线维护窗口人工执行） |
| AC-20 | 审查 P2：`verify-frontend.ps1` 默认验证不修改 `wwwroot` | 脚本参数检查与语法解析 | PASS（同步改为显式 `-SyncWwwroot`；UTF-8 BOM 与 PowerShell 语法已校验） |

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
| 码垛限高 2125mm（不含托盘） | 2026-12-16 由现场包装规格图片确认，替代旧 2000mm |
| PLC 20 点托盘感应 | 已由用户确认真实接线 |
