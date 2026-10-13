# 事故复盘：HMI 输入组件纵向拉伸变形与单元测试盲区 (2026-10-13)

- **事故分类**：P2 - 工控 HMI 关键参数配置抽屉视觉塌陷与布局溢出
- **发现时间**：2026-10-13
- **受影响模块**：前端配方管理模块（[`RecipeInspectorPanel.vue`](file:///d:/Dev/Domec/DPS/frontend/src/modules/recipes/components/RecipeInspectorPanel.vue)）
- **核心诱因**：通用原子组件 [`NumericKeypadInput.vue`](file:///d:/Dev/Domec/DPS/frontend/src/components/NumericKeypadInput.vue) 根节点滥用外部 Flex 排版样式，与纵向父容器产生破坏性级联。

---

## 1. 故障现象与影响

在工控机操作站打开“码垛配方”页面并展开右侧“配方参数与发布校验”检视抽屉时：
1. **输入框严重变形**：“码垛总层数”与“标称单箱重量”输入框被垂直拉伸为高达 **180px ~ 199px** 的巨大正方形方框；
2. **文字排版失常**：输入数值（如 `5`、`21.39`）与单位、小键盘图标掉落在方框最底部，上方留出大片荒谬的空白；
3. **网格同行被迫留白**：右侧同行的“层排布规则”下拉框被迫跟随拉伸，产生大面积非预期空白；
4. **横向滚动条溢出**：检视抽屉右侧被撑出横向滚动条，破坏了工控触摸屏（1024×768 / 1280×800）的整洁度与防误触要求。

---

## 2. 根因链条分析 (Root Cause & Multi-Stage Cascade)

通过在真实无头浏览器中提取受影响 DOM 节点的计算样式（Computed Styles）与 `boundingBox`，确认该缺陷是由 **CSS 语义在不同 Flex 容器方向下的歧义性** 引发的经典多米诺骨牌级联：

```mermaid
flowchart TD
    A["父级表单项 .form-field (flex-direction: column 纵向排布)"] --> B["通用组件 .numeric-input (NumericKeypadInput.vue)"]
    B --> C["错误样式: flex: 1 1 180px; min-width: 170px;"]
    C --> D["在纵向 Flex 容器中，主轴为垂直 Y 轴！"]
    D --> E["flex-basis: 180px 致命地生效为组件垂直高度 (Height = 180px)"]
    E --> F[".numeric-input__control 被父级 align-items: stretch 拉伸至 180px 高"]
    F --> G["多列网格单元格被撑开至 199px，同行普通控件被迫留白"]
    C --> H["min-width: 170px 在 320px 两列网格中超出可用宽度，撑破容器出现横向滚动条"]
```

1. **第一级诱因（过度设想）**：
   组件最初实现时，开发者设想其放置在水平操作栏内，为了防止被压缩，声明了 `flex: 1 1 180px; min-width: 170px;`（意图为横向建议宽度为 180px）。
2. **第二级级联（主轴方向突变）**：
   在检视面板中，表单项 `.form-field` 采用了标准的纵向标签结构（`flex-direction: column`）。当该组件作为直接子项时，`flex-basis: 180px` **直接作用于垂直主轴，将基准高度定死为 180px**。
3. **第三级级联（网格拉伸与溢出）**：
   两列网格（`1fr 1fr`）具有默认的 `align-self: stretch`，导致整行行高暴增至 199px；同时 `170px * 2 + gap + padding` 突破了 320px 面板边界，生成横向滚动条。

---

## 3. 测试盲区深度剖析 (Test Blind Spot)

> **这是本次事故最值得警醒的工程教训**：在事故发生时，全量单元测试（`pnpm test:unit`，43 个测试文件、240 项测试）**全部通过，没有任何报错**。

### 为什么单元测试没有拦截到变形？
1. **JSDOM 不计算 CSS 盒模型**：
   Vitest 与 `@vue/test-utils` 运行在 Node 进程的 JSDOM 环境中。JSDOM 只维护 DOM 树节点与虚拟事件机制，**不具备浏览器真实的排版与渲染引擎（Layout Engine）**，它不会计算盒模型几何尺寸，更不会计算 Flex/Grid 的弹性拉伸。
2. **断言维度的偏差**：
   测试仅断言了“输入框元素是否存在”、“`update:modelValue` 事件是否正确发射”，这些功能逻辑确实 100% 正确；但视觉上，组件已经彻底塌陷。
3. **虚假安全感（False Sense of Security）**：
   “单元测试全绿”成了掩盖视觉塌陷的遮羞布。如果仅凭单测退出码为 0 就断言开发完成，前端视觉缺陷必然直接流向现场。

---

## 4. 修复与验证方案

### 4.1 核心修复
1. **组件根节点剥离外部排版依赖**：
   在 [`NumericKeypadInput.vue`](file:///d:/Dev/Domec/DPS/frontend/src/components/NumericKeypadInput.vue) 中移除写死的 `flex: 1 1 180px` 和 `min-width: 170px`，统一遵循标准：
   ```css
   .numeric-input {
     position: relative;
     display: inline-flex;
     width: 100%;
     min-width: 0;
   }
   ```
2. **表单网格高度统一对齐**：
   在检视抽屉中，为普通 input、select 及 `.numeric-input__control` 统一声明紧凑级标尺 `--dps-input-height (36px)`，同行表单项高度强对齐。

### 4.2 真实视口尺寸复验（Evidence-First）
通过 Playwright 驱动真实无头浏览器，在 1280×800 典型工控视口下提取盒模型数据：

| 测量指标 | 修复前测量值 | 修复后测量值 | 验收状态 |
| :--- | :--- | :--- | :--- |
| **“码垛总层数”父容器高度** | `199px` | **`65px`** (含 16px 标签 + 3px gap + 46px 控件) | PASS |
| **输入控件实际高度** | `180px` | **`36px ~ 46px`**（标准紧凑阶梯） | PASS |
| **横向滚动条状态** | 存在非预期滚动条 | **彻底消失**（自适应抽屉宽度） | PASS |

---

## 5. 长效机制与工程闭环

为了确保今后任何开发者或 AI Agent 不再重蹈覆辙，已完成以下两项顶层治理沉淀：
1. **设计规范约束**：在根目录 [`DESIGN.md`](file:///d:/Dev/Domec/DPS/DESIGN.md) 确立“组件盒模型与布局隔离契约”，确立“通用组件根节点严禁声明外部排版样式”的铁律；
2. **执行门禁约束**：在根目录 [`AGENTS.md`](file:///d:/Dev/Domec/DPS/AGENTS.md) 写入架构不变量第 10 条，并在第 4 节明确“凡涉及布局或样式的改动，必须使用真实无头浏览器验证视口盒模型尺寸，严禁仅凭单测宣称完成”。
