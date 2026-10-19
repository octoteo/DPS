---
documentId: DPS-ARCH-PALLET-LAYOUT-RULES
title: DPS 码垛配方智能排布引擎核心规则与一等公民架构规范
version: 1.0.0
status: Active
canonical: true
documentType: architecture-standard
parent: docs/architecture/sad.md
---

# DPS 码垛配方智能排布引擎核心规则与一等公民架构规范

## 一页规则全景图

```mermaid
flowchart TD
    subgraph CoreGoal ["核心设计目标: 物理可垛 · 力学稳定 · 轨迹无碰 · 节拍最优 · 视觉可读"]
        direction TB
    end

    subgraph R1_Stability ["一、结构力学与物理堆码稳定性"]
        R1["【规则 1】层排布成对互锁与错缝咬合 (Pattern Pair)"]
        R2["【规则 2】整垛 3D 复合重心代数自平衡 (3D CoM Balancing)"]
        R3["【规则 3】托盘边缘控制与防滑移收敛 (Overhang & Flush Control)"]
    end

    subgraph R2_Kinematics ["二、机器人运动学与执行可行性"]
        R4["【规则 4】基于拓扑 DAG 的免干涉放料时序 (Collision-Free Sequence)"]
        R5["【规则 5】夹爪动态进退走廊与净空包络 (Gripper Clearance Corridor)"]
    end

    subgraph R3_Throughput ["三、产线节拍与生产效率"]
        R6["【规则 6】双箱/多箱联抓成组规划 (Multi-Pick Clustering)"]
    end

    subgraph R4_Process ["四、工艺包装与物流质检"]
        R7["【规则 7】层间隔板与护角垫板插入 (Slip Sheet / Tier Sheet)"]
        R8["【规则 8】外周标签 360° 无盲区朝外与视距 (Perimeter Label Facing)"]
    end

    CoreGoal --> R1_Stability
    CoreGoal --> R2_Kinematics
    CoreGoal --> R3_Throughput
    CoreGoal --> R4_Process
```

---

## 1. 中文术语表

| 中文术语 | Code / API 映射 | 工业定义与约束 |
|---|---|---|
| **成对互锁图样** | `PatternPair` | 主层（Layer A）与交替层（Layer B）联合求解的互补图样对，两层箱数相同且相互错缝咬合 |
| **错缝搭接率** | `InterlockingRatio` | 上层纸箱跨接覆盖在下层接缝处的非重叠有效咬合面积占比（ASTM D4169 / ISO 2234 标准） |
| **垂直通缝** | `Chimney / Column Seam` | 上下层纸箱边界完全重合形成的贯通缝隙；通缝率高会导致独立柱倾倒瓦解 |
| **3D 复合重心自平衡** | `3D CoM Self-Balancing` | 奇偶层偏心矢量在空间上反向代数抵消，使整垛高位合成重力线严格收敛在托盘中心核心区 |
| **免干涉放料拓扑** | `Collision-Free Sequence` | 遵循“由远及近、由内向外、由低向高”空间拓扑 DAG 生成的无碰撞放料次序 |
| **夹爪进退净空走廊** | `Gripper Clearance Corridor` | 纸箱在被夹爪置入目标位姿瞬间，夹爪物理外廓所需的安全进入与退刀无障碍空域 |
| **多箱联抓成组率** | `Multi-Pick Clustering Ratio` | 布局中可被夹爪同时并排抓取的箱对/箱组比例，直接决定产线抓取循环总次数与整线 OEE |
| **托盘边缘裕量** | `Edge Margin / Overhang` | 货物外轮廓相对于托盘物理边界的齐平（Flush）、受控微外悬（Overhang）或安全缩进（Inset） |
| **层间隔板** | `Slip Sheet / Tier Sheet` | 插入特定层间的抗剪切瓦楞板或防滑垫片，用于增强摩擦力或隔绝上下层压力 |
| **外周标签朝外率** | `OutwardLabelRatio` | 托盘外周露出的外贴标签占外围总箱数的比例，用于保证立库扫码门 100% 可视读 |

---

## 2. 核心规则一等公民体系

### 规则 1：层排布成对互锁与错缝咬合规则（Pattern Pair Interlocking Rule）

#### 1.1 工业力学背景与直立通缝危害
- **直立柱堆码（Column Stacking）**：上下层箱角对齐，垂直抗压理论最大，但**横向抗剪切力几乎为零**。在叉车转弯、起停颠簸（ASTM D4169）或急刹时，各独立柱失去侧向牵拉，极易沿垂直通缝发生灾难性整体坍塌；
- **互锁交替堆码（Interlocking Stacking）**：上层箱体骑跨在下层两只或多只箱子的接缝上（类似建筑砌砖“错缝咬合”），通过货物重力产生层间静摩擦力，将相邻立柱锁紧为整体刚性网格，抗倾翻能力提升 300% 以上。

#### 1.2 中心对称陷阱与数学反证
在纯几何求解中，若将正交居中网格（$M \times N$）仅做中心 180° 对称反演：
$$x' = L_p - x, \quad y' = W_p - y, \quad \theta' = (\theta + 180^\circ) \pmod{360^\circ}$$
- **反证证明**：中心对称正交网格在中心点 180° 反演后，每个箱位的占地包围盒（Footprint）恰好映射到对称网格的原位置上，投影轮廓 100% 重合；
- **结论**：中心 180° 翻转对于正交矩阵无法产生任何物理错缝，直立通缝依然贯通，错缝搭接率恒等于 0.0%。

#### 1.3 四大工业互锁生成算子
系统为每个主层候选 $P_A$ 动态合成或匹配交替层 $P_B$：

```mermaid
flowchart LR
    A["主层图样 P_A"] --> Op1["算子 1: 正交 90° 旋转对偶 (Orthogonal 90° Swap)"]
    A --> Op2["算子 2: 轴对称镜像反演 (Axis-Aligned Mirror X / Y)"]
    A --> Op3["算子 3: 对偶分块置换 (Dual Block Partition Swap)"]
    A --> Op4["算子 4: 砌砖错位平移 (Brick Staggering)"]
    Op1 & Op2 & Op3 & Op4 --> Eval["计算层间错缝搭接率 (Interlocking Ratio)"]
```

1. **正交 90° 旋转对偶**：主层为 0° 横向排列，交替层为 90° 纵向排列；错缝搭接率天然接近 100%；
2. **轴对称镜像反演**：沿托盘对称中轴线 $X = L_p/2$ 或 $Y = W_p/2$ 执行镜像，彻底打破中心对称性，使原有交错线在空间上完全错开；
3. **对偶分块置换**：针对分块正交（如左侧竖放、右侧横放），交替层执行区域置换（左侧横放、右侧竖放），箱数严格守恒且接缝垂直正交互锁；
4. **砌砖错位平移**：针对纯单向网格，相邻行或交替层整体平移半个箱长 $\Delta = L_b/2$，两端错位补齐。

#### 1.4 错缝搭接率量化度量公式
设主层箱集合为 $\{A_i\}_{i=1}^N$，交替层箱集合为 $\{B_j\}_{j=1}^M$。

对于主层任意箱 $A_i$，其与交替层箱 $B_j$ 的投影交集面积为 $\text{Overlap}(A_i, B_j)$。定义单箱最大重叠比率：
$$S(A_i) = \frac{\max_{j=1}^M \text{Overlap}(A_i, B_j)}{\text{Area}(A_i)}$$
整垛层间错缝搭接率定义为：
$$\text{InterlockingRatio}(A, B) = 1.0 - \frac{1}{N} \sum_{i=1}^N S(A_i)$$
- **指标门限**：
  - $\text{InterlockingRatio} = 0.0$：完全通缝直列（最不稳定）；
  - $0.0 < \text{InterlockingRatio} < 0.30$：微弱搭接（需补强包装或缠膜）；
  - $\text{InterlockingRatio} \ge 0.30$：工业级合格互锁（基本抗剪切）；
  - $\text{InterlockingRatio} \ge 0.50$：优质互锁咬合（ASTM D4169 推荐标准）。

---

### 规则 2：整垛 3D 复合重心代数自平衡规则（3D Center of Mass Balancing）

#### 2.1 复合偏载机理
单层重心偏心量虽然较小（如 30mm），但多层累积后：
$$\vec{E}_{total} = \frac{\sum_{k=1}^K m_k \cdot z_k \cdot \vec{e}_k}{\sum_{k=1}^K m_k \cdot z_k}$$
若各层偏心方向一致，高位质心会导致侧翻倾覆力矩剧增，叉车制动与立库穿梭车高速转弯时极易脱轨或倾翻。

#### 2.2 互补代数自平衡设计
在求解交替图样对 $(P_A, P_B)$ 时，将偏心互补作为重要硬性指标：
$$\vec{e}_A + \vec{e}_B \to \mathbf{0}$$
奇数层偏向方位角 $\phi$，偶数层自适应偏向 $\phi + 180^\circ$。双层偶数堆叠完成后，整托总偏心量自动在空间上代数抵消，合成质心始终锁定在托盘物理轴心 $\pm 10\text{mm}$ 安全柱体内。

---

### 规则 3：托盘边缘控制与防滑移规则（Pallet Edge & Overhang Control）

#### 3.1 边缘策略配置矩阵

| 策略枚举 | Code | 物理约束行为 | 典型适用场景 |
|---|---|---|---|
| **零外悬齐平** | `FlushOnly` | 纸箱外轮廓严禁超出托盘承载边缘（外悬容差 $= 0\text{mm}$） | 自动化立体仓库、窄巷道穿梭车、高密货架 |
| **受控微外悬** | `AllowSymmetricOverhang` | 允许且要求四周对称外凸 $10 \sim 25\text{mm}$，且必须两边对称 | 海运集装箱内胆密排、高密度公路干线物流卡车 |
| **防滑移内缩** | `AntiSlipInset` | 纸箱边缘距托盘外沿至少内缩 $\ge 20\text{mm}$，且留白分布均匀 | 缠绕膜整体包络作业、防叉车角刮蹭保护 |

---

### 规则 4：免干涉放料拓扑时序规则（Collision-Free Sequence Rule）

#### 4.1 碰撞干涉物理成因
机器人机械臂末端安装有夹爪或吸盘。若排布方案中的序号 `Sequence`（1, 2, 3...）未经过运动学规划，一旦先在靠外或靠前位置放置了纸箱，后续机械臂将低位/深位纸箱放置进托盘深处时，夹爪工具外廓或被搬运纸箱必定与已有箱体发生致命刚性碰撞。

#### 4.2 空间拓扑有向无环图（DAG）时序求解
排布引擎在完成几何求解后，必须根据机器人工位机座原点与来料输送线方位角，执行三维拓扑排序：
1. **深度优先原点投射**：定义投射轴 $\vec{V}_{\text{feed}}$（由机器人基座朝向托盘远端）；
2. **拓扑序构建原则**：
   - **由远及近（Far to Near）**：远离来料与机器人基座的深角箱位优先放置；
   - **由内向外（Inside to Outside）**：中心包裹箱位优先于外沿包围箱位放置；
   - **由低向高（Bottom to Top）**：底层图层 100% 放置完成后才允许开始上一层。
3. **输出承诺**：引擎输出的 `BoxPlacement.Sequence` 即为免干涉执行时序，现场 PLC / 机器人控制器直接按序取放即可确保 0 碰撞。

---

### 规则 5：夹爪动态进退走廊与净空规则（Gripper Clearance Corridor）

#### 5.1 夹爪动态包络
夹爪的有效物理包络厚度为 $T_{\text{gripper}}$（真空吸盘侧裙 $15\sim 25\text{mm}$，侧向夹爪气缸 $40\sim 60\text{mm}$）。
每个箱位在执行“就位（Place）与释放（Release）”动作时：
- 必须保证至少有一侧存在宽度大于 $T_{\text{gripper}}$ 的退刀无障碍通道；
- 避免四周被其他已放置箱位完全“封死”形成垂直深井无法退刀。

---

### 规则 6：多箱联抓成组规划规则（Multi-Pick Grouping Rule）

#### 6.1 产线节拍与 OEE 瓶颈
在高速流水线（如饮料、啤酒、调味品）中，单箱抓取（1 Pick 1 Place）机器人物理极限为 600~800 箱/小时。当来料节拍达到 1200~1800 箱/小时时，必须采用**双箱联抓（Twin-Pick）或整排抓取（Row-Pick）**。

#### 6.2 联抓成组度量因子
图样中两两相邻、方向相同且共线对齐的纸箱对被标记为一个联抓单元（Pick Group）。
- **成组利用率**：$\eta_{\text{group}} = \frac{2 \times N_{\text{pairs}}}{N_{\text{total}}}$；
- **抓取节拍循环估算**：$\text{TotalCycles} = N_{\text{total}} - N_{\text{pairs}}$；
- 引擎 Pareto 优化时，对高成组率的候选给予显著正向加权。

---

### 规则 7：层间隔板/垫板插入规则（Slip Sheet / Tier Sheet Rule）

#### 7.1 隔板的力学分流效应
- 插入特定层间的硬纸板具有极高的面内抗剪切刚度；
- **自适应策略切换**：
  - 在**铺设有层间隔板的接触面**，上下层允许采用**直立对齐堆码（Column Stacking）**，以获取 100% 纸箱垂直抗压强度，由隔板承担横向拉扯防滑；
  - 在**无隔板直接接触面**，强制采用**错缝互锁堆码（Interlocking Stacking）**，通过箱体咬合保障稳定性。

---

### 规则 8：外周标签 360° 无盲区朝外规则（Perimeter Label Facing Rule）

#### 8.1 视觉可读性硬性闭环
1. 托盘外周露出的外侧立面，是立库读码门与出库扫码相机唯一可见视角；
2. 任何处于外周的纸箱，其固有标签面 `LabelFace` 经过旋转后，**必须朝向托盘外部法线方向**；
3. **尽力而为（Best-effort）与阻断分级**：当几何比例无法做到 100% 标签全朝外时，引擎采用最小未朝外惩罚，并在 HMI 准确标识异常箱位。

---

## 3. 多目标 Pareto 决策体系与演进路线

```mermaid
flowchart TD
    subgraph MultiObjective ["通用排布引擎 Pareto 综合评价函数"]
        Score["Fitness = w1·CapacityTier + w2·InterlockingRatio + w3·OutwardLabelRatio - w4·CoMOffset + w5·MultiPickBonus"]
    end

    subgraph PhaseRoadmap ["分阶段演进路线"]
        P1["第一阶段: 核心物理闭环 (当前交付)"]
        P2["第二阶段: 动力学自平衡与高节拍"]
        P3["第三阶段: 高级工艺与包装辅料"]
        P1 -->|巩固稳定基线| P2 -->|产线极致赋能| P3
    end

    P1 -.->|落地规则| R1_impl["规则 1 (互锁对) + 规则 8 (标签朝外) + 规则 4 (免干涉时序)"]
    P2 -.->|落地规则| R2_impl["规则 2 (3D 重心) + 规则 6 (多箱联抓) + 规则 3 (边缘控制)"]
    P3 -.->|落地规则| R3_impl["规则 7 (层间隔板) + 规则 5 (夹爪退刀净空)"]
```

### 第一阶段（当前交付范围）：核心物理闭环
1. **层排布成对互锁图样求解（Pattern Pair）**：实现四大交替算子，杜绝垂直通缝，计算错缝搭接率；
2. **外周标签朝外优化**：保持固有属性，自动自适应计算最佳朝向；
3. **免干涉放料时序生成**：按照由远及近、由内向外拓扑排序生成 `Sequence`。

### 第二阶段：动力学自平衡与产线高节拍
1. **3D 重心反向自平衡**：奇偶层偏心矢量代数抵消；
2. **多箱联抓成组规划**：双箱成对识别与抓取循环总数优化；
3. **托盘边缘控制参数化**：支持齐平、微外悬与安全内缩策略配置。

### 第三阶段：高级工艺与包装辅料全闭环
1. **层间隔板/垫板插入与分流展开**；
2. **夹爪进退净空走廊与退刀碰撞检测**。

---

## 4. 验收矩阵

| 规则 | 验证场景 | 预期断言与交付证据 |
|---|---|---|
| **规则 1 错缝互锁** | 奇偶层交替模式排布求解 | 主层与交替层几何轮廓非 100% 重合；$\text{InterlockingRatio} \ge 30\%$；杜绝直立贯穿通缝 |
| **规则 1 错缝搭接率** | 完全重叠正交网格反例 | 错缝咬合率计算输出严格为 0.0%，并输出“直立通缝无咬合”诊断警告 |
| **规则 4 免干涉时序** | 托盘深角与外侧箱位时序比对 | 远离机器人基座（托盘远端深角）的箱位 Sequence 严格小于托盘前沿外侧箱位 |
| **规则 8 标签朝外** | 外围箱位旋转与法向量校验 | 外周箱位实际标签朝向属于外露法向量集合，无朝向垛内缺陷 |
| **单层重复兼容性** | 单层重复模式求解 | 保持经典单层最高利用率与垂直抗压，不强制生成交替层 |

---

## 5. Code / API Mapping

| 中文业务概念 | 契约 / 领域映射 | 模块归属 |
|---|---|---|
| 成对互锁候选 | `AutoLayoutCandidateResponse.AlternatePlacements` | `Domec.DPS.Contracts` |
| 错缝搭接率 | `AutoLayoutCandidateResponse.InterlockingRatio` | `Domec.DPS.Contracts` |
| 互锁描述信息 | `AutoLayoutCandidateResponse.InterlockingDescription` | `Domec.DPS.Contracts` |
| 错缝搭接率算法 | `RecipeGeometry.CalculateInterlockingRatio` | `Domec.DPS.Domain` |
| 免干涉放料排序 | `LayoutHelper.SortCollisionFreeSequence` | `Domec.DPS.Domain` |
| 成对图样生成调度 | `PalletLayoutEngine.ResolvePatternPair` | `Domec.DPS.Domain` |
| 互锁可视化徽标 | `RecipeInspectorPanel.vue` | `frontend` |
