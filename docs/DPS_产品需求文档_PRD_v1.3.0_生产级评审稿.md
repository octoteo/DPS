# DPS · 多麦智能码垛系统

## 生产级产品需求文档（PRD）

**副标题：全线扫码称重分流、物料主数据、码垛配方引擎与双层输送集成**  
**文档版本：** v1.3.0-DRAFT  
**文档状态：** 生产级评审稿 · 原型重构门禁  
**当前基线：** PRD v1.0.0 + v1.1.0-DRAFT + v1.2.0-DRAFT + DPS V2.5.0-RC + V2.6.0-RC + 本轮现场确认  
**目标原型：** DPS V2.7.0-RC（本文档评审通过后启动）  
**目标实现：** Windows · .NET 10 · WPF · SQLite WAL  
**现场通信：** PLC：OPC UA；CAM-01 / CAM-02 / SCALE-01：TCP  
**日期：** 2026-08-08  
**责任组织：** Domec Industrial / 多麦智能制造

> 本文档是 DPS 后续 WPF 生产实现、V2.7 原型重构、PLC/TCP 联调、FAT/SAT 与数据迁移的需求主基线。本文档通过评审前，不开始原型重构；现场 NodeId、IP、端口、厂家命令、机械极限和安全参数不得由软件团队自行推断。

## 文档控制

| 项目 | 内容 |
| --- | --- |
| 产品 | DPS · Domec Palletizing System · 多麦智能码垛系统 |
| 文档用途 | 产品范围冻结、架构输入、开发拆分、测试验收、客户技术评审 |
| 版本 | v1.3.0-DRAFT |
| 状态 | 生产级评审稿 |
| 需求优先级 | P0 必须；P1 重要；P2 增强 |
| 运行模式 | 仅自动模式、手动模式；不引入半自动模式 |
| 安全边界 | DPS 不替代 PLC / 安全 PLC / 硬接线安全回路 |
| 原型门禁 | 本 PRD 评审批准后才启动 V2.7.0-RC 重构 |

### 修订记录

| 版本 | 日期 | 状态 | 主要变化 |
| --- | --- | --- | --- |
| v1.0.0 | 2026-08-04 | 生产实现基线 | 冻结 WPF 主功能、配方、托盘、PLC 握手、权限、追溯与运维基线。 |
| v1.1.0-DRAFT | 2026-08-08 | 评审稿 | 将 CAM-01 / CAM-02 / SCALE-01 纳入 DPS；增加 S1 NG 分流、S2 上下层分流、全线 2D/3D 重构。 |
| v1.2.0-DRAFT | 2026-08-08 | 评审稿 | 产品管理重构为物料管理；配方选择成品物料与包装物料；运行托盘绑定配方版本；新增层型规则/奇偶层；纸箱能力范围改为版本化可配置参数。 |
| v1.3.0-DRAFT | 2026-08-08 | 本稿 | 冻结包装尺寸/码垛字段数据归属：长宽高归包装物料；码垛层数归配方；每层数量、总数、总高由配方引擎派生；A～L“单重”定义为包装成品单元标称重量并归 RecipeVersion。 |

### 本版覆盖的旧结论

| 旧结论 | v1.3.0 处理 |
| --- | --- |
| Product 一条记录同时表示成品、纸箱尺寸和配方 | 废止；统一为 Material 物料主数据，成品与包装纸箱均为独立物料。 |
| 配方独立维护纸箱长宽高 | 废止；配方选择包装物料，尺寸从包装物料读取并形成版本快照。 |
| 成品物料直接作为生产时唯一配方绑定事实 | 调整；生产运行以 ProductionPallet → RecipeVersion 为事实，配方自身包含成品物料与包装物料。 |
| 纸箱最大/最小尺寸硬编码 | 废止；改为版本化 Packaging Capability Profile，可在机械绝对能力内调整运行允许范围。 |
| S1/S2 仅外围设备诊断 | 废止；S1/S2 属于 DPS 正式业务分流流程。 |
| CAMERA-02 计算最终托盘 | 废止；S2 只决定 Upper/Lower，最终托盘与 XYZR 只在最终抓取点计算。 |
| 两机器人竞争一个公共抓取队列 | 不再作为主模型；Upper → Pick1 → Robot1，Lower → Pick2 → Robot2。 |
| A～L 表“单重”作为包装物料自身重量 | 废止；“单重”定义为装入成品后的包装成品单元标称重量，归属 RecipeVersion.NominalPackedUnitWeight；包装物料只维护纸箱几何主数据，空包装自重如有需要另设可选字段。 |

# 1. 执行摘要

DPS 是运行于 Windows 工业一体机的码垛 WCS/HMI。系统负责物料、码垛配方、运行托盘、两处前置分流、最终抓取点码垛计算、双机器人任务、PLC 业务握手、设备通信、报警、追溯、权限、诊断、备份和升级。

本版将业务闭环明确分成三段：

```text
S1 质量分流
PLC到位 → CAM-01扫码 + SCALE-01称重 → DPS判定 CONTINUE / NG → PLC执行

S2 物流分流
PLC到位 → CAM-02扫码 → DPS判定 UPPER / LOWER → PLC执行

最终抓取点码垛
Pick1/2到位 → DPS核心计算 → 选择最终托盘 → 层/箱位 → XYZR → 机器人执行 → 完成确认
```

本版同时冻结新的主数据与配方模型：

```text
Material（物料）
├─ 成品物料：例如 XMSU7
└─ 包装物料：例如 XMSU7BZ（实际纸箱物料，维护长/宽/高；空包装自重可选）

RecipeVersion（码垛配方版本）
├─ FinishedMaterialId = XMSU7
├─ PackagingMaterialId = XMSU7BZ
├─ PalletTypeId
├─ NominalPackedUnitWeight（包装成品单元标称重量）
├─ LayerCount
├─ LayerPatterns（层型 A/B/...）
├─ LayerRule（单层重复 / 奇偶层交替 / 自定义循环 / 逐层指定）
└─ 几何、顺序、偏移、派生总数/总高、校验与版本信息

ProductionPallet（运行托盘）
└─ 绑定一个不可变 Published RecipeVersion
```

核心产品原则：

- 前置相机只做分流，不提前锁定最终托盘箱位。
- 纸箱物理尺寸属于“包装物料”主数据，不在配方中作为第二份可编辑事实。
- A～L 表中的“单重”定义为实际被称重和抓取的包装成品单元标称重量，属于 RecipeVersion，而不是空纸箱物料自身重量。
- 配方定义“什么成品、使用什么包装物料、在什么托盘规格上、按什么层型规则码”。
- 运行托盘在一个托盘周期内固定引用一个已发布配方版本。
- 纸箱最大/最小能力边界不硬编码，采用可配置、可版本化、可审计的能力配置。
- PLC 是物理执行权威；WPF 写入成功不等于 PLC 接受，更不等于机械动作完成。

# 2. 产品定位、目标与非目标

## 2.1 产品定位

DPS 不是机器人运动控制器，也不是纯数据看板。它是码垛单元的上层业务控制与工业 HMI：负责业务识别、分流判定、配方与托盘运行事实、任务规划、目标位姿、通信协调、恢复、追溯和运维；实时运动、安全互锁和低层执行由 PLC、机器人控制器和安全系统负责。

## 2.2 产品目标

1. 建立从 S1 检测、S2 上下层分流到最终码垛完成的可确定、可追溯、可恢复闭环。
2. 建立统一 Material 主数据，使成品、包装纸箱等均以物料方式维护，不混淆“产品”和“包装尺寸”。
3. 建立通用码垛配方引擎，支持自定义包装尺寸、层型、奇偶层规则和版本化发布。
4. 让运行托盘绑定明确的配方版本，避免生产过程中配方漂移。
5. 在低成本 Windows 一体机上保持稳定、可诊断、可升级、可恢复。

## 2.3 非目标

- 不直接驱动电磁阀、电机、气缸、变频器、安全继电器或安全回路。
- 不在 WPF 中实现急停、安全门、光栅、安全速度或机器人安全防碰撞逻辑。
- 不计算机器人完整运动轨迹、抓手 TCP 接近轨迹或伺服插补。
- 不在本版建设 WMS/MES/ERP、云端多工厂平台或移动端主控。
- 不负责上游二维码打印。
- 不以 3D 作为生产控制闭环的唯一信息源。
- 不在未拿到厂家协议时虚构 TCP 命令、IP、端口、帧格式或 OPC UA NodeId。
- 不默认支持混合 SKU 同托盘；如未来需要，另立需求。

# 3. 系统边界与全线拓扑

## 3.1 控制责任

| 对象 | DPS | PLC / 机器人 / 安全系统 |
| --- | --- | --- |
| S1 到位 | 订阅、创建业务事务 | 传感器判断并上报 |
| CAM-01 / SCALE-01 | TCP 主动读取、解析、业务判定 | 不负责 DPS 业务规则 |
| NG 判定 | 负责 CONTINUE / NG 业务结果 | 执行输送与 NG 物理动作 |
| S2 分流 | 负责 UPPER / LOWER 业务结果 | 执行提升/分流机构 |
| 最终托盘选择 | 负责 | 提供现场设备状态 |
| 层/箱位/XYZR | 负责纸箱目标位姿 | 负责运动执行与坐标转换约定 |
| 安全 | 只读显示、命令前置校验 | 最终安全权威 |

## 3.2 全线业务拓扑

```text
包装/前处理
    ↓
S1 · 自动称重 + CAMERA-01扫码 + NG剔除
    ├─ NG → NG回收线
    └─ CONTINUE
         ↓
S2 · CAMERA-02扫码分流
    ├─ UPPER → 上层输送 → Pick Point 1 → Robot 1
    └─ LOWER → 下层输送 → Pick Point 2 → Robot 2
                                      ↓
                           最终抓取点核心码垛计算
                                      ↓
                         运行托盘 / 20个托盘工位
```

## 3.3 现场布局参考

[[LAYOUT_IMAGE]]

该图用于表达设备相对位置和物流拓扑，不作为坐标、尺寸、NodeId、机械包络或安全距离的工程依据。最终 2D/3D 应以现场机械图、电气图和签字的坐标表为准。

# 4. 产品原则

1. **Alarm Always Wins**：活动严重报警优先于统计和装饰。
2. **Safety Before Convenience**：危险动作先校验权限、模式、互锁和数据质量。
3. **2D First**：2D 是默认生产视图；3D 独立、可关闭、可降级。
4. **Single Source of Truth**：包装物料长/宽/高只维护在 Material；包装成品单元标称重量维护在 RecipeVersion；配方对尺寸只读引用并形成发布快照。
5. **Recipe Version Is Immutable in Production**：运行托盘固定引用 Published RecipeVersion。
6. **Routing Is Not Palletizing**：S1/S2 是分流；最终托盘和码放计算只在抓取点发生。
7. **Write Success Is Not Completion**：传输成功、PLC 接受、机械执行、业务落库分别建模。
8. **Unknown Is First-Class**：无法确认最终状态时进入 Unknown / ReconciliationRequired，不猜测完成。
9. **Configuration Over Hardcode**：纸箱能力范围、托盘规格、路由策略等必须配置化并受治理。
10. **No Silent Override**：超出机械绝对能力不得通过工程师“强制忽略”绕过。

# 5. 用户、权限与运行模式

## 5.1 角色

| 角色 | 主要职责 | 典型限制 |
| --- | --- | --- |
| 操作员 | 生产值守、报警确认、运行托盘/换板、查看追溯 | 不编辑配方、能力参数、通信参数和手动点动 |
| 工程师 | 物料、配方、层型、手动控制、标定、设备诊断、运行能力范围 | 不管理系统级账号策略和软件发布治理 |
| 管理员 | 用户、权限、系统配置、机械能力参数、备份恢复、升级回滚 | 仍受 PLC 安全互锁和审计约束 |

## 5.2 运行模式

系统只存在：

- 自动模式：执行自动生产流程；禁止危险工程调试和点动。
- 手动模式：允许经授权的手动控制、标定和工程调试；停止创建新的自动码垛任务。

暂停、恢复、故障、对账属于生产/业务状态，不是第三种运行模式。

## 5.3 高风险操作

以下动作必须经过 Application 层统一权限管道：能力参数激活、机械绝对边界修改、配方发布、强制换板/释放、标定、受控 PLC 写入、设备主动调试、备份恢复、升级回滚。高风险动作至少记录用户、角色、时间、原因、前后值、CommandId/CorrelationId 和最终结果。

# 6. 物料管理（由“产品管理”重构）

## 6.1 业务定义

“产品管理”在正式产品中定义为 **物料管理（Material Management）**。成品和纸箱包装均是独立物料，不采用“成品 + 包装子表”的专用数据结构。

示例：

```text
Material XMSU7
类型：成品物料
名称：手机型号 XMSU7

Material XMSU7BZ
类型：包装物料
名称：XMSU7 手机包装盒/纸箱
尺寸：由该物料自身维护
```

## 6.2 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| MAT-001 | P0 | 系统必须以 Material 为统一主数据实体，至少支持“成品物料、包装物料”两种业务类型。 | 同一页面可创建两种类型并按类型筛选。 |
| MAT-002 | P0 | MaterialCode 必须唯一、不可为空；已被配方/生产引用的物料不得物理删除。 | 重复编码被拒绝；引用物料仅允许停用。 |
| MAT-003 | P0 | 包装物料必须支持 Length、Width、Height、单位、状态和备注；这些字段描述纸箱物料自身几何规格。 | 正数、单位、精度和范围校验生效。 |
| MAT-004 | P0 | 成品物料与包装物料均可维护 Barcode/GTIN 或识别映射信息，但不得默认 Barcode=MaterialCode。 | 未配置映射时系统不进行字符串猜测。 |
| MAT-005 | P0 | 包装物料尺寸必须由 Material 主数据维护，配方不得创建第二套可编辑长宽高。 | 配方页面尺寸字段为只读引用。 |
| MAT-006 | P0 | 包装物料启用“可用于码垛”前必须通过当前有效 Packaging Capability Profile。 | 超出运行允许范围时不能被新配方发布使用。 |
| MAT-007 | P1 | 物料支持 CSV/JSON 导入导出、模板校验和批量停启用。 | 导入错误返回行级/字段级原因。 |
| MAT-008 | P1 | 物料详情显示反向引用：被哪些配方版本、运行托盘、批次和追溯记录使用。 | 引用关系可查询且历史不可丢失。 |
| MAT-009 | P1 | 如现场需要记录空包装物料自重，可维护可选 TareWeight；该值与 A～L 表“单重”语义严格区分。 | UI/导出明确标注“空包装自重”，不会被默认用于 S1 包装成品重量判定。 |
| MAT-010 | P0 | 系统不得把 A～L 表中的“单重”自动迁移为 PackagingMaterial 自重。 | 旧数据迁移必须先确认语义，未确认时保持待映射。 |

## 6.3 字段建议

| 字段 | 说明 |
| --- | --- |
| MaterialId | 内部不可变 ID |
| MaterialCode | 业务物料编码，例如 XMSU7 / XMSU7BZ |
| MaterialName | 名称 |
| MaterialType | FinishedGoods / Packaging / 扩展类型 |
| BarcodeRuleId | 可选识别规则 |
| Length / Width / Height | 包装物料必填；单位 mm；纸箱几何唯一主数据源 |
| TareWeight | 可选；空包装物料自重，kg；不等于包装成品单元标称重量 |
| UnitOfMeasure | 件、箱等 |
| EnabledForPalletizing | 是否允许进入码垛配方 |
| State | 启用 / 停用 |
| CreatedAt / UpdatedAt | 时间 |
| Revision | 主数据修订号 |

## 6.4 字段归属与派生规则

为避免物料、配方和运行数据形成多份可冲突事实，DPS 对包装与码垛字段采用以下唯一归属：

| 字段 | 业务归属 | 维护方式 | 规则 |
| --- | --- | --- | --- |
| 长 / 宽 / 高 | PackagingMaterial | 工程师维护 | 纸箱物料几何主数据；RecipeVersion 只读引用并在发布时快照。 |
| 码垛层数 | RecipeVersion.LayerCount | 工程师维护 | 配方输入参数；发布后版本不可原地修改。 |
| 码垛数量/层 | LayerPattern 派生 | 系统计算 | 由该层型实际 BoxPlacement 数量得到；奇偶层型数量允许不同。 |
| 总数 | RecipeVersion 派生 | 系统计算 | 按 LayerRule 展开全部层后对 BoxPlacement 求和，不允许独立手工覆盖。 |
| 总高 | RecipeVersion 派生 | 系统计算 | 由包装高度与实际层序计算；作为配方发布校验结果，不允许独立手工覆盖。 |
| 单重 | RecipeVersion.NominalPackedUnitWeight | 工程师维护 | 表示装入成品后的完整包装单元标称重量；不是空纸箱自重。 |
| 实际重量 | InspectionTransaction.ActualWeight | SCALE-01 采集 | 单箱运行事实，只用于判定/追溯，不回写物料或配方主数据。 |
| 最大/最小尺寸能力 | PackagingCapabilityProfile | 受控配置 | 版本化、可审计；运行范围不得超出机械绝对能力。 |

# 7. 包装物料能力配置（Packaging Capability Profile）

## 7.1 设计目的

历史资料出现过“最小 110×330×135 mm、最大 693×455×525 mm”的能力表达。本版明确：**这些数字不得写死在配方代码中，最大/最小必须可调整、可版本化、可审计。**

同时，A～L 已确认规格中 B/C/H 的水平短边小于 330 mm，因此历史“110×330×135”不能未经解释地直接实现为 `LengthMin=110 / WidthMin=330 / HeightMin=135` 的逐轴硬限制。系统必须支持明确的水平尺寸方向策略。

## 7.2 两级能力模型

```text
机械绝对能力边界 Mechanical Envelope
       ↓ 运行允许范围必须是其子集
运行允许能力 Operational Profile
       ↓
物料启用校验 / 配方发布校验 / 运行托盘激活校验
```

- 机械绝对能力：由机械、抓具、输送和机器人能力共同确认；管理员/授权工程人员才能变更。
- 运行允许能力：工程师/管理员可在机械边界以内调整，用于当前项目工艺限制。
- 两者均采用版本化配置；激活新版本必须记录变更原因和审批信息。

## 7.3 水平尺寸方向策略

支持至少两种策略：

1. **NormalizedHorizontalSides（推荐）**：`LongSide=max(L,W)`，`ShortSide=min(L,W)` 后校验，适用于纸箱可在水平面旋转且 L/W 命名不应成为能力障碍的场景。
2. **AxisLocked**：严格按 Length / Width 固定机械方向校验，仅在现场确认输送方向和抓取方向固定时启用。

若采用 Normalized 模式，历史表达可作为候选初始值解释为：

```text
LongSide   330 ～ 693 mm
ShortSide  110 ～ 455 mm
Height     135 ～ 525 mm
```

以上初始值仍属于待机械确认参数，不作为软件硬编码常量。

## 7.4 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| CAP-001 | P0 | 纸箱/包装物料最小与最大尺寸必须可配置，不得硬编码。 | 修改配置无需重新编译。 |
| CAP-002 | P0 | 系统必须区分机械绝对能力与运行允许能力；运行范围不得超出机械范围。 | 超界保存/激活被阻断。 |
| CAP-003 | P0 | 尺寸能力必须支持 NormalizedHorizontalSides 与 AxisLocked 策略。 | A～L 校验可按配置得到可解释结果。 |
| CAP-004 | P0 | 能力配置采用 Draft → Active → Superseded 生命周期；Active 版本不可原地修改。 | 每次调整形成新版本和差异。 |
| CAP-005 | P0 | 激活能力配置前必须处于手动模式、无正在执行的自动命令，并通过权限、二次确认和审计。 | 自动模式下无法激活。 |
| CAP-006 | P0 | 新能力版本激活后，现有 Published Recipe 必须重新评估并标记 Valid / NeedsRevalidation。 | 不静默修改配方内容。 |
| CAP-007 | P0 | 未通过当前能力复核的配方不得用于创建新的运行托盘。 | 新托盘绑定被阻断并显示原因。 |
| CAP-008 | P1 | 能力配置可扩展包装成品单元重量范围、最大码垛高度、允许旋转、最小间隙等字段。 | Schema 可版本化扩展。 |

## 7.5 配置变更影响

能力范围被收窄时：

- Draft 配方立即重新校验。
- Published 配方内容保持不可变，但运行资格标记为 NeedsRevalidation。
- 已完成历史生产不受影响。
- 正在执行的自动生产不得通过中途激活能力版本被静默改变；能力版本激活应在手动模式和受控停机窗口完成。

# 8. 托盘规格、托盘工位与运行托盘

## 8.1 三个概念必须分离

| 概念 | 定义 | 是否绑定配方 |
| --- | --- | --- |
| PalletType 托盘规格 | 例如 1400×1200 mm，属于工艺/几何参数 | 被 RecipeVersion 选择 |
| PalletStation 托盘工位/垛位 | P01～P20 等固定物理位置、标定和状态 | 不永久绑定配方 |
| ProductionPallet 运行托盘/托盘周期 | 某次生产中位于某工位的实际托盘业务实例 | **绑定一个 Published RecipeVersion** |

## 8.2 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| PAL-001 | P0 | 系统必须支持至少 20 个 PalletStation，并允许通过配置扩展。 | 工位数量变化不修改领域核心代码。 |
| PAL-002 | P0 | PalletStation 维护世界坐标、标定偏移、在位、启用、锁定、故障和服务域配置。 | 2D、托盘页、标定页状态一致。 |
| PAL-003 | P0 | 创建/激活 ProductionPallet 时必须绑定一个 Published RecipeVersion。 | 运行托盘详情可追溯到不可变配方版本。 |
| PAL-004 | P0 | 一个运行托盘周期内不得切换 RecipeVersion、成品物料或包装物料。 | 中途修改被拒绝；换板后新建周期。 |
| PAL-005 | P0 | 运行托盘保存 CurrentLayer、CurrentBoxIndex、CompletedCount、状态、批次和起止时间。 | 完成反馈只推进一次。 |
| PAL-006 | P0 | 配方绑定的是运行托盘，不是 P01/P02 等固定工位的永久属性。 | 同一工位换板后可绑定不同配方。 |
| PAL-007 | P0 | 满托进入 FullWaitingRemoval，确认离位/换板后结束当前周期并创建下一周期。 | 未满足条件不得自动复用旧周期。 |
| PAL-008 | P1 | 可按权限批量为多个空运行托盘准备/分配配方。 | 批量动作逐项校验并审计。 |

# 9. 码垛配方引擎

## 9.1 配方职责

码垛配方描述：**某成品物料使用某包装物料，在某托盘规格上，按照哪些层型和层规则进行码垛，并经过哪些校验后允许生产。**

配方不是纸箱主数据，也不是机器人轨迹文件。

## 9.2 配方核心字段

```text
RecipeVersion
├─ RecipeCode / Version / Status
├─ FinishedMaterialId
├─ PackagingMaterialId
├─ PackagingMaterialRevision / DimensionSnapshot
├─ PalletTypeId
├─ CapabilityProfileVersion
├─ NominalPackedUnitWeight
├─ LayerCount
├─ LayerPatterns
├─ LayerRule
├─ BoxGap / EdgeClearance
├─ Placements(X,Y,ZOffset,R,Sequence,LabelDirection)
├─ DerivedMetrics(BoxCountByPattern / TotalBoxes / CalculatedStackHeight)
├─ ValidationResult / RuleVersion / ContentHash
└─ CreatedBy / ApprovedBy / PublishedAt / ChangeReason
```

## 9.3 配方与物料关系

- `FinishedMaterialId`：业务成品，例如 XMSU7。
- `PackagingMaterialId`：机器人实际抓取并码放的包装物料，例如 XMSU7BZ。
- 包装长/宽/高从 Packaging Material 读取，配方中只读显示。
- `NominalPackedUnitWeight` 属于 RecipeVersion，表示“成品 + 包装物料”形成的完整包装单元标称重量；若包装物料另有 `TareWeight`，仅表示空包装自重。
- RecipeVersion 发布时保存包装物料修订号及尺寸快照，同时冻结 `NominalPackedUnitWeight`，用于历史可重复性；这些快照不反向修改主数据。
- 同一个成品可存在多个配方；同一个包装物料也可被多个配方引用。

## 9.4 层型、层规则、垛型与配方术语

| 术语 | 定义 |
| --- | --- |
| LayerPattern 层型 | 单层纸箱的二维/局部三维布局，包含各箱位 XYZR、顺序、标签方向。 |
| LayerRule / Palletizing Layer Rule 码垛层规则 | 决定第 N 层使用哪个层型，例如奇偶层交替。 |
| StackPattern 垛型 | 将层规则展开后的整托层序列与所有箱位结果，可用于预览和验收。 |
| RecipeVersion 码垛配方版本 | 成品物料 + 包装物料 + 托盘规格 + 层型 + 层规则 + 校验与版本治理。 |

## 9.5 层规则

首版必须支持：

- SinglePatternRepeat：单层型重复，例如 A/A/A/A。
- OddEvenAlternating：奇偶层交替，例如 A/B/A/B/A/B。

首版建议支持：

- CyclicSequence：自定义周期，例如 A/B/C/A/B/C。
- ExplicitByLayer：逐层指定，例如 A/A/B/C/A。

奇偶层示例：

```text
LayerPattern A = 奇数层层型
LayerPattern B = 偶数层层型

第1层 → A
第2层 → B
第3层 → A
第4层 → B
...
```

## 9.6 配方功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| RCP-001 | P0 | 配方必须选择 FinishedMaterial、PackagingMaterial 和 PalletType。 | 缺任一字段不能进入 ReviewReady。 |
| RCP-002 | P0 | PackagingMaterial 必须是启用且通过当前能力配置的包装物料。 | 不合格物料不可发布。 |
| RCP-003 | P0 | 配方中包装尺寸为只读引用，并在版本发布时保存尺寸快照。 | 修改物料后历史配方仍能还原原尺寸。 |
| RCP-004 | P0 | 配方采用 Draft → ReviewReady → Approved → Published → Disabled 生命周期。 | Published 不可原地修改。 |
| RCP-005 | P0 | 2D 编辑器必须支持层型创建、复制、删除、箱体拖放、旋转、对齐、吸附、顺序和偏移。 | 不启用 3D 也能完成全部配方编辑。 |
| RCP-006 | P0 | 必须支持 SinglePatternRepeat 与 OddEvenAlternating。 | 可创建 A/B 层型并自动展开 N 层。 |
| RCP-007 | P1 | 支持 CyclicSequence 与 ExplicitByLayer。 | 规则展开结果稳定且可预览。 |
| RCP-008 | P0 | 总箱数必须由展开后的 BoxPlacement 自动计算，不允许作为独立事实手工冲突输入。 | 修改层型后总数自动更新。 |
| RCP-009 | P0 | 理论总高必须由包装高度与层数/层结构计算，显示为派生字段。 | 与已知 A～L 基线一致。 |
| RCP-010 | P0 | 发布校验至少覆盖能力范围、越界、重叠、间隙、层序、总高度、标签方向、支撑率、重心和必填数据。 | 任一阻断项存在时不能发布。 |
| RCP-011 | P0 | 发布前必须校验包装物料和 CapabilityProfileVersion 的有效性。 | 过期/NeedsRevalidation 不能用于新托盘。 |
| RCP-012 | P0 | 发布记录父版本、修改原因、规则版本、内容哈希、物料修订、发布人和时间。 | 任一生产记录可追溯到精确版本。 |
| RCP-013 | P1 | 支持配方复制、版本差异、历史引用和从历史版本创建新修订。 | 历史版本不可直接篡改。 |
| RCP-014 | P1 | 支持 JSON 导入导出，包含 SchemaVersion、MaterialCode、PalletType、LayerPattern、LayerRule 和哈希。 | 不兼容 Schema 被明确拒绝。 |
| RCP-015 | P0 | 配方必须支持 `NominalPackedUnitWeight`；当当前 S1 重量策略选择“配方标称包装单元重量”作为参考时，该字段为发布必填。 | 空值/非正值时对应重量策略下禁止发布；生产追溯可还原该版本重量。 |
| RCP-016 | P0 | “码垛数量/层、总数、总高”必须是配方引擎派生结果，不得作为可与层型冲突的独立主数据。 | 修改 LayerPattern、LayerRule 或 LayerCount 后三项实时重算；发布结果与展开垛型一致。 |

## 9.7 几何与可执行性原则

- 托盘局部坐标原点与轴方向必须由标定规范统一。
- XY 表示纸箱底面中心或经签字确认的统一参考点；Z 表示纸箱底面目标高度；R 为绕世界 Z 轴旋转。
- R 标准化为 `[-180°,180°)`；允许方向由配方/能力配置决定。
- DPS 计算最终纸箱目标位姿，不负责抓手 TCP 的接近高度、真空补偿和运动轨迹。
- 机器人可达性、抓具覆盖、负载和实体碰撞所需的机械参数必须在正式 WPF 算法阶段接入；无参数时不得伪造“可执行”。

# 10. 批次与物料/配方约束

批次继续保留，但业务主体从 Product 调整为 FinishedMaterial。

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| BAT-001 | P0 | 批次维护 FinishedMaterial、计划数量、实际数量、状态、起止时间和来源。 | 逐箱追溯可回溯到批次。 |
| BAT-002 | P0 | 若存在活动批次，运行托盘绑定的 RecipeVersion.FinishedMaterial 必须与批次一致。 | 不一致的托盘激活被阻断。 |
| BAT-003 | P0 | 换批/结班不得修改已在执行中的托盘配方版本。 | 现有运行托盘按策略完成或受控结束。 |

# 11. S1 · 称重扫码与 NG 分流

## 11.1 业务职责

S1 只回答：**纸箱继续向前还是进入 NG 支路。**

```text
PLC → OPC UA：S1.Arrived + ReqSeq
DPS → TCP：触发 CAM-01 读码
DPS → TCP：读取 SCALE-01
CAM-01 → DPS：RawPayload / Barcode / QrGrossWeight / QrNetWeight
SCALE-01 → DPS：ActualWeight / Stable / Quality
DPS：解析、关联、重量规则判定
DPS → OPC UA：CONTINUE / NG + ResultSeq + ReasonCode
PLC：执行正常输送或 NG 剔除
PLC → DPS：物理动作完成反馈
```

## 11.2 重量规则

重量判定策略必须配置化。系统至少应具备：

- 参考重量来源可配置：二维码毛重/净重、`RecipeVersion.NominalPackedUnitWeight`，或经现场确认的其他正式业务字段。
- 公差可配置：绝对值 kg、百分比或上下限模式；具体启用模式由现场评审冻结。
- SCALE-01 必须满足 Stable/Quality 条件后才能作为有效判定输入；具体稳定语义由厂家协议确认。
- 不得使用上一箱的相机/秤值填补当前箱读取失败。

## 11.3 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| INS-001 | P0 | PLC 通过 OPC UA 通知 S1 到位，DPS 按 ReqSeq 幂等创建 S1 事务。 | 重复 ReqSeq 不重复判定或记录。 |
| INS-002 | P0 | DPS 通过 TCP 主动调用 CAM-01 与 SCALE-01。 | 自动生产无需人工触发。 |
| INS-003 | P0 | 相机结果与称重结果必须绑定同一 S1 事务和新鲜度窗口。 | 旧数据不会误关联。 |
| INS-004 | P0 | DPS 产生 CONTINUE / NG 业务结果，并经 OPC UA 返回 PLC。 | 结果有序列和原因码。 |
| INS-005 | P0 | PLC 物理剔除/继续执行结果必须反馈并形成完成状态。 | 写结果成功不直接记物理完成。 |
| INS-006 | P0 | 读码失败、称重超时、非稳定、BadQuality、解析失败均不得默认判 OK。 | 进入明确异常/Unknown。 |
| INS-007 | P0 | NG 业务结果与设备故障报警分离。 | 重量不合格不自动被当作相机故障。 |
| INS-008 | P1 | 工程页面显示参考重量、实测重量、偏差、公差和判定依据。 | 单箱判定可解释。 |
| INS-009 | P0 | 若重量策略使用 RecipeVersion 标称重量，S1 必须能够唯一解析对应 RecipeVersion；存在多个候选时不得猜测。 | 无唯一配方时返回 WeightReferenceAmbiguous/等价异常，不默认判 CONTINUE。 |
| INS-010 | P0 | 每次重量判定必须追溯 WeightReferenceSource、ReferenceValue、ToleranceRuleVersion、ActualWeight 和最终 Decision。 | 任一 NG/CONTINUE 可复盘当时使用的重量基准与规则版本。 |

# 12. S2 · CAMERA-02 上下层分流

## 12.1 业务职责

S2 只回答：**该纸箱进入 Upper 还是 Lower。**

```text
PLC → OPC UA：S2.Arrived + ReqSeq
DPS → TCP：主动触发 CAM-02
CAM-02 → DPS：与 CAM-01 同类二维码内容
DPS：解析业务身份 → 计算 RouteDomain
DPS → OPC UA：UPPER / LOWER / 明确异常结果
PLC：执行上下层物理分流
PLC → DPS：分流动作完成反馈
```

S2 禁止：

- 选择 P01/P02 等最终托盘工位；
- 预占最终托盘箱位；
- 计算 Layer / BoxIndex / XYZR；
- 把“分流成功”当作“码垛任务已创建”。

## 12.2 Route Domain 原则

已确认固定关系：

```text
UPPER → Pick Point 1 → Robot 1
LOWER → Pick Point 2 → Robot 2
```

S2 的具体 Upper/Lower 策略必须是确定性的、可配置的，并只计算“机器人/输送域资格”，不选择最终托盘。可作为策略输入的业务事实包括：解析后的成品物料、可识别的包装物料、上下层设备状态、Robot1/2 可用性、两个域中是否存在可接收该物料/配方的运行托盘等。**具体初始优先级仍需现场业务评审冻结。**

若只解析出 FinishedMaterial，而上下层存在多个无法区分的包装/配方候选，系统不得猜测，应返回 RouteAmbiguous / NoRoute 等明确结果。

## 12.3 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| RTE-001 | P0 | PLC 通过 OPC UA 通知 S2 到位，DPS 按 ReqSeq 幂等处理。 | 重复请求不重复分流。 |
| RTE-002 | P0 | DPS 通过 TCP 主动触发 CAM-02，读取与 CAM-01 同类二维码。 | 原始报文可诊断。 |
| RTE-003 | P0 | S2 输出仅为路由域结果及原因码，不包含最终 PalletStation/XYZR。 | 接口合同无目标托盘字段或其值为空。 |
| RTE-004 | P0 | UPPER 固定对应 Robot1 抓取域，LOWER 固定对应 Robot2 抓取域。 | 2D/3D、调度和追溯一致。 |
| RTE-005 | P0 | 分流策略必须配置化、确定性、可解释；同一状态输入产生同一结果。 | Simulation 可复现。 |
| RTE-006 | P0 | 无可用域、条码不明、候选歧义、设备状态不可信时不得随机路由。 | 返回明确异常结果并报警/等待。 |
| RTE-007 | P0 | PLC 必须反馈上下层物理分流完成或失败。 | DPS 不以写入结果作为完成。 |

# 13. 最终抓取点与码垛核心计算

## 13.1 核心原则

真正的码垛核心计算只在纸箱到达 Pick Point 1 或 Pick Point 2 后执行。

```text
纸箱到最终抓取点
→ PLC到位/请求
→ 确认 Robot Domain
→ 解析/确认物料身份
→ 获取该域内可接收的运行托盘
→ 选择最终 ProductionPallet / PalletStation
→ 读取其 Published RecipeVersion
→ 计算当前层
→ 按 LayerRule 选择 LayerPattern
→ 取得下一 BoxPlacement
→ 计算最终 XYZR
→ 下发任务
→ PLC/机器人 Accepted → Executing → Completed
→ 托盘进度事务更新
→ 追溯落库
```

## 13.2 候选托盘规则

最终候选至少满足：

- 位于当前 Robot 的实际可服务 PalletStation 集合内；该集合由机械/标定数据配置，不在 PRD 中假定列 1–5 / 6–10。
- ProductionPallet 状态允许继续码垛。
- 绑定 RecipeVersion 为 Published 且通过当前能力复核。
- RecipeVersion.FinishedMaterial 与纸箱成品物料一致。
- 若已解析包装物料，则 RecipeVersion.PackagingMaterial 必须一致。
- 批次、锁定、故障、满托和在位状态满足要求。

若多个候选同时可用，选择策略必须配置化并可解释；具体优先级在调度策略评审中冻结。

## 13.3 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| PLZ-001 | P0 | 最终托盘选择、层、箱位和 XYZR 仅在最终抓取点请求后计算。 | S1/S2 日志中无最终箱位预约。 |
| PLZ-002 | P0 | Robot1 只处理 Upper/Pick1 到达任务；Robot2 只处理 Lower/Pick2 到达任务。 | 跨域任务被拒绝。 |
| PLZ-003 | P0 | 调度器必须从当前机器人可服务工位集合中筛选候选托盘。 | 服务集合配置变更可验证。 |
| PLZ-004 | P0 | 选择运行托盘后必须以其 RecipeVersion 作为码垛事实源。 | 不从 Material 临时切换另一配方。 |
| PLZ-005 | P0 | 下一箱位由当前进度 + LayerRule + LayerPattern 决定。 | 奇偶层规则下层型选择正确。 |
| PLZ-006 | P0 | PLC/机器人完成反馈匹配后，托盘进度和逐箱追溯在同一业务事务提交。 | 崩溃恢复不重复加箱。 |
| PLZ-007 | P0 | 无候选托盘、配方失效、箱位耗尽或状态冲突时必须拒绝/等待并显示原因。 | 不生成虚假 XYZR。 |
| PLZ-008 | P0 | `req_seq / done_seq` 或经签字确认的等价序列用于幂等和完成对账。 | 重复/乱序故障注入通过。 |

# 14. 机器人、上下层输送与托盘服务域

已确认：上下层输送把最终抓取任务物理分离，Upper 由 Robot1 处理、Lower 由 Robot2 处理。这是两台机器人不以“争抢同一抓取任务”为主模型的基础。

尚未确认：Robot1/Robot2 最终可服务哪些具体托盘工位、是否存在共享可达区、共享区的安全约束。该数据必须配置化并由机械/PLC/安全负责人签字。

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| ROB-001 | P0 | Robot1 / Robot2 各维护独立的 PickPoint、任务槽、状态和可服务 PalletStation 集合。 | 两域可并发且状态不覆盖。 |
| ROB-002 | P0 | 服务工位集合属于现场配置，不硬编码旧“列1-5/列6-10”假设。 | 配置与机械签字表一致。 |
| ROB-003 | P0 | 如果未来存在共享可达区，必须有独立互斥/预约规则且不能替代 PLC 实时防碰撞。 | 默认无共享策略时不跨区。 |
| ROB-004 | P0 | 机器人故障、不可接受任务、通信 Bad 时，该域不得接收新的最终抓取任务。 | S2/最终抓取策略得到明确不可用事实。 |

# 15. Barcode、物料解析与一箱全链路身份

## 15.1 原始二维码

已知示例：

```text
条码:RF2666612381289
毛重:6.6
净重:5.6
```

两台相机读取同一张/同类二维码标签。

## 15.2 数据语义

| 字段 | 定义 |
| --- | --- |
| Barcode | 二维码原始箱体条码，不等于 MaterialCode 的默认假设 |
| FinishedMaterialId | 解析/映射得到的成品物料 |
| PackagingMaterialId | 若二维码或映射可唯一得出则记录；否则可由匹配的 RecipeVersion 确认 |
| QrGrossWeight / QrNetWeight | 二维码字段 |
| ActualWeight | SCALE-01 实际称重 |
| BoxFlowId / TrackingId | 贯穿 S1、S2、最终抓取点的业务关联标识 |

## 15.3 功能需求

- Barcode 到物料的解析规则必须配置化/版本化，不能默认截取固定前缀。
- 若 Barcode 在生产范围内并非唯一，PLC 或现场必须提供足以建立一箱唯一关联的 TrackingId/序列机制。
- CAM-01 与 CAM-02 读到的 Barcode 不一致时必须进入 BoxIdentityMismatch 异常，不得悄悄串箱。
- S1/S2/最终抓取点的 ReqSeq、时间和 BoxFlowId 必须能形成因果链。

# 16. PLC OPC UA 接口需求

## 16.1 通信原则

- DPS 作为 OPC UA Client；实际 PLC Endpoint 数量以现场为准。
- 支持 Session、Subscription、证书、安全策略、数据质量、SourceTimestamp、心跳和重连。
- 业务使用 LogicalPoint；NodeId/寄存器属于 PointBinding 配置。
- 重连后必须先读取权威状态并对账，再允许新命令。

## 16.2 逻辑接口域

| 接口域 | 关键语义 |
| --- | --- |
| S1 Arrival | Arrived、ReqSeq、源时间 |
| S1 Result | Decision、ResultSeq、ReasonCode |
| S1 Physical Ack | Continue/NG 执行状态、完成序列/结果 |
| S2 Arrival | Arrived、ReqSeq、源时间 |
| S2 Route Result | Upper/Lower、ResultSeq、ReasonCode |
| S2 Physical Ack | 分流执行状态、完成序列/结果 |
| Pick1 / Pick2 | 到位、ReqSeq、纸箱身份关联 |
| Robot Task | TargetPallet、Layer、BoxIndex、XYZR、CommandId |
| Robot Completion | Accepted、Executing、Completed、done_seq、故障 |
| Safety Readonly | 急停、安全门、光栅等只读状态 |

真实 NodeId、数据类型、枚举值、PLC 扫描周期、状态拥有方和超时必须由 PLC 工程师签字确认。

# 17. CAM-01 / CAM-02 / SCALE-01 TCP 集成

## 17.1 连接模型

每台外围设备由一个长生命周期服务拥有连接，不允许不同 ViewModel 各自打开 Socket。

配置至少包括：

- DeviceCode、IP、Port；
- DPS TCP Client/Server 角色；
- Connect / Receive / Command Timeout；
- Reconnect Policy；
- Heartbeat；
- Framing：CRLF/LF/固定长度/长度前缀/厂家协议；
- Encoding；
- 厂家 Trigger/Read 命令及应答；
- 原始帧保留和脱敏策略。

以上具体值全部属于 `TODO_SITE_CONFIRMATION`，不得在生产实现中用演示值冒充现场事实。

## 17.2 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| TCP-001 | P0 | CAM-01、CAM-02、SCALE-01 使用独立、可观察、可重连的设备连接服务。 | UI切页不影响连接。 |
| TCP-002 | P0 | 自动业务触发与工程调试共享连接所有权并通过命令仲裁。 | 不出现两个会话同时写设备。 |
| TCP-003 | P0 | 每次读操作具备 Command/CorrelationId、超时和取消。 | 超时不会无限阻塞。 |
| TCP-004 | P0 | 原始文本与原始字节/HEX 可在工程诊断中查看。 | 编码/分帧问题可定位。 |
| TCP-005 | P0 | 数据必须携带 ReadAt、ReceivedAt、Quality/Freshness。 | 断线后旧值不显示为实时。 |
| TCP-006 | P0 | 自动流程不得因为设备重连而盲目重发可能产生重复物理效果的命令。 | 重连场景有幂等策略。 |
| TCP-007 | P1 | 支持录制/回放协议帧用于合同测试，不使用随机结果掩盖失败分支。 | CI/Simulation 可重放固定场景。 |

# 18. 设备诊断与工程 HMI

保留现有“设备与通信 / 设备诊断 · 工程 HMI”模块，不新增一级导航。

设备树至少包含：PLC、Robot1、Robot2、输送、CAM-01、CAM-02、SCALE-01。

外围设备页签：

```text
总览 | 实时数据 | 工程调试 | 原始通信 | 事件日志
```

相机显示：连接、Ready、质量、设备ID、位置、编码、最新Barcode、二维码毛/净重、原始载荷、读码/接收时间、成功/失败计数。  
称重显示：连接、质量、实时重量、Stable、单位、更新时间、接收计数和错误。

主动 Trigger/Read/重连仅允许工程师/管理员在手动模式和设备允许状态下执行；置零/去皮等影响测量状态的命令只有厂家协议与安全要求确认后才启用。

# 19. 2D 全线布局重构要求

## 19.1 范围

2D 必须从“码垛核心局部图”升级为“完整 DPS 业务控制范围图”，表达：

- 前段包装/输送上下文；
- S1 称重扫码工位；
- CAM-01、SCALE-01；
- NG 回收支路；
- S2 CAMERA-02 扫码分流；
- 提升/分层结构；
- Upper / Lower 两条输送路径；
- Pick Point 1 / 2；
- Robot1 / Robot2；
- 20 个托盘工位；
- 如现场保留，人工码垛区域作为物理上下文显示。

## 19.2 展示原则

建议在同一 PlantLayoutView 内提供：`全线 | S1检测/NG | S2分流 | 码垛核心` 聚焦，不新增一级导航。

物流颜色/线型必须能区分：正常路径、NG路径、Upper、Lower；状态必须同时使用颜色、图标和文字。

对象点击后展示实时详情，但原始 TCP 帧、长日志等工程细节留在诊断模块，避免主图过载。

## 19.3 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| UI2D-001 | P0 | 2D 完整表达 S1→S2→Upper/Lower→Pick1/2→Robot1/2→托盘的真实拓扑。 | 现场人员可一眼解释物流方向。 |
| UI2D-002 | P0 | 2D 默认生产视图，在 1366×768、1920×1080、100/125/150% DPI 可用。 | 关键对象和报警无遮挡。 |
| UI2D-003 | P0 | S1/S2 当前事务、Route、NG、设备质量和抓取点状态可见。 | 页面不需进入日志即可判断当前阶段。 |
| UI2D-004 | P0 | 运行托盘显示 RecipeVersion、成品/包装物料、当前层、进度和状态。 | 与托盘详情数据一致。 |

# 20. 3D 布局与配方预览

3D 是可选能力，默认关闭并延迟加载。全线 3D 不追求完整数字孪生；重点正确表达：

- Upper / Lower 的真实 Z 向层级；
- Pick1 → Robot1、Pick2 → Robot2；
- 两机器人、20托盘工位和当前纸箱/托盘状态；
- S1/S2/NG 仅做轻量空间标识；
- 配方 3D 用于整托层型/垛型预览，不作为唯一发布校验来源。

3D 加载失败时，所有 P0 生产、配方、报警、诊断和追溯仍可在 2D 完成。

# 21. 报警、追溯、日志与审计

## 21.1 报警分类

业务 NG 与设备技术故障必须分开：

- 业务结果：重量不合格、NoRoute、物料/配方不匹配等。
- 技术异常：相机离线、秤离线、TCP 超时、帧解析失败、OPC UA Bad、PLC动作超时、done_seq不一致、数据库写入失败等。

## 21.2 单箱追溯

完整事件链至少记录：

```text
S1
Barcode / RawQR / QrGross / QrNet / ActualWeight / WeightRuleVersion / Decision
  ↓
S2
Barcode / MaterialResolution / RouteResult / RoutePolicyVersion
  ↓
Final Pick
PickPoint / Robot / ProductionPallet / RecipeVersion / Layer / BoxIndex / XYZR
  ↓
Completion
PLC accepted / executing / done_seq / 完成时间 / 托盘进度事务
```

关联键至少包括 BoxFlowId/TrackingId、CorrelationId、S1/S2/Pick ReqSeq、Robot CommandId 和 done_seq。

## 21.3 审计

必须审计：物料修改、配方发布、层规则修改、能力范围修改、运行托盘配方绑定、强制换板、手动控制、设备调试、受控 PLC 写入、用户权限、备份恢复、升级回滚。

# 22. 核心状态机与命令语义

## 22.1 通用设备命令生命周期

```text
Requested → Validating → Sending → Accepted → Executing → Completed
异常终态：Rejected / TimedOut / Failed / Unknown / Cancelled
```

传输层 Sent/WriteSuccess 只能作为技术状态，不等于 Accepted 或 Completed。

## 22.2 InspectionFlow

```text
Idle
→ ArrivalReceived
→ AcquiringCameraAndScale
→ ValidatingInputs
→ EvaluatingWeight
→ DecisionReady
→ ResultSubmitted
→ AwaitingPlcPhysicalAck
→ Completed
```

异常：ReadTimeout / InvalidPayload / UnstableWeight / PlcRejected / PhysicalAckTimeout / Unknown。

## 22.3 RoutingFlow

```text
Idle
→ ArrivalReceived
→ ReadingCamera2
→ ResolvingMaterial
→ EvaluatingRouteDomain
→ RouteReady
→ ResultSubmitted
→ AwaitingPlcRouteAck
→ Completed
```

异常：NoRead / MaterialUnknown / RouteAmbiguous / NoRoute / AckTimeout / Unknown。

## 22.4 PalletizingFlow

```text
PickPointArrived
→ ValidatingIdentity
→ SelectingProductionPallet
→ ResolvingLayerPattern
→ CalculatingPlacement
→ RobotCommandRequested
→ Accepted
→ Executing
→ Completed
→ PalletProgressCommitted
→ TraceRecorded
```

任一无法确认的中间状态进入 ReconciliationRequired，不允许猜测已完成。

# 23. 数据模型

| 实体 | 关键字段/关系 |
| --- | --- |
| Material | Code、Name、Type、L/W/H、可选TareWeight、BarcodeRule、Revision、State |
| PackagingCapabilityProfile | Mechanical/Operational、DimensionPolicy、Min/Max、Version、Status、Reason |
| PalletType | Code、L/W、有效区域、最大高度/载荷等可配置参数 |
| Recipe / RecipeVersion | FinishedMaterial、PackagingMaterial、PalletType、CapabilityVersion、NominalPackedUnitWeight、LayerCount、派生总数/总高、生命周期、哈希 |
| LayerPattern | RecipeVersion、PatternCode、Name |
| BoxPlacement | Pattern、Sequence、X/Y/ZOffset/R、LabelDirection |
| LayerRule | RuleType、OddPattern、EvenPattern、Cycle/ExplicitMapping |
| PalletStation | StationId、坐标、标定、状态、ServiceDomain/ServiceableRobot |
| ProductionPallet | Station、RecipeVersion、Batch、CurrentLayer、Count、State |
| InspectionTransaction | S1 ReqSeq、CameraResult、ScaleResult、WeightReferenceSource/Value、WeightRuleVersion、Decision、Ack |
| RoutingTransaction | S2 ReqSeq、CameraResult、MaterialResolution、Route、Ack |
| RobotTask | PickPoint、Robot、ProductionPallet、Layer、BoxIndex、XYZR、CommandId、done_seq |
| TraceRecord | BoxFlowId、S1/S2/RobotTask 关联与不可变业务快照 |
| Device / ConnectionProfile | 协议、Endpoint/IP/Port、超时、质量、能力 |
| LogicalPoint / PointBinding | 稳定业务语义 → NodeId/现场地址 |
| User / Role / Permission / Session | 身份、权限版本、会话 |
| AuditLog / RuntimeLog | 行为、前后值、结果、关联ID、版本 |

## 23.1 一致性规则

- 生产事实采用单写者事务队列修改；SQLite 使用 WAL。
- Published RecipeVersion 不可原地修改。
- ProductionPallet 在周期内固定 RecipeVersion。
- Material 发生尺寸修改不会反向篡改历史 RecipeVersion 的尺寸快照。
- Capability Profile 变化通过“重新验证资格”影响未来使用，不改写历史生产。
- Completed 计产必须有匹配的 PLC/机器人完成证据。
- 日志/追溯写入失败不得静默丢弃，必须报警并受控降级。

# 24. 配方编辑器与物料/托盘交互设计要求

配方编辑器继续采用高信息密度的工业工作区，但信息架构调整为：

```text
左侧：配方库 / 版本 / 状态 / 搜索
中部：基本信息 + LayerPattern 2D编辑画布
右侧：校验 / 参数 / 可选3D预览
底部：规则展开结果 / 总层数 / 总箱数 / 总高 / 保存 / 发布
```

基本信息至少显示：

```text
成品物料        [XMSU7 ▼]
包装物料        [XMSU7BZ ▼]
包装尺寸        550 × 410 × 380 mm    来源：包装物料，只读
包装成品单元标称重量 [21.39] kg       归属：配方
托盘规格        [PAL-1400x1200 ▼]
码垛层规则      [奇偶层交替 ▼]
奇数层层型      [Pattern A ▼]          6 箱/层（自动）
偶数层层型      [Pattern B ▼]          6 箱/层（自动）
总层数          [5]
总箱数          30                     自动计算，只读
理论总高        1900 mm                自动计算，只读
```

层型编辑应支持：选择、框选、多选、复制、粘贴、删除、旋转、对齐、均匀分布、毫米级吸附、方向键微调、抓取/放置顺序重排、撤销/重做。

# 25. 系统设置与能力参数 UI

不新增一级导航，在现有“系统设置”内增加“设备能力 / 包装尺寸能力”区域。

页面必须同时显示：

- 当前 Active 机械绝对能力版本；
- 当前 Active 运行允许范围版本；
- DimensionPolicy；
- 修改前/后差异；
- 受影响的包装物料数量；
- 受影响 Published Recipe 数量；
- 激活前置条件；
- 修改原因和审批人。

运行范围编辑对工程师开放；机械绝对边界调整至少需要管理员权限和高风险确认。所有保存与激活动作由 Application 层再次授权，不能依赖按钮隐藏。

# 26. 认证、安全、备份与升级

沿用生产基线：

- 本地账号、现代密码哈希、失败锁定、首次改密、锁屏、注销和会话撤销。
- 操作员/工程师/管理员三级默认角色与动作级权限。
- Windows 安全存储保护证书/敏感配置。
- 数据库、配置、物料、配方和能力参数均纳入备份。
- 恢复必须在受控停机状态完成，随后与 PLC/设备对账。
- 在线/离线升级包必须签名、校验哈希、支持 Schema 迁移、外部 Updater 和失败回滚。

# 27. WPF 工程与架构约束

目标架构继续采用 .NET 10 WPF、Generic Host + DI、SQLite WAL、结构化日志、单写者生产状态机。

建议边界：

```text
Presentation
Application
Domain
Infrastructure
Communication
  ├─ OpcUa
  ├─ TcpCamera
  ├─ TcpScale
  └─ Simulation
ThreeD（独立/延迟加载）
Updater / Watchdog（独立进程）
```

关键约束：

- View 不直接访问 Socket、OPC UA SDK 或数据库写事务。
- ViewModel 不直接决定安全权限或生产事实。
- 外设连接由长生命周期服务单一拥有。
- UI 线程不轮询设备，不做大查询，不同步等待网络。
- DataGrid 使用虚拟化与异步分页。
- 3D 与生产状态机解耦。
- Simulation 必须确定性，可配置拒绝、超时、断线、BadQuality、乱序，不使用随机成功。

# 28. 非功能需求

| ID | 类别 | P | 要求 | 验收 |
| --- | --- | --- | --- | --- |
| NFR-PERF-001 | 性能 | P0 | 在必要设备数据已到达后，DPS 业务计算、事务与 PLC 响应不得成为产线节拍瓶颈；目标 P95 ≤ 200 ms，最终以 HIL/FAT 签字。 | 目标机统计 P50/P95/P99。 |
| NFR-PERF-002 | 性能 | P0 | 2D 可见状态更新 100–250 ms 级，普通本地交互反馈 ≤100 ms 目标。 | 1366/1920 实机。 |
| NFR-REL-001 | 可靠性 | P0 | 重复 ReqSeq、done_seq、断线重连、进程强杀不产生重复分流、重复码放或重复计产。 | 故障注入。 |
| NFR-REL-002 | 可靠性 | P0 | 启动后读取 SQLite 未完成事务并与 PLC/设备权威状态对账。 | 断电恢复。 |
| NFR-SEC-001 | 安全 | P0 | 无明文密码；高风险动作不可绕过权限和审计。 | 安全验收。 |
| NFR-SAFE-001 | 安全边界 | P0 | DPS 不替代安全功能，Bad/Unknown 时危险操作默认禁止。 | PLC/软件联合测试。 |
| NFR-UX-001 | UX | P0 | Per-Monitor DPI V2；1366×768、1920×1080、100/125/150% DPI 无关键裁切。 | Windows UI 验收。 |
| NFR-UX-002 | UX | P0 | 状态用图标+颜色+文字；按钮禁用必须给出原因。 | 可用性测试。 |
| NFR-OBS-001 | 可观测 | P0 | S1/S2/码垛、TCP、OPC UA、数据库、能力配置、升级均可通过关联ID诊断。 | 支持包演练。 |
| NFR-MNT-001 | 可维护 | P0 | 物料、配方、能力、点位和协议均配置化/版本化，不把现场参数硬编码进 UI。 | 配置替换测试。 |
| NFR-STAB-001 | 稳定性 | P0 | 目标硬件完成 8/24/72 小时分阶段长稳，无持续内存增长和任务丢失。 | 长稳报告。 |

# 29. 原型 V2.7 重构范围（评审通过后执行）

不新增无必要的一级导航，基于现有模块重构：

1. “产品管理”改造为“物料管理”，支持成品物料/包装物料。
2. 配方新增 FinishedMaterial、PackagingMaterial、PalletType、NominalPackedUnitWeight、LayerPattern、LayerRule；尺寸改为物料只读引用，每层数量/总数/总高改为引擎派生。
3. 托盘模块新增 ProductionPallet → RecipeVersion 绑定。
4. 系统设置新增 Packaging Capability Profile 版本管理。
5. S1 正式实现扫码+称重+NG 分流业务原型。
6. S2 正式实现 CAMERA-02 + Upper/Lower 分流业务原型。
7. 2D 重构完整全线拓扑；3D 修正上下层和双机器人空间关系。
8. 设备诊断保留 CAM-01/CAM-02/SCALE-01 TCP 工程 HMI。
9. 追溯扩展到 S1→S2→Pick→Robot→Pallet 全链。
10. Simulation 采用确定性场景，不使用随机数决定业务结果。

# 30. 从当前原型/数据模型迁移的要求

| 当前模型 | 目标模型 | 迁移原则 |
| --- | --- | --- |
| Product | Material | 现有演示数据需人工确认是成品还是包装物料，不自动猜类型。 |
| Product.L/W/H | Packaging Material.L/W/H | 只有确认属于纸箱/包装的数据才迁移。 |
| Product.Recipe | RecipeVersion 反向关系 | 不作为生产事实直接迁移。 |
| Product.Weight / 旧“产品单重” | RecipeVersion.NominalPackedUnitWeight 候选 | 只有确认其语义为“装箱后完整包装单元标称重量”时才迁移；不得自动写入 PackagingMaterial.TareWeight。 |
| Recipe.BoxL/W/H 可编辑 | PackagingMaterial + DimensionSnapshot | 历史原型尺寸只作为迁移提示，需匹配物料。 |
| Recipe Layers | LayerPattern + LayerRule | 可将逐层布局转换为 ExplicitByLayer；重复层可人工归并为 A/B。 |
| PalletStation.Product | ProductionPallet.RecipeVersion | 工位不永久绑定物料/配方。 |

生产数据库迁移必须有 SchemaVersion、备份、Dry Run、差异报告和回滚路径；原型演示数据不等于现场生产主数据。

# 31. 验收策略

## 31.1 需求/原型评审门禁

- 本 PRD 的物料、配方、托盘、能力、S1/S2、最终抓取点原则由产品/工艺/PLC/软件共同确认。
- 评审通过前不开始 V2.7 原型重构。

## 31.2 软件与 Simulation 验收

至少覆盖：

- 成品物料与包装物料建档；
- 包装尺寸自定义、能力范围内/外校验；
- Normalized 与 AxisLocked 两种方向策略；
- 能力范围版本修改、影响分析和 NeedsRevalidation；
- 配方选择成品/包装物料；
- SinglePatternRepeat；
- OddEvenAlternating A/B/A/B；
- 配方“每层数量、总箱数、总高”按 LayerPattern/LayerRule 自动计算；
- RecipeVersion.NominalPackedUnitWeight 的维护、版本冻结和 S1 引用；
- 运行托盘绑定/冻结 RecipeVersion；
- S1 OK、NG、相机失败、秤失败、重复 ReqSeq；
- S2 Upper、Lower、NoRoute、RouteAmbiguous、重复 ReqSeq；
- S2 不提前选择最终托盘；
- Pick1/Robot1、Pick2/Robot2 的最终托盘/箱位/XYZR 计算；
- 双域并行、断线、BadQuality、done_seq 不匹配；
- 全链路追溯与重启对账。

## 31.3 FAT / HIL

- 三台 TCP 设备真实协议、Trigger/Read、超时、分帧、编码、重连。
- OPC UA 完整 NodeId、类型、时序、ReqSeq/ResultSeq/done_seq 和错误码。
- PLC 实际执行 S1 NG 和 S2 Upper/Lower 的完成反馈。
- Robot1/2 服务工位集合和机械可达性。
- A～L 真实包装样箱的配方、层型、层数和码放可行性。
- 目标 Windows 一体机 100/125/150% DPI、触摸、断网、断电和长稳。

## 31.4 SAT

- 真实产线节拍与稳定性；
- 真实安全回路、急停、安全门、光栅由 PLC/安全系统独立验收；
- 现场换板、满托、NG、上下层分流和人工干预；
- 操作员/工程师培训、备份恢复和升级回滚演练。

# 32. 包装规格 A～L 与码垛基线

以下数据作为当前已确认的生产样本/验收输入，不构成配方引擎支持规格白名单。配方引擎允许在当前 Active Capability Profile 内创建其他自定义包装物料和配方。

| 纸箱规格 | 长（mm） | 宽（mm） | 高（mm） | 码垛层数 | 码垛数量/层 | 总数 | 总高（mm） | 单重（kg） |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A | 550 | 410 | 380 | 5 | 6 | 30 | 1900 | 21.39 |
| B | 420 | 285 | 330 | 6 | 9 | 54 | 1980 | 17.5 |
| C | 523 | 275 | 315 | 6 | 10 | 60 | 1890 | 29 |
| D | 540 | 360 | 465 | 4 | 7 | 28 | 1860 | 19.825 |
| E | 540 | 360 | 425 | 5 | 7 | 35 | 2125 | 21.96 |
| F | 693 | 455 | 525 | 4 | 5 | 20 | 2100 | 26.57 |
| G | 693 | 455 | 425 | 5 | 5 | 25 | 2125 | 13.375 |
| H | 500 | 240 | 210 | 10 | 12 | 120 | 2100 | 23 |
| I | 615 | 375 | 520 | 4 | 6 | 24 | 2080 | 15.175 |
| J | 450 | 370 | 455 | 4 | 9 | 36 | 1820 | 12.11 |
| K | 693 | 455 | 455 | 4 | 5 | 20 | 1820 | 19.27 |
| L | 693 | 455 | 500 | 4 | 5 | 20 | 2000 | 18.334 |

数据归属与一致性：长/宽/高进入 PackagingMaterial；码垛层数进入 RecipeVersion；“码垛数量/层、总数、总高”由 LayerPattern/LayerRule/LayerCount 展开后自动计算；最后一列进入 `RecipeVersion.NominalPackedUnitWeight`，表示装入成品后的完整包装单元标称重量，不作为空纸箱物料自重。上述基线均满足 `总数 = 层数 × 每层数量`、`总高 = 高 × 层数`；若未来奇偶层箱数不同，则总数按实际层型展开求和，不再使用简单乘法。

# 33. 风险、依赖与待确认事项

| ID | 待确认/风险 | 影响 | 责任方 |
| --- | --- | --- | --- |
| SITE-001 | S1 重量判定参考源（二维码毛/净重或 RecipeVersion.NominalPackedUnitWeight）、公差类型与数值 | NG 业务结果 | 工艺/客户 |
| SITE-002 | CAMERA-01/02、SCALE-01 品牌型号、IP/Port、DPS角色、厂家协议 | TCP 实现 | 设备供应商 |
| SITE-003 | S1/S2/PP1/PP2 OPC UA NodeId、类型、时序和错误码 | PLC 联调 | PLC 工程师 |
| SITE-004 | 一箱唯一 TrackingId/Barcode 唯一性 | 防串箱/追溯 | PLC/工艺 |
| SITE-005 | S2 Upper/Lower 初始路由策略及双域同时可用时优先级 | 分流行为 | 产品/工艺 |
| SITE-006 | Robot1/Robot2 可服务 PalletStation 集合、是否存在共享区 | 最终调度/安全 | 机械/PLC |
| SITE-007 | 历史“110×330×135 ～ 693×455×525”真实机械含义和 DimensionPolicy | 能力配置初值 | 机械/工艺 |
| SITE-008 | 抓具最大/最小可抓尺寸、最大单箱重量、旋转限制 | 配方可执行性 | 机械/机器人 |
| SITE-009 | 托盘规格、有效边界、最大码垛高度和载荷 | 配方校验 | 工艺/机械 |
| SITE-010 | 二维码 Barcode 到 FinishedMaterial/PackagingMaterial 的正式映射规则 | S1/S2/最终抓取 | 工艺/IT |
| SITE-011 | 下层输送与人工码垛区域最终关系 | 2D/3D布局/异常旁路 | 机械/工艺 |
| SITE-012 | S1/S2 端到端节拍预算和设备响应时间 | 性能验收 | 设备/PLC/软件 |

# 34. 需求追踪矩阵

| 业务目标 | 需求族 | 主要验收 |
| --- | --- | --- |
| 统一物料模型 | MAT-* | 物料建档、引用、迁移 |
| 包装规格可自定义且受能力约束 | CAP-* / MAT-* | 范围内/外、版本变更、A～L |
| 通用配方引擎 | RCP-* | 层型、奇偶层、包装成品单元标称重量、派生总数/总高、发布、快照 |
| 托盘绑定配方版本 | PAL-* | 换板、版本冻结、追溯 |
| S1 质量分流 | INS-* / TCP-* / OPC | OK/NG、异常、物理反馈 |
| S2 上下层分流 | RTE-* / TCP-* / OPC | Upper/Lower/歧义/NoRoute |
| 最终抓取点核心计算 | PLZ-* / ROB-* | 目标托盘、层/箱位、XYZR |
| 全线工业 HMI | UI2D-* + 3D/诊断 | 1366/1920、DPI、状态可读 |
| 不重复、不丢任务 | PLZ-* + 状态机 + NFR-REL-* | 断网、强杀、序列对账 |
| 可维护可交付 | NFR-* + 备份升级 | 长稳、恢复、FAT/SAT |

# 35. 评审签署建议

| 评审项 | 结论 |
| --- | --- |
| Material 统一物料模型：成品与包装纸箱均为物料 | □同意 □修改 |
| RecipeVersion 选择成品物料 + 包装物料 + 托盘规格 | □同意 □修改 |
| ProductionPallet 绑定 Published RecipeVersion | □同意 □修改 |
| 配方支持 LayerPattern + 奇偶层 LayerRule | □同意 □修改 |
| 包装尺寸能力最大/最小可配置、版本化 | □同意 □修改 |
| 字段归属：L/W/H→包装物料；层数/标称包装单元重量→配方；每层数量/总数/总高→系统派生 | □同意 □修改 |
| S1/S2 仅分流，最终抓取点才计算托盘/XYZR | □同意 □修改 |
| Upper→Robot1、Lower→Robot2 | □同意 □修改 |
| 2D/3D 全线布局重构范围 | □同意 □修改 |
| PLC/TCP/安全边界 | □同意 □待联调 |
| V2.7 原型重构启动 | □批准 □暂缓 |

# 36. 关键术语

| 术语 | 定义 |
| --- | --- |
| Material | 统一物料主数据；成品和包装纸箱均可为独立物料。 |
| FinishedMaterial | 业务成品物料，例如 XMSU7。 |
| PackagingMaterial | 实际纸箱/包装物料，例如 XMSU7BZ；维护纸箱长/宽/高，空包装自重如有需要可另设 TareWeight。 |
| NominalPackedUnitWeight | 配方中的包装成品单元标称重量，表示成品装入包装物料后被称重/抓取的完整单元重量。 |
| RecipeVersion | 不可变码垛配方版本，包含成品、包装物料、包装成品单元标称重量、托盘、层型、层规则及派生结果。 |
| LayerPattern | 单层箱体布局。 |
| LayerRule | 第 N 层选择哪个层型的规则，例如奇偶层交替。 |
| StackPattern | LayerRule 展开后的整托垛型。 |
| PalletType | 托盘规格。 |
| PalletStation | 固定物理托盘工位/垛位。 |
| ProductionPallet | 某个托盘周期的运行实例，绑定 RecipeVersion。 |
| Capability Profile | 包装尺寸等设备/工艺能力的版本化配置。 |
| BoxFlowId | 贯穿 S1/S2/最终抓取的单箱业务关联标识。 |
| req_seq / done_seq | PLC 业务请求与完成对账序列。 |
| Unknown | 无法确认最终状态时的显式状态，需要对账。 |
| FAT / SAT | 工厂验收测试 / 现场验收测试。 |

> **原型启动门禁：** 本文档评审通过后，才开始 DPS V2.7.0-RC 原型重构。原型可以模拟确认的业务语义，但不得把未确认的 NodeId、IP、Port、协议命令、公差、机械包络和安全参数伪装成现场事实。
