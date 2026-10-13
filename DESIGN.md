---
version: "1.0.0"
name: "DPS HMI Design System"
description: "多麦智能码垛系统（Domec Palletizing System）HMI 与边缘工控界面设计规范。本规范基于 Domec Design System（DDS）母体构建，定义工业视觉语言、触控高度阶梯、UI 组件盒模型契约与布局隔离防变形准则。"
parentDesignSystem: "DDS (Domec Design System - D:\\Dev\\domec-design\\domec-design-system)"
status: "Active"
---

# DPS HMI 设计系统规范 (DPS HMI Design System)

本文档是多麦智能码垛系统（Domec Palletizing System, DPS）前端人机交互界面（HMI）的**唯一视觉与布局设计事实源**。所有面向 DPS HMI 的界面设计、组件封装、样式重构与 Agent 代码生成，均须无条件遵守本规范。

---

## 1. 核心哲学与工业原则 (Core Philosophy & Industrial Invariants)

DPS HMI 运行在工厂产线工控机、电气柜触摸屏及车间操作站中。它不是消费级 SaaS，也不是通用后台管理模板，而是一个强调**高可靠、高确定性与高可读性**的工业实时控制系统。

### 1.1 核心价值标准
```text
清晰 > 炫技
秩序 > 装饰
语义 > 视觉冲击
安全 > 极简
复用 > 重复创造
```

### 1.2 工业五大不变量 (Industrial Invariants)

1. **报警永远拥有最高视觉优先级 (Alarm Always Wins)**：
   发生设备停机、安全门互锁、码垛夹爪超载或产线阻断时，报警中心与全局警示栏必须立刻占据最显著视觉焦点，严禁将报警折叠在二级菜单或低对比度区域。
2. **现场实时状态优先于历史统计 (Realtime Before Statistics)**：
   工位实时流转状态、机械手当前坐标、箱体光电检测与通信链路状态始终优先显示；报表统计与历史追溯作为辅助，不得遮挡实时产线监控。
3. **安全防呆优先于视觉简洁 (Safety Before Aesthetics)**：
   涉及机械手单轴点动、气阀强制输出、配方下发与用户提权等高风险操作，必须具备防误触保护与明确的二次确认弹窗，不得为了追求“极简无感”而省略确认门禁。
4. **高密度且秩序井然 (Data Density With Order)**：
   工控场景允许较高信息密度，但必须通过清晰的栅格、等宽字体、明确标签与状态标签形成严格秩序，杜绝杂乱拥挤。
5. **操作员界面纯正简体中文与技术无感知 (Plain Language, Zero Leaks)**：
   界面文案强制使用规范简体中文；**严禁向现场操作员暴露技术内部乐观锁版本号（Version）或英文底层协议代码**（版本号仅保留于底座通信），业务配方修订号（Revision）除外。

---

## 2. 视觉基线与 Tokens 标尺 (Visual Tokens)

DPS 样式基于 CSS 自定义属性构建（定义于 [`frontend/src/styles/tokens.css`](file:///d:/Dev/Domec/DPS/frontend/src/styles/tokens.css) 与 [`workstation.css`](file:///d:/Dev/Domec/DPS/frontend/src/styles/workstation.css)）。严禁在组件内部使用硬编码颜色或裸像素高度。

### 2.1 色彩语义
- **工控底色 (`--dps-desktop`)**：`#e8e2d5`（温润柔和工业暖灰底色，微网格背景，杜绝大面积刺眼纯白）。
- **容器与卡片面 (`--dps-surface`)**：`#fcfbf9`（主卡片、绘图画布容器、弹窗底色）。
- **辅助面 (`--dps-surface-2` / `--dps-surface-3`)**：`#f3efe6` / `#e9e3d5`（输入框背景、表格斑马纹、侧边栏标题栏）。
- **品牌暖金 (`--dps-primary`)**：`#b8860b` / `#d97706`（主操作按钮、选中项高亮、关键数据指示）。
- **边框体系 (`--dps-border` / `--dps-border-strong`)**：`#dfd7c8` / `#cfc4b0`（清晰工控结构分割线）。
- **语义状态色**：
  - **危险/报警 (`--dps-danger`)**：`#dc2626`（急停、故障、超限、内向贴标违规）；
  - **警告/注意 (`--dps-warn`)**：`#d97706` / `#f59e0b`（待评估、夹缝边缘警告、软限位接近）；
  - **正常/在线 (`--dps-success`)**：`#16a34a` / `#15803d`（运行正常、校验通过、已发布）；
  - **信息/系统 (`--dps-info`)**：`#2563eb`（设备参数、通讯就绪提示）。

### 2.2 字体排印规范
- **界面常规文字**：`var(--dps-font-body)` (`Noto Sans SC`, system-ui, sans-serif)，保证中文在低分辨率工控屏上笔画清晰。
- **工业数据与编码**：`var(--dps-font-mono)` (`JetBrains Mono`, `SFMono-Regular`, monospace)，**所有** 设备编码、配方代号、X/Y/Z/R 物理坐标、箱规尺寸、标称重量、批次号与通信点位，**强制使用等宽字体**展示，保证垂直扫读对齐。

### 2.3 工控控件高度标尺阶梯 (Control Height Scale)
DPS 界面包含触控屏主台与参数配置面板两类密度需求，严格划分三级高度标尺：

| 标尺级别 | 变量 / 尺寸 | 适用场景 | 交互特性 |
| :--- | :--- | :--- | :--- |
| **触控级 (Touch)** | `--dps-touch` (**42px ~ 46px**) | 产线主操作按键、急停复位、顶部操作轨、全屏数字小键盘弹出键 | 适于现场戴手套或手指直接点按，防误触。 |
| **紧凑级 (Compact)** | `--dps-input-height` (**36px**) | 右侧参数检视面板（Inspector）、多列表单、弹窗配置项、下拉选择框 | 兼顾触摸可点击性与信息紧凑度，同一网格行统一对齐。 |
| **致密级 (Dense)** | `--dps-control-height-dense` (**28px ~ 30px**) | 数据表格行内操作按钮、工具栏分段切片胶囊（Seg-Pill）、微调按钮 | 空间高度受限、鼠标/精细指针密集操作场景。 |

---

## 3. UI 组件盒模型与布局隔离契约 (Box Model & Layout Isolation)

> [!IMPORTANT]
> **组件盒模型契约是杜绝组件非预期变形、拉伸与溢出的终极防线。任何通用控件均不得预设立场，严禁侵犯外部容器的排版主权。**

### 3.1 铁律一：通用组件不得声明外部排版样式 (Zero Layout Context Pollution)
通用原子组件（如 [`NumericKeypadInput.vue`](file:///d:/Dev/Domec/DPS/frontend/src/components/NumericKeypadInput.vue)、[`IndustrialButton.vue`](file:///d:/Dev/Domec/DPS/frontend/src/components/IndustrialButton.vue)、`DictSelect.vue` 等）的根节点：
1. **绝对禁止声明外部外边距 (`margin`)**：组件间距一律由父容器的 `gap` 或栅格布局统一分发。
2. **绝对禁止在根节点声明 `flex-basis`、`flex-grow` 或 `flex-shrink`**（如 `flex: 1 1 180px`）：
   - 在水平 Flex 下，`flex-basis: 180px` 表示宽度；但在垂直 Flex（`flex-direction: column`）下，**它直接被浏览器当成 180px 垂直高度解析**，导致单行输入框瞬间暴增为正方形大方框！
   - 通用组件根元素默认标准为：
     ```css
     .numeric-input {
       position: relative;
       display: inline-flex;
       width: 100%;
       min-width: 0; /* 允许在栅格和窄容器中自适应，杜绝撑裂 */
     }
     ```
3. **弹性伸缩所有权归父级**：如果某个局部工具栏需要特定宽度，由**父级通过样式或包装类指定**，严禁污染组件本身。

### 3.2 铁律二：Flex/Grid 子项必须声明 `min-width: 0` 防溢出 (Zero Overflow Defense)
在 CSS 规范中，Flex 项和 Grid 项的默认最小宽度为 `min-width: auto`。当容器内部包含文本、等宽编号或输入控件时，容易将父级单元格无限撑大，导致右侧面板被撑出水平滚动条。
- **约束**：所有放置在 `.form-grid`、`.two-column` 或抽屉面板内的表单子项，必须具备 `min-width: 0`。
- **验收标准**：在 1024 视口下，右侧参数检视抽屉、弹窗主体严禁出现任何非预期的横向滚动条。

### 3.3 铁律三：同行表单项高度与基线强对齐 (Row Alignment & Parity)
在多列网格表单（如两列网格 `.form-grid`）中：
- 每一行的左列与右列表单控件，**必须拥有完全一致的计算高度**；
- 若左侧使用了 `NumericKeypadInput`，右侧使用了原生 `<select>` 或 `<input>`，两者的外部控制器容器高度必须严格统一为 `36px`（或同行标尺）；
- 严禁出现同行的某一列因未受控的 flex 伸展而将整行行高拉伸为成百上千像素。

### 3.4 铁律四：组件封装性与深度穿透限制 (Encapsulation Integrity)
- 父组件严禁使用 `:deep()` 强行修改子组件内部私有的内部 padding、结构边框；
- 若组件需要支持紧凑（Compact）与标准触控（Touch）两种尺寸，必须通过明确的组件 Props（如 `size="compact" | "touch"`）暴露 API，保持样式显式可控。

### 3.5 经典案例复盘：NumericKeypadInput 纵向拉伸变形缺陷 (Case Study: The 180px Defect)

> [!WARNING]
> **真实缺陷回顾（2026-10-13）**：在配方检视面板（`RecipeInspectorPanel`）中，“码垛总层数”与“标称单箱重量”输入框被撑大为高达 **180px~199px** 的巨大正方形方框，输入数值沉底、上方大片空白，且抽屉面板底部被撑出横向滚动条。

#### 1. 缺陷机理与多米诺骨牌效应 (Mechanism)
```text
父容器 .form-field (flex-direction: column)
   └── 子组件 .numeric-input (NumericKeypadInput.vue)
          └── 错误样式：flex: 1 1 180px; min-width: 170px;
                 ├── 致命点 1：在纵向 Flex 下，主轴是 Y 轴，flex-basis: 180px 直接变成组件基准高度 (180px)！
                 ├── 致命点 2：父容器 align-items: stretch，将内部控制器撑大至 180px 高！
                 ├── 致命点 3：所在网格行（form-grid）被撑大至 199px，同行元素被迫留白！
                 └── 致命点 4：min-width: 170px 在 320px 两网格下挤爆宽度，产生非预期横向滚动条！
```

#### 2. 测试盲区深度剖析 (Test Blind Spot)
在本次缺陷发生时，全量单元测试（`pnpm test:unit`，43 个测试文件、240 项测试）**全部通过**。
- **原因**：Vitest + `@vue/test-utils` 运行在 Node/JSDOM 虚拟环境中，只断言了虚拟 DOM 节点存在性与 `emit('update:modelValue')` 数据流，**完全没有真实浏览器 CSS 渲染引擎、不计算布局树（Layout Tree）与盒模型几何尺寸**；
- **教训**：**绝不能把单元测试通过等同于界面没有变形**！样式缺陷必须在真实无头浏览器中进行盒模型尺寸测量（Evidence-First）。

#### 3. 错误代码 vs 正确修复对比 (Bad vs Good)

##### ❌ 错误做法 (Bad Practice)：
```css
/* 错误：通用组件根节点强加外部排版假设与弹性系数 */
.numeric-input {
  position: relative;
  display: inline-flex;
  flex: 1 1 180px; /* 致命：纵向 flex 下变成高度 180px！ */
  min-width: 170px; /* 致命：两列窄网格下撑破父容器产生滚动条 */
}
```

##### ✅ 正确做法 (Good Practice)：
```css
/* 正确：组件根节点只做自适应填充，将排版弹性留给父容器 */
.numeric-input {
  position: relative;
  display: inline-flex;
  width: 100%;
  min-width: 0; /* 允许在网格中自由缩放，杜绝撑裂 */
}

/* 在使用它的面板中，统一绑定高度阶梯 (如紧凑级 36px) */
.form-field input,
.form-field select,
.form-field :deep(.numeric-input__control) {
  min-height: var(--dps-input-height, 36px);
}
```

---

## 4. HMI 场景模式与排版规范 (HMI Patterns)

### 4.1 工控视口基线
DPS 支持以下标准工控分辨率，以无滚动条（No Body Scroll）为原则：
- **最小基线**：`1024 × 768`（4:3 传统触控屏）；
- **主流标准**：`1280 × 800` / `1280 × 1024`（16:10 / 5:4 宽屏操作台）；
- **宽屏工位**：`1440 × 900` / `1920 × 1080`（大型监控与全线双工位）。

### 4.2 典型工作区布局架构 (Workstation App Shell)
```text
┌────────────────────────────────────────────────────────────────────────┐
│ Titlebar: 品牌标识 | 当前页面标题 | 全局通信 LED 指示 | 操作员提权状态 │
├────────────────────────────────────────────────────────────────────────┤
│ Runtime Rail: 模式/状态 | 运行准备就绪 | 机械手链路 | 当前节拍与活动批次│
├───────────────────┬────────────────────────────────┬───────────────────┤
│ Left Rail         │ Center Work Area               │ Right Inspector   │
│ 业务导航 / 配方库 │ 2D/3D 数字孪生画布 / 运行监控  │ 工艺参数检视面板  │
│ (240px ~ 280px)   │ (自适应剩余空间 Flex 1)        │ (320px ~ 360px)   │
├───────────────────┴────────────────────────────────┴───────────────────┤
│ Footer Dock: 仿真控制 / 全局微调快捷键指引 / 严重阻断警告               │
└────────────────────────────────────────────────────────────────────────┘
```

### 4.3 表单检视抽屉 (Inspector Panel) 规范
- **容器属性**：宽度固定（`320px ~ 360px`），垂直滚动，水平 `overflow-x: hidden`。
- **分组卡片 (`.section-card`)**：每组之间以 `1px solid var(--dps-border)` 分割，包含清晰的 12px 粗体分组标题。
- **表单网格 (`.form-grid`)**：标准采用两列 `grid-template-columns: 1fr 1fr; gap: 8px;`。
- **全宽表单项 (`.full-row`)**：跨越两列（`grid-column: span 2;`），用于长备注、全局重要参数。

---

## 5. Agent UI 开发与交付验证门禁 (Agent Verification Gate)

所有 Agent 在进行前端 UI 开发、重构或缺陷修复时，必须执行以下验证闭环：

### 5.1 编码前四项自检 (Pre-flight Checklist)
- [ ] 1. 组件根节点是否干干净净？（无 `margin`，无 `flex-basis: ...`，无写死像素宽度）
- [ ] 2. 子项是否声明了 `min-width: 0` 防溢出？
- [ ] 3. 同行控件高度是否对齐到了 `--dps-input-height (36px)` 或 `--dps-touch (42-46px)`？
- [ ] 4. 文案是否为纯正简体中文，是否隐藏了内部 Version？

### 5.2 证据优先的无头浏览器视口验证 (Visual Evidence Required)
> [!CAUTION]
> **严禁仅凭单测退出码为 0 或编译无报错即断言“UI 修复完成”。DOM 存在性断言无法替代真实 CSS 盒模型渲染！**

交付涉及布局/样式的改动前，必须使用无头浏览器（Playwright）在真实工控视口（如 1280×800）下运行验证，提取计算样式与 `boundingBox`，确认：
1. 目标控件的高度在指定标尺公差内（如 36px ± 2px）；
2. 页面无横向滚动条产生；
3. 将实际渲染截图存入证据目录并供核验。
