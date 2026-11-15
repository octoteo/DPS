# Work Item: OPC UA 订阅管理 (`opcua-subscription-management`)

- **Work Item ID**: `opcua-subscription-management`
- **状态 (Status)**: `Implemented` (已完成)
- **分支规范**: `feat/opcua-subscription-management`
- **事实源与关联文档**:
  - [OPC UA 订阅管理功能需求 (PRD)](../../product/features/opcua-subscription-management.md) (v0.4.0)
  - [单物理PLC承载双码垛机械手架构决策 (ADR-0010)](../../adr/0010-single-plc-dual-robot-partitioning.md)
  - [系统架构文档 (SAD)](../../architecture/sad.md)
  - [设备通信架构文档](../../architecture/device-communication.md)
  - [AGENTS 工程规范](../../../AGENTS.md)
  - [HMI 设计规范](../../../DESIGN.md)

---

## 1. 目标与范围 (Goals & Scope)

### 1.1 业务与工程目标

1. **物理连接与计划订阅 1:1 归并与自动派生标识**：
   - 后端基于各设备台账的 `ConnectionProfileJson`（归一化 `EndpointUrl`），将共用同一物理连接的多个逻辑设备（如 ROBOT-01 与 ROBOT-02）合并映射为唯一起效的计划订阅（`ObservationPlan`）；
   - 派生唯一的稳定标识 `subscriptionId`（格式为 `sub-{endpoint_sha256_short}` 或显式连接标识）；
   - 计划订阅名称由系统自动派生（只读）：若连接有独立命名则为「`{连接名称} 采集订阅`」，若单设备独占则为「`{设备名称} 采集订阅`」。
2. **逆向草稿闭环与安全放弃（Discard Draft）**：
   - 引入命令 `Device.LedgerDraftDiscard`；
   - 当设备存在未生效草稿且已有运行版本（`activeRevision != null`）时，在 Single Writer 事务中从 `device_config_assets` 读取当前激活配置资产覆盖回退草稿内容，将草稿版本与激活版本对齐，清空 `pendingDraft` 状态；若从未激活过（`activeRevision == null`），则重置为模板预设；
   - 明确操作入口生命周期：严禁在「配置订阅」编辑表单内部放置放弃草稿按钮；放弃草稿仅在详情页待生效区域与「待生效变更抽屉」中提供，表单弹窗底部仅保留标准的 `[取消]` 与 `[保存草稿]`。
3. **跨页面台账错误闭环与跳转**：
   - 在「验证并生效」弹窗与生效失败（`CandidateCompileFailed` / `DeviceBindingCompilationFailed`）反馈中，识别出非订阅参数（连接/点位 NodeId 绑定）变更，展示直达设备台账编辑的跳转入口。
4. **采集恢复原语命令（Resynchronize & Rebuild）**：
   - 引入命令 `Observation.Resynchronize` 与 `Observation.Rebuild`；
   - 在 `contracts/operation-gate-matrix.json` 中配置安全门禁（`StandardEngineeringReasoned` 与 `HighRiskEngineering`，限制仅在手动/维护且满足无在途自动任务窗口下执行）；
   - 恢复操作由后端真实调度连接观察流核验点位初值，避免对生产业务产生重复任务副作用。
5. **查询端点与契约落地（Subscription Endpoints）**：
   - 实现 6 个高内聚查询端点：
     - `GET /api/v1/devices/subscriptions`（列表与全局统计概览，统计不受当前状态筛选影响）；
     - `GET /api/v1/devices/subscriptions/{subscriptionId}`（详情）；
     - `GET /api/v1/devices/subscriptions/{subscriptionId}/points`（监控点位分页与质量/异常过滤）；
     - `GET /api/v1/devices/subscriptions/{subscriptionId}/parameters`（当前请求值 vs 服务端协商值 Revised）；
     - `GET /api/v1/devices/subscriptions/{subscriptionId}/audits`（操作历史记录）；
     - `POST /api/v1/devices/subscriptions/{subscriptionId}/diagnostics/export`（自适应 Markdown 快照导出）；
   - 在原有 `GET /api/v1/devices` 台账响应中扩充 `ObservationSummary`（`[正常采集] 238/238点`，非 OPC UA 设备标记为 `不适用`）。
6. **前端 HMI 界面组件重构**：
   - 在 `/devices` 路由下构建顶层 Tab 导航（`[设备台账]` 与 `[订阅管理]`）；
   - 遵循 `DESIGN.md`：核心按钮常驻、不可用时置灰并提供 Tooltip 提示、表单项严格 36px/46px 规范高度、无非预期横向滚动条；
   - 点位配置采用逻辑设备页签切换，专属与公共点位正交隔离。

### 1.2 非目标 (Non-Goals)

- 不支持 OPC UA 动态地址空间通用浏览（Address Space Browsing）；
- 不提供任意节点 NodeId 写入功能；
- 不接管第三方客户端会话，不承担历史时序数据库功能；
- 诊断导出仅提供当前状态快照，不承担历史趋势检索。

---

## 2. 架构决策与技术规格 (Technical Specifications)

### 2.1 物理连接与订阅聚合根设计

在 DPS 通信运行时中，物理连接会话（`ConnectionRuntime`）是 OPC UA 协议资源的所有者。

```mermaid
flowchart TD
    subgraph 存储层 [持久化存储 (SQLite device_ledger)]
        D1["ROBOT-01 草稿与激活定义 (Endpoint: 192.168.105.20:4840)"]
        D2["ROBOT-02 草稿与激活定义 (Endpoint: 192.168.105.20:4840)"]
    end

    subgraph 聚合投影 [聚合服务 (SubscriptionQueryService)]
        NORM["连接归一化算法: NormalizeEndpoint(EndpointUrl)"]
        PLAN["计划订阅 (ObservationPlan)<br/>ID: sub-opcua-192-168-105-20-4840<br/>名称: 西门子S7-1500主控 采集订阅"]
    end

    subgraph 通信运行时 [运行时会话 (ConnectionRuntime)]
        HUB["ConnectionObservationHub (单物理Session)"]
        SUB["OPC UA Subscription (DisplayName: DPS.Observe.Shared)"]
    end

    D1 --> NORM
    D2 --> NORM
    NORM --> PLAN
    PLAN <==> HUB
    HUB --> SUB
```

1. **归一化算法**：
   从 `device_ledger` 的 `connection_profile_json` 中解析 `endpointUrl`（缺失时取 `opc.tcp://{host}:{port}/`），去尾部斜杠并小写化。
2. **标识生成**：
   `subscriptionId = "sub-opcua-" + MurmurHash3(NormalizedEndpointUrl)` 或标准短 Hex，确保唯一且在 URL 中安全传输。
3. **关联设备集合**：
   凡是具有相同归一化连接端点的设备，均视为该订阅的关联设备成员。

### 2.2 命令契约 (Command Contracts)

在 `Domec.DPS.Contracts` 中新增或对齐以下 Command Payload：

#### 1. `Device.LedgerDraftDiscard` (放弃草稿)
- **命令标识**: `Device.LedgerDraftDiscard`
- **Payload**:
  ```json
  {
    "deviceId": "ROBOT-01",
    "expectedVersion": 2
  }
  ```
- **执行语义**:
  - Single Writer 串行管道执行；
  - 检查版本 CAS，若设备 `active_revision` 为空，清空草稿为模板配置；若有 `active_revision`，从 `device_config_assets` 读取并覆盖草稿，递增 revision，清空 `pendingDraft`；
  - 若属于共享连接，自动同步撤销关联设备的草稿变更（或按单设备独立撤销）。

#### 2. `Observation.Resynchronize` (重新同步)
- **命令标识**: `Observation.Resynchronize`
- **Payload**:
  ```json
  {
    "subscriptionId": "sub-opcua-192-168-105-20-4840",
    "reason": "例行核对采集数据基线"
  }
  ```
- **执行语义**:
  - 校验当前连接状态为 `Connected` 且订阅处于 `Ready` 或 `Degraded`；
  - 触发全量监控项 Read 并核验数据可信状态；记录操作审计。

#### 3. `Observation.Rebuild` (重建订阅)
- **命令标识**: `Observation.Rebuild`
- **Payload**:
  ```json
  {
    "subscriptionId": "sub-opcua-192-168-105-20-4840",
    "reason": "通信故障恢复后重建采集资源"
  }
  ```
- **执行语义**:
  - 校验处于允许的维护操作窗口且无在途自动生产任务；
  - 关闭旧底层 Subscription，重新创建 MonitoredItems，核验初始化数据后重置健康判定。

#### 4. 门禁矩阵配置 (`operation-gate-matrix.json`)
```json
{ "commandType": "Device.LedgerDraftDiscard", "permission": "Device.Configure", "implementation": "Active", "profile": "StandardEngineeringReasoned", "allowedOperatingModes": ["Unknown", "Manual", "Automatic"], "allowedRuntimeStates": ["Ready", "Paused", "Maintenance"] },
{ "commandType": "Observation.Resynchronize", "permission": "Device.Debug", "implementation": "Active", "profile": "StandardDiagnostic", "allowedOperatingModes": ["Manual"], "allowedRuntimeStates": ["Ready", "Paused", "Maintenance"] },
{ "commandType": "Observation.Rebuild", "permission": "Device.Configure", "implementation": "Active", "profile": "HighRiskEngineering", "allowedOperatingModes": ["Manual"], "allowedRuntimeStates": ["Ready", "Paused", "Maintenance"] }
```

### 2.3 查询契约与端点模型 (Query Endpoints)

#### 1. `GET /api/v1/devices/subscriptions`
- **入参**:
  - `search`: string (订阅、连接或设备关键词)
  - `connectionName`: string
  - `deviceId`: string
  - `status`: string (未建立 / 建立中 / 初始化中 / 正常采集 / 部分异常 / 恢复中 / 采集故障 / 已停用)
  - `page`: int (默认 1)
  - `pageSize`: int (默认 20)
- **响应**:
  ```json
  {
    "items": [
      {
        "subscriptionId": "sub-opcua-192-168-105-20-4840",
        "name": "西门子S7-1500主控 采集订阅",
        "connectionName": "西门子S7-1500主控",
        "endpointUrl": "opc.tcp://192.168.105.20:4840/",
        "deviceIds": ["ROBOT-01", "ROBOT-02"],
        "deviceNames": ["二层A区码垛机械手", "一层B区码垛机械手"],
        "status": "NormalCollecting",
        "statusDisplay": "正常采集",
        "totalItemCount": 494,
        "healthyItemCount": 494,
        "hasPendingDraft": false,
        "lastPublishTime": "2026-11-12T10:00:00Z"
      }
    ],
    "metrics": {
      "plannedCount": 3,
      "establishedCount": 2,
      "abnormalCount": 0,
      "unestablishedCount": 1
    },
    "page": 1,
    "pageSize": 20,
    "total": 3
  }
  ```
  *注：`metrics` 中的统计指标基于搜索词、连接和设备过滤聚合，不随 `status` 筛选本身变动而失真。*

#### 2. `GET /api/v1/devices/subscriptions/{subscriptionId}`
- **响应**: 订阅全量元数据，包括当前运行参数、待生效草稿参数对比、关联设备状态、是否具有待生效配置等。

#### 3. `GET /api/v1/devices/subscriptions/{subscriptionId}/points`
- **入参**: `page`, `pageSize`, `search`, `quality`, `onlyAbnormal`, `deviceId`
- **响应**: 监控点位分页列表，包含点位名称、物理地址（工程详情）、所属设备、当前值、数据质量、新鲜度、源时间戳、接收时间戳、是否必需点位。

#### 4. `GET /api/v1/devices/subscriptions/{subscriptionId}/parameters`
- **响应**: 采集参数列表，包含发布周期、采样周期、队列容量、丢弃策略，并列展示「请求值」与「服务端实际值（Revised）」。

#### 5. `GET /api/v1/devices/subscriptions/{subscriptionId}/audits`
- **入参**: `page`, `pageSize`, `type`, `status`
- **响应**: 操作记录列表（时间、类型、操作人、原因、影响设备、状态、结果）。

#### 6. `POST /api/v1/devices/subscriptions/{subscriptionId}/diagnostics/export`
- **入参**:
  ```json
  {
    "scope": "OnlyAbnormal", // All | OnlyAbnormal | CurrentFilter
    "filterCriteria": { ... }
  }
  ```
- **响应**: Markdown 格式文本内容下载（超 1000 点自动收敛为 `OnlyAbnormal` 并带超限注释）。

---

## 3. 前端组件结构与路由拆分 (Frontend Architecture)

```mermaid
flowchart TD
    subgraph 路由层 [路由: /devices]
        DV[DevicesView.vue 顶层导航容器]
    end

    subgraph 页签组件 [页签视图]
        LT[DeviceLedgerTab.vue 设备台账]
        ST[SubscriptionManagementTab.vue 订阅管理]
    end

    subgraph 订阅子组件 [订阅管理子模块]
        SL[SubscriptionListView.vue 订阅列表与指标看板]
        SD[SubscriptionDetailView.vue 详情工作区]
        CD[SubscriptionConfigDialog.vue 配置订阅弹窗 - 逻辑设备Tab]
        DD[SubscriptionDiffDrawer.vue 待生效变更对比抽屉]
        PD[SubscriptionPointDrawer.vue 点位详情抽屉]
        AD[SubscriptionAuditDrawer.vue 操作详情抽屉]
        ED[DiagnosticsExportDialog.vue 诊断导出弹窗]
    end

    DV -->|view=ledger 默认| LT
    DV -->|view=subscriptions| ST
    ST --> SL
    SL -->|查看详情| SD
    SD --> CD
    SD --> DD
    SD --> PD
    SD --> AD
    SD --> ED
```

1. **状态常驻与防误触准则**：
   - 配置表单弹窗底部仅保留 `[取消] [保存草稿]`；
   - 放弃草稿入口仅驻留在 `SubscriptionDetailView` 待生效提示横幅与 `SubscriptionDiffDrawer` 抽屉底部；
   - 关键操作按钮全生命周期常驻展示，状态不满足时置灰并带 Tooltip 说明。

---

## 4. 实施步骤与任务拆解 (Implementation Steps)

1. **Step 1: 契约与安全门禁 (Contracts & Security Gate)**
   - 增加 Command 合约模型与 DTO（`Device.LedgerDraftDiscard`、`Observation.Resynchronize`、`Observation.Rebuild`）；
   - 更新 `contracts/operation-gate-matrix.json` 与 `contracts/traceability.json`；
   - 编写 Contract 自动化测试。
2. **Step 2: 后端仓储与 Single Writer 执行器 (Persistence & Command Executors)**
   - 在 `IDeviceLedgerRepository` 中实现 `DiscardDraftAsync`；
   - 实现 `DeviceLedgerDraftDiscardCommandExecutor`；
   - 实现 `ObservationResynchronizeCommandExecutor` 与 `ObservationRebuildCommandExecutor`。
3. **Step 3: 通信运行时与订阅聚合服务 (Runtime & Subscription Query Service)**
   - 在 `Domec.DPS.Communication.Runtime` 与 `OpcUaConnection` 中捕获协商参数（Revised Interval）及点位运行时状态；
   - 实现 `ISubscriptionQueryService`，按物理连接归并多设备，输出稳定的 `SubscriptionId`、列表指标与点位详情。
4. **Step 4: 后端 HTTP 端点 (Server Endpoints)**
   - 新增 `SubscriptionEndpoints.cs`，实现 6 个 REST 查询端点；
   - 设备台账端点补充 `ObservationSummary`。
5. **Step 5: 前端 API 客户端与 ViewModel (Frontend Client & Stores)**
   - 在 `src/api/query-client.ts` 中封装订阅查询与导出接口；
   - 在 `src/contracts/production.ts` 中声明订阅相关的 TypeScript 接口；
   - 构建 `useSubscriptionStore` 维护详情与轮询逻辑。
6. **Step 6: 前端 HMI 组件与页面集成 (HMI Views & Dialogs)**
   - 拆分 `DevicesView.vue`，实现 `DeviceLedgerTab` 与 `SubscriptionManagementTab`；
   - 实现列表看板、详情页三大页签、逻辑设备 Tab 配置弹窗、待生效变更对比抽屉、诊断导出弹窗。
7. **Step 7: 自动化测试与 Canonical 验证 (Testing & Verification)**
   - 补充后端集成测试与前端组件测试；
   - 运行 `./eng/verify.ps1 -Profile Full` 确保全线测试通过；
   - 执行 `./eng/evidence.ps1` 生成正式交付 Evidence。

---

## 5. 验收依据 (Acceptance Criteria)

- [x] `OBS-HMI-001..020` 全部 20 项页面与交互验收通过；
- [x] `OBS-MGT-001..008` 全部 8 项配置、放弃草稿与恢复操作验收通过；
- [x] `OBS-REL-001..014` 连续采集与正交分区双机器人观测验收通过；
- [x] Full Profile 构建与全部测试 100% 通过（`VERIFY_STATUS=PASS`）；
- [x] Clean Worktree 下生成合规 `evidence.json`。
