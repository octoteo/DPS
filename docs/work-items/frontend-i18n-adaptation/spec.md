# Work Item: DPS 前端本地化规范、业务域 i18n 联动与低分辨率自适应 (frontend-i18n-adaptation)

## 1. 目标与范围边界 (Goals & Boundary)

### 1.1 核心目标
结合 DPS 工业上位机设计语言（触控友好、高对比度、呼吸灯、状态指示轨、工业胶囊切片），解决当前前端存在的以下核心问题：
1. **统一领域术语格式化层**：构建强类型格式化工具库 `formatters.ts`，消除硬编码和脑补翻译，保持“工业中文 (ContractCode)”在 UI 中的清晰表达。
2. **动态错误码映射管道**：实现 ProblemCode 与命令失败原因的双语本地化与保真展示（`[本地化简述]：服务器原始详情 (ProblemCode)`），绝不吞掉后端机器代码与诊断细节。
3. **i18n 命名空间与双语字典架构**：结构化重构 `i18n/index.ts`，建立 `common`、`runtime`、`system`、`error`、`audit`、`units` 命名空间，实现无刷新即时语言切换。
4. **低分辨率防截断弹性自适应 (1024×768 基线)**：解耦 `RuntimeStatusRail.vue` 的 `1180px` 硬编码宽度，在 1024px ~ 1279px 小屏触控平板/工控机下保证核心单元格优先展示与无溢出，弹窗增加视口高度限制与纵向滚动。
5. **系统管理业务域与核心交互容器全量覆盖**：
   - 核心外壳：`WorkstationLayout.vue`、`RuntimeStatusRail.vue`、`HighRiskConfirmDialog.vue`、`LoginView.vue`
   - 系统管理 6 大视图：`SystemPageView.vue`、`UsersView.vue`、`RolesView.vue`、`CapabilitiesView.vue`、`SettingsView.vue`、`AuditView.vue`

### 1.2 非本期目标 (Non-Goals)
- 物料（Materials）、配方（Recipes）、托盘（Pallets）、批次（Batches）、设备通信（Devices）、报警中心（Alarms）、报表（Reports）等制造业务页面的**内部深层业务表单**不在本期逐个重写，留待各业务域专项迭代（本期建立其顶级导航与字典支持）。

---

## 2. 关键业务术语规范与第一性原理对齐

严格对齐 PRD、SAD 与领域模型（`PackagingCapabilityProfile.cs`、`ProductionContracts.cs`），剔除脑补语义：

| 契约原始枚举 / Code | 本地化规范工业中文 (`zh-CN`) | 国际化规范工业英文 (`en-US`) | 语义校准说明与第一性原理依据 |
|---|---|---|---|
| `NormalizedHorizontalSides` | **水平边长短归一** (`NormalizedHorizontalSides`) | **Normalized Horizontal Sides** | 仅代表尺寸判定时取长宽 max/min 比对，不代表设备或配方支持物理旋转。 |
| `AxisLocked` | **长宽轴向固定** (`AxisLocked`) | **Axis-Locked** | 严格区分绝对长度与绝对宽度，定向入料。 |
| `Unknown` (Command State) | **结果未知** (`Unknown`) | **Outcome Unknown** | 遵循主 PRD 第 40 行，代表命令已派发但远端结果未明，需人工对账 (Reconcile)。 |
| `Unknown` (Device/Channel) | **状态未知** (`Unknown`) | **Status Unknown** | 通讯通道或设备实况无法读取。 |
| `Mechanical` | **机械极限** (`Mechanical`) | **Mechanical Limit** | 产线硬件物理尺寸硬极限。 |
| `Operational` | **运行工艺包络** (`Operational`) | **Operational Envelope** | 当前许可投产的安全工艺范围。 |
| `Draft` | **草稿** (`Draft`) | **Draft** | 编辑中未生效版本。 |
| `Active` | **已生效** (`Active`) | **Active** | 正在运行生效的不可变快照。 |
| `Superseded` | **已废弃** (`Superseded`) | **Superseded** | 被新版本替代的历史快照。 |
| `User Projection` | **用户列表** | **System Users** | CQRS 技术外溢词清洗为自然工业概念。 |

---

## 3. 拟变更文件清单

### 3.1 基础设施与字典
- `frontend/src/i18n/locale.ts` (新建：locale 领域契约与规范化唯一事实源，消除循环依赖与重复分支)
- `frontend/src/utils/formatters.ts` (新建/重构：统一重导出 `@/i18n/locale` 中的规范化函数与类型)
- `frontend/src/i18n/index.ts` (修改：重导出 locale 模块并让 `readStoredLocale()` 调用统一纯函数)

### 3.2 共享容器与根布局
- `frontend/src/components/RuntimeStatusRail.vue` (修改：收敛消费统一的 `toSupportedLocale` 规范化计算属性)
- `frontend/src/layouts/WorkstationLayout.vue` (修改)
- `frontend/src/components/HighRiskConfirmDialog.vue` (修改)
- `frontend/src/modules/auth/LoginView.vue` (修改)

### 3.3 系统管理业务域视图
- `frontend/src/modules/system/SystemPageView.vue` (修改)
- `frontend/src/modules/system/UsersView.vue` (修改)
- `frontend/src/modules/system/RolesView.vue` (修改)
- `frontend/src/modules/system/CapabilitiesView.vue` (修改)
- `frontend/src/modules/system/SettingsView.vue` (修改)
- `frontend/src/modules/audit/AuditView.vue` (修改)

### 3.4 自动化测试套件
- `frontend/tests/unit/locale.spec.ts` (新建：覆盖 `toSupportedLocale` 针对合法、非法、空值及默认回退，验证导出同源性)
- `frontend/tests/unit/formatters.spec.ts` (新建：覆盖全部领域枚举、运行模式、能力维度策略、已知与未知 ProblemCode 的中英双语保真映射)
- `frontend/tests/component/runtime-status-rail-responsive.spec.ts` (新建：验证 1024px 视口下状态导轨流式自适应、无截断、核心单元格触控面积)
- `frontend/tests/component/command-error-persistence.spec.ts` (新建：验证命令终态失败时不被后续后台 query 刷新清除的独立错误通道)
- `frontend/tests/e2e/responsive-1024.spec.ts` (新建：固定针对 1024×768 与 1280×800 两个工控机实际视口尺寸的布局验证用例，2 个用例，验证操作可见性、无溢出裁剪与状态轨无省略号截断)
- `frontend/tests/e2e/locale-persistence.spec.ts` (新建：端到端语言切换持久化测试，1 个用例，使用 Playwright project 配置视口，不覆盖尺寸、不篡改 Store/DOM，通过真实按钮点击与 `page.reload()` 验证中英文双向持久化与首次挂载一致性)
- `frontend/tests/setup.ts` (修改：配置全局测试插件注入，保障单测环境与运行时环境双重健壮)
- **测试指标精准区分**：
  - **单元与组件测试**：35 个测试文件，共 166 个测试用例全部通过（补充真实字典兜底与双语插值回归用例）；
  - **集成测试**：5 个测试文件，共 26 个测试用例全部通过；
  - **端到端 E2E 测试**：3 个测试文件，共 4 个测试用例（Test Cases），在 4 组 Project 视口配置下共运行 16 次（Test Runs）全部通过。

### 3.5 关键工程决策沉淀
1. **`locale` 领域契约与单一事实源收敛 (`frontend/src/i18n/locale.ts`)**：
   将 `LOCALE_STORAGE_KEY`、`DEFAULT_LOCALE`、`SupportedLocale` 与 `toSupportedLocale` 下沉至独立的纯领域无副作用叶子模块。`i18n/index.ts`、`utils/formatters.ts` 与 `RuntimeStatusRail.vue` 均作为消费方统一引用，消除了启动读取、存储写入、组件内部各自定义的重复三元判断与逻辑漂移风险。
2. **端到端语言切换刷新持久化真实验收 (`locale-persistence.spec.ts`)**：
   坚持真实 UI 交互与刷新验收原则。持久化测试使用 Playwright project 默认配置的视口，不调用 `setViewportSize` 覆盖尺寸，不篡改 Pinia Store 或直接修改 DOM。通过真实点击 `.seg-pill--locale` 语言按钮触发切换，断言导航菜单、`html.lang` 和 `localStorage`，再通过 `page.reload()` 刷新页面验证首屏即时挂载状态，确保中英文双向持久化链路完整闭环。
3. **单测防御性 i18n 机制 (`useSafeI18n`)**：
   原生 `useI18n()` 强依赖 `app.use(i18n)` 注入，在孤立组件测试中易因未挂载上下文而抛出致命异常。本期在 `i18n/index.ts` 抽象并导出 `useSafeI18n()`，遇到未挂载上下文时自动回退至内部安全的静态代理字典（优雅降级输出 key 或默认中文）；配合 `tests/setup.ts` 的全局注入，形成双层安全网。
4. **TypeScript 严格模式与 ESLint 规范收敛 (`toSupportedLocale`)**：
   通过纯函数 `toSupportedLocale(locale: string | null | undefined): SupportedLocale` 统一收敛 Locale 规范化，消除组件内的强转断言与 ESLint `no-unnecessary-condition` 警告。
5. **事实保真错误展示管道与错误状态解耦**：
   严格落实 `[本地化简述]：服务器原始详情 (ProblemCode)` 格式，发生错误时保证排障线索完整可见；同时彻底解耦各视图的 `commandError` 与 `queryError`，确保高危写命令的错误提示不会因随后自动触发的后台 `loadXxx()` 读查询成功而被意外冲刷。
6. **小屏与宽屏渐进断点布局 (1365px 断点与双行排版)**：
   工控机与上位机典型分辨率涵盖 1024×768、1280×800、1366×768 等；将紧凑断点提升至 `@media (max-width: 1365px)`，确保 1280px 视口下 Logout 等核心操作保留安全边距；状态轨时间与设备状态采用竖向紧凑双行排版，根治了文字单行撑宽导致的省略号截断。
7. **命令受理后结果未知状态与事实边界严格对齐 (P1 闭环)**：
   严格遵循主 PRD 第 40 行与 SAD 架构不变量：命令受理（HTTP 202）后若轮询超时或查询网络异常，绝不推断为“失败”（`Failed`），而必须将命令状态保持为 `Unknown` 并强保留 `commandId`，向操作员提示人工对账（Reconcile）警告，并在各系统管理视图的错误信息中完整呈现 `commandId`，防止误导重复提交。
8. **低分辨率极端合法状态零截断与能力画像双语闭环 (P2 闭环)**：
   结构性放宽 `@media (max-width: 1365px)` 下 `.user-chip-name` 最大宽度至 115px（消除 `Simulator User` 的截断）；在 1024px 视口下微调 SignalR 与设备列宽及字距，在合法极端长状态（`▲ VersionMismatch`、`· Uncertain/Unknown`）下实现状态轨全单元格 100% 零省略号截断；彻底清空 `CapabilitiesView.vue` 硬编码中文，补齐 `capabilities` 与 `rail` 工业本地化双语字典。
9. **写命令受理后查询 4xx 状态分类与读写时序彻底解耦 (Astra 第五轮审查 P1 闭环)**：
   严格区分生命周期阶段：只有在尚未受理（`!accepted`）的前提下，收到 4xx 才代表服务端明确拒绝受理（`isDefinitiveRejection`）；一旦命令已返回 202（`accepted === true`），说明写命令已由 Single Writer 接管，后续轮询查询遇到任何 403（会话权限降级）或 404（从库延迟不可见）等，只能判定为结果未知（`Unknown`）并提示人工对账，绝不能判定为写命令被服务端拒绝；
   彻底解耦高危写命令与随后的后台读刷新（`loadConfigs`/`loadUsers`/`loadRoles`/`load`）：写命令达成终态（Completed/Failed/Unknown）后，后台列表刷新独立包裹在内部 `try...catch` 中，读刷新遇到故障时仅设置 `queryError`，绝不外溢或反向污染写状态机的终态。
10. **状态指示轨紧凑格式化、Store 真实状态注入与中英双全量 E2E 验证 (Astra 审查 P2 深度闭环)**：
   针对 1024px 视口下状态轨第一格（分配宽度仅 ~97px）此前因带有长英文全称括号（`状态 维护中 (Maintenance)` 宽达 113px）导致的截断问题，专门引入 `formatRailOperatingMode` 与 `formatRailOperatingState` 紧凑纯中/英格式化器（中文仅 2~4 字符，宽度降至 ~48-56px，余量高达 40px+），同时在父元素绑定 `:title="modeStateTitle"` 完整保全中英对照与技术全称；
   彻底废弃生硬的 DOM textContent 篡改方式，重构 Playwright 端到端测试与组件测试：在开发测试模式下通过 Runtime Store 真实注入合法契约状态（Maintenance / Initializing / VersionMismatch）；注入与导轨槽位精准匹配的 PLC/Robot 完整设备数据，真实呈现最长状态组合（`· Uncertain/Unknown`）与长工程版本号（`S 0.1.0-engineering-build`），先强断言目标元素实际渲染注入值，再精确测量裁剪（`scrollWidth <= clientWidth + 1`），并在业务交互前恢复通信与发布状态，实现全语言 100% 真实端到端防护。
11. **通用查询与命令错误兜底字典对齐与真实字典验证 (P3 闭环)**：
    补齐 `system.queryFailed` 双语字典（中：'系统查询失败'，英：'System query failed'），消除 `formatQueryErrorInfo` 在普通 `Error` 场景下输出未翻译 key 的缺口；同时补齐 `system.declaredPermissions` 英文翻译，并将 `capabilities.unknownOutcome` 中文插值参数与英文 `{type}` / `{id}` 对齐；单测中废弃单一的 mock 翻译函数，增加针对真实字典导出内容及其插值槽位的断言回归。

---

## 4. 验证策略 (Canonical Verification)

1. 前端代码质量与规范检查：
   - `pnpm --dir frontend format:check`
   - `pnpm --dir frontend lint`
   - `pnpm --dir frontend lint:style`
   - `pnpm --dir frontend typecheck`
2. 前端全套流水线验证：
   `powershell -NoProfile -File ./eng/verify-frontend.ps1 -Mode Full`
3. Work Item Canonical Verify & Evidence 捕获：
   `powershell -NoProfile -File ./eng/evidence.ps1 -WorkItemId frontend-i18n-adaptation -Profile Full`
4. 交互与分辨率专项验收：
   - 1024×768 视口下状态导轨无横向滚动条、无截断、触控单元格完整可辨；
   - 切换【中 / EN】后所有系统管理页面、状态导轨及弹窗内容纯净即时切换。
