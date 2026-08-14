# DPS · 多麦智能码垛系统

## 生产级产品需求文档（PRD）—— ASP.NET Core + Vue 技术路线同步版

**副标题：全线扫码称重分流、物料主数据、码垛配方引擎与双层输送集成**  
**文档版本：** v2.0.1-DRAFT  
**文档状态：** 生产级重构评审稿 · 技术路线冻结候选  
**需求基线：** PRD v2.0.0-DRAFT（2026-08-10）+ SAD v2.0.0-DRAFT（ASP.NET Core + Vue）+ DPS V2.7.0-RC3 原型 + 2026-08-13 现场工位流程确认  
**目标版本：** DPS Production Candidate（基于 V2.7.0-RC3 交互与布局基线重构）  
**目标实现：** Windows · .NET 10 · ASP.NET Core · Vue 3 · TypeScript · Vite · SQLite WAL · SignalR · Edge Kiosk  
**现场通信：** PLC：OPC UA；CAM-01 / CAM-02 / SCALE-01：TCP  
**日期：** 2026-08-13  
**责任组织：** Domec Industrial / 多麦智能制造

> **变更声明：** 本版严格基于 PRD v2.0.0-DRAFT 进行增量修订。根据最新现场确认，原“CAM-01 与 SCALE-01 位于同一 S1 工位并行采集”的假设废止：二维码相机工位与称重工位是两个物理独立工位，两个工位均由 PLC 通过 OPC UA 发出到位/请求信号后才允许 DPS 调用对应 TCP 设备；二维码在前置相机工位由 DPS 获取后回传 PLC，由 PLC 随物理纸箱跨工位携带，并在称重工位到位请求中再次提交给 DPS。ASP.NET Core + Vue 技术路线、Material / RecipeVersion / ProductionPallet、S2 与最终抓取点语义保持不变。
>
> **现场事实门禁：** 未确认的 NodeId、IP、Port、厂家命令、TCP 帧格式、称重 Stable/Quality 语义、机械绝对能力、机器人服务工位、安全参数、坐标转换和节拍预算必须保持 `TBC` / `TODO_SITE_CONFIRMATION`，不得以演示值、原型值或软件团队推断替代现场签字事实。

## 文档控制

| 项目 | 内容 |
| --- | --- |
| 产品 | DPS · Domec Palletizing System · 多麦智能码垛系统 |
| 文档用途 | 产品范围冻结、架构输入、开发拆分、测试验收、客户技术评审 |
| 版本 | v2.0.1-DRAFT |
| 状态 | 生产级重构评审稿 · 技术路线冻结候选 |
| 需求优先级 | P0 必须；P1 重要；P2 增强 |
| 运行模式 | 仅自动模式、手动模式；不引入半自动模式 |
| 安全边界 | DPS 不替代 PLC / 安全 PLC / 硬接线安全回路 |
| 实施门禁 | 本 PRD v2.0.1 与 SAD v2.0.1 同步评审通过后，才进入 Production Candidate 正式重构与现场合同冻结 |

### 修订记录

| 版本 | 日期 | 状态 | 主要变化 |
| --- | --- | --- | --- |
| v1.0.0 | 2026-08-04 | 生产实现基线 | 冻结 WPF 主功能、配方、托盘、PLC 握手、权限、追溯与运维基线。 |
| v1.1.0-DRAFT | 2026-08-08 | 评审稿 | 将 CAM-01 / CAM-02 / SCALE-01 纳入 DPS；增加 S1 NG 分流、S2 上下层分流、全线 2D/3D 重构。 |
| v1.2.0-DRAFT | 2026-08-08 | 评审稿 | 产品管理重构为物料管理；配方选择成品物料与包装物料；运行托盘绑定配方版本；新增层型规则/奇偶层；纸箱能力范围改为版本化可配置参数。 |
| v1.3.0-DRAFT | 2026-08-08 | 历史评审稿 | 冻结包装尺寸/码垛字段数据归属：长宽高归包装物料；码垛层数归配方；每层数量、总数、总高由配方引擎派生；A～L“单重”定义为包装成品单元标称重量并归 RecipeVersion。 |
| v2.0.0-DRAFT | 2026-08-10 | 基线 | 保持 v1.3.0 业务基线，正式将 HMI/宿主技术路线由 WPF 调整为 .NET 10 ASP.NET Core Windows Service + Vue 3/TypeScript + Edge Kiosk；新增 Web HMI、REST/SignalR、浏览器故障隔离、Web 安全、两级 Ready、恢复、升级与发布门禁。 |
| v2.0.1-DRAFT | 2026-08-13 | 本稿 | 基于 v2.0.0 修正 S1 现场事实：CAM-01 二维码工位与 SCALE-01 称重工位物理分离；两工位均由 PLC OPC UA 到位信号触发；二维码经 DPS→PLC→称重工位→DPS 完成跨工位身份交接；同步修订状态机、接口域、追溯、恢复与验收。 |

### 本版继续覆盖的历史结论

| 历史结论 | v2.0.1 处理 |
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

生产实现采用 `Domec.DPS.Server.exe`（.NET 10 / ASP.NET Core Windows Service）作为唯一后台生产 Runtime，Vue 3 + TypeScript 作为本地 HMI，运行于 Microsoft Edge Kiosk。浏览器只承载显示与用户输入；关闭、刷新或重启 HMI 不得直接清空 OPC UA/TCP 会话、生产状态机或已持久化业务事实。

本版将业务闭环明确分成三段，其中 S1 质量分流内部由两个物理独立工位串联完成：

```mermaid
flowchart LR
  A[包装/前处理] --> QR[二维码相机工位<br/>PLC 到位 → DPS 触发 CAM-01]
  QR --> H[二维码身份交接<br/>DPS → PLC]
  H --> W[称重工位<br/>PLC 到位 + 携带二维码 → DPS]
  W --> SCL[DPS 触发 SCALE-01<br/>获取 Stable/Quality/ActualWeight]
  SCL --> D1{DPS 重量与身份判定}
  D1 -->|NG| NG[NG 回收支路]
  D1 -->|CONTINUE| S2[S2 物流分流]
  S2 --> C2[CAM-02 扫码]
  C2 --> D2{DPS 路由判定}
  D2 -->|UPPER| P1[Pick Point 1 → Robot1]
  D2 -->|LOWER| P2[Pick Point 2 → Robot2]
  P1 --> CORE[最终抓取点核心码垛计算]
  P2 --> CORE
  CORE --> PAL[ProductionPallet / Layer / BoxIndex / XYZR]
  PAL --> PLC2[PLC / Robot 执行]
  PLC2 --> DONE[Completed + 业务提交 + 追溯]
```

本版同时冻结新的主数据与配方模型：

```mermaid
flowchart TB
  FG[FinishedMaterial
成品物料] --> R[RecipeVersion
不可变发布版本]
  PKG[PackagingMaterial
L/W/H + 可选 TareWeight] --> R
  PT[PalletType] --> R
  CAP[PackagingCapabilityProfile] --> R
  R --> LP[LayerPatterns]
  R --> LR[LayerRule]
  LP --> BP[BoxPlacements
X/Y/ZOffset/R/Sequence]
  LR --> DER[派生：每层数量 / 总箱数 / 总高]
  R --> PP[ProductionPallet
运行托盘周期]
  PP --> PS[PalletStation
固定物理工位]
```

核心产品原则：

- 前置相机只负责读取并建立/确认箱体业务身份，不提前锁定最终托盘箱位。
- **PLC Arrival Drives Acquisition**：二维码相机工位和称重工位的自动设备调用均由 PLC OPC UA 到位/请求事件触发；DPS 不通过相机/秤的后台数据自行推断纸箱已到位。
- **PLC Carries Identity Between Stations**：DPS 在二维码工位取得二维码后回传 PLC；PLC 负责让该二维码与物理纸箱跨工位同行，并在称重工位到位时再次提交给 DPS。
- 纸箱物理尺寸属于“包装物料”主数据，不在配方中作为第二份可编辑事实。
- A～L 表中的“单重”定义为实际被称重和抓取的包装成品单元标称重量，属于 RecipeVersion，而不是空纸箱物料自身重量。
- 配方定义“什么成品、使用什么包装物料、在什么托盘规格上、按什么层型规则码”。
- 运行托盘在一个托盘周期内固定引用一个已发布配方版本。
- 纸箱最大/最小能力边界不硬编码，采用可配置、可版本化、可审计的能力配置。
- PLC 是物理执行权威；DPS Server 的网络写入成功不等于 PLC 接受，更不等于机械动作完成。
- Browser Is Not Runtime：Vue/Edge 不是生产事实源；浏览器故障不得自然演化成业务状态丢失。
- Local-First：生产运行不依赖互联网、CDN 或云服务；前后端同包交付并保持 ReleaseId 一致。

# 2. 产品定位、目标与非目标

## 2.1 产品定位

DPS 不是机器人运动控制器，也不是纯数据看板。它是码垛单元的上层业务控制与工业 HMI：负责业务识别、分流判定、配方与托盘运行事实、任务规划、目标位姿、通信协调、恢复、追溯和运维；实时运动、安全互锁和低层执行由 PLC、机器人控制器和安全系统负责。

## 2.2 产品目标

1. 建立从“二维码相机工位 → PLC 跨工位身份交接 → 称重/NG 工位 → S2 上下层分流 → 最终码垛完成”的可确定、可追溯、可恢复闭环。
2. 建立统一 Material 主数据，使成品、包装纸箱等均以物料方式维护，不混淆“产品”和“包装尺寸”。
3. 建立通用码垛配方引擎，支持自定义包装尺寸、层型、奇偶层规则和版本化发布。
4. 让运行托盘绑定明确的配方版本，避免生产过程中配方漂移。
5. 在低成本 Windows 一体机上保持稳定、可诊断、可升级、可恢复。

## 2.3 非目标

- 不直接驱动电磁阀、电机、气缸、变频器、安全继电器或安全回路。
- 不在 DPS Server、Vue HMI、SignalR 或浏览器中实现急停、安全门、光栅、安全速度或机器人安全防碰撞逻辑。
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
| 二维码相机工位到位 | 订阅 PLC 到位/请求，按序列创建或推进 S1 事务 | 传感器判断纸箱到位并通过 OPC UA 上报 |
| CAM-01 读码 | **仅在二维码工位 PLC 到位后**通过 TCP 触发、解析并形成二维码结果 | 不负责 DPS 业务规则 |
| 二维码跨工位交接 | 将 CAM-01 二维码结果通过 OPC UA 返回 PLC，并保存可追溯快照 | PLC 接收二维码并负责让其与该物理纸箱跨工位同行 |
| 称重工位到位 | 订阅 PLC 称重到位请求，接收 PLC 携带回来的二维码/Tracking 信息并进行身份关联 | 传感器判断纸箱到位，通过 OPC UA 上报并返回该箱二维码 |
| SCALE-01 称重 | **仅在称重工位 PLC 到位且身份输入有效后**通过 TCP 触发/读取、校验 Stable/Quality | 不负责 DPS 业务规则 |
| NG 判定 | 结合 PLC 返回身份、二维码业务字段、SCALE-01 实际重量与重量规则产生 CONTINUE / NG | 执行输送与 NG 物理动作 |
| S2 分流 | 负责 UPPER / LOWER 业务结果 | 执行提升/分流机构 |
| 最终托盘选择 | 负责 | 提供现场设备状态 |
| 层/箱位/XYZR | 负责纸箱目标位姿 | 负责运动执行与坐标转换约定 |
| 安全 | 只读显示、命令前置校验 | 最终安全权威 |

## 3.2 全线业务拓扑

```mermaid
flowchart LR
  IN[包装/前处理] --> QRS[二维码相机工位<br/>CAM-01]
  QRS -->|DPS→PLC 二维码交接| TRANS[输送 / PLC 身份携带]
  TRANS --> SWS[称重工位<br/>SCALE-01]
  SWS -->|NG| NG[NG 回收线]
  SWS -->|CONTINUE| S2[S2<br/>CAM-02]
  S2 -->|UPPER| U[上层输送]
  S2 -->|LOWER| L[下层输送]
  U --> P1[Pick Point 1]
  L --> P2[Pick Point 2]
  P1 --> R1[Robot1]
  P2 --> R2[Robot2]
  R1 --> C[最终抓取点核心码垛计算]
  R2 --> C
  C --> PAL[ProductionPallet<br/>20+ PalletStation]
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
- 机器人可达性、抓具覆盖、负载和实体碰撞所需的机械参数必须在正式生产算法阶段接入；无参数时不得伪造“可执行”。

# 10. 批次与物料/配方约束

批次继续保留，但业务主体从 Product 调整为 FinishedMaterial。

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| BAT-001 | P0 | 批次维护 FinishedMaterial、计划数量、实际数量、状态、起止时间和来源。 | 逐箱追溯可回溯到批次。 |
| BAT-002 | P0 | 若存在活动批次，运行托盘绑定的 RecipeVersion.FinishedMaterial 必须与批次一致。 | 不一致的托盘激活被阻断。 |
| BAT-003 | P0 | 换批/结班不得修改已在执行中的托盘配方版本。 | 现有运行托盘按策略完成或受控结束。 |

# 11. S1 · 二维码采集、称重与 NG 分流

## 11.1 业务职责与物理工位拆分

S1 仍只回答：**当前纸箱继续向前还是进入 NG 支路**。但 S1 不再是一个“扫码+称重并行发生”的物理工位，而是由两个前后串联、相互独立的现场工位组成：

1. **二维码相机工位**：PLC 确认纸箱到位后通过 OPC UA 通知 DPS；DPS 才通过 TCP 触发 CAM-01；DPS 获取并解析二维码后将二维码结果通过 OPC UA 返回 PLC。
2. **称重工位**：PLC 负责让前一工位获得的二维码与该物理纸箱跨工位同行；纸箱到达称重工位后，PLC 通过 OPC UA 再次通知 DPS，并把该箱二维码/Tracking 信息一并提交给 DPS；DPS 校验身份后才通过 TCP 调用 SCALE-01，取得实际重量并进行 CONTINUE / NG 判定。

```mermaid
sequenceDiagram
  autonumber
  participant PLC
  participant DPS as DPS Runtime
  participant CAM as CAM-01
  participant SCALE as SCALE-01

  Note over PLC,CAM: 阶段 A：二维码相机工位
  PLC->>DPS: QrStation.Arrived + QrReqSeq + TrackingId?(OPC UA)
  DPS->>CAM: Trigger/Read(QrCorrelationId, TCP)
  CAM-->>DPS: RawPayload + Barcode + QR Weight + Quality
  DPS->>DPS: Parse / Validate / Persist BoxFlow & QR snapshot
  DPS-->>PLC: QrResult + Barcode + QrResultSeq + ReasonCode(OPC UA)
  PLC-->>DPS: 二维码接收/交接确认（具体 Ack 形式 TBC）

  Note over PLC,DPS: PLC 负责让二维码身份随物理纸箱输送到称重工位

  Note over PLC,SCALE: 阶段 B：称重工位与 NG 判定
  PLC->>DPS: ScaleStation.Arrived + ScaleReqSeq + Barcode + TrackingId?(OPC UA)
  DPS->>DPS: Correlate PLC-carried identity with BoxFlow / QR snapshot
  DPS->>SCALE: ReadWeight(ScaleCorrelationId, TCP)
  SCALE-->>DPS: ActualWeight + Stable + Quality
  DPS->>DPS: Freshness + Identity + WeightPolicy Evaluation
  DPS-->>PLC: CONTINUE / NG + ResultSeq + ReasonCode(OPC UA)
  PLC->>PLC: 执行正常输送或 NG 剔除
  PLC-->>DPS: PhysicalAck / done_seq
```

> 图中的 LogicalPoint 名称用于表达接口语义，不是现场最终 NodeId。真实节点名、数据类型、字符串长度、Ack 形式和时序必须在 PLC ICD 中冻结。

## 11.2 工位触发、二维码交接与身份关联原则

- **PLC 是工位到位权威**。CAM-01、SCALE-01 的自动 Trigger/Read 均必须由对应 PLC 到位/请求事件触发；设备连接、心跳、诊断数据或后台 Receive Loop 本身不得创建新的生产事务。
- 二维码相机工位与称重工位必须拥有**独立的请求序列**（例如 QrReqSeq、ScaleReqSeq 或现场签字的等价字段），不得把一个 ReqSeq 同时解释为两个物理到位事件。
- DPS 在二维码工位获得的 `QrCapturedBarcode` 必须持久化，并把同一业务值返回 PLC；PLC 在称重工位返回的 `ScalePresentedBarcode` 必须与当前 BoxFlow 的已确认身份进行一致性校验。
- 如果 Barcode 在生产范围内不唯一，则必须同时使用 PLC 提供的持久 `TrackingId`、交接序列或经现场签字的其他唯一关联机制；DPS 禁止用“时间最接近”“队头默认对应”等猜测方式跨工位串接。
- `QrCapturedBarcode != ScalePresentedBarcode`、TrackingId 冲突、交接证据缺失或重复序列参数冲突时，不得继续重量判定，应进入 `BoxIdentityMismatch` / `IdentityUncertain` / `ReconciliationRequired` 等明确异常路径。
- 二维码从 DPS 写入 PLC 的“网络写成功”只代表传输层成功；是否已被 PLC 接收并作为后续称重工位身份携带，必须由 PLC ICD 定义可证明的握手/状态语义。

## 11.3 重量规则

重量判定策略必须配置化。系统至少应具备：

- 参考重量来源可配置：二维码毛重/净重、`RecipeVersion.NominalPackedUnitWeight`，或经现场确认的其他正式业务字段。
- 公差可配置：绝对值 kg、百分比或上下限模式；具体启用模式由现场评审冻结。
- SCALE-01 必须满足 Stable/Quality 条件后才能作为有效判定输入；具体稳定语义由厂家协议确认。
- 不得使用上一箱的相机/秤值填补当前箱读取失败。
- 重量判定只能在“称重工位到位 + PLC 返回身份有效 + 当前 SCALE-01 结果有效”三个条件同时成立后执行。

## 11.4 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| INS-001 | P0 | PLC 必须通过 OPC UA 独立通知“二维码相机工位到位”，DPS 按 QrReqSeq/等价序列幂等创建或推进 S1 事务。 | 重复同序列不重复触发相机；同序列参数冲突进入合同异常。 |
| INS-002 | P0 | DPS 仅在收到有效二维码工位到位请求后通过 TCP 主动触发 CAM-01。 | 无 PLC 到位事件时，自动流程不会因相机推送/旧缓存自行创建当前箱读码事务。 |
| INS-003 | P0 | CAM-01 读码成功后，DPS 必须持久化二维码快照，并通过 OPC UA 将 Barcode/读码结果和对应 ResultSeq 返回 PLC。 | PLC 可获得与该请求对应的二维码；重复请求返回相同已提交结果，不重新制造另一业务事实。 |
| INS-004 | P0 | PLC 负责让二维码身份随物理纸箱跨工位传递；到达称重工位时必须通过 OPC UA 独立发送 ScaleReqSeq/等价序列，并把该箱 Barcode 与可用 Tracking 信息再次提交给 DPS。 | 称重工位请求中可以证明当前箱身份来源；缺少必需身份字段时不进入正常重量判定。 |
| INS-005 | P0 | DPS 仅在收到有效称重工位到位请求并通过身份前置校验后，通过 TCP 主动调用 SCALE-01。 | 无称重到位请求时不为自动生产主动发起本箱称重；二维码工位到位不会提前读取并锁定后续称重结果。 |
| INS-006 | P0 | `QrCapturedBarcode`、PLC 在称重工位返回的 `ScalePresentedBarcode` 与 TrackingId/交接序列必须按现场身份规则关联。 | 不一致时返回明确身份异常，禁止 CONTINUE/NG 正常判定。 |
| INS-007 | P0 | DPS 在取得当前箱有效 Stable/Quality 重量后，结合身份、二维码业务字段与版本化重量规则产生 CONTINUE / NG。 | 旧重量、Stale 数据、BadQuality、非稳定值均不会参与本箱判定。 |
| INS-008 | P0 | DPS 必须经 OPC UA 返回 CONTINUE / NG + ResultSeq + ReasonCode；PLC 物理剔除/继续执行结果必须反馈并形成完成状态。 | 写结果成功不直接记物理完成；重复 PhysicalAck/done_seq 不重复提交。 |
| INS-009 | P0 | 读码失败、二维码交接未知、称重超时、非稳定、BadQuality、解析失败、身份不一致均不得默认判 OK。 | 进入明确 Error/Unknown/Recovery 路径，且不会使用上一箱数据补齐。 |
| INS-010 | P1 | 工程页面必须分阶段显示二维码工位请求/结果/PLC 交接、称重工位请求/返回身份、实际重量、偏差、公差和判定依据。 | 单箱可解释“在哪个工位、由哪个序列、使用了什么身份和重量”得到最终结果。 |
| INS-011 | P0 | 若重量策略使用 RecipeVersion 标称重量，系统必须能够唯一解析对应 RecipeVersion；存在多个候选时不得猜测。 | 无唯一配方时返回 `WeightReferenceAmbiguous`/等价异常，不默认判 CONTINUE。 |
| INS-012 | P0 | 每次重量判定必须追溯 QrReqSeq、QrResultSeq、ScaleReqSeq、QrCapturedBarcode、ScalePresentedBarcode、WeightReferenceSource、ReferenceValue、ToleranceRuleVersion、ActualWeight 和最终 Decision。 | 任一 NG/CONTINUE 可复盘两工位完整因果链。 |
| INS-013 | P0 | 二维码工位与称重工位的请求、结果和 Ack 必须分别幂等；服务重启后可依据 SQLite + PLC 当前状态恢复到正确阶段。 | 在两个工位之间重启、结果重发、重复到位、Ack 丢失等故障注入下不串箱、不重复判定。 |

# 12. S2 · CAMERA-02 上下层分流

## 12.1 业务职责

S2 只回答：**该纸箱进入 Upper 还是 Lower。**

```mermaid
sequenceDiagram
  participant PLC
  participant DPS as DPS Runtime
  participant CAM as CAM-02
  PLC->>DPS: S2.Arrived + ReqSeq
  DPS->>CAM: Trigger/Read
  CAM-->>DPS: Barcode + RawPayload + Quality
  DPS->>DPS: Resolve Material / Box Identity
  DPS->>DPS: Evaluate RoutePolicyVersion
  DPS-->>PLC: UPPER / LOWER / Error + ResultSeq
  PLC->>PLC: 执行提升/分流
  PLC-->>DPS: PhysicalRouteAck / done_seq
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

```mermaid
flowchart TB
  A[Pick1/2 到位 + ReqSeq] --> B[确认 Robot Domain / Box Identity]
  B --> C[筛选可接收 ProductionPallet]
  C --> D{有候选?}
  D -->|否| W[Waiting / NoCandidate / 明确原因]
  D -->|是| E[确定性选择 ProductionPallet]
  E --> F[读取 Published RecipeVersion]
  F --> G[CurrentLayer + LayerRule → LayerPattern]
  G --> H[取得下一 BoxPlacement]
  H --> I[计算与校验最终 XYZR]
  I --> J[持久化 Task + Reservation + Outbox]
  J --> K[下发 PLC / Robot Command]
  K --> L[Accepted]
  L --> M[Executing]
  M --> N[Completed + done_seq]
  N --> O[同一事务提交 Pallet Progress + Trace + Ack Outbox]
  O --> P[CompletionAck]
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

CAM-01 在二维码相机工位读取该箱二维码；CAM-02 在 S2 工位再次读取同一张/同类二维码标签。二维码相机工位与称重工位之间不由 SCALE-01 再次识别二维码，而由 PLC 携带前一工位从 DPS 接收到的箱体身份，并在称重到位时回传 DPS。

## 15.2 数据语义

| 字段 | 定义 |
| --- | --- |
| Barcode | 二维码原始箱体条码，不等于 MaterialCode 的默认假设 |
| QrCapturedBarcode | CAM-01 在二维码相机工位实际读取并经 DPS 持久化的 Barcode 快照 |
| ScalePresentedBarcode | PLC 在称重工位到位请求中携带回 DPS 的该箱 Barcode；正常情况下应与 QrCapturedBarcode 一致 |
| FinishedMaterialId | 解析/映射得到的成品物料 |
| PackagingMaterialId | 若二维码或映射可唯一得出则记录；否则可由匹配的 RecipeVersion 确认 |
| QrGrossWeight / QrNetWeight | 二维码字段 |
| ActualWeight | SCALE-01 在称重工位实际采集的重量 |
| QrReqSeq / ScaleReqSeq | 两个物理工位各自的 PLC 请求序列；用于幂等和跨阶段因果链 |
| BoxFlowId / TrackingId | 贯穿二维码工位、称重工位、S2、最终抓取点的业务关联标识 |

## 15.3 功能需求

- Barcode 到物料的解析规则必须配置化/版本化，不能默认截取固定前缀。
- 若 Barcode 在生产范围内并非唯一，PLC 或现场必须提供足以建立一箱唯一关联的 TrackingId/交接序列机制。
- DPS 必须保存“CAM-01 实际读取值”和“PLC 在称重工位返回值”两个不可混淆的阶段快照；正常路径要求二者按身份规则一致。
- CAM-01 与称重工位 PLC 回传 Barcode 不一致时必须进入 `BoxIdentityMismatch`；不得继续使用该重量做 CONTINUE/NG 判定。
- CAM-01 与 CAM-02 读到的 Barcode 不一致时同样必须进入 `BoxIdentityMismatch`，不得悄悄串箱。
- 二维码工位 QrReqSeq、称重工位 ScaleReqSeq、S2/Pick ReqSeq、时间、BoxFlowId 与 TrackingId 必须能形成可审计因果链。

# 16. PLC OPC UA 接口需求

## 16.1 通信原则

- DPS 作为 OPC UA Client；实际 PLC Endpoint 数量以现场为准。
- 支持 Session、Subscription、证书、安全策略、数据质量、SourceTimestamp、心跳和重连。
- 业务使用 LogicalPoint；NodeId/寄存器属于 PointBinding 配置。
- **PLC 到位事件是自动调用 CAM-01 / SCALE-01 的业务触发源**；DPS 不从 TCP 设备状态反向推断纸箱到位。
- 重连后必须先读取权威状态并对账，再允许新命令。

## 16.2 逻辑接口域

| 接口域 | 关键语义 |
| --- | --- |
| QR Station Arrival | Arrived、QrReqSeq、TrackingId?、源时间 |
| QR Capture Result / Handoff | QrReqSeq、Barcode/二维码结果、QrResultSeq、ReasonCode、提交状态 |
| QR Handoff Ack | PLC 对二维码交接的接收/消费证据；具体 Ack 节点/状态形式 TBC |
| Scale Station Arrival / Identity Return | Arrived、ScaleReqSeq、Barcode、TrackingId?、源时间 |
| S1 Inspection Result | Decision、ResultSeq、ReasonCode、对应 ScaleReqSeq |
| S1 Physical Ack | Continue/NG 执行状态、完成序列/结果 |
| S2 Arrival | Arrived、ReqSeq、源时间 |
| S2 Route Result | Upper/Lower、ResultSeq、ReasonCode |
| S2 Physical Ack | 分流执行状态、完成序列/结果 |
| Pick1 / Pick2 | 到位、ReqSeq、纸箱身份关联 |
| Robot Task | TargetPallet、Layer、BoxIndex、XYZR、CommandId |
| Robot Completion | Accepted、Executing、Completed、done_seq、故障 |
| Safety Readonly | 急停、安全门、光栅等只读状态 |

真实 NodeId、数据类型、Barcode 最大长度/编码、枚举值、PLC 扫描周期、状态拥有方、Qr/Scale 两阶段序列关系、Ack 形式和超时必须由 PLC 工程师签字确认。

# 17. CAM-01 / CAM-02 / SCALE-01 TCP 集成

## 17.1 连接模型

每台外围设备由一个长生命周期服务拥有连接，不允许不同页面、前端组件或应用服务各自打开 Socket。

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
| TCP-008 | P0 | CAM-01 自动 Trigger 必须由二维码工位 PLC 到位事务触发；SCALE-01 自动 Read 必须由称重工位 PLC 到位事务触发。 | 单独启动/重连 TCP Session 不会创建生产读码或称重事务。 |
| TCP-009 | P0 | TCP 设备结果必须绑定对应阶段的 CorrelationId 与 QrReqSeq/ScaleReqSeq 因果上下文；无活动上下文的历史/迟到结果不得进入当前箱业务判定。 | 迟到帧、重连旧帧、上一箱残留值均只保留诊断或标记 Stale。 |
| TCP-010 | P0 | 自动流程的设备调用权属于 Runtime/Device Command Arbiter，TCP Receive Loop、心跳和诊断采集不得直接推进 InspectionTransaction。 | 代码审查与故障注入证明通信回调不能绕过业务状态机。 |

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
- S1 二维码相机工位（CAM-01）；
- 二维码工位到称重工位之间的输送/PLC 身份携带关系；
- S1 称重与 NG 工位（SCALE-01）；
- NG 回收支路；
- S2 CAMERA-02 扫码分流；
- 提升/分层结构；
- Upper / Lower 两条输送路径；
- Pick Point 1 / 2；
- Robot1 / Robot2；
- 20 个托盘工位；
- 如现场保留，人工码垛区域作为物理上下文显示。

## 19.2 展示原则

建议在同一 PlantLayoutView 内提供：`全线 | S1扫码 | S1称重/NG | S2分流 | 码垛核心` 聚焦，不新增一级导航。

物流颜色/线型必须能区分：正常路径、NG路径、Upper、Lower；状态必须同时使用颜色、图标和文字。

对象点击后展示实时详情，但原始 TCP 帧、长日志等工程细节留在诊断模块，避免主图过载。

## 19.3 功能需求

| ID | 优先级 | 需求 | 验收标准 |
| --- | --- | --- | --- |
| UI2D-001 | P0 | 2D 完整表达“二维码工位→称重/NG 工位→S2→Upper/Lower→Pick1/2→Robot1/2→托盘”的真实拓扑，并明确两个 S1 子工位不是同一物理位置。 | 现场人员可一眼解释物流方向和身份交接位置。 |
| UI2D-002 | P0 | 2D 默认生产视图，在 1366×768、1920×1080、100/125/150% DPI 可用。 | 关键对象和报警无遮挡。 |
| UI2D-003 | P0 | S1 必须分别显示二维码工位阶段、PLC 身份交接/在途阶段、称重工位阶段，以及 S2 Route、NG、设备质量和抓取点状态。 | 页面不需进入日志即可判断纸箱当前处于哪个工位/阶段。 |
| UI2D-004 | P0 | 运行托盘显示 RecipeVersion、成品/包装物料、当前层、进度和状态。 | 与托盘详情数据一致。 |


## 19.4 Web HMI 布局模型与坐标隔离

V2.7.0-RC3 已验证 `1973 × 532` CAD 平面参考模型可同时驱动 2D 与 3D 的展示锚点。正式产品可以继承这一 **HMI 布局模型语义**，但必须与机器人/托盘生产世界坐标彻底隔离。

```mermaid
flowchart LR
  CAD[HMI CAD Coordinate\n1973 x 532 reference] --> SVG[Vue 2D SVG]
  CAD --> V3[Optional 3D Scene]
  RT[Runtime ReadModel] --> SVG
  RT --> V3

  WORLD[Production World Coordinate\nPallet/Robot XYZR] --> ROBOT[PLC / Robot]
  CAD -.不得作为生产坐标.-> WORLD
```

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| UI2D-005 | P0 | HMI CAD 坐标仅用于显示、点击和相对位置，不得直接参与机器人目标 XYZR、机械包络或安全距离计算。 | 坐标代码/数据模型审查通过。 |
| UI2D-006 | P0 | 2D 对象必须使用稳定 ObjectId，并由 Runtime ReadModel 叠加实时状态，不把 SVG/DOM 属性作为状态事实。 | 页面刷新后状态从 Server 重建。 |
| UI2D-007 | P0 | 2D 应支持全线、S1扫码、S1称重/NG、S2、码垛核心聚焦视图，聚焦不改变底层设备拓扑和对象 ID。 | 五种视图状态一致。 |
| UI2D-008 | P1 | 工程模式可提供现场 CAD/机械图对照入口，但必须明确“参考图，不作为坐标/安全签字依据”。 | 页面提示和权限符合要求。 |

# 20. 3D 布局与配方预览

3D 是可选能力，默认关闭并延迟加载。全线 3D 不追求完整数字孪生；重点正确表达：

- Upper / Lower 的真实 Z 向层级；
- Pick1 → Robot1、Pick2 → Robot2；
- 两机器人、20托盘工位和当前纸箱/托盘状态；
- S1/S2/NG 仅做轻量空间标识；
- 配方 3D 用于整托层型/垛型预览，不作为唯一发布校验来源。

3D 加载失败时，所有 P0 生产、配方、报警、诊断和追溯仍可在 2D 完成。


## 20.1 3D 功能需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| UI3D-001 | P0 | 3D 必须是可关闭、延迟加载的独立能力；从不进入生产完成、路由或安全判定。 | 禁用 3D 后所有 P0 功能正常。 |
| UI3D-002 | P0 | Three.js 等依赖必须本地打包并由锁文件固定，不允许运行时从 CDN 加载。 | 断网/抓包验证。 |
| UI3D-003 | P0 | WebGL 不可用、GPU 异常、3D 资源加载失败时自动回退 2D，并显示可诊断原因。 | 禁用 WebGL 后 2D 可用。 |
| UI3D-004 | P0 | 3D 与 2D 共用 PlantLayoutDefinition/HMI 平面锚点，但生产世界坐标仍独立。 | 同一 ObjectId 在 2D/3D 可关联，生产坐标不依赖 CAD 像素。 |
| UI3D-005 | P1 | 配方 3D 预览必须按 Published/Draft 配方数据生成，不允许用手工演示模型替代实际层序。 | 与 2D 展开结果一致。 |
| UI3D-006 | P0 | 3D 页面隐藏或离开后应停止重型动画/渲染，避免低成本工控机持续 GPU 占用。 | 浏览器性能测试通过。 |

# 21. 报警、追溯、日志与审计

## 21.1 报警分类

业务 NG 与设备技术故障必须分开：

- 业务结果：重量不合格、NoRoute、物料/配方不匹配等。
- 技术异常：相机离线、秤离线、TCP 超时、帧解析失败、OPC UA Bad、PLC动作超时、done_seq不一致、数据库写入失败等。

## 21.2 单箱追溯

完整事件链至少记录：

```text
S1-A · 二维码相机工位
QrReqSeq / TrackingId / CAM-01 RawQR / QrCapturedBarcode / QrGross / QrNet / QrResultSeq
  ↓
PLC 跨工位身份交接
BarcodeSentToPlc / HandoffAck(TBC) / InTransit
  ↓
S1-B · 称重工位
ScaleReqSeq / ScalePresentedBarcode / IdentityMatchResult / SCALE-01 ActualWeight / Stable / Quality
  ↓
S1 Decision
WeightRuleVersion / WeightReference / CONTINUE|NG / ResultSeq / PhysicalAck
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

关联键至少包括 BoxFlowId/TrackingId、CorrelationId、QrReqSeq/QrResultSeq、ScaleReqSeq、S2/Pick ReqSeq、Robot CommandId 和 done_seq。

## 21.3 审计

必须审计：物料修改、配方发布、层规则修改、能力范围修改、运行托盘配方绑定、强制换板、手动控制、设备调试、受控 PLC 写入、用户权限、备份恢复、升级回滚。

# 22. 核心状态机与命令语义

## 22.1 通用设备命令生命周期

```mermaid
stateDiagram-v2
  [*] --> Requested
  Requested --> Validating
  Validating --> Sending
  Sending --> Accepted
  Accepted --> Executing
  Executing --> Completed
  Validating --> Rejected
  Sending --> TimedOut
  Accepted --> Failed
  Executing --> Failed
  Sending --> Unknown
  Executing --> Unknown
  Requested --> Cancelled
```

传输层 Sent/WriteSuccess 只能作为技术状态，不等于 Accepted 或 Completed。

## 22.2 InspectionFlow

```mermaid
stateDiagram-v2
  [*] --> Idle
  Idle --> QrArrivalReceived: PLC QrStation Arrived
  QrArrivalReceived --> ReadingCamera1: Trigger CAM-01
  ReadingCamera1 --> QrCaptured: valid QR result
  QrCaptured --> QrResultSubmitted: persist + return Barcode to PLC
  QrResultSubmitted --> AwaitingScaleArrival: identity handed to PLC
  AwaitingScaleArrival --> ValidatingReturnedIdentity: PLC ScaleStation Arrived + Barcode
  ValidatingReturnedIdentity --> ReadingScale: identity valid
  ReadingScale --> EvaluatingWeight: Stable + Good weight
  EvaluatingWeight --> DecisionReady
  DecisionReady --> ResultSubmitted
  ResultSubmitted --> AwaitingPlcPhysicalAck
  AwaitingPlcPhysicalAck --> Completed
  Completed --> [*]

  ReadingCamera1 --> ReconciliationRequired: timeout / bad / parse error
  QrResultSubmitted --> ReconciliationRequired: handoff state unknown
  ValidatingReturnedIdentity --> ReconciliationRequired: mismatch / uncertain
  ReadingScale --> ReconciliationRequired: timeout / unstable / bad quality
  AwaitingPlcPhysicalAck --> ReconciliationRequired: ack timeout / unknown
```

异常至少包括：CameraReadTimeout / InvalidQrPayload / QrHandoffUnknown / BoxIdentityMismatch / IdentityUncertain / ScaleReadTimeout / UnstableWeight / BadQuality / PlcRejected / PhysicalAckTimeout / Unknown。

## 22.3 RoutingFlow

```mermaid
stateDiagram-v2
  [*] --> Idle
  Idle --> ArrivalReceived
  ArrivalReceived --> ReadingCamera2
  ReadingCamera2 --> ResolvingMaterial
  ResolvingMaterial --> EvaluatingRouteDomain
  EvaluatingRouteDomain --> RouteReady
  RouteReady --> ResultSubmitted
  ResultSubmitted --> AwaitingPlcRouteAck
  AwaitingPlcRouteAck --> Completed
  Completed --> [*]
```

异常：NoRead / MaterialUnknown / RouteAmbiguous / NoRoute / AckTimeout / Unknown。

## 22.4 PalletizingFlow

```mermaid
stateDiagram-v2
  [*] --> PickPointArrived
  PickPointArrived --> ValidatingIdentity
  ValidatingIdentity --> SelectingProductionPallet
  SelectingProductionPallet --> ResolvingLayerPattern
  ResolvingLayerPattern --> CalculatingPlacement
  CalculatingPlacement --> RobotCommandRequested
  RobotCommandRequested --> Accepted
  Accepted --> Executing
  Executing --> Completed
  Completed --> PalletProgressCommitted
  PalletProgressCommitted --> TraceRecorded
  TraceRecorded --> [*]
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
| InspectionTransaction | BoxFlowId、QrReqSeq、CameraResult、QrCapturedBarcode、QrResultSeq/交接状态、ScaleReqSeq、ScalePresentedBarcode、IdentityMatchResult、ScaleResult、WeightReferenceSource/Value、WeightRuleVersion、Decision、PhysicalAck |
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

# 27. 产品级技术路线与部署约束

## 27.1 技术路线冻结

本版产品实现基线冻结为：

```text
Windows 工业一体机
.NET 10
ASP.NET Core
Vue 3 + TypeScript + Vite
SQLite WAL
REST API + SignalR
Microsoft Edge Kiosk
PLC：OPC UA
CAM-01 / CAM-02 / SCALE-01：TCP
```

该技术路线改变的是 **HMI 与宿主实现方式**，不改变 DPS 的业务责任：生产事实、设备通信、S1/S2、码垛任务、托盘进度、恢复与审计必须由后台 DPS Runtime 持有；Vue 只是 HMI。

```mermaid
flowchart TB
  subgraph WIN[Windows 工业一体机]
    SVC[Domec.DPS.Server.exe\n.NET 10 / ASP.NET Core\nWindows Service + Production Runtime]
    EDGE[Microsoft Edge\nKiosk HMI]
    KL[Domec.DPS.KioskLauncher.exe]
    UPD[Domec.DPS.Updater.exe]
    DB[(SQLite WAL)]
    DATA[ProgramData\nConfig / Logs / Cert / Backup / Dump]

    KL --> EDGE
    EDGE <-->|Loopback HTTPS\nREST + SignalR| SVC
    SVC <--> DB
    SVC <--> DATA
    UPD --> SVC
    UPD --> DB
  end

  SVC <-->|OPC UA| PLC[PLC]
  SVC <-->|TCP| CAM1[CAM-01]
  SVC <-->|TCP| CAM2[CAM-02]
  SVC <-->|TCP| SCALE[SCALE-01]
  PLC --> ROBOT[Robot1 / Robot2]
  SAFE[Safety PLC / 硬接线安全回路] --> PLC
  SAFE --> ROBOT
```

## 27.2 产品级实现原则

1. **Runtime Is the Product**：浏览器不是生产 Runtime，关闭/刷新 HMI 不得清空生产事实。
2. **Local-First / Offline-First**：正式生产不依赖互联网、CDN、云认证、远程字体或外部脚本。
3. **One Release, One Contract**：Vue 静态资产与 Server API 同包发布，必须具有相同 `ReleaseId`。
4. **Loopback by Default**：首版 Web 服务默认只监听本机 Loopback；远程访问不是默认能力。
5. **No Direct Device Access from Browser**：浏览器不得直接连接 OPC UA、TCP 设备或 SQLite。
6. **No PWA Runtime Cache**：首版不依赖 Service Worker 缓存生产 HMI，避免前后端版本漂移。
7. **Production Fact Single Writer**：所有改变生产事实的动作必须进入后端统一生产状态提交路径。
8. **Configuration Over Demo Values**：现场参数必须通过配置/ICD 冻结，不把 RC3 演示值写进生产代码。

## 27.3 功能需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| TECH-001 | P0 | `Domec.DPS.Server.exe` 必须可作为 Windows Service 自动启动并承载业务 Runtime、API、SignalR、静态 HMI、OPC UA/TCP 后台服务。 | Windows 重启后 Server 自动启动；无需人工登录即可恢复后台服务。 |
| TECH-002 | P0 | Edge/Kiosk 崩溃、关闭、刷新或重新启动不得直接终止 OPC UA/TCP Session、生产状态机或 SQLite 事实。 | 在进行中的 Simulation/HIL 场景中强杀 Edge，后台状态继续正确；恢复 HMI 后可重建界面。 |
| TECH-003 | P0 | Vue 构建产物必须随 Server 同包本地部署；目标机运行时不要求 Node.js/npm/Vite。 | 断网目标机可完整启动 HMI；未安装 Node.js 仍可运行。 |
| TECH-004 | P0 | 所有生产依赖的 JS/CSS/字体/图标/Three.js 资源必须本地打包，不允许运行时访问 CDN。 | 拔除互联网后功能完整；网络抓包无外部依赖请求。 |
| TECH-005 | P0 | 首版 Kestrel 默认只绑定 Loopback；开启 LAN 监听必须是显式安全变更。 | 默认防火墙/监听检查无厂区网暴露端口。 |
| TECH-006 | P0 | Vue、Server、数据库 Schema 必须携带兼容版本与 ReleaseId；版本不一致时 HMI 必须阻断高风险操作并提示刷新/恢复。 | 故意混入旧前端资源时出现明确版本不一致状态。 |
| TECH-007 | P0 | 浏览器不得保存生产事实；刷新后必须从 Server Bootstrap/Snapshot 恢复。 | 清空浏览器缓存/LocalStorage 后生产数据与状态不丢失。 |
| TECH-008 | P1 | `KioskLauncher` 应等待 `ServiceReady` 后拉起 Edge，并在 Edge 异常退出后按受控策略恢复。 | Server 未 Ready 时不展示空白/错误生产页；Edge 强杀后可恢复。 |
| TECH-009 | P0 | 远程 HMI、厂区网络访问、移动端控制首版默认关闭。 | 默认配置不存在远程控制入口；如未来开启必须经过独立安全评审。 |
| TECH-010 | P0 | DWF 中任何 WPF/XAML 专属程序集不得成为生产 Server 的强依赖；如复用，只允许纯 .NET、无 Windows UI 依赖的能力。 | 依赖图/构建审查通过。 |

# 28. Web HMI 产品需求

## 28.1 HMI 定位

Vue HMI 是 DPS 的本地工业操作界面，负责：

- 展示生产事实和设备状态；
- 接收授权用户输入；
- 提交命令意图；
- 展示命令的 Requested / Accepted / Executing / Completed / Failed 等完整生命周期；
- 在 Server Offline / Stale / Recovery / Faulted 时给出明确、阻断性的工业提示；
- 不承担设备协议、数据库事务和生产完成判定。

## 28.2 信息架构

一级导航建议冻结为：

```text
生产总览
物料管理
码垛配方
运行托盘 / 托盘工位
批次
设备与通信
报警中心
追溯
报表
系统管理
```

系统管理/工程二级能力包括：

```text
用户与权限
包装能力
标定
设备配置
诊断
审计
备份恢复
升级
系统信息
```

不因为 Web 化而无节制增加一级导航；RC3 已验证的空间布局、操作路径和模块命名可作为交互基线，但最终权限与事实来源以本 PRD 为准。

## 28.3 全局工业 Shell

所有页面持续可见：

- 当前运行模式；
- `ServiceReady / OperationalReady`；
- PLC 连接与关键 Quality；
- Robot1 / Robot2 状态；
- 当前严重报警；
- 当前用户/角色；
- Server/HMI ReleaseId；
- 当前时间；
- 网络/实时推送状态。

严重报警与 Recovery Banner 的层级必须高于普通统计卡片、3D 或装饰信息。

## 28.4 实时状态与断线行为

```mermaid
stateDiagram-v2
  [*] --> Live
  Live --> Stale: SignalR 断开/Seq 缺口
  Stale --> Reconnecting: 自动重连
  Reconnecting --> Resyncing: 连接恢复
  Resyncing --> Live: Full Snapshot 成功
  Reconnecting --> Offline: 超出短时重连窗口
  Offline --> Reconnecting: Server 恢复
  Live --> VersionMismatch: ReleaseId 变化
  VersionMismatch --> Resyncing: 重新 Bootstrap
```

- HMI 不得把“最后一次成功显示的值”继续伪装为 Live。
- Stale/Offline 时，所有依赖实时状态的危险操作必须按策略禁用。
- 断线后恢复必须先全量 Snapshot，再恢复差量流，不允许直接假定中间事件没有丢失。

## 28.5 Web HMI 功能需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| HMI-001 | P0 | HMI 必须运行于 Edge Kiosk，全屏显示且无需操作员输入 URL。 | 开机后自动进入 DPS；普通浏览器导航被隐藏/限制。 |
| HMI-002 | P0 | 页面不得直接连接 PLC/TCP/SQLite；只能访问同源 DPS API/SignalR。 | 源码审查与网络抓包通过。 |
| HMI-003 | P0 | 页面切换、刷新和路由跳转不得影响设备后台连接。 | 在 CAM/SCALE 连续会话中切换所有主要页面，连接不断开。 |
| HMI-004 | P0 | 实时状态默认由 SignalR 推送；禁止以 100 ms `setInterval` 轮询全系统。 | 前端性能审查；无全局高频 API 轮询。 |
| HMI-005 | P0 | 浏览器刷新后必须通过 Bootstrap + Snapshot 恢复当前用户允许看到的运行状态。 | F5/强刷后 5 秒内恢复到正确状态或明确 Offline。 |
| HMI-006 | P0 | 生产总览、报警、运行托盘、S1/S2、Pick/Robot 的关键状态必须使用颜色 + 图标 + 文字三重表达。 | 色盲/灰阶审查仍可判断关键状态。 |
| HMI-007 | P0 | 所有禁用按钮必须显示 `disabledReason` 或等价原因，不允许仅灰掉。 | 操作员测试可解释不可用原因。 |
| HMI-008 | P0 | 危险动作必须显示影响对象、当前状态、预计动作、风险提示，并二次确认；高风险动作要求再认证与原因。 | 权限/交互测试通过。 |
| HMI-009 | P0 | 1366×768、1920×1080、Windows 100/125/150% 缩放下关键操作无遮挡、无横向整体缩放导致的不可读。 | 实机截图与触摸验收。 |
| HMI-010 | P0 | 触摸主要操作目标建议不小于约 44–48 CSS px；数字参数提供工业数字键盘/软键盘。 | 目标触摸屏完成操作员任务。 |
| HMI-011 | P0 | 报警/追溯/审计/日志等大表格必须后端分页，并支持前端虚拟滚动或等价机制。 | 10 万级历史数据测试不导致页面长时间冻结。 |
| HMI-012 | P0 | 前端输入校验只用于即时反馈；所有业务规则、权限与发布校验必须在 Server 再执行。 | 绕过 UI 直接调用 API 时仍被正确拒绝。 |
| HMI-013 | P1 | 支持中文/英文切换；业务代码、错误码与内部字段不因 UI 语言变化。 | 同一追溯记录中英文显示一致。 |
| HMI-014 | P1 | 支持浅色/深色工业主题，但报警严重度、状态含义在主题间必须一致。 | 主题切换不改变语义。 |
| HMI-015 | P0 | HMI 必须明确显示 SignalR Stale/Offline，而不是继续显示“在线”。 | 强制断开 WebSocket 后状态明显变化。 |
| HMI-016 | P0 | 浏览器本地存储只允许保存非事实偏好，如主题和列表列宽；不得保存长期凭据、生产计数或配方发布事实。 | LocalStorage/IndexedDB 审计通过。 |

# 29. API、实时通信与命令产品语义

## 29.1 查询与命令分离

产品对 HMI 暴露的接口必须区分：

- **Query**：读取 Snapshot/列表/详情；
- **Command**：提交有副作用的业务意图；
- **Realtime Event**：推送已发生的状态变化。

HTTP 200/202 只能表示 Web/API 层接收成功，不代表 PLC/机械动作完成。

## 29.2 命令生命周期

```mermaid
sequenceDiagram
  participant UI as Vue HMI
  participant API as DPS API
  participant RT as Production Runtime
  participant DB as SQLite
  participant PLC as PLC / Device

  UI->>API: POST Command(CommandId, ExpectedVersion, Payload)
  API->>API: Authenticate / Authorize / Validate
  API->>RT: Enqueue normalized command
  RT->>DB: Commit Command Intent + Outbox
  DB-->>RT: Durable
  API-->>UI: 202 Accepted + CommandId
  RT->>PLC: Dispatch external command
  PLC-->>RT: Accepted
  RT-->>UI: CommandStateChanged(Accepted)
  PLC-->>RT: Executing
  RT-->>UI: CommandStateChanged(Executing)
  PLC-->>RT: Completed / Failed
  RT->>DB: Commit final business state
  RT-->>UI: CommandStateChanged(Completed/Failed)
```

## 29.3 Command Contract 需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| API-001 | P0 | 所有有副作用操作必须携带唯一 `CommandId`；重复 CommandId 不重复执行。 | 重复提交 100 次只产生一次业务效果。 |
| API-002 | P0 | 基于可变对象的修改应支持 `ExpectedVersion`/等价并发检查，避免用户基于旧状态覆盖新事实。 | 两个会话同时修改时旧版本被明确冲突拒绝。 |
| API-003 | P0 | 高风险 Command 必须携带 Reason 或在确认步骤收集原因。 | 审计记录可看到原因与最终结果。 |
| API-004 | P0 | Server 对命令必须执行 Authentication、Permission、Mode、Quality/Freshness、State、Idempotency、Audit 门禁。 | 直接 API 越权与状态绕过测试全部失败。 |
| API-005 | P0 | API 接收成功不得被 HMI显示为“机械完成”；必须等待后端正式最终状态。 | PLC 延迟/失败时 UI 仍显示处理中/失败而非成功。 |
| API-006 | P0 | 所有错误必须提供稳定机器码与可本地化用户消息，建议采用 Problem Details 或等价合同。 | 自动化测试可断言稳定错误码。 |
| API-007 | P0 | API DTO 不得暴露 OPC UA SDK、Socket、EF/SQLite 内部类型。 | OpenAPI/Contract 审查通过。 |
| API-008 | P0 | 首版同源部署默认不启用 CORS；未来开放远程客户端时另立安全需求。 | 默认响应无宽泛 `*` CORS。 |

## 29.4 Realtime Contract 需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| RTM-001 | P0 | SignalR 只承担状态推送和通知，不作为高风险控制命令的唯一提交通道。 | 高风险动作必须通过审计型 Command API。 |
| RTM-002 | P0 | Runtime 推送必须包含 `ServerEpoch`、`SnapshotVersion` 或 `StreamSeq` 等足以检测断线缺口的信息。 | 注入消息丢失后客户端触发全量重同步。 |
| RTM-003 | P0 | Server 重启导致 Epoch 变化时客户端必须重新 Bootstrap/Snapshot。 | 强杀 Server 后恢复，HMI 不沿用旧内存状态。 |
| RTM-004 | P0 | Hidden/非当前页面不得持续进行重型 2D/3D 重绘；状态仍可在 Store 中更新。 | 浏览器性能测试 CPU/GPU 可控。 |
| RTM-005 | P0 | SignalR 离线不等于 Runtime 停止；HMI 必须区分“浏览器实时连接故障”和“Server/设备故障”。 | 单独断 WebSocket 与强杀 Server 显示不同诊断。 |

# 30. 认证、授权、会话与 Web 安全

## 30.1 身份与角色

默认角色继续为操作员、工程师、管理员；如交付项目需要班组长、维护、审计等角色，可通过权限集扩展，不改变领域核心。

权限至少分为：

```text
页面可见
查询
普通业务命令
高风险命令
工程调试
配方/能力发布
标定
用户与权限
备份恢复
升级回滚
Recovery Authority
```

## 30.2 授权管道

```mermaid
flowchart LR
  C[用户提交命令] --> N[Authentication]
  N --> Z[Permission]
  Z --> R{High Risk?}
  R -->|是| A[Recent Re-authentication]
  R -->|否| M[Mode Gate]
  A --> M
  M --> Q[Device Quality / Freshness]
  Q --> S[State / Interlock Gate]
  S --> V[ExpectedVersion]
  V --> I[CommandId Idempotency]
  I --> U[Audit Intent]
  U --> RT[Runtime]
```

Vue 的按钮隐藏/禁用只是 UX，后端是最终授权点。

## 30.3 安全需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| SEC-001 | P0 | 系统不得提供通用默认管理员密码；首次管理员凭据必须由受控安装流程/秘密提供，首次登录强制改密。 | 新装实例无已知通用密码。 |
| SEC-002 | P0 | 密码必须使用经审计的现代密码哈希方案；禁止明文、可逆加密或源码硬编码。 | 数据库与代码扫描通过。 |
| SEC-003 | P0 | 登录失败必须有锁定/节流策略并记录安全日志。 | 自动暴力尝试触发锁定/延迟。 |
| SEC-004 | P0 | 高风险动作要求后端再认证或满足“近期再认证”策略，并强制填写原因。 | 过期会话无法直接发布配方/恢复/升级。 |
| SEC-005 | P0 | 同源 HMI 优先采用服务端 Cookie Session；长期 Token 不得保存在 LocalStorage。 | 浏览器存储审计通过。 |
| SEC-006 | P0 | 有副作用请求必须具备 CSRF/Anti-forgery 防护或经安全评审批准的等价机制。 | 伪造跨站请求测试失败。 |
| SEC-007 | P0 | 生产 HMI 应启用严格 CSP、本地资源策略、禁止外部脚本/CDN与 `unsafe-eval`。 | CSP 报告/浏览器控制台无生产违规。 |
| SEC-008 | P0 | 二维码、TCP 原始文本、设备返回字符串展示时必须安全转义，不能成为 XSS 输入。 | 注入 `<script>`/HTML 载荷不执行。 |
| SEC-009 | P0 | Kiosk Windows 用户不得拥有 Server 程序目录、数据库、证书私钥和升级目录的任意写权限。 | ACL 审查通过。 |
| SEC-010 | P0 | Server 应使用专用 Service Identity/受控账户运行，遵循最小权限。 | Windows 服务账户与 ACL 检查通过。 |
| SEC-011 | P0 | 首版默认 Loopback HTTPS；如临时使用 HTTP，必须有显式风险接受且同时禁止 LAN 监听。 | 配置审查/端口扫描通过。 |
| SEC-012 | P0 | 证书、私钥、敏感设备凭据必须通过 Windows 受控存储/ACL 保护，不得写入前端静态文件。 | 发布包与浏览器 DevTools 中无秘密。 |
| SEC-013 | P0 | 用户禁用、改密、权限降低后必须按策略撤销现有会话。 | 权限变更后旧会话不能继续高权限操作。 |
| SEC-014 | P0 | 审计日志不得由普通用户删除；备份/恢复/升级/Recovery 等事件必须完整审计。 | 权限和删除测试通过。 |

# 31. 启动、Ready、恢复与可控降级

## 31.1 两级 Ready

系统必须区分：

- **ServiceReady**：Server、数据库、认证、静态 HMI、基础配置可用；允许登录、查看诊断、维护和恢复。
- **OperationalReady**：关键生产设备合同、状态质量、未完成事务对账和自动模式前置条件满足；允许创建新的自动生产事务。

这样即使 PLC/相机故障，HMI 仍可用于诊断，而不会把“Web 页面能打开”误认为“产线可自动生产”。

## 31.2 启动流程

```mermaid
flowchart TB
  A[Windows Service Start] --> B[Load Release / Config / Secrets]
  B --> C[Validate ProgramData / ACL]
  C --> D[Open SQLite / Schema / WAL / Integrity]
  D --> E[Initialize Auth / Data Protection]
  E --> F[Start Kestrel → ServiceReady]
  F --> G[Start OPC UA / TCP Hosted Services]
  G --> H[Contract Check / Device Quality]
  H --> I[Read PLC / Device Authority State]
  I --> J[Load unfinished Tx / Inbox / Outbox]
  J --> K{Reconciliation}
  K -->|一致| L[OperationalReady]
  K -->|部分能力不可用| M[Degraded\n阻断受影响流程]
  K -->|事实冲突| N[Recovery\n禁止新自动事务]
```

## 31.3 恢复原则

- SQLite 已提交业务事实 + PLC/设备权威状态是恢复依据。
- Vue/Pinia、SignalR 缓存、浏览器 DOM 不是恢复依据。
- 重连后先对账再允许新命令。
- 对于无法确定是否完成的外部动作，进入 `Unknown / ReconciliationRequired`。
- 人工恢复只能通过受控 `Recovery Authority` 用例进行，禁止在数据库工具中直接改生产状态。

## 31.4 对账需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| REC-001 | P0 | 服务每次启动必须加载未完成 Inspection/Route/Palletizing/DeviceCommand/Outbox 并读取 PLC/设备权威状态。 | 强杀后启动日志显示对账步骤。 |
| REC-002 | P0 | 本地已提交结果、PLC 仍为相同 ReqSeq Requested 时，只允许重发同一结果，不重新计算新业务事务。 | 故障注入不重复判定/码放。 |
| REC-003 | P0 | 本地 Task Active、PLC Accepted/Executing 且 CommandId 一致时保持等待，不新建任务。 | 重启后在途任务不丢失。 |
| REC-004 | P0 | 本地已 Completed、PLC 仍 Completed 且 Ack 未确认时只重试 Ack，不重复推进托盘数量。 | Ack 失败 100 次计数仍只 +1。 |
| REC-005 | P0 | 本地 Active、PLC Completed 且 done_seq/CommandId 可证明一致时只执行一次完成事务。 | Completed→Commit 崩溃点恢复正确。 |
| REC-006 | P0 | RequestId/ReqSeq/done_seq 冲突、状态倒退、关键数据缺失时进入 Recovery，禁止新自动任务。 | 冲突注入后自动生产门禁生效。 |
| REC-007 | P0 | SQLite 不可写、磁盘满或事务持久化不可保证时必须阻止新的生产事实提交。 | 磁盘满测试不继续盲目生产计数。 |
| REC-008 | P0 | Recovery 人工处置必须展示本地/PLC 两侧证据、序列、时间和关联日志，并记录操作者、原因、前后状态。 | 审计可完整复盘。 |
| REC-009 | P0 | `OperationalReady=false` 时 HMI 仍应在 `ServiceReady=true` 条件下可登录诊断。 | 拔 PLC 网络后仍可打开诊断页。 |
| REC-010 | P1 | 恢复完成后必须重新读取权威状态并重新计算 Ready，不以“用户点击恢复”直接置 Ready。 | Recovery E2E 测试。 |

## 31.5 HMI 故障时的生产策略

产品行为冻结为：

- Edge/Kiosk 崩溃 **不自动等同于生产停止**；
- Server Runtime、PLC、设备健康且当前自动流程不需要新的人工确认时，可继续按照已冻结状态机处理在途业务；
- 需要人工确认、换板、Recovery、重大报警确认等场景仍必须等待 HMI/人员；
- 如果客户安全/工艺要求“HMI 不可用即停止接受新任务”，可通过项目级策略配置，但该策略必须由 PLC/工艺评审确认，不能由浏览器进程意外退出自然决定。

# 32. 备份、恢复、升级与回滚

## 32.1 备份范围

至少包括：

- `dps.db` 一致性快照；
- 配置；
- Material / Recipe / Capability；
- PalletStation 与标定版本；
- 用户/角色/权限；
- 证书信任信息（私钥按安全策略处理，不默认明文导出）；
- 必要的生产运行事实；
- SchemaVersion / ReleaseId；
- 备份清单、哈希、时间、创建人/来源。

## 32.2 备份/恢复需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| BAK-001 | P0 | 备份必须使用 SQLite 一致性机制，不得在数据库活跃写入时直接复制单个主文件作为唯一方案。 | 备份恢复后 integrity/checkpoint 验证通过。 |
| BAK-002 | P0 | 支持手动备份、升级前自动备份和配置的周期备份。 | 三种场景均产生可验证备份记录。 |
| BAK-003 | P0 | 恢复必须在受控停机/Maintenance 下执行；恢复后必须进行 Schema、配置、身份和 PLC/设备对账。 | 有自动生产时恢复按钮被阻断。 |
| BAK-004 | P0 | 备份文件需包含 Manifest/Hash/SchemaVersion/ReleaseId。 | 篡改备份被拒绝或明确报警。 |
| BAK-005 | P1 | 支持导出脱敏支持包；不得包含密码、私钥和明文长期凭据。 | 支持包安全审查通过。 |

## 32.3 前后端同包升级

```mermaid
flowchart TB
  A[选择升级包] --> B[Verify Signature / Hash / ProductId]
  B --> C{前置条件满足?}
  C -->|否| X[拒绝升级 + 明确原因]
  C -->|是| D[进入 Maintenance / 停新任务]
  D --> E[处理在途任务]
  E --> F[Backup DB + Config]
  F --> G[Stop Server]
  G --> H[Install Immutable Release]
  H --> I[Schema Migration]
  I --> J[Start Server]
  J --> K[Health + ReleaseId + Migration Check]
  K -->|成功| L[启动/刷新 Kiosk\n重新对账]
  K -->|失败| R[Rollback Program + DB/Config]
  R --> J
```

## 32.4 升级需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| UPD-001 | P0 | 在线/离线升级包必须签名并验证哈希、ProductId、目标版本和兼容性。 | 错签、损坏、错误产品包被拒绝。 |
| UPD-002 | P0 | 升级前必须停止创建新自动事务，并按策略等待/处置在途任务。 | 有活动 RobotTask 时直接升级被阻断或进入受控 Drain。 |
| UPD-003 | P0 | 升级前自动创建数据库/配置备份；Schema Migration 失败必须回滚。 | 故意破坏 Migration 后自动恢复旧版本。 |
| UPD-004 | P0 | Server 与 Vue 必须同一 ReleaseId；升级后 Edge 必须加载新前端，不能继续使用旧缓存。 | 升级后前后端版本一致。 |
| UPD-005 | P0 | 首版不依赖 PWA Service Worker；`index.html` 应避免持久旧缓存，Hash 静态资产可长期缓存。 | 浏览器缓存回归测试。 |
| UPD-006 | P0 | 回滚必须同时考虑程序、数据库 Schema 和配置兼容，不允许只替换 EXE。 | 双向升级/回滚演练通过。 |
| UPD-007 | P0 | 升级、回滚、失败原因、包版本、签名、备份和健康结果必须审计。 | 审计记录完整。 |
| UPD-008 | P1 | 支持 U 盘离线升级；生产终端不要求访问互联网更新源。 | 断网状态完成升级与回滚。 |

# 33. 非功能需求

## 33.1 性能、实时性与资源

| ID | 类别 | P | 要求 | 验收 |
| --- | --- | --- | --- | --- |
| NFR-PERF-001 | 业务性能 | P0 | 每个工位在其所需输入齐全后，DPS 业务计算 + SQLite 短事务 + PLC 结果准备目标 P95 ≤ 200 ms；二维码工位到称重工位之间的物理输送时间不计入该软件处理指标，最终阈值以 HIL/FAT 签字为准。 | 分别测量 QrStation 与 ScaleStation 的 P50/P95/P99。 |
| NFR-PERF-002 | HMI | P0 | 2D 可见状态 100–250 ms 级更新；普通本地点击/切页反馈目标 ≤100 ms（不含机械执行）。 | 1366/1920 实机。 |
| NFR-PERF-003 | API | P0 | 本地只读查询在常用数据规模下 P95 不应阻塞 HMI；大历史查询必须分页。 | 10 万级历史数据压测。 |
| NFR-PERF-004 | Runtime | P0 | 单写者生产事务不得等待 OPC UA/TCP 网络 I/O；设备 I/O 必须通过异步 Worker/结果消息返回。 | 代码审查 + 故障注入。 |
| NFR-RES-001 | 资源 | P0 | 目标 N100/N95/8GB/SSD 或最终冻结硬件上，Server + Edge 长稳无持续内存、句柄、WebSocket、GPU 资源泄漏。 | 8/24/72 h 资源曲线。 |
| NFR-RES-002 | 队列 | P0 | 生产关键 Runtime 队列必须有界且不可静默丢关键消息；背压必须可报警。 | 压力注入触发 Degraded/报警。 |

## 33.2 可靠性与可恢复性

| ID | 类别 | P | 要求 | 验收 |
| --- | --- | --- | --- | --- |
| NFR-REL-001 | 幂等 | P0 | 重复 ReqSeq、ResultSeq、CommandId、done_seq 不产生重复分流、重复码放或重复计产。 | 100 次重复注入。 |
| NFR-REL-002 | 断线 | P0 | OPC UA/TCP/SignalR 断线重连不能使用旧数据冒充新数据。 | Stale/Freshness 测试。 |
| NFR-REL-003 | 崩溃 | P0 | Server 在 Tx A/外部发送/Accepted/Executing/Completed/Tx B/Ack 任意关键点崩溃后可明确恢复或进入 Recovery。 | 崩溃点矩阵。 |
| NFR-REL-004 | UI 隔离 | P0 | Edge 强杀/刷新不造成生产事实丢失。 | Web 专项故障测试。 |
| NFR-REL-005 | 数据 | P0 | SQLite 写失败、磁盘满、损坏嫌疑时不得继续产生无法可靠持久化的新生产事实。 | 磁盘/SQLite 故障注入。 |
| NFR-STAB-001 | 长稳 | P0 | 目标硬件完成 8/24/72 小时分阶段长稳；无崩溃、无任务丢失、无持续资源增长。 | 长稳报告。 |

## 33.3 安全、功能安全边界与数据保护

| ID | 类别 | P | 要求 | 验收 |
| --- | --- | --- | --- | --- |
| NFR-SEC-001 | 身份 | P0 | 无默认密码、无明文长期凭据、最小权限、完整审计。 | 安全验收。 |
| NFR-SEC-002 | Web | P0 | Loopback 默认、CSRF/CSP/XSS 防护、严格 Cookie、无 CDN。 | Web 安全测试。 |
| NFR-SEC-003 | 供应链 | P0 | .NET/NPM 依赖锁定、漏洞审计、SBOM/许可证清单进入发布证据。 | CI 发布证据。 |
| NFR-SAFE-001 | 安全边界 | P0 | Vue/ASP.NET Core/SignalR/SQLite/Edge 均不声明为功能安全组件；急停、安全门、光栅、安全停止等由安全系统实现。 | 安全责任矩阵签字。 |
| NFR-SAFE-002 | Fail Closed | P0 | 安全/设备关键状态 Bad/Unknown/Stale 时危险操作默认禁止。 | PLC/软件联合故障测试。 |

## 33.4 UX、兼容性、可维护性与可观测性

| ID | 类别 | P | 要求 | 验收 |
| --- | --- | --- | --- | --- |
| NFR-UX-001 | 屏幕 | P0 | 1366×768、1920×1080、Windows 100/125/150% 缩放可用，关键报警/按钮无遮挡。 | 目标机截图与操作员任务。 |
| NFR-UX-002 | 状态 | P0 | 颜色 + 图标 + 文字表达状态；禁用给原因；严重报警始终可见。 | 可用性评审。 |
| NFR-UX-003 | 触摸 | P0 | 主要操作支持触摸、软键盘、数字键盘；误触高风险动作必须有确认。 | 现场触摸测试。 |
| NFR-OBS-001 | 关联 | P0 | S1/S2/Pick/Robot/API/TCP/OPC UA/DB/升级均可通过 CorrelationId/BoxFlowId/ReqSeq/CommandId/done_seq 等关联。 | 支持包演练。 |
| NFR-OBS-002 | 质量 | P0 | 设备状态必须显示 Connection + Quality + Freshness，不能只显示“Connected”。 | 断线与旧值测试。 |
| NFR-MNT-001 | 配置 | P0 | 物料、配方、能力、设备、LogicalPoint/NodeId、协议、路由策略、服务工位、保留策略必须配置化/版本化。 | 配置替换测试。 |
| NFR-MNT-002 | 诊断 | P0 | 在 `OperationalReady=false` 时仍能通过 HMI 进入诊断、查看合同/数据库/设备状态。 | PLC 离线启动测试。 |
| NFR-COMP-001 | OS | P0 | 新部署以受支持的 Windows 11 x64 为主；工业长期维护场景优先评估 Windows 11 IoT Enterprise LTSC 2024；旧 Windows 10 仅在仍受支持的 LTSC/ESU 与客户风险接受下使用。 | 安装/兼容性矩阵。 |
| NFR-COMP-002 | 浏览器 | P0 | 生产 Edge 版本/更新策略应纳入目标机验证，浏览器更新不得破坏 Kiosk/HMI。 | 浏览器版本回归。 |
| NFR-DATA-001 | 数据 | P0 | 任务、物料、配方、托盘、追溯、审计具备版本、备份、迁移、恢复和保留策略。 | 恢复演练。 |

# 34. V2.7.0-RC3 原型到生产产品的重构范围

## 34.1 可继承的设计资产

V2.7.0-RC3 可作为以下**设计基线**：

- 页面与模块信息架构；
- 生产总览交互；
- S1/S2/码垛核心视觉关系；
- 1973×532 CAD 平面参考坐标模型；
- 2D/3D 共用布局锚点的思想；
- 配方编辑器交互；
- 工业主题、状态卡片、诊断页交互；
- 已经过评审的字段与业务术语。

这些资产是产品设计输入，不等于生产代码。

## 34.2 不得直接继承的原型实现

- 单文件全局 JavaScript 状态；
- 浏览器内存作为生产事实；
- `handleAction` 一类统一演示动作分发；
- 随机业务成功/失败；
- 动态 CDN Three.js；
- 演示 IP/Port/NodeId；
- 前端模拟 PLC/Robot 完成；
- 无认证或仅前端认证；
- LocalStorage 持有关键生产状态；
- 原型日志数组代替正式追溯/审计。

## 34.3 原型到生产映射

| RC3 原型概念 | 生产实现/产品要求 |
| --- | --- |
| Renderer Registry | Vue Router + 模块化页面 |
| 全局状态 | Server ReadModel + Pinia 只读投影 |
| `handleAction` | REST Command Endpoint |
| `queueCommand` | Runtime Command + Outbox |
| 内存用户 | Server 本地认证 + SQLite |
| 2D PlantLayout | Versioned `PlantLayoutDefinition` + SVG |
| Three.js 动态外链 | npm 锁定、本地打包、lazy chunk |
| 原型日志 | Structured Log + Trace/Audit |
| 演示状态推进 | Deterministic Simulation Adapter |
| 浏览器启动即“Ready” | ServiceReady / OperationalReady |
| 页面连接设备 | HostedService / Device Session Owner |

## 34.4 重构需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| MIG-UI-001 | P0 | 生产 Vue UI 可以继承 RC3 视觉与交互语义，但不得复制其全局内存状态模式作为 Runtime。 | 源码架构审查。 |
| MIG-UI-002 | P0 | 1973×532 只作为 HMI CAD 坐标；生产世界坐标/XYZR 必须独立。 | 坐标模型测试与工程评审。 |
| MIG-UI-003 | P0 | 2D 为 P0；3D 必须可完全关闭，加载失败不影响配方、报警、诊断和生产。 | 禁用 WebGL/删除 3D chunk 后 P0 功能仍可用。 |
| MIG-UI-004 | P0 | Simulation 必须确定性，可按场景控制拒绝、超时、BadQuality、乱序和断线。 | 相同 seed/scenario 得到相同结果。 |
| MIG-UI-005 | P0 | 生产模式不得加载 Simulator 作为现场设备替代。 | Release 配置/启动门禁。 |

# 35. 数据模型迁移要求

## 35.1 迁移原则

数据迁移继续遵循“**不猜语义、不覆盖历史、不把原型演示数据当生产事实**”。

| 当前/历史模型 | 目标模型 | 迁移原则 |
| --- | --- | --- |
| Product | Material | 人工确认 FinishedGoods / Packaging，不自动猜类型。 |
| Product.L/W/H | PackagingMaterial.L/W/H | 只有确认描述纸箱/包装几何才迁移。 |
| Product.Recipe | RecipeVersion 关系 | 只作为映射提示，不直接形成生产运行事实。 |
| Product.Weight / 旧单重 | RecipeVersion.NominalPackedUnitWeight 候选 | 只有确认语义为装箱后完整包装单元标称重量才迁移；不得自动写 TareWeight。 |
| Recipe.BoxL/W/H | PackagingMaterial + DimensionSnapshot | 旧字段只用于匹配/差异报告。 |
| Recipe Layers | LayerPattern + LayerRule | 逐层布局可迁移为 ExplicitByLayer；重复模式可人工归并为 A/B/C。 |
| PalletStation.Product | ProductionPallet.RecipeVersion | 固定工位不永久绑定产品/配方。 |
| 原型前端状态 | 不迁移 | 运行事实重新由 Server/DB/PLC 建立。 |

## 35.2 数据迁移功能需求

| ID | P | 需求 | 验收标准 |
| --- | --- | --- | --- |
| MIG-DATA-001 | P0 | 每次生产数据迁移必须记录 SourceSchemaVersion、TargetSchemaVersion、工具版本和时间。 | Migration Report 完整。 |
| MIG-DATA-002 | P0 | 正式迁移前必须支持 Dry Run、字段级差异报告和阻断项。 | Dry Run 不修改目标库。 |
| MIG-DATA-003 | P0 | 迁移前必须创建可恢复备份；失败自动回滚或保留原库。 | 注入失败后原库可恢复。 |
| MIG-DATA-004 | P0 | 无法确认物料类型、重量语义、Barcode 映射或 Recipe 归属的数据必须进入 `NeedsMapping`，禁止自动猜。 | 模糊样本不会自动进入 Published/Active。 |
| MIG-DATA-005 | P0 | Published 历史配方迁移后应保存尺寸/重量/规则快照与内容哈希。 | 历史追溯可复原。 |
| MIG-DATA-006 | P0 | 迁移后的 ProductionPallet/在途任务不得仅由旧 UI 状态恢复；必须与 PLC/现场事实对账。 | 带在途数据的迁移演练。 |
| MIG-DATA-007 | P1 | 导入工具应支持 JSON/CSV 业务数据模板并返回行级/字段级错误。 | 批量错误可定位。 |

# 36. 测试与验收策略

## 36.1 评审门禁

进入正式生产重构前，至少完成：

1. PRD v2.0.1 业务评审；
2. SAD v2.0.1 架构评审；
3. 关键 TBC 项责任人明确；
4. Material / Recipe / Pallet / S1 两工位身份交接 / S2 / Pick 语义确认；
5. Web HMI 技术路线冻结；
6. PLC/TCP ICD 模板建立；
7. 数据迁移策略批准。

## 36.2 软件与 Simulation 验收

至少覆盖：

- Material 两类物料建档、停用、反向引用；
- Capability Mechanical/Operational 两级范围；
- NormalizedHorizontalSides / AxisLocked；
- Capability 收窄后的 `NeedsRevalidation`；
- Recipe Draft→ReviewReady→Approved→Published；
- SinglePatternRepeat；
- OddEvenAlternating；
- CyclicSequence / ExplicitByLayer（P1）；
- 每层数量/总箱数/总高派生；
- NominalPackedUnitWeight 版本冻结；
- ProductionPallet 固定 RecipeVersion；
- S1 二维码工位到位→CAM-01→二维码回传 PLC；
- PLC 跨工位携带二维码→称重工位到位+二维码回传 DPS；
- S1 CONTINUE/NG、相机失败、二维码交接未知、身份不一致、称重失败、不稳定、BadQuality、QrReqSeq/ScaleReqSeq 重复与参数冲突；
- DPS 在两个 S1 工位之间重启/断线后的恢复与对账；
- S2 UPPER/LOWER/NoRoute/RouteAmbiguous/重复 ReqSeq；
- S2 不提前选托盘；
- Pick1→Robot1 / Pick2→Robot2；
- 最终托盘、Layer、BoxIndex、XYZR；
- Completed 仅推进一次；
- Outbox 重发；
- SignalR 断线/重连/Seq 缺口；
- Edge F5/强杀；
- Server 强杀；
- SQLite busy/磁盘满；
- 权限绕过；
- 备份恢复；
- 升级/错签/迁移失败/回滚；
- 前后端 ReleaseId 不一致；
- 2D/3D 降级；
- 8/24/72 小时长稳。

## 36.3 Web 专项故障矩阵

| 场景 | 预期 |
| --- | --- |
| Edge 强杀 | Server/设备会话继续；Kiosk 恢复后 Snapshot 重建。 |
| F5 刷新 | 不产生新 Command，不重置托盘/S1/S2。 |
| SignalR 断开 30 s | UI Stale；危险按钮按策略禁用；恢复后全量同步。 |
| Server 重启 | UI Offline；Server 启动对账后给出 ServiceReady/OperationalReady。 |
| 旧前端访问新 Server | ReleaseId/合同不兼容时阻断并刷新，不静默运行。 |
| 浏览器缓存损坏 | 清缓存后从 Server 获取完整静态资源和 Snapshot。 |
| 注入恶意 Barcode/RawPayload | 页面仅显示转义文本，不执行脚本。 |
| 直接构造未授权 POST | 后端 401/403/业务拒绝，不执行设备动作。 |

## 36.4 HIL / FAT

- PLC 全部 NodeId、数据类型、权限、质量码、时序和错误码；
- 二维码工位 QrReqSeq/QrResultSeq/交接 Ack、称重工位 ScaleReqSeq/S1 ResultSeq/Physical done_seq，以及 S2/Pick 的 ReqSeq/ResultSeq/done_seq；
- CAM-01/02、SCALE-01 真实 Trigger/Read、分帧、编码、超时、Stable/Quality，并验证 CAM-01 与 SCALE-01 的自动调用分别受对应 PLC 工位到位事件门控；
- Robot1/2 实际服务工位集合；
- PLC 完成反馈与 DPS Tx B；
- 断网、PLC 重启、设备重启、Server 强杀；
- Edge 强杀不影响 Runtime；
- 实际目标硬件 1366/1920、100/125/150%、触摸；
- 证书、Windows Service、Kiosk、ACL、防火墙；
- 升级/回滚；
- A～L 实物配方与码放；
- 72 小时长稳。

## 36.5 SAT

- 真实现场节拍；
- 真实包装/物料/Barcode；
- 真实 NG；
- 真实 Upper/Lower；
- 真实 Pick1/2 与 Robot1/2；
- 20+ PalletStation 与换板；
- 真实坐标、标定与机械可达性；
- 急停、安全门、光栅、安全停止由安全系统独立验收；
- UPS/突然断电与自动恢复；
- 操作员/工程师培训；
- 备份恢复与离线升级演练；
- 客户签署。

# 37. 包装规格 A～L 与当前码垛验收基线

以下数据继续作为当前确认的生产样本/验收输入，不构成配方引擎的白名单。配方引擎必须支持在当前 Active Capability Profile 内创建其他自定义包装物料与配方。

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

数据归属：

- L/W/H → `PackagingMaterial`；
- LayerCount → `RecipeVersion`；
- 每层数量 → `LayerPattern` 派生；
- TotalBoxes → LayerRule 展开派生；
- CalculatedStackHeight → 配方引擎派生；
- “单重” → `RecipeVersion.NominalPackedUnitWeight`，表示装入成品后的完整包装单元标称重量；
- `PackagingMaterial.TareWeight` 仅表示空包装自重，不能从该列自动迁移。

A～L 的实际层型、间隙、标签方向、支撑率、抓具覆盖和可达性仍需通过工程/实物试码验证。

# 38. 风险、依赖与待确认事项

## 38.1 现场 TBC

| ID | 待确认/风险 | 影响 | 责任方 |
| --- | --- | --- | --- |
| SITE-001 | S1 重量参考源、公差类型与数值 | WeightPolicy / NG | 工艺/客户 |
| SITE-002 | CAM-01/02、SCALE-01 品牌、IP/Port、DPS Client/Server 角色、协议 | TCP Adapter | 设备供应商 |
| SITE-003 | 二维码工位、称重工位、S2、Pick1/Pick2、Robot 的 OPC UA NodeId、类型、两阶段 ReqSeq/ResultSeq/Ack 时序、Barcode 字符串约束和错误码 | PLC ICD | PLC |
| SITE-004 | 一箱唯一 TrackingId / Barcode 唯一性 | BoxFlow 防串箱 | PLC/工艺 |
| SITE-005 | S2 双域同时可用时 UPPER/LOWER 优先级 | RoutingPolicy | 产品/工艺 |
| SITE-006 | Robot1/2 服务 PalletStation 集合、共享可达区 | 最终调度 | 机械/PLC |
| SITE-007 | 历史 `110×330×135 ～ 693×455×525` 的机械语义 | Capability Profile | 机械/工艺 |
| SITE-008 | 抓具尺寸、最大箱重、旋转限制、标签方向 | Recipe Validation | 机械/机器人 |
| SITE-009 | PalletType、有效区域、最大高度/载荷 | 配方/机械校验 | 工艺/机械 |
| SITE-010 | Barcode → FinishedMaterial/PackagingMaterial 正式映射 | Identity | 工艺/IT |
| SITE-011 | 下层输送与人工码垛区域最终关系 | Layout / 旁路 | 机械/工艺 |
| SITE-012 | 二维码工位响应、跨工位输送/交接、称重工位判定、S2/Pick 的分阶段节拍预算 | 性能门禁 | 设备/PLC/软件 |
| SITE-013 | Edge/Windows 目标版本、更新策略、企业策略 | HMI 稳定性 | 客户 IT/交付 |
| SITE-014 | Loopback HTTPS 证书发行/轮换方案 | Web 安全 | 客户 IT/交付 |
| SITE-015 | 日志、追溯、审计、原始帧的保留周期 | 容量/合规 | 客户/产品 |
| SITE-016 | HMI 不可用时是否允许继续新自动事务 | 生产策略 | 工艺/PLC/客户 |
| SITE-017 | PLC 在二维码工位接收 Barcode、跨工位携带、称重工位回传 Barcode 的具体数据结构、缓冲/队列策略和交接确认语义 | 防串箱 / Recovery / PLC ICD | PLC/软件 |

## 38.2 Web 技术路线新增风险

| 风险 | 后果 | 缓解 |
| --- | --- | --- |
| 浏览器更新导致兼容性变化 | Kiosk/HMI 异常 | 冻结目标版本策略、回归矩阵、浏览器更新纳入变更控制 |
| SignalR 短时断开 | UI 旧值 | Stale 明示、序列检测、全量重同步 |
| 前后端缓存版本不一致 | UI/API 合同漂移 | 同包 ReleaseId、无 PWA Service Worker、index no-cache |
| HMI 被误认为 Runtime | 浏览器崩溃导致错误设计 | Runtime/事实全部后端持有 |
| Web 服务意外暴露 LAN | 攻击面扩大 | Loopback 默认、端口扫描、防火墙、显式远程访问评审 |
| DOM/原始设备文本 XSS | 本地 HMI 被注入 | 默认转义、CSP、无 `unsafe-eval` |
| 3D/GPU 占用过高 | 低配机卡顿 | 2D P0、3D lazy、隐藏页停止渲染、可关闭 |
| npm 供应链 | 漏洞/许可 | lockfile、SBOM、漏洞/许可证审计、离线构建产物 |

# 39. 需求追踪矩阵

| 产品目标 | 需求族 | 关键设计/事实 | 主要验收 |
| --- | --- | --- | --- |
| Material 统一主数据 | MAT-* | Material / Revision | 建档、反向引用、迁移 |
| 包装能力配置 | CAP-* | Mechanical + Operational | 范围、版本、NeedsRevalidation |
| 通用配方 | RCP-* | RecipeVersion / LayerPattern / LayerRule | 发布、派生、A～L |
| 运行托盘 | PAL-* | ProductionPallet → RecipeVersion | 换板、冻结、恢复 |
| S1 两工位质量分流 | INS-* | InspectionTransaction + BoxFlow | 二维码工位→PLC交接→称重工位→CONTINUE/NG/物理反馈 |
| S2 物流分流 | RTE-* | RoutingTransaction | UPPER/LOWER/歧义/NoRoute |
| 最终码垛 | PLZ-* / ROB-* | PalletizingTask | 托盘、层、箱位、XYZR、done_seq |
| 单箱身份 | Barcode/BoxFlow 需求 | BoxFlowId/TrackingId + QrReqSeq/ScaleReqSeq | QR工位→PLC交接→Scale工位→S2→Pick 全链 |
| 设备通信 | OPC/TCP 需求 | LogicalPoint / DeviceProfile | 合同、质量、重连 |
| 2D/3D HMI | UI2D-* / HMI-* | SVG/Three.js ReadModel | 触摸、DPI、GPU降级 |
| Web Runtime 隔离 | TECH-* | Server Service + Edge | Edge 强杀/刷新 |
| 命令语义 | API-* / RTM-* / CMD-* | CommandId / ExpectedVersion | API绕过、重复、生命周期 |
| Web 安全 | SEC-* | Auth/Permission/Session/CSP | 安全测试 |
| 恢复 | REC-* | SQLite + PLC Authority | 强杀、断网、Ack故障 |
| 数据完整 | NFR-REL-* | Inbox/Outbox/TxA/TxB | 故障注入 |
| 运维 | BAK-* / UPD-* | Backup/Updater/ReleaseId | 恢复/升级/回滚 |
| 可交付性 | NFR-* / SITE-* | 证据化门禁 | CI/HIL/FAT/SAT |

# 40. 生产发布门禁与 Definition of Done

## 40.1 软件构建门禁

P0：

- .NET Restore/Build/Test/Publish 成功；
- Vue `npm ci`/TypeScript/Vite production build 成功；
- 前端 lint/test/e2e 达到项目冻结要求；
- Warning 必须为 0 或有批准记录；
- .NET/NPM 漏洞审计；
- SBOM 与许可证清单；
- 一方 EXE/DLL/升级包签名；
- OpenAPI/Contract 兼容检查；
- 数据库 Migration 测试；
- 发布物不包含开发 secret、私钥、源码映射敏感信息和 Simulator 默认启用配置。

## 40.2 功能门禁

- 所有 P0 Requirement 通过；
- 所有 `TODO_SITE_CONFIRMATION` 在生产配置中不得以演示默认值伪装“已确认”；
- S1/S2/Pick/Robot 完成序列合同通过；
- Material/Recipe/ProductionPallet 迁移通过；
- 权限/审计通过；
- 备份/恢复通过；
- 升级/回滚通过；
- Edge 强杀/Server 强杀通过；
- 断网/断电恢复通过；
- 72 h 长稳通过。

## 40.3 现场门禁

```mermaid
flowchart LR
  PRD[PRD v2.0 批准] --> SAD[SAD v2.0 批准]
  SAD --> ICD[OPC UA/TCP ICD 冻结]
  ICD --> SIM[Simulation / Contract Tests]
  SIM --> HIL[HIL]
  HIL --> FAT[FAT]
  FAT --> SAT[SAT]
  SAT --> GA[Production GA / Customer Sign-off]
```

任何一个阶段通过都不能替代后续阶段：源码完成不等于 Windows 实机通过；Simulation 不等于 PLC 合同通过；FAT 不等于现场安全/SAT 通过。

# 41. 实施阶段与版本计划

| Phase | 主要范围 | 退出条件 |
| --- | --- | --- |
| Phase 0 · Requirement Freeze | PRD v2.0.1、SAD v2.0.1、ADR、TBC 责任人 | 产品/架构评审批准 |
| Phase 1 · Platform Skeleton | Server Service、Auth、SQLite、Vue Shell、Kiosk、ReleaseId、Health | Edge/Server 分离与离线启动通过 |
| Phase 2 · Master Data & Recipe | Material、Capability、Recipe、2D Editor、Pallet | 领域/页面/迁移基础通过 |
| Phase 3 · Production Runtime | S1、S2、Pick、OPC UA、TCP、Single Writer、Inbox/Outbox | Simulation 合同全绿 |
| Phase 4 · Reliability & Security | Recovery、备份、升级、Web 安全、故障注入 | P0 可靠性/安全通过 |
| Phase 5 · HIL/FAT | 真实 PLC/设备、A～L、目标机、Kiosk、证书、长稳 | FAT 批准 |
| Phase 6 · SAT | 现场机械/坐标/安全/节拍/培训 | 客户 SAT 签署 |
| Phase 7 · Operations | 保留、备份演练、升级治理、支持包 | 运营 SLA 与版本治理建立 |

# 42. 评审签署建议

| 评审项 | 结论 |
| --- | --- |
| Material 统一模型：成品与包装均为 Material | □同意 □修改 |
| L/W/H 归 PackagingMaterial；NominalPackedUnitWeight 归 RecipeVersion | □同意 □修改 |
| RecipeVersion Published 不可变 | □同意 □修改 |
| ProductionPallet 绑定 Published RecipeVersion | □同意 □修改 |
| LayerPattern + LayerRule + 派生总数/总高 | □同意 □修改 |
| S1 仍只做 CONTINUE/NG，但由“二维码相机工位→PLC身份交接→称重工位”两个物理独立工位串联完成 | □同意 □修改 |
| S2 只做 UPPER/LOWER，不提前选最终托盘 | □同意 □修改 |
| UPPER→Pick1→Robot1；LOWER→Pick2→Robot2 | □同意 □修改 |
| 最终抓取点才计算 ProductionPallet/Layer/BoxIndex/XYZR | □同意 □修改 |
| PLC/Robot/Safety 是物理与安全权威 | □同意 □修改 |
| 主技术路线采用 .NET 10 ASP.NET Core + Vue 3 + Edge Kiosk | □同意 □修改 |
| DPS Server 是 Runtime；Vue 仅为 HMI | □同意 □修改 |
| Edge 崩溃不等于生产事实丢失 | □同意 □修改 |
| 首版默认 Loopback、无远程控制 | □同意 □修改 |
| SQLite WAL + 幂等序列 + Inbox/Outbox + 启动对账 | □同意 □修改 |
| 2D P0、3D 可选/可降级 | □同意 □修改 |
| Web 安全/权限/再认证/审计 | □同意 □修改 |
| 备份恢复、签名升级、失败回滚 | □同意 □修改 |
| 所有 SITE-TBC 由责任方签字冻结 | □同意 □待确认 |
| Production Candidate 重构启动 | □批准 □暂缓 |

# 43. 关键术语

| 术语 | 定义 |
| --- | --- |
| DPS Server | `.NET 10 / ASP.NET Core` 后台生产 Runtime 与本地 Web Host；不是单纯 API Server。 |
| Vue HMI | 运行在 Edge Kiosk 的工业操作界面，只展示/提交意图，不持有生产事实。 |
| ServiceReady | Server/DB/Auth/HMI 基础能力可用，可进入诊断。 |
| OperationalReady | 设备合同、状态质量、对账、运行门禁满足，可创建新自动生产事务。 |
| Material | 统一物料主数据。 |
| FinishedMaterial | 成品物料。 |
| PackagingMaterial | 包装/纸箱物料；L/W/H 唯一主数据源。 |
| TareWeight | 空包装自重，可选；不等于包装成品单元标称重量。 |
| NominalPackedUnitWeight | RecipeVersion 中的完整包装成品单元标称重量。 |
| PackagingCapabilityProfile | 机械绝对能力与运行允许能力的版本化配置。 |
| RecipeVersion | 不可变码垛配方发布版本。 |
| LayerPattern | 单层箱体布局。 |
| LayerRule | 第 N 层选择哪个 LayerPattern 的规则。 |
| StackPattern | LayerRule 展开后的整托层序列和箱位结果。 |
| PalletType | 托盘规格。 |
| PalletStation | 固定物理托盘工位。 |
| ProductionPallet | 某次实际托盘周期，固定绑定 RecipeVersion。 |
| BoxFlowId | DPS 内部贯穿二维码工位→称重工位→S2→Pick→Pallet 的单箱业务关联 ID。 |
| TrackingId | 如现场提供的可跨工位唯一身份。 |
| InspectionTransaction | S1 两工位单箱质量分流事务，覆盖二维码采集/PLC 身份交接/称重/NG 判定。 |
| RoutingTransaction | S2 单箱物流域分流事务。 |
| PalletizingTask | 最终抓取点至机器人完成的码垛任务。 |
| CommandId | 用户/系统控制命令的幂等 ID。 |
| ReqSeq / ResultSeq / done_seq | PLC 业务请求、结果和物理完成对账序列。 |
| Inbox | 防止重复输入消息造成重复业务效果的持久化幂等记录。 |
| Outbox | 业务事务提交后可靠发送 PLC/设备副作用的持久化队列。 |
| Unknown | 无法证明最终结果时的显式状态。 |
| ReconciliationRequired | 需要系统/人工依据权威事实进行对账。 |
| Recovery Authority | 受权限、原因、审计约束的人工恢复业务用例。 |
| LogicalPoint | 稳定业务语义点名，与现场 NodeId 解耦。 |
| DeviceProfile | TCP 外设的版本化连接/协议配置。 |
| CAD/HMI Coordinate | 2D/3D 展示坐标，不是机器人生产世界坐标。 |
| Production World Coordinate | 经机械/PLC/标定冻结的真实 XYZR 坐标体系。 |
| ReleaseId | Server 与 Vue 同包版本一致性标识。 |
| FAT / HIL / SAT | 工厂验收 / 硬件在环 / 现场验收。 |
| TBC / TODO_SITE_CONFIRMATION | 尚未由责任方签字确认，生产实现不得自行猜测的现场事实。 |

# 44. 参考基线与文档优先级

## 44.1 内部基线

本 PRD 的直接来源与设计输入：

1. `DPS_PRD_v2.0.0_ASPNETCore_Vue_生产级产品需求文档`（本次直接修改基线）；
2. `DPS_SAD_v2.0.0_ASPNETCore_Vue_生产级架构设计`（同步架构基线）；
3. `DPS_产品需求文档_PRD_v1.3.0_生产级评审稿` 与更早 v1.1 历史需求；
4. `DPS-SAD-v1.1`（历史 WPF 架构参考）；
5. `DPS V2.7.0-RC3` 原型；
6. 2026-08-10 已确认的 ASP.NET Core + Vue 技术路线决策；
7. 2026-08-13 最新现场确认：二维码相机工位与称重工位物理分离、两工位均由 PLC 到位事件触发、Barcode 由 PLC 跨工位携带。

## 44.2 文档冲突处理

- **业务需求冲突**：以本 PRD v2.0.1 的最新已批准条款为准。
- **架构实现冲突**：以与本 PRD 同版本基线的 SAD/ADR 为准，但架构不得削弱 P0 产品需求。
- **现场接口冲突**：以经责任方签署的 ICD/坐标表/机械能力表/安全设计为准；未签署前保持 TBC。
- **原型冲突**：原型仅为设计/交互输入，不覆盖已批准 PRD/SAD。
- **安全冲突**：PLC/安全 PLC/硬接线安全回路和经风险评估的安全设计拥有最终安全权威。

> **最终生产门禁：** 本 PRD 批准后仍不能直接宣称“生产已完成”。正式投产必须同时具备：批准的 PRD/SAD、冻结的 OPC UA/TCP ICD、目标 Windows 工控机 Build/Publish 证据、Simulation/Contract/HIL/FAT/SAT 证据、数据迁移与备份恢复证据、安全边界签署、升级/回滚演练和客户/项目负责人签署。

---

**End of Document**
