---
documentId: DPS-PRD
title: DPS 产品需求
version: 2.3.0
status: Active
canonical: true
documentType: product-overview
---

# DPS 产品需求

## 一页业务全景

```mermaid
flowchart LR
    物料[物料与包装能力] --> 配方[配方与托盘作业]
    配方 --> 检测[S1 读码与称重]
    检测 --> 分流[S2 分流]
    分流 --> 取料[机械手取料/取容器]
    取料 --> 放料[托盘码垛放料]
    放料 --> 追溯[追溯与恢复]
    操作员[操作员与工程人员] --> HMI[工业 HMI]
    HMI --> 运行时[生产 Runtime]
    运行时 --> 检测
    运行时 --> 分流
    运行时 --> 取料
    运行时 --> 放料
```

| 中文业务概念 | Code / API 映射 | 业务含义 |
|---|---|---|
| 容器流程 | `ContainerFlow` (`BoxFlow`) | 一只容器（当前为纸箱，抽象支持周转箱/料箱）从读码到码垛完成的唯一生命周期 |
| 容器编号 | `ContainerCode` / `Barcode` | 容器的物理唯一条码，穿透 S1、S2、取放料、PLC 校验与停机对账 |
| 托盘工位 | `PalletStation` | 托盘码放目标。现场 PLC 绑定 A101~A110、B101~B110，逻辑工位可按工区扩展 |
| 托盘周期 | `PalletCycle` | 一块物理托盘从开始到满托或清托的业务周期 |
| 取料任务 | `PickTask` | 抓取点到位后机械手取走容器的任务，ID 绑定 `PICK:{ContainerCode}` |
| 放料任务 | `PlaceTask` | 重新确认目标后将容器放入托盘工位的任务，ID 绑定 `PLACE:{ContainerCode}` |
| 机械手持物 | `HeldByRobot` | 取料完成、放料未完成的持物状态，对应 PLC 机械手当前箱号 |
| 控制命令 | `ControlCommand` | 经 Server 持久化、执行和审计的副作用意图 |
| 二维码载荷与在途标签 | `QrCodePayload` / `InFlightLabel` | CAM-01 自适应解析毛重净重、MES 富化、人工补录与 Manual 溢流旁路 |
| 结果未知 | `Unknown` | 已派发但不能证明远端最终结果的状态 |

产品事实由本文件定义全局规则，由[配方功能 PRD](features/recipe.md)细化配方能力。系统结构见[系统架构设计](../architecture/sad.md)，现场未知值见[待确认项登记](../../contracts/tbc-register.json)。

## 中文业务概念

| 中文名称 | 统一含义 | 禁止混用 |
|---|---|---|
| 物料 | 成品物料与包装物料的统一主数据 | 不再使用“产品”作为第二套实体 |
| 容器身份 | 当前业务流程中的容器/箱体身份（`ContainerCode = Barcode`） | 不按时间队列猜测身份 |
| 生产事实 | 已由 Server 事务提交的业务状态 | 不以 HMI、设备缓存或 HTTP `202` 代替 |
| 设备实况 | 带质量、新鲜度和连接 Epoch 的外部状态 | 不直接作为已完成业务事实 |
| 本地主控终端 | 工控一体机上的受信任 HMI | 不表示绕过权限或命令合同 |
| 受管远程终端 | 经登记策略允许访问的浏览器或平板 | 不得直连现场设备 |

同一概念的代码名称只在映射表中出现。跨文档冲突按 [AGENTS.md](../../AGENTS.md) 的事实源优先级处理。

## 用户与目标

| 用户 | 主要目标 | 产品保护 |
|---|---|---|
| 操作员 | 观察生产、处理报警、执行授权操作 | 禁用原因、确认、权限和状态门禁 |
| 班组与工艺人员 | 管理物料、配方、工位和托盘周期 | 版本化、审计和不可变历史 |
| 维护工程师 | 诊断设备、通信和运行状态 | 诊断不绕过生产与安全边界 |
| 系统管理员 | 管理身份、终端与发布配置 | 最近再认证、原因和完整审计 |
| 现场交付人员 | 冻结设备、节拍和机械参数 | 未确认值保持 `Unconfigured` |

## 端到端业务流程

```mermaid
sequenceDiagram
    participant PLC as PLC
    participant DPS as 生产 Runtime
    participant DEV as 相机/秤/机械手
    participant DB as 业务数据库
    participant HMI as 工业 HMI
    PLC->>DPS: 工位到位与身份请求
    DPS->>DEV: 版本化设备操作
    DEV-->>DPS: 结果、质量与时间
    DPS->>DB: 单一写入者事务提交
    DB-->>DPS: 已提交业务事实
    DPS-->>PLC: 接收与完成阶段结果
    DPS-->>HMI: Realtime Projection
```

1. 二维码工位由 PLC 到位请求触发，CAM-01 不能自行创建生产事务。
2. 称重工位必须使用 PLC 提供的当前 Barcode 恢复容器身份，再读取 SCALE-01。
3. S2 识别结果只决定固定上层或下层服务域（对应 A区 / B区 机械手），不提前决定最终托盘和坐标。
4. 抓取点到位后 DPS 下发取料命令（含取料位 XYZR 坐标与吸盘数）；抓取完成后容器进入“机械手持物（HeldByRobot）”，PLC 状态变量同步记录该容器号。
5. 放料前基于最新托盘占用重新确认目标，由 DPS 计算预放位 XYZR、目标位 XYZR 坐标与吸盘数；放料完成只有在业务事务提交后才推进托盘计数。
6. HMI 只消费 Query、Command 和 Realtime Projection，不持有生产事实。

详细状态、握手和恢复见[核心业务流程](../architecture/core-business.md)；设备时序见[设备通信架构](../architecture/device-communication.md)。

## 能力域索引

| 能力域 | 产品责任 | 详细事实源 | Requirement 家族 |
|---|---|---|---|
| 物料与包装能力 | 主数据、尺寸能力、生产资格 | 本文件验收目录 | `MAT-*`、`CAP-*` |
| 配方 | 层型、顺序、坐标、发布和生产快照 | [配方功能 PRD](features/recipe.md) | `RCP-*` |
| 生产管理 | 调度、工位登记、托盘周期和完工记录 | [生产管理](features/production-management.md) | `PAL-*` |
| S1 检测 | 读码、称重、NG 与身份交接 | [核心业务流程](../architecture/core-business.md) | `INS-*` |
| S2 分流 | 身份恢复和固定服务域 | [核心业务流程](../architecture/core-business.md) | `RTE-*` |
| 取箱与放箱 | 两阶段任务、重规划和计数提交点 | [核心业务流程](../architecture/core-business.md) | `PLZ-*`、`ROB-*`、`BOX-*` |
| 工业 HMI | 2D/3D、终端控制、命令反馈 | [系统架构设计](../architecture/sad.md) | `HMI-*`、`MTHMI-*`、`UI2D-*`、`UI3D-*` |
| 安全与交付 | 身份、安全、备份、升级和非功能门禁 | [系统架构设计](../architecture/sad.md) | `SEC-*`、`BAK-*`、`UPD-*`、`NFR-*` |
| 系统参数与配置 | 在线参数管理、部署配置只读投影与安全参数热消费 | 本文件验收目录 | `CFG-*` |
| 数据迁移 | 历史业务数据与视觉资产迁移 | [Traceability](../../contracts/traceability.json) | `MIG-DATA-*`、`MIG-UI-*` |

## 跨域业务规则

| 规则 | 必须保持的结论 |
|---|---|
| 单一事实所有者 | `backend` Runtime 与持久化层拥有生产事实；前端 Projection 可重建 |
| 容器身份 | `ContainerFlowId = ContainerCode = Barcode`；身份冲突或缺失时 fail-closed；现场映射为“箱号” |
| 命令完成 | HTTP `202`、设备 Write 成功和 PLC 接收确认都不等于机械完成 |
| 任务绑定 | `PickTask` 与 `PlaceTask` 业务主键强绑定 `ContainerCode`，面向 PLC 握手不引入额外 Task Seq，以容器号作为 Correlation ID |
| 空间坐标与吸盘决策 | DPS 配方与几何运动规划器负责计算取料位、预放位、目标位 3 组 XYZR 空间坐标与 1~3 吸盘组合下发；PLC 仅负责防呆校验与执行运动 |
| 托盘目标与基线同步 | 对 PLC 使用 `PalletStationId`（A101~A110, B101~B110）；DPS 向 PLC 维护并同步 20 工位基线数组（总层/行/列与当前层/行/列） |
| 垛位离线安全 | 支持工位“申请离线 ➔ 允许离线 ➔ 换托确认 ➔ 恢复在线”安全流程，离线状态下 PLC 拒绝放料（错误码 200） |
| 上位机心跳看门狗 | DPS 维持 1Hz `上位机在线状态` 心跳写入，供 PLC 看门狗监控；心跳中断触发 PLC 安全停止 |
| 任务拆分 | `PickTask` 与 `PlaceTask` 分别握手、审计和恢复 |
| 最终规划 | 放箱前基于当前托盘状态重新规划，旧状态版本不能继续使用 |
| 生产推进 | 只有数据库提交完成才能推进容器和托盘计数 |
| 安全边界 | 急停、安全门和安全停止属于安全 PLC/回路，不由 Web 软件实现 |
| 现场事实 | 未确认参数只允许 `TODO_SITE_CONFIRMATION`、`Unknown` 或 `Unconfigured` |
| 远程控制 | 所有终端使用同一 Server 权限、命令和审计管道，不存在设备旁路 |

## 异常与恢复

```mermaid
stateDiagram-v2
    [*] --> 未派发
    未派发 --> 已派发: 设备或 PLC 已接收
    已派发 --> 已完成: 有最终证据
    已派发 --> 已拒绝: 明确拒绝
    已派发 --> 已失败: 明确远端失败
    已派发 --> 结果未知: 超时/断线/进程终止
    结果未知 --> 恢复对账
    恢复对账 --> 已完成: 证据证明成功
    恢复对账 --> 已失败: 证据证明失败
```

| 异常 | 产品行为 |
|---|---|
| Barcode 缺失、重复或错配 | 阻断自动推进，进入身份异常或恢复 |
| 质量为 Bad、Stale 或 Unknown | 不把设备值用于危险操作或完成判定 |
| PLC/设备响应丢失 | 已派发操作进入结果未知，不盲目重试 |
| Server 重启 | 重新 Bootstrap、恢复持久化状态并与 PLC/设备对账 |
| SignalR 断线或序列缺口 | HMI 离开 Live，重新 Bootstrap/Snapshot |
| 托盘状态在取箱期间变化 | 废弃旧放箱计划并重新选择或进入恢复 |
| 数据库不可写 | 停止产生新的生产事实，保持诊断可用 |
| 现场参数缺失 | 工程验证可继续，Production Release 返回 `BLOCKED_TBC` |

## 验收标准

以下目录保留原 Requirement ID 与可测试语义。实现关系由 [Traceability](../../contracts/traceability.json) 管理，现场参数由 [TBC Register](../../contracts/tbc-register.json) 管理。

### BAK 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `BAK-001` | BAK | P0 | 备份必须使用 SQLite 一致性机制，不得在数据库活跃写入时直接复制单个主文件作为唯一方案。 | 备份恢复后 integrity/checkpoint 验证通过。 |
| `BAK-002` | BAK | P0 | 支持手动备份、升级前自动备份和配置的周期备份。 | 三种场景均产生可验证备份记录。 |
| `BAK-003` | BAK | P0 | 恢复必须在受控停机/Maintenance 下执行；恢复后必须进行 Schema、配置、身份和 PLC/设备对账。 | 有自动生产时恢复按钮被阻断。 |
| `BAK-004` | BAK | P0 | 备份文件需包含 Manifest/Hash/SchemaVersion/ReleaseId。 | 篡改备份被拒绝或明确报警。 |
| `BAK-005` | BAK | P1 | 支持导出脱敏支持包；不得包含密码、私钥和明文长期凭据。 | 支持包安全审查通过。 |

### BAT 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|

### BOX 能力验收（容器与箱体生命周期）

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `BOX-001` | BOX | P0 | 业务单箱/容器主键语义为 `ContainerCode`（物理条码 Barcode，对 PLC 映射为“箱号”）。 | API/Domain/Trace/PLC 统一以此为准，不再产生第二套业务主键。 |
| `BOX-002` | BOX | P0 | 每个活动 ContainerFlow 具有可证明的物理来源、状态和成品绑定结果。 | 全链路可追溯。 |
| `BOX-003` | BOX | P0 | 跨工位 Barcode/ContainerCode 不一致时禁止自动继续。 | 进入 IdentityMismatch/Recovery。 |
| `BOX-004` | BOX | P0 | S2 与抓取点均通过 ContainerCode 恢复当前容器业务上下文。 | 不按时间猜测。 |
| `BOX-005` | BOX | P0 | 历史 Barcode 如允许重复，数据库不得简单依赖 Barcode 的永久全局唯一索引。 | 历史可保留且活动唯一规则仍成立。 |

### CAP 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `CAP-001` | CAP | P0 | 纸箱/包装物料最小与最大尺寸必须可配置，不得硬编码。 | 修改配置无需重新编译。 |
| `CAP-002` | CAP | P0 | 系统必须区分机械绝对能力与运行允许能力；运行范围不得超出机械范围。 | 超界保存/激活被阻断。 |
| `CAP-003` | CAP | P0 | 尺寸能力必须支持 NormalizedHorizontalSides 与 AxisLocked 策略。 | A～L 校验可按配置得到可解释结果。 |
| `CAP-004` | CAP | P0 | 能力配置采用 Draft → Active → Superseded 生命周期；Active 版本不可原地修改。 | 每次调整形成新版本和差异。 |
| `CAP-005` | CAP | P0 | 激活能力配置前必须处于手动模式、无正在执行的自动命令，并通过权限、二次确认和审计。 | 自动模式下无法激活。 |
| `CAP-006` | CAP | P0 | 新能力版本激活后，现有 Published Recipe 必须重新评估并标记 Valid / NeedsRevalidation。 | 不静默修改配方内容。 |
| `CAP-007` | CAP | P0 | 未通过当前能力复核的配方不得用于创建新的 PalletCycle。 | 新托盘周期绑定被阻断并显示原因。 |
| `CAP-008` | CAP | P1 | 能力配置可扩展包装成品单元重量范围、最大码垛高度、允许旋转、最小间隙等字段。 | Schema 可版本化扩展。 |

### HMI 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `HMI-001` | HMI | P0 | 工控一体机必须提供 Edge Kiosk 本地主控体验；同时允许已登记授权的 ManagedRemote 平板/浏览器通过受控 HTTPS 访问同一 HMI。 | Kiosk 开机自动进入 DPS；受管平板可在权限和终端策略允许时访问，二者使用同一前端与 Server 合同。 |
| `HMI-002` | HMI | P0 | 页面不得直接连接 PLC/TCP/SQLite；只能访问同源 DPS API/SignalR。 | 源码审查与网络抓包通过。 |
| `HMI-003` | HMI | P0 | 页面切换、刷新和路由跳转不得影响设备后台连接。 | 在 CAM/SCALE 连续会话中切换所有主要页面，连接不断开。 |
| `HMI-004` | HMI | P0 | 实时状态默认由 SignalR 推送；禁止以 100 ms `setInterval` 轮询全系统。 | 前端性能审查；无全局高频 API 轮询。 |
| `HMI-005` | HMI | P0 | 浏览器刷新后必须通过 Bootstrap + Snapshot 恢复当前用户允许看到的运行状态。 | F5/强刷后 5 秒内恢复到正确状态或明确 Offline。 |
| `HMI-006` | HMI | P0 | 生产总览、报警、托盘工位、S1/S2、Pick/Robot 的关键状态必须使用颜色 + 图标 + 文字三重表达。 | 色盲/灰阶审查仍可判断关键状态。 |
| `HMI-007` | HMI | P0 | 所有禁用按钮必须显示 `disabledReason` 或等价原因，不允许仅灰掉。 | 操作员测试可解释不可用原因。 |
| `HMI-008` | HMI | P0 | 危险动作必须显示影响对象、当前状态、预计动作、风险提示，并二次确认；高风险动作要求再认证与原因。 | 权限/交互测试通过。 |
| `HMI-009` | HMI | P0 | 1366×768、1920×1080、Windows 100/125/150% 缩放下关键操作无遮挡、无横向整体缩放导致的不可读。 | 实机截图与触摸验收。 |
| `HMI-010` | HMI | P0 | 触摸主要操作目标建议不小于约 44–48 CSS px；数字参数提供工业数字键盘/软键盘。 | 目标触摸屏完成操作员任务。 |
| `HMI-011` | HMI | P0 | 报警/追溯/审计/日志等大表格必须后端分页，并支持前端虚拟滚动或等价机制。 | 10 万级历史数据测试不导致页面长时间冻结。 |
| `HMI-012` | HMI | P0 | 前端输入校验只用于即时反馈；所有业务规则、权限与发布校验必须在 Server 再执行。 | 绕过 UI 直接调用 API 时仍被正确拒绝。 |
| `HMI-013` | HMI | P1 | 支持中文/英文切换；业务代码、错误码与内部字段不因 UI 语言变化。 | 同一追溯记录中英文显示一致。 |
| `HMI-014` | HMI | P1 | 支持浅色/深色工业主题，但报警严重度、状态含义在主题间必须一致。 | 主题切换不改变语义。 |
| `HMI-015` | HMI | P0 | HMI 必须明确显示 SignalR Stale/Offline，而不是继续显示“在线”。 | 强制断开 SignalR Transport/网络后状态明显变化。 |
| `HMI-016` | HMI | P0 | 浏览器本地存储只允许保存非事实偏好，如主题和列表列宽；不得保存长期凭据、生产计数或配方发布事实。 | LocalStorage/IndexedDB 审计通过。 |
| `HMI-017` | HMI | P0 | HMI 必须响应 PLC 驱动的模态报警弹窗；当 PLC 置位对应工区报警弹窗时，HMI 必须弹出模态提示，并在操作员确认后向 PLC 发送对应【是】/【否】按钮确认脉冲。 | 仿真注入 PLC 报警弹窗，HMI 弹出并正确回写按钮脉冲。 |

### INS 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `INS-001` | INS | P0 | PLC 通过输送线工位到位信号（`Station3011.ScanRequest`）上升沿通知到位，DPS 执行四步握手与自愈复位，幂等创建/推进 BoxFlow。 | 同一未结束周期的重复通知、重订阅和重启重放只触发一次。本轮读码失败按 NG 回写。新的有效周期允许按既有准入规则重扫在途箱并重置进度。 |
| `INS-002` | INS | P0 | DPS 只在二维码到位请求有效时触发 CAM-01。 | 相机后台数据不自行开启生产事务。 |
| `INS-003` | INS | P0 | 成功 Barcode 必须形成 `BoxFlowId=Barcode` 并持久化，再通过 OPC UA 写入 `Station3011.Barcode` 并置位 `ScanDone`（失败置位 `ScanFailed`）返回 PLC。 | Server 重启后不需要重复读码才能恢复身份。 |
| `INS-004` | INS | P0 | PLC 在称重工位通过称重请求信号（`Station3012.ScaleRequest`）上升沿通知到位。DPS 核对当前箱体身份后触发 SCALE-01。同一条码在 3012 完成上一轮后，收到新上升沿时重新采集、判定并回写 PLC。 | 一次持续高电平只处理一次，复称期间迟到的上轮重量不参与本轮判定。身份不一致、标签作废或已进入下游作业时按既有规则拒绝称重。 |
| `INS-005` | INS | P0 | SCALE-01 的实际重量必须满足新鲜度、Stable、Quality 要求。 | Bad/Stale/Unstable 不可被当作有效重量。 |
| `INS-006` | INS | P0 | DPS 输出 CONTINUE/NG 及原因，先写回毛重/净重与良品标识（`QualityFlag`），再置位 `Station3012.ScaleDone` 完成标志返回 PLC。 | Write 成功不记物理完成；3012 称重请求下降沿触发 DPS 撤销称重完成标志，并将不良品标识、毛重和净重清零。 |
| `INS-007` | INS | P0 | 常规运行时，输送线 3012 判定称重不合格后，DPS 同步保存称重结果与标签「异常剔除」，再向 PLC 回写不良品标识 `2`。开启「3012 称重调试放行」时，标签保留不合格结论和偏差，箱子继续进入 S2 分流。使用独立完成证据的握手按其回执提交业务完成事实。 | 有效不合格的标签在常规运行时当站结案；调试放行时仍可由 S2 读取。新的有效到位上升沿按该轮读数更新称重结果。重复完成反馈不重复提交。 |
| `INS-008` | INS | P0 | 读码失败、称重超时、解析失败与条码不匹配均记录真实结果。「3012 称重调试放行」默认关闭，开启后，3012 对重量超差、称重无法判定或条码不匹配的箱子回写不良品标识 `1` 并置位称重完成。 | 称重无法判定或身份无法匹配的箱子仍进入后段，S2 无法匹配可分流标签时按既有规则送往人工码垛区。 |
| `INS-009` | INS | P0 | NG 业务结果与设备故障报警分离。 | 重量不合格不等于通讯故障。 |
| `INS-010` | INS | P0 | 重量基准必须能唯一解析；歧义时不得猜测。 | 返回明确业务错误。 |
| `INS-011` | INS | P1 | HMI 显示上游条码、称重工位 PLC 条码及称重结果。详情展示实测重量、判定基准、偏差和原因，规则版本随判定记录保留。 | 3012 的不合格判定保存后，条码标签列表同时显示「称重不合格」与「异常剔除」，S1 检测页同步刷新。 |
| `INS-012` | INS | P0 | 二维码工位完成后 Server 重启，恢复时不得再次触发 CAM-01；应恢复为等待称重到位。 | 故障注入通过。 |
| `INS-013` | INS | P0 | Barcode 在同一活动生产窗口出现重复且无法证明是同一物理箱时必须阻断并进入异常处理。 | 不创建并行同身份活动流程。 |

### MAT 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `MAT-001` | MAT | P0 | 系统必须以 Material 为统一主数据实体，至少支持“成品物料、包装物料”两种业务类型。 | 同一页面可创建两种类型并按类型筛选。 |
| `MAT-002` | MAT | P0 | MaterialCode 必须唯一、不可为空；已被配方/生产引用的物料不得物理删除。 | 重复编码被拒绝；引用物料仅允许停用。 |
| `MAT-003` | MAT | P0 | 包装物料必须支持 Length、Width、Height、单位、状态和备注；这些字段描述纸箱物料自身几何规格。 | 正数、单位、精度和范围校验生效。 |
| `MAT-004` | MAT | P0 | 成品物料与包装物料均可维护 Barcode/GTIN 或识别映射信息，但不得默认 Barcode=MaterialCode。 | 未配置映射时系统不进行字符串猜测。 |
| `MAT-005` | MAT | P0 | 包装物料尺寸必须由 Material 主数据维护，配方不得创建第二套可编辑长宽高。 | 配方页面尺寸字段为只读引用。 |
| `MAT-006` | MAT | P0 | 包装物料启用“可用于码垛”前必须通过当前有效 Packaging Capability Profile。 | 超出运行允许范围时不能被新配方发布使用。 |
| `MAT-007` | MAT | P1 | 物料支持 CSV/JSON 导入导出、模板校验和批量停启用。 | 导入错误返回行级/字段级原因。 |
| `MAT-008` | MAT | P1 | 物料详情显示反向引用：被哪些配方版本、托盘周期和追溯记录使用。 | 引用关系可查询且历史不可丢失。 |
| `MAT-009` | MAT | P1 | 如现场需要记录空包装物料自重，可维护可选 TareWeight；该值与 A～L 表“单重”语义严格区分。 | UI/导出明确标注“空包装自重”，不会被默认用于 S1 包装成品重量判定。 |
| `MAT-010` | MAT | P0 | 系统不得把 A～L 表中的“单重”自动迁移为 PackagingMaterial 自重。 | 旧数据迁移必须先确认语义，未确认时保持待映射。 |

### BOM 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `BOM-001` | BOM | P0 | 系统采用标准“头-体（Header-Detail）”装箱 BOM 模型：`MaterialBomHeader` 以包装物料为主体，每个包装物料全厂最多建立 1 个 BOM 头，物理尺寸与空箱皮重以 `materials` 为唯一事实源；BOM 与码垛配方解耦，不绑定或展示配方。 | 同一包装物料重复建头被拒绝；列表和详情直接展示尺寸与皮重。 |
| `BOM-002` | BOM | P0 | `MaterialBomItem` 维护适用该包装物料的成品物料及各自的装箱数量、单箱标称毛重与净重；同一款成品物料全厂仅允许在 1 条启用状态（`is_enabled=1`）的 BOM 明细中出现，确保 S1 扫码唯一锁定纸箱与标称重量；停用历史明细保留追溯。 | 跨 BOM 冲突时支持显式拒斥或一键迁移改箱，数据库中存在启用态部分唯一索引保护。 |
| `BOM-003` | BOM | P0 | 系统权限目录独立提供 `Bom.Read` 与 `Bom.Edit` 原子权限，并对头部与明细全面支持单条与批量操作（支持软停用与物理删除，且存在启用明细时禁止直接物理删除 BOM 头）。 | 仅持 `Bom.Read` 无法写操作；存在启用明细时物理删头被拒绝。 |
| `BOM-004` | BOM | P1 | BOM 管理支持标准扁平化 Excel 模板一键导入，按包装物料编码自动聚合成头并批量 Upsert 明细；引用 `Inactive` 停用物料时允许以停用态保存并禁止启用。 | 导入预览正确拦截文件内冲突成品；停用物料导入后自动降级为停用状态。 |
| `BOM-005` | BOM | P0 | 产线 S1 扫码与称重联动支持按 `FinishedMaterialCode` 反查有效 BOM 获取包装物料与装箱参数，再独立按包装物料检索已发布码垛配方；重量校验遵循 `Label.GrossWeightKg > BOM.NominalGrossWeightKg > Recipe.NominalPackedUnitWeightKg`，缺 BOM/配方时维持非阻断 Manual 旁路。 | 产线端到端与运行时测试覆盖标签权重回落及缺 BOM/配方旁路分流。 |

### MIG-DATA 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `MIG-DATA-001` | MIG-DATA | P0 | 每次生产数据迁移必须记录 SourceSchemaVersion、TargetSchemaVersion、工具版本和时间。 | Migration Report 完整。 |
| `MIG-DATA-002` | MIG-DATA | P0 | 正式迁移前必须支持 Dry Run、字段级差异报告和阻断项。 | Dry Run 不修改目标库。 |
| `MIG-DATA-003` | MIG-DATA | P0 | 迁移前必须创建可恢复备份；失败自动回滚或保留原库。 | 注入失败后原库可恢复。 |
| `MIG-DATA-004` | MIG-DATA | P0 | 无法确认物料类型、重量语义、Barcode 映射或 Recipe 归属的数据必须进入 `NeedsMapping`，禁止自动猜。 | 模糊样本不会自动进入 Published/Active。 |
| `MIG-DATA-005` | MIG-DATA | P0 | Published 历史配方迁移后应保存尺寸/重量/规则快照与内容哈希。 | 历史追溯可复原。 |
| `MIG-DATA-006` | MIG-DATA | P0 | 迁移后的 PalletCycle/在途任务不得仅由旧 UI 状态恢复；必须与 PLC/现场事实对账。 | 带在途数据的迁移演练。 |
| `MIG-DATA-007` | MIG-DATA | P1 | 导入工具应支持 JSON/CSV 业务数据模板并返回行级/字段级错误。 | 批量错误可定位。 |

### MIG-UI 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `MIG-UI-001` | MIG-UI | P0 | 生产 Vue UI 可以继承 RC3 视觉与交互语义，但不得复制其全局内存状态模式作为 Runtime。 | 源码架构审查。 |
| `MIG-UI-002` | MIG-UI | P0 | 1973×532 只作为 HMI CAD 坐标；生产世界坐标/XYZR 必须独立。 | 坐标模型测试与工程评审。 |
| `MIG-UI-003` | MIG-UI | P0 | 2D 为 P0；3D 必须可完全关闭，加载失败不影响配方、报警、诊断和生产。 | 禁用 WebGL/删除 3D chunk 后 P0 功能仍可用。 |
| `MIG-UI-004` | MIG-UI | P0 | Simulation 必须确定性，可按场景控制拒绝、超时、BadQuality、乱序和断线。 | 相同 seed/scenario 得到相同结果。 |
| `MIG-UI-005` | MIG-UI | P0 | 生产模式不得加载 Simulator 作为现场设备替代。 | Release 配置/启动门禁。 |

### MTHMI 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `MTHMI-001` | MTHMI | P0 | Kiosk、平板和授权浏览器必须使用同一 DPS.Server、同一 REST/SignalR 合同和同一命令管道。 | 不存在 Remote-only 或 Kiosk-only 设备控制旁路。 |
| `MTHMI-002` | MTHMI | P0 | 业务实时通道统一为 SignalR；不额外暴露业务 Raw WebSocket API。 | 接口清单和源码审查通过。 |
| `MTHMI-003` | MTHMI | P0 | Remote HMI 必须经过 Terminal Registration/Trust Gate；未登记终端不得执行设备控制。 | 未登记浏览器控制请求 403/明确拒绝。 |
| `MTHMI-004` | MTHMI | P0 | 同一目标设备的持续人工控制采用排他 ControlLease。 | 双终端同时申请只允许一个 Owner。 |
| `MTHMI-005` | MTHMI | P0 | Lease 心跳超时、SignalR 断开、会话撤销、终端失效时执行 DisconnectPolicy。 | Wi-Fi 断开/浏览器强杀测试通过。 |
| `MTHMI-006` | MTHMI | P0 | 一次性命令在 Client 断开后由 Server 继续跟踪，不自动取消。 | 命令下发后断网仍得到最终或 Unknown 状态。 |
| `MTHMI-007` | MTHMI | P0 | LocalSupervisory + SuperAdministrator 可 Revoke/ForceTakeover/DisableRemoteControl。 | 权限矩阵和端到端测试通过。 |
| `MTHMI-008` | MTHMI | P0 | Remote SuperAdministrator 不能执行 LocalSupervisory 专属接管操作。 | 从平板以同账号调用被后端拒绝。 |
| `MTHMI-009` | MTHMI | P0 | ForceTakeover 必须阻断原 Owner 新命令，并在持续动作安全收敛后才授予新 Lease。 | 在 Jog 中执行接管不会出现两个控制者同时有效。 |
| `MTHMI-010` | MTHMI | P0 | 所有控制、撤权、接管、远程控制开关、终端信任变化必须进入 Audit Trail。 | 可按 User/Terminal/Device/CommandId 还原事件链。 |
| `MTHMI-011` | MTHMI | P0 | HMI 必须显示当前 ControlOwner、来源终端、Lease 状态和远程控制 Enabled/Disabled。 | 三终端同时查看状态一致。 |
| `MTHMI-012` | MTHMI | P1 | 支持按设备/设备组配置 RemoteControlPolicy，例如只读、允许一次性命令、允许持续控制。 | 配置切换后权限实时生效并审计。 |

### NFR-COMP 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-COMP-001` | OS | P0 | 新部署以受支持的 Windows 11 x64 为主；工业长期维护场景优先评估 Windows 11 IoT Enterprise LTSC 2024；旧 Windows 10 仅在仍受支持的 LTSC/ESU 与客户风险接受下使用。 | 安装/兼容性矩阵。 |
| `NFR-COMP-002` | 浏览器 | P0 | 生产 Edge 版本/更新策略应纳入目标机验证，浏览器更新不得破坏 Kiosk/HMI。 | 浏览器版本回归。 |

### NFR-DATA 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-DATA-001` | 数据 | P0 | 任务、物料、配方、托盘、追溯、审计具备版本、备份、迁移、恢复和保留策略。 | 恢复演练。 |

### NFR-MNT 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-MNT-001` | 配置 | P0 | 物料、配方、能力、设备、LogicalPoint/NodeId、协议、路由策略、服务工位、保留策略必须配置化/版本化。 | 配置替换测试。 |
| `NFR-MNT-002` | 诊断 | P0 | 在 `OperationalReady=false` 时仍能通过 HMI 进入诊断、查看合同/数据库/设备状态。 | PLC 离线启动测试。 |

### NFR-OBS 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-OBS-001` | 关联 | P0 | S1/S2/Pick/Robot/API/TCP/OPC UA/DB/升级均可通过 CorrelationId/BoxFlowId/CommandId/done_seq 等关联。 | 支持包演练。 |
| `NFR-OBS-002` | 质量 | P0 | 设备状态必须显示 Connection + Quality + Freshness，不能只显示“Connected”。 | 断线与旧值测试。 |

### NFR-PERF 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-PERF-001` | 业务性能 | P0 | 每个工位在其所需输入齐全后，DPS 业务计算 + SQLite 短事务 + PLC 结果准备目标 P95 ≤ 200 ms；二维码工位到称重工位之间的物理输送时间不计入该软件处理指标，最终阈值以 HIL/FAT 签字为准。 | 分别测量 QrStation 与 ScaleStation 的 P50/P95/P99。 |
| `NFR-PERF-002` | HMI | P0 | 2D 可见状态 100–250 ms 级更新；普通本地点击/切页反馈目标 ≤100 ms（不含机械执行）。 | 1366/1920 实机。 |
| `NFR-PERF-003` | API | P0 | 本地只读查询在常用数据规模下 P95 不应阻塞 HMI；大历史查询必须分页。 | 10 万级历史数据压测。 |
| `NFR-PERF-004` | Runtime | P0 | 单写者生产事务不得等待 OPC UA/TCP 网络 I/O；设备 I/O 必须通过异步 Worker/结果消息返回。 | 代码审查 + 故障注入。 |

### NFR-RC 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-RC-001` | 一致性 | P0 | 多终端看到的 ControlOwner/Lease/RemoteControlPolicy 必须来自 Server 同一版本化投影。 | 三终端并发状态一致性测试。 |
| `NFR-RC-002` | 延迟 | P0 | Lease/Heartbeat/持续控制时延预算不得在文档中硬编码生产数值；必须由 HIL 测量并冻结 MaxAge/Timeout/PLC Watchdog。 | HIL 报告有 P50/P95/P99/Max。 |
| `NFR-RC-003` | 可恢复 | P0 | SignalR 瞬断、Wi-Fi 漫游、平板休眠、浏览器强杀、Server 重启都必须有确定的 Lease/Command 状态收敛。 | 故障注入矩阵通过。 |
| `NFR-RC-004` | 可观测 | P0 | 指标至少包含 ActiveTerminal、ActiveLease、LeaseHeartbeatAge、LeaseExpired、ForceTakeover、RemoteControlRejected。 | 诊断页/指标可查询。 |
| `NFR-RC-005` | 安全 | P0 | Remote HMI 不能直接访问现场协议 Endpoint。 | 网络隔离测试。 |
| `NFR-RC-006` | 可审计 | P0 | 所有副作用操作必须能按 User、Terminal、Target、CommandId、时间范围检索并串联 PLC 证据。 | 审计查询用例通过。 |
| `NFR-RC-007` | 可用性 | P1 | Remote HMI 断线不影响自动生产 Runtime；除非业务策略明确要求 HMI 在线。 | 关闭全部浏览器后自动流程继续。 |

### NFR-REL 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-REL-001` | 幂等 | P0 | 重复到位信号、CommandId、done_seq 不产生重复分流、重复码放或重复计产。 | 100 次重复注入。 |
| `NFR-REL-002` | 断线 | P0 | OPC UA/TCP/SignalR 断线重连不能使用旧数据冒充新数据。 | Stale/Freshness 测试。 |
| `NFR-REL-003` | 崩溃 | P0 | Server 在 Tx A/外部发送/Accepted/Executing/Completed/Tx B/Ack 任意关键点崩溃后可明确恢复或进入 Recovery。 | 崩溃点矩阵。 |
| `NFR-REL-004` | UI 隔离 | P0 | Edge 强杀/刷新不造成生产事实丢失。 | Web 专项故障测试。 |
| `NFR-REL-005` | 数据 | P0 | SQLite 写失败、磁盘满、损坏嫌疑时不得继续产生无法可靠持久化的新生产事实。 | 磁盘/SQLite 故障注入。 |

### NFR-RES 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-RES-001` | 资源 | P0 | 目标 N100/N95/8GB/SSD 或最终冻结硬件上，Server + Edge 长稳无持续内存、句柄、WebSocket、GPU 资源泄漏。 | 8/24/72 h 资源曲线。 |
| `NFR-RES-002` | 队列 | P0 | 生产关键 Runtime 队列必须有界且不可静默丢关键消息；背压必须可报警。 | 压力注入触发 Degraded/报警。 |

### NFR-SAFE 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-SAFE-001` | 安全边界 | P0 | Vue/ASP.NET Core/SignalR/SQLite/Edge 均不声明为功能安全组件；急停、安全门、光栅、安全停止等由安全系统实现。 | 安全责任矩阵签字。 |
| `NFR-SAFE-002` | Fail Closed | P0 | 安全/设备关键状态 Bad/Unknown/Stale 时危险操作默认禁止。 | PLC/软件联合故障测试。 |

### NFR-SEC 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-SEC-001` | 身份 | P0 | 无默认密码、无明文长期凭据、最小权限、完整审计。 | 安全验收。 |
| `NFR-SEC-002` | Web | P0 | HTTPS、显式 HMI 网络绑定、CSRF/CSP/XSS 防护、严格 Cookie、无 CDN；Remote HMI 受 Terminal Trust 与防火墙控制。 | Web 安全与网络边界测试。 |
| `NFR-SEC-003` | 供应链 | P0 | .NET/NPM 依赖锁定、漏洞审计、SBOM/许可证清单进入发布证据。 | CI 发布证据。 |

### NFR-STAB 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-STAB-001` | 长稳 | P0 | 目标硬件完成 8/24/72 小时分阶段长稳；无崩溃、无任务丢失、无持续资源增长。 | 长稳报告。 |

### NFR-UX 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `NFR-UX-001` | 屏幕 | P0 | 1366×768、1920×1080、Windows 100/125/150% 缩放可用，关键报警/按钮无遮挡。 | 目标机截图与操作员任务。 |
| `NFR-UX-002` | 状态 | P0 | 颜色 + 图标 + 文字表达状态；禁用给原因；严重报警始终可见。 | 可用性评审。 |
| `NFR-UX-003` | 触摸 | P0 | 主要操作支持触摸、软键盘、数字键盘；误触高风险动作必须有确认。 | 现场触摸测试。 |

### PAL 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `PAL-001` | PAL | P0 | 每个 PalletStation 具有唯一 `PalletStationId`（A101~A110, B101~B110），作为 DPS 与 PLC 的托盘目标标识。 | PLC Place/Clear 等合同不得同时传第二套“运行托盘号”。 |
| `PAL-002` | PAL | P0 | PalletStation 运行状态必须可持久化/恢复，并包含单调递增或等价的 `StateVersion`。 | 状态变化后旧放箱计划可被识别为过期。 |
| `PAL-003` | PAL | P0 | PalletCycle 在新托盘开始时创建，在满托、强制清托或经批准的周期终止时结束。 | 同一工位连续两块物理托盘的历史可区分。 |
| `PAL-004` | PAL | P0 | PalletCycle 绑定已发布 RecipeVersion；周期内不得因配方原地编辑而漂移。 | 历史任务可恢复当时配方版本。 |
| `PAL-005` | PAL | P0 | Place 下发前重新验证 PalletStation 可用性、配方/物料匹配、未满、无故障、未锁定、非离线。 | 任一变化使旧计划失效并重新规划；离线垛位不可选为目标。 |
| `PAL-006` | PAL | P0 | Place Done 经业务事务提交成功后才能推进 CurrentLayerCount/TotalPlacedCount。 | PLC Done 回调本身不直接 +1。 |
| `PAL-007` | PAL | P0 | 满托后 PalletStation 进入不可继续放箱状态，等待物理换托/PLC 状态恢复和新 PalletCycle。 | 满托后不会继续生成 PlaceTask。 |
| `PAL-008` | PAL | P0 | 强制清托可在未满时提前终止 PalletCycle；必须记录原因、用户、实际数量、PLC 结果。 | 审计与追溯完整。 |
| `PAL-009` | PAL | P1 | HMI 显示工位、当前周期、配方、层、层内序号、总数、目标总数、托盘在位与阻断原因。 | 页面可解释“为什么不可码放”。 |
| `PAL-010` | PAL | P0 | DPS 负责维护并向 PLC 同步 20 工位基线数组（总层/行/列与当前层/行/列）；支持“垛申请离线 ➔ 允许离线 ➔ 换托确认 ➔ 恢复在线”安全交互时序。 | 离线时放料被安全拦截（PLC 错误码 200）；换托后计数与基线一致。 |

### PLZ 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `PLZ-001` | PLZ | P0 | 抓取点到位必须包含当前 Barcode/ContainerCode，并与活动 ContainerFlow 匹配。 | 不按时间队列猜身份。 |
| `PLZ-002` | PLZ | P0 | PickTask 与 PlaceTask 业务主键强绑定 `ContainerCode`（`PICK:{ContainerCode}`、`PLACE:{ContainerCode}`），状态、错误和审计独立，面向 PLC 不依赖外部 Task Seq。 | 任一失败可单独恢复，全链路 Correlation 清晰。 |
| `PLZ-003` | PLZ | P0 | Accepted（PLC 回复命令请求且参数回读校验通过）后 DPS 本地进入 Executing。 | PLC 镜像校验失败直接报警拦截。 |
| `PLZ-004` | PLZ | P0 | Pick Done 后进入 HeldByRobot，Robot 在 Place 结束前不可开始下一 Pick；PLC 状态变量同步记录该容器号。 | 并发与重启对账测试通过。 |
| `PLZ-005` | PLZ | P0 | Place 前必须重新验证 PalletStation 并计算最终规划（坐标与吸盘数）。 | Pick 期间清托或离线会触发重规划。 |
| `PLZ-006` | PLZ | P0 | 放料任务必须向 PLC 下发 `PalletStationId`（垛编号）、预放位坐标 (XYZR)、目标位坐标 (XYZR)、目标层/行/列及吸盘数量 (1~3)，由 DPS 规划器计算。 | PLC 校验坐标合法性，超界或冲突时返回错误码拒绝。 |
| `PLZ-007` | PLZ | P0 | Place Done 只有在 SQLite 完成事务成功后才推进托盘计数与当前层行列。 | Done 重复不重复计数。 |
| `PLZ-008` | PLZ | P0 | Timeout/断线后无法证明结果时进入 Unknown/Reconcile，禁止自动生成新的等价 Place。 | 故障注入通过。 |
| `PLZ-009` | PLZ | P0 | 取料任务必须向 PLC 下发取料位坐标 (XYZR)、容器号及吸盘数量 (1~3)，吸盘开启组合由 DPS 根据物料尺寸与重量规则下发。 | PLC 接收并执行对应吸盘真空开启。 |

### RCP 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `RCP-001` | RCP | P0 | 配方必须选择 FinishedMaterial、PackagingMaterial 和 PalletType。 | 缺任一字段不能进入 ReviewReady。 |
| `RCP-002` | RCP | P0 | PackagingMaterial 必须是启用且通过当前能力配置的包装物料。 | 不合格物料不可发布。 |
| `RCP-003` | RCP | P0 | 配方中包装尺寸为只读引用，并在版本发布时保存尺寸快照。 | 修改物料后历史配方仍能还原原尺寸。 |
| `RCP-004` | RCP | P0 | 配方采用 Draft → ReviewReady → Approved → Published → Disabled 生命周期。 | Published 不可原地修改。 |
| `RCP-005` | RCP | P0 | 2D 编辑器必须支持层型创建、复制、删除、箱体拖放、旋转、对齐、吸附、顺序和偏移。 | 不启用 3D 也能完成全部配方编辑。 |
| `RCP-006` | RCP | P0 | 必须支持 SinglePatternRepeat 与 OddEvenAlternating。 | 可创建 A/B 层型并自动展开 N 层。 |
| `RCP-007` | RCP | P1 | 支持 CyclicSequence 与 ExplicitByLayer。 | 规则展开结果稳定且可预览。 |
| `RCP-008` | RCP | P0 | 总箱数必须由展开后的 BoxPlacement 自动计算，不允许作为独立事实手工冲突输入。 | 修改层型后总数自动更新。 |
| `RCP-009` | RCP | P0 | 理论总高必须由包装高度与层数/层结构计算，显示为派生字段。 | 与已知 A～L 基线一致。 |
| `RCP-010` | RCP | P0 | 发布校验至少覆盖能力范围、越界、重叠、间隙、层序、总高度、标签方向、支撑率、重心和必填数据。 | 任一阻断项存在时不能发布。 |
| `RCP-011` | RCP | P0 | 发布前必须校验包装物料和 CapabilityProfileVersion 的有效性。 | 过期/NeedsRevalidation 不能用于新托盘。 |
| `RCP-012` | RCP | P0 | 发布记录父版本、修改原因、规则版本、内容哈希、物料修订、发布人和时间。 | 任一生产记录可追溯到精确版本。 |
| `RCP-013` | RCP | P1 | 支持配方复制、版本差异、历史引用和从历史版本创建新修订。 | 历史版本不可直接篡改。 |
| `RCP-014` | RCP | P1 | 支持 JSON 导入导出，包含 SchemaVersion、MaterialCode、PalletType、LayerPattern、LayerRule 和哈希。 | 不兼容 Schema 被明确拒绝。 |
| `RCP-015` | RCP | P0 | 配方必须支持 `NominalPackedUnitWeight`；当当前 S1 重量策略选择“配方标称包装单元重量”作为参考时，该字段为发布必填。 | 空值/非正值时对应重量策略下禁止发布；生产追溯可还原该版本重量。 |
| `RCP-016` | RCP | P0 | “码垛数量/层、总数、总高”必须是配方引擎派生结果，不得作为可与层型冲突的独立主数据。 | 修改 LayerPattern、LayerRule 或 LayerCount 后三项实时重算；发布结果与展开垛型一致。 |

### ROB 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `ROB-001` | ROB | P0 | Robot1 仅服务上层抓取点和上层执行域的托盘工位。 | 越域计划被拒绝。 |
| `ROB-002` | ROB | P0 | Robot2 仅服务下层抓取点和下层执行域的托盘工位。 | 越域计划被拒绝。 |
| `ROB-003` | ROB | P0 | ROBOT-01 (二层A区) 与 ROBOT-02 (一层B区) 物理上由单台西门子 S7-1500 PLC 主控承载，通信层复用单物理会话；软件运行时逻辑解耦为两个独立逻辑设备，各自拥有独立状态机与控制台分舱，单区故障或维保不连带阻断另一区。 | 逻辑设备解耦与正交测试通过。 |
| `ROB-004` | ROB | P0 | 上位机在线心跳看门狗在单物理 PLC 下由 ROBOT-01 维持单向 1Hz 脉冲写，ROBOT-02 被动订阅，杜绝双写竞态导致的看门狗闪烁断连。 | 自动化通信测试通过。 |

### RTE 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `RTE-001` | RTE | P0 | S2 自动读码只能由 PLC 到位事件触发。 | TCP 推送不能自行创建 RoutingFlow。 |
| `RTE-002` | RTE | P0 | CAM-02 Barcode 必须命中活动 BoxFlow。 | 未命中进入异常，不猜测。 |
| `RTE-003` | RTE | P0 | DPS 根据正式路由规则产生 UPPER/LOWER。 | 规则可测试、可版本追溯。 |
| `RTE-004` | RTE | P0 | DPS 将 **Barcode + Route** 一起返回 PLC。 | PLC 端可把身份用于下游抓取点交接。 |
| `RTE-005` | RTE | P0 | PLC 执行分流并返回物理完成证据。 | 写 Route 成功不等于分流完成。 |
| `RTE-006` | RTE | P0 | 抓取点到位时 PLC 必须提供当前 Barcode。 | DPS 不按时间队列猜身份。 |
| `RTE-007` | RTE | P0 | UPPER/LOWER 与 Robot1/Robot2/托盘区域固定映射不得被普通配方修改。 | 自动测试覆盖。 |

### SEC 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `SEC-001` | SEC | P0 | 系统不得提供通用默认管理员密码；首次管理员凭据必须由受控安装流程/秘密提供，首次登录强制改密。 | 新装实例无已知通用密码。 |
| `SEC-002` | SEC | P0 | 密码必须使用经审计的现代密码哈希方案；禁止明文、可逆加密或源码硬编码。 | 数据库与代码扫描通过。 |
| `SEC-003` | SEC | P0 | 登录失败必须有锁定/节流策略并记录安全日志。 | 自动暴力尝试触发锁定/延迟。 |
| `SEC-004` | SEC | P0 | 高风险动作要求后端再认证或满足“近期再认证”策略，并强制填写原因。 | 过期会话无法直接发布配方/恢复/升级。 |
| `SEC-005` | SEC | P0 | 同源 HMI 优先采用服务端 Cookie Session；长期 Token 不得保存在 LocalStorage。 | 浏览器存储审计通过。 |
| `SEC-006` | SEC | P0 | 有副作用请求必须具备 CSRF/Anti-forgery 防护或经安全评审批准的等价机制。 | 伪造跨站请求测试失败。 |
| `SEC-007` | SEC | P0 | 生产 HMI 应启用严格 CSP、本地资源策略、禁止外部脚本/CDN与 `unsafe-eval`。 | CSP 报告/浏览器控制台无生产违规。 |
| `SEC-008` | SEC | P0 | 二维码、TCP 原始文本、设备返回字符串展示时必须安全转义，不能成为 XSS 输入。 | 注入 `<script>`/HTML 载荷不执行。 |
| `SEC-009` | SEC | P0 | Kiosk Windows 用户不得拥有 Server 程序目录、数据库、证书私钥和升级目录的任意写权限。 | ACL 审查通过。 |
| `SEC-010` | SEC | P0 | Server 应使用专用 Service Identity/受控账户运行，遵循最小权限。 | Windows 服务账户与 ACL 检查通过。 |
| `SEC-011` | SEC | P0 | 本机 Kiosk 与 Remote HMI 均必须使用 HTTPS；Server 只监听显式配置的 HMI 网络接口/地址，禁止无控制地暴露到不受信网络。 | 证书、监听地址、防火墙和端口扫描通过。 |
| `SEC-012` | SEC | P0 | 证书、私钥、敏感设备凭据必须通过 Windows 受控存储/ACL 保护，不得写入前端静态文件。 | 发布包与浏览器 DevTools 中无秘密。 |
| `SEC-013` | SEC | P0 | 用户禁用、改密、权限降低后必须按策略撤销现有会话。 | 权限变更后旧会话不能继续高权限操作。 |
| `SEC-014` | SEC | P0 | 审计日志不得由普通用户删除；备份/恢复/升级/Recovery 等事件必须完整审计。 | 权限和删除测试通过。 |
| `SEC-015` | SEC | P0 | 远程设备控制必须同时通过 User Authorization 与 Terminal Trust Policy；只检查用户角色不够。 | 同账号从不同终端得到不同受控权限。 |
| `SEC-016` | SEC | P0 | LocalSupervisory 专属强制撤权/接管必须要求 SuperAdministrator + 近期再认证 + 原因。 | 平板或普通管理员调用被拒绝。 |
| `SEC-017` | SEC | P0 | TerminalId 必须由 Server 端登记和管理；客户端自报 TerminalId 不得直接成为可信身份。 | 伪造 TerminalId 无法获得受信权限。 |
| `SEC-018` | SEC | P0 | Remote HMI 不得访问 PLC/设备网络服务；应通过网络分区、Windows Firewall/ACL 和路由策略保证只访问 DPS HTTPS/SignalR。 | 平板网络扫描无法连接 PLC/相机/秤端口。 |
| `SEC-019` | SEC | P0 | 远程控制默认限于受控厂内/工业网络；如未来需要跨公网/VPN，必须重新进行威胁建模和安全评审。 | 生产配置无直接公网监听。 |
| `SEC-020` | SEC | P1 | 受管终端可采用终端证书、MDM 或等价设备身份增强；如果未启用，不得在合规文案中宣称密码学不可抵赖。 | 安全配置与文案一致。 |

### 设备交互日志

| 编号 | 能力域 | 优先级 | 需求 | 验收 |
| --- | --- | --- | --- | --- |
| DEVICE-LOG-001 | 设备交互日志 | P1 | 维护人员从「设备日志」分别按追踪号或纸箱条码查询。有效到位请求创建工位周期追踪号，未检测到请求时不生成周期日志。即使未读出条码，也能凭追踪号查看到位及后续交互，并在报文详情查看 PLC 节点的原始读值。 | 注入空闲、正常扫码及未读出条码的周期。验证空闲时无新增记录，有效周期的记录共用追踪号，报文保留原始读值。 |

### TCP-NEW 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `TCP-NEW-001` | TCP-NEW | P0 | Application 不得直接使用 Socket/NetworkStream/厂商命令。 | Architecture Test 阻断。 |
| `TCP-NEW-002` | TCP-NEW | P0 | 同一逻辑操作的同步/异步 I/O 具有一致结果、质量、错误域、Epoch、Timeout 语义。 | Contract Test 通过。 |
| `TCP-NEW-003` | TCP-NEW | P0 | 控制队列满时不得静默丢弃命令。 | 明确拒绝/等待且有指标。 |
| `TCP-NEW-004` | TCP-NEW | P0 | Timeout 后远端结果不确定时返回 Unknown，而不是默认 Failed。 | 故障注入通过。 |

### UI2D 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `UI2D-001` | UI2D | P0 | 2D 完整表达“二维码工位→称重/NG 工位→S2→Upper/Lower→上/下层抓取点→Robot1/2→托盘”的真实拓扑，并明确两个 S1 子工位不是同一物理位置。 | 现场人员可一眼解释物流方向和身份交接位置。 |
| `UI2D-002` | UI2D | P0 | 2D 默认生产视图，在 1366×768、1920×1080、100/125/150% DPI 可用。 | 关键对象和报警无遮挡。 |
| `UI2D-003` | UI2D | P0 | S1 必须分别显示二维码工位阶段、PLC 身份交接/在途阶段、称重工位阶段，以及 S2 Route、NG、设备质量和抓取点状态。 | 页面不需进入日志即可判断纸箱当前处于哪个工位/阶段。 |
| `UI2D-004` | UI2D | P0 | 托盘工位显示当前 PalletCycle、RecipeVersion、成品/包装物料、当前层、进度和状态。 | 与托盘详情数据一致。 |
| `UI2D-005` | UI2D | P0 | HMI CAD 坐标仅用于显示、点击和相对位置，不得直接参与机器人目标 XYZR、机械包络或安全距离计算。 | 坐标代码/数据模型审查通过。 |
| `UI2D-006` | UI2D | P0 | 2D 对象必须使用稳定 ObjectId，并由 Runtime ReadModel 叠加实时状态，不把 SVG/DOM 属性作为状态事实。 | 页面刷新后状态从 Server 重建。 |
| `UI2D-007` | UI2D | P0 | 2D 应支持全线、S1扫码、S1称重/NG、S2、码垛核心聚焦视图，聚焦不改变底层设备拓扑和对象 ID。 | 五种视图状态一致。 |
| `UI2D-008` | UI2D | P1 | 工程模式可提供现场 CAD/机械图对照入口，但必须明确“参考图，不作为坐标/安全签字依据”。 | 页面提示和权限符合要求。 |

### UI3D 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `UI3D-001` | UI3D | P0 | 3D 必须是可关闭、延迟加载的独立能力；从不进入生产完成、路由或安全判定。 | 禁用 3D 后所有 P0 功能正常。 |
| `UI3D-002` | UI3D | P0 | Three.js 等依赖必须本地打包并由锁文件固定，不允许运行时从 CDN 加载。 | 断网/抓包验证。 |
| `UI3D-003` | UI3D | P0 | WebGL 不可用、GPU 异常、3D 资源加载失败时自动回退 2D，并显示可诊断原因。 | 禁用 WebGL 后 2D 可用。 |
| `UI3D-004` | UI3D | P0 | 3D 与 2D 共用 PlantLayoutDefinition/HMI 平面锚点，但生产世界坐标仍独立。 | 同一 ObjectId 在 2D/3D 可关联，生产坐标不依赖 CAD 像素。 |
| `UI3D-005` | UI3D | P1 | 配方 3D 预览必须按 Published/Draft 配方数据生成，不允许用手工演示模型替代实际层序。 | 与 2D 展开结果一致。 |
| `UI3D-006` | UI3D | P0 | 3D 页面隐藏或离开后应停止重型动画/渲染，避免低成本工控机持续 GPU 占用。 | 浏览器性能测试通过。 |

### UPD 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `UPD-001` | UPD | P0 | 在线/离线升级包必须签名并验证哈希、ProductId、目标版本和兼容性。 | 错签、损坏、错误产品包被拒绝。 |
| `UPD-002` | UPD | P0 | 升级前必须停止创建新自动事务，并按策略等待/处置在途任务。 | 有活动 RobotTask 时直接升级被阻断或进入受控 Drain。 |
| `UPD-003` | UPD | P0 | 升级前自动创建数据库/配置备份；Schema Migration 失败必须回滚。 | 故意破坏 Migration 后自动恢复旧版本。 |
| `UPD-004` | UPD | P0 | Server 与 Vue 必须同一 ReleaseId；升级后 Edge 必须加载新前端，不能继续使用旧缓存。 | 升级后前后端版本一致。 |
| `UPD-005` | UPD | P0 | 首版不依赖 PWA Service Worker；`index.html` 应避免持久旧缓存，Hash 静态资产可长期缓存。 | 浏览器缓存回归测试。 |
| `UPD-006` | UPD | P0 | 回滚必须同时考虑程序、数据库 Schema 和配置兼容，不允许只替换 EXE。 | 双向升级/回滚演练通过。 |
| `UPD-007` | UPD | P0 | 升级、回滚、失败原因、包版本、签名、备份和健康结果必须审计。 | 审计记录完整。 |
| `UPD-008` | UPD | P1 | 支持 U 盘离线升级；生产终端不要求访问互联网更新源。 | 断网状态完成升级与回滚。 |

### CFG 能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `CFG-001` | CFG | P0 | 系统参数在线管理经 Command 管道（Single Writer），编码唯一且创建后不可变；更新需匹配 RowVersion 乐观并发控制并记录审计。 | 增改删全链路经过受控命令，并发冲突被 409 拦截。 |
| `CFG-002` | CFG | P0 | 部署参数（安全传输、会话默认时长、队列容量、通信超时、工艺约束等）由配置文件持有，HMI 仅提供只读投影，无在线写入口。 | 页面只读展示，修改走受控变更流程。 |
| `CFG-003` | CFG | P0 | 内置系统参数（如安全会话参数）由迁移种子预置，允许维护值与说明，但严格禁止在线删除（fail-closed 拒绝）。 | 尝试删除内置键返回 `SystemConfigIsProtected`。 |
| `CFG-004` | CFG | P0 | 核心安全参数（会话时长、单设备登录）支持热消费生效；参数缺失或类型非法时自动回落部署默认值，单设备登录触发旧会话撤销与连接中断。 | 修改参数后新登录即时生效，旧会话被强制吊销。 |

### 数据字典能力验收

| Requirement ID | 能力/类别 | 优先级 | 业务规则 | 验收条件 |
|---|---|---|---|---|
| `DICT-001` | DICT | P0 | 数据字典类型与数据项在线管理经 Command 管道（Single Writer），编码唯一且创建后不可变；写命令携带 TypeInstanceId 防范删除重建 ABA 危害。 | 增改删全链路经过受控命令，并发冲突与实例不匹配被拦截。 |
| `DICT-002` | DICT | P0 | 字典类型支持封闭枚举标识（is_closed）；封闭类型（如 MaterialKind）禁止在管理端增删明细项。 | 尝试增删封闭字典明细返回 `DictTypeIsClosed`。 |
| `DICT-003` | DICT | P0 | 内置字典数据项支持核心项标识（is_core）；核心项（如 FinishedGoods、piece 等）禁止停用。 | 尝试停用核心项返回 `CoreDictItemCannotBeDisabled`。 |
| `DICT-004` | DICT | P0 | 计量单位明细物理删除前执行物料业务引用强校验；已被物料引用的单位禁止物理删除。 | 尝试删除被引用单位返回 `DictItemReferencedByMaterial`。 |
| `DICT-005` | DICT | P0 | 快照读取提供读写缓存与原子世代水位防护，字典变更发布 Outbox 事件实时广播；前端提供请求世代隔离防滞后回填污染。 | 跨实例与乱序读请求被安全丢弃，不污染最新快照。 |

## Code/API Mapping

| 中文业务概念 | Code / API | Contract |
|---|---|---|
| 引导快照 | `BootstrapResponse`、`RuntimeSnapshot` | [机器 Contract](../../contracts/README.md) |
| 命令受理 | `CommandRequest`、`CommandReceipt` | [版本与兼容策略](../../contracts/versioning-policy.md) |
| 命令状态 | `CommandStatus` | HTTP Query 与 Realtime Event |
| 系统参数配置 | `SystemConfig`、`SystemConfigRecord` | `SystemConfig.Save`、`SystemConfig.Delete` |
| 部署参数投影 | `DeploymentSettingsResponse` | `GET /api/v1/system/deployment-settings` |
| 数据字典管理 | `SysDictType`、`SysDictData` | `DictType.Save`、`DictType.Delete`、`DictData.Save`、`DictData.Delete` |
| 数据字典快照 | `DictSnapshotResponse` | `GET /api/v1/system/dicts/{typeCode}/snapshot` |
| 容器流程 | `ContainerFlow` (`BoxFlow`) | Domain / Runtime |
| 容器编号 | `ContainerCode` (`Barcode`，现场 PLC 映射“箱号”) | Domain / Contract |
| 机械手持物 | `HeldByRobot` (对应 PLC `机械手当前箱号`) | Domain / Realtime Projection |
| 托盘工位与周期 | `PalletStation` (20工位基线)、`PalletCycle` | Domain / Runtime |
| 取料与放料 | `PickTask` (`PICK:{ContainerCode}`)、`PlaceTask` (`PLACE:{ContainerCode}`) | PLC Task Contract |
| 上位机心跳看门狗 | `HeartbeatWatchdog` (1Hz `上位机在线状态`) | Device Communication |
| 控制权 | `ControlLease` | Server Command Contract |
| 现场待确认 | `SITE-001..SITE-023` | [待确认项登记](../../contracts/tbc-register.json) |
