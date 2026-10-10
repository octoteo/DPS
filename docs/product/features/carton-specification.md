---
documentId: DPS-PRD-CARTON-SPEC
title: DPS 包装纸箱规格与托盘码垛物理约束规范
version: 1.0.0
status: Active
canonical: true
documentType: feature-prd
parent: docs/product/features/recipe.md
---

# DPS 包装纸箱规格与托盘码垛物理约束规范

## 1. 概述与范围

本规范定义了 DPS（Domec Palletizing System）工业码垛系统中**包装纸箱规格（Packaging Material / Carton Specification）**、**标准托盘承载空间**以及在配方设计与生产执行过程中的**物理几何约束与防呆校验规则**。

本文档作为 [DPS 配方引擎产品需求](recipe.md) 与 [物料主数据](material-domain.md) 的物理约束规范基准，供工艺工程师设计配方、HMI 交互防呆及服务端几何校验引擎共同遵循。

```mermaid
flowchart TD
    Carton[包装纸箱规格 L×W×H] --> CheckCapacity{物理容量与边界评估}
    Pallet[标准托盘 1400×1200mm] --> CheckCapacity
    CheckCapacity --> RuleBoundary[托盘边界无外悬约束]
    CheckCapacity --> RuleOverlap[箱间零重叠与干涉检查]
    CheckCapacity --> RuleCapacity[单层最大箱数容量上限]
    CheckCapacity --> RuleHeight[整托总高度与安全载荷]
    RuleBoundary --> HMI[HMI 实时防呆与智能寻位]
    RuleOverlap --> HMI
    RuleCapacity --> HMI
    RuleHeight --> ServerVal[服务端发布原子性校验]
```

---

## 2. 术语与定义

| 中文术语 | 英文 / 代码映射 | 工业定义与约束 |
|---|---|---|
| **包装纸箱** | `PackagingMaterial` / `Carton` | 用于容纳成品的瓦楞纸箱包装单元，包含长、宽、高三维几何尺寸与空箱自重 |
| **标准托盘** | `StandardPallet` | 当前项目统一采用的木质/复合工业托盘，标称承载尺寸为 1400 mm × 1200 mm |
| **箱位足印** | `BoxFootprint` | 纸箱在托盘承载平面（XY 二维平面）上的物理投影矩形 |
| **外悬容差** | `Overhang Tolerance` | 箱体超出托盘物理承载边缘的最大允许外凸距离；当前工程基准要求外悬为 0 mm（即严禁越界） |
| **箱间干涉** | `Collision / Overlap` | 同一层内两个箱位的足印投影发生相交或间距小于安全阈值 |
| **单层容量上限** | `MaxLayerCapacity` | 基于托盘物理面积与单箱底面积推导出的理论最大容纳箱数，用于 HMI 防呆拦截 |
| **标签外贴面** | `LabelFace` | 纸箱外贴条码标签的朝向侧面（前向 Front、后向 Back、左向 Left、右向 Right） |

---

## 3. 包装纸箱物理规格要求

### 3.1 基础几何与重量属性
包装纸箱的主数据在物料域（`Kind == 'Packaging'`）中集中维护，配方仅引用物料快照：

| 参数 | 字段名称 | 单位 | 允许范围 / 校验要求 |
|---|---|---|---|
| **箱体长度** | `LengthMm` | mm | 100.0 ～ 800.0 mm，必须为正数 |
| **箱体宽度** | `WidthMm` | mm | 100.0 ～ 600.0 mm，必须为正数，且 $WidthMm \le LengthMm$ |
| **箱体高度** | `HeightMm` | mm | 50.0 ～ 500.0 mm，必须为正数 |
| **空箱自重** | `TareWeightKg` | kg | 0.050 ～ 5.000 kg，包装物料专用，成品严禁配置 |
| **满箱标称重量** | `NominalPackedUnitWeightKg` | kg | 0.100 ～ 50.000 kg，配方工艺配置属性 |

### 3.2 纸箱旋转位姿与尺寸变换
纸箱在二维托盘平面的旋转角度仅支持正交四向（$0^\circ, 90^\circ, 180^\circ, 270^\circ$）：
- **$0^\circ$ / $180^\circ$（正向/反向）**：
  $$\text{投影长边 } L_{footprint} = LengthMm, \quad \text{投影短边 } W_{footprint} = WidthMm$$
- **$90^\circ$ / $270^\circ$（顺时针 90°/270°）**：
  $$\text{投影长边 } L_{footprint} = WidthMm, \quad \text{投影短边 } W_{footprint} = LengthMm$$

---

## 4. 托盘物理空间基准与局部坐标系

标准工业托盘采用严格局部笛卡尔直角坐标系：
- **机械基准原点 (0, 0, 0)**：位于托盘承载面机械定位基准角 A（俯视视角左下角）。
- **X 轴正方向**：沿托盘 1400 mm 长边向右，有效范围 $[0, 1400]$ mm。
- **Y 轴正方向**：沿托盘 1200 mm 短边向上，有效范围 $[0, 1200]$ mm。
- **Z 轴正方向**：沿垂直向上方向，托盘承载上表面为 $Z = 0$。
- **箱位参考点**：采用**纸箱底面几何中心** $(x_{center}, y_{center})$ 作为参考坐标。

---

## 5. 码垛物理约束与防呆规则矩阵

为保障码垛机器人安全运行与运输稳定性，系统在 **HMI 设计态** 与 **Server 发布态** 实施以下物理防呆与几何校验：

### 5.1 托盘边界无外悬约束（No-Overhang Rule）
任何箱位的底面投影矩形必须完全落在托盘物理承载区域之内：
$$\begin{cases}
x_{center} - \frac{L_{footprint}}{2} \ge 0 \\
x_{center} + \frac{L_{footprint}}{2} \le 1400 \\
y_{center} - \frac{W_{footprint}}{2} \ge 0 \\
y_{center} + \frac{W_{footprint}}{2} \le 1200
\end{cases}$$
- **HMI 防呆**：坐标输入框自动钳位在 $[L_{footprint}/2, 1400 - L_{footprint}/2]$ 与 $[W_{footprint}/2, 1200 - W_{footprint}/2]$ 范围内；拖拽时自动吸附且禁止拖出边界。
- **违规处理**：若箱位越界，画布箱体高亮标红，右侧校验卡片提示“箱位超出托盘物理边界”，阻断配方提交与发布。

### 5.2 箱体零碰撞与间隙约束（Collision & Gap Rule）
同层内任意两个箱位 $A$ 与 $B$ 的投影包围盒不得重叠：
$$\text{Overlap}(A, B) \iff (|x_A - x_B| < \frac{L_A + L_B}{2} + \text{gap}) \land (|y_A - y_B| < \frac{W_A + W_B}{2} + \text{gap})$$
- 当前基准最小安全间隙 $\text{gap} \ge 0$ mm。
- **HMI 防呆**：移动或添加箱位时，实时进行 2D AABB 碰撞检测。若检测到重叠，发生干涉的箱位边框呈现红色警示虚线，右侧校验卡片实时显示“存在箱体干涉重叠”，保存时提示风险。

### 5.3 单层最大容纳箱数与添加防呆（Capacity Limit Rule）
为杜绝操作员在界面上无限制盲目添加纸箱导致堆叠死锁，系统建立单层物理容量限制：
$$\text{MaxBoxesPerLayer} = \min\left(100, \left\lfloor \frac{1400 \times 1200}{L_{box} \times W_{box}} \times 1.15 \right\rfloor\right)$$
- **HMI 防呆**：当当前层箱数达到 $\text{MaxBoxesPerLayer}$ 时，“+ 添加纸箱”按钮自动禁用，悬停提示“已达到托盘单层物理容量上限”。
- **智能排布空位寻址**：点击“+ 添加纸箱”时，系统自动扫描托盘网格寻找第一个能够容纳箱体且与其他箱体不重叠的可用坐标；若当前层空间已满无可用空位，立即终止添加并提示操作员。

### 5.4 标签外贴朝向规则（Label Facing Rule）
位于托盘外围四周边沿的纸箱，其条码标签面应优先朝向托盘外部空间，以便立体库扫码相机和叉车读码器采集：
- 靠下沿箱位（$y \approx W/2$）：标签面应为“前向（Front）”；
- 靠上沿箱位（$y \approx 1200 - W/2$）：标签面应为“后向（Back）”；
- 靠左沿箱位（$x \approx L/2$）：标签面应为“左向（Left）”；
- 靠右沿箱位（$x \approx 1400 - L/2$）：标签面应为“右向（Right）”。
- **校验反馈**：若外围箱体标签面朝向垛内，校验卡片提示“建议调整外周纸箱标签朝向为向外”。

### 5.5 整托总高度与总重量物理安全阈值
- **最大码垛总高度**：
  $$H_{total} = \text{LayerCount} \times HeightMm \le 2000 \text{ mm}$$
  超过 2000 mm 时，系统给出黄色高度超限安全预警。
- **最大托盘载荷**：
  $$W_{total} = \text{TotalBoxes} \times \text{NominalPackedUnitWeightKg} \le 1500 \text{ kg}$$
  超过标准工业木托盘安全额定载荷 1500 kg 时，系统给出超重安全预警并阻断发布。

---

## 6. HMI 操作防呆与交互响应行为

1. **选择包装物料联动**：选择纸箱规格后，系统实时加载长度、宽度、高度，并在画布底部显示纸箱尺寸 `长×宽×高 mm`。
2. **单层箱数指示器**：实时计算每层箱数与整托总箱数，当接近或达到物理面积上限时给出直观指示。
3. **撤销与恢复快捷控制**：支持快捷键 `R`（旋转 90°）、`Delete`（删除箱位）、方向键微调（网格 10mm 吸附）。
4. **一键智能排布**：基于确定性正交几何算法生成合规候选方案，推荐最佳利用率布局。
