# RecipeDependencyRepair — 已发布配方依赖快照受控修复

## 背景与根因

旧版 `eng/scripts/rifeng_material_importer.py` 在导入日丰物料时：

1. 只 `UPDATE recipe_versions.packaging_material_id / finished_material_id`，没有同步
   `definition_json` 与 `publication_json` 内的依赖；
2. 后续又用 `_align_recipe_json` 直接改写已发布配方的 `definition_json / publication_json`，
   却保留原 `content_hash`（以及 `publication.contentHash`），制造了“看似对齐、实际哈希过期”的
   不可变发布记录；
3. 修复入口只按 `packaging_material_id` 仍为旧编码判断，对于“关系列已改成真实物料、但 JSON 仍指旧物料”
   的存量库，重跑导入不会修复。

已发布（`Published`）配方是生产追溯事实。直接改其 JSON/哈希或原地改关系列都会破坏不可变性；
正确做法只能是从源版本创建**新修订**，用真实编译器按当前依赖重新编译，再发布**新版本**。

## 当前机制

### 1. 导入脚本只改物料主数据

`rifeng_material_importer.py` 不再写 `recipe_versions` 的任何字段，只做物料主数据 upsert，
并把“哪些配方版本的目标依赖应对齐到哪个真实物料”输出为计划文件：

```
<DatabasePath>.recipe-repair-plan.json
```

计划中同时覆盖：

- 关系列仍为旧编码的存量库（使用导入映射给出真实物料目标）；
- 关系列已对齐、但 `definition_json` / `publication_json` 仍指旧物料的存量库（以关系列为目标）；
- 非已发布版本也会列入计划供人工处理（工具不会自动改 Draft/Approved 等）。

导入脚本打印的计划路径可直接传给本工具的 `--plan`。

### 2. 修复工具只新增受控修订并发布

`RecipeDependencyRepair` 复用生产代码：

- `IRecipeRepository.FindAsync` 读取真实领域模型；
- `RecipeVersion.CreateRevision` 创建新修订；
- `IRecipeCompilationService.CompileAsync`（内部即 `RecipeCompiler` + 真实物料/能力/现场约束源）
  重新编译新定义，得到真实的依赖快照、布局、`contentHash`；
- `RecipeVersion.SaveDraft` 走 `ReviewReady → Approved`，再由 `RecipeVersion.Publish` 发布；
- 每一步都经 `IRecipeRepository`（乐观锁 + outbox 原子写入）落库。

**不会发生**：原地 UPDATE 已发布源行、手写 `contentHash`、伪造 JSON 快照、删除或改写历史版本。
`content_hash`、`eligibility_status`、关系列等均由 `RecipeVersionEntity.FromDomain` 从新发布结果派生。

检测口径（仅扫描 `Published`）：

- 关系列 vs `definition_json` 的成品/包装 ID；
- 关系列/定义 vs `publication_json.dependencies` 的依赖快照 ID；
- 行 `content_hash` / `eligibility_status` vs `publication_json`；
- 用真实 `RecipeCompiler.Compile(definition, publication.Dependencies, publication.SiteConstraints, ruleSetVersion)`
  复算已落库发布内容的哈希，识别旧脚本“改了 JSON 却保留旧 hash”的假对齐。

自动修复只作用于每个 `recipe_id` 的最新修订且为 `Published` 的版本；历史被取代的已发布版本保持原样并标记为
`Superseded`。若存在更新的 Draft/ReviewReady/Approved 修订，若无更新的已发布修订，返回 `Blocked`。请核对人工草稿或中断的修订，完成发布后重新扫描。

## 使用方式（离线维护窗口）

> 必须先停止后端 Server。生产数据库写入必须由单一写入者完成，本工具是离线维护工具，
> 不应在 Server 运行时并行执行。执行前请自行按现场备份流程备份数据库。

1. 导入物料并生成修复计划（脚本不会改配方）：

```powershell
powershell -NoProfile -File .\eng\scripts\Import-RiFengMaterials.ps1 `
  -DatabasePath .\backend\src\Domec.DPS.Server\data\production.db `
  -ExcelPath .\BOM(3)(1).XLSX
```

2. 只读演练（不写库）：

```powershell
dotnet run -c Release --project .\backend\tools\RecipeDependencyRepair -- `
  --db .\backend\src\Domec.DPS.Server\data\production.db `
  --plan .\backend\src\Domec.DPS.Server\data\production.db.recipe-repair-plan.json
```

3. 确认识别结果后执行受控修订发布：

```powershell
dotnet run -c Release --project .\backend\tools\RecipeDependencyRepair -- `
  --db .\backend\src\Domec.DPS.Server\data\production.db `
  --plan .\backend\src\Domec.DPS.Server\data\production.db.recipe-repair-plan.json `
  --apply
```

可选参数：

- `--config <appsettings.json>`：加载与生产 Server 相同的配置（尤其 `Recipes:SiteConstraints`），
  使新发布的 `siteConstraints` / `contentHash` 与 Server 侧真实编译器一致；托盘规格实时读 `pallets` 表。
  若 Server 以 `appsettings.Development.json` 等环境配置运行，请传入实际生效的合并配置或对应的配置文件。
- `--actor <id>`：新修订的创建者/发布者标识，默认 `system:recipe-dependency-repair`。
- `--reason <文本>`：发布原因，默认说明为修复旧版导入遗留的依赖不一致；最大 512 字符。

退出码：`0` 正常（含演练）；`2` 执行模式存在被阻断项；`1` 参数/文件/解析错误。

## 限制与注意事项

- 不会自动修 `Draft / ReviewReady / Approved / NeedsRevalidation / Disabled`；工具会在结果中提示
  `SkippedNonPublished`，请在配方管理中人工处理。
- 若真实编译器编译新定义时报告阻断问题（物料缺失、停用、几何/标签/承载约束不满足等），该配方不会创建任何修订，
  结果为 `Blocked` 并列出原因；修复物料或配置后重新演练。
- 新修订不继承旧版的 `is_default` 以外任何元数据；若同一配方组任一版本带默认标记，新修订会继承默认标记，
  使最新修订在默认优先的选择规则下仍能胜出。
- 旧脚本已经“假对齐”的版本会被重新编译并发布新版本，原假对齐记录仍保留为历史不可变记录，
  生产选择按最高修订号优先，因此新版本生效。
- 工具写出的 outbox 事件使用运行时版本时钟的新 epoch，供 Server 重启后正常增量同步。

## 定向验证

```powershell
# Python 导入脚本不可变性回归（标准库 unittest，无需 pytest）
python -m unittest -v eng/scripts/test_rifeng_material_importer.py

# C# SQLite 临时库 + 真实迁移/编译器/仓储回归
dotnet test backend/tests/Domec.DPS.Persistence.IntegrationTests/Domec.DPS.Persistence.IntegrationTests.csproj `
  -c Release --filter "FullyQualifiedName~RecipeDependencyRepairToolTests"
```

覆盖：

- 导入脚本不改写任何 `recipe_versions` 行（JSON/关系列/哈希/时间戳原样），仅生成计划；
- 关系列已对齐但 JSON 仍指旧物料的已发布配方可检测，经新修订→真实编译器→发布修复；
- 旧脚本假对齐（JSON 已改、旧 hash 保留）可被哈希复算检测并重编译修复；
- 新发布的 `definition_json`、`publication_json`、`content_hash` 与真实 `IRecipeCompilationService` 输出逐字节一致；
- 原已发布版本在修复前后所有列完全一致，重复执行不再产生新版本；
- 导入计划可驱动旧关系列场景的受控修订。
