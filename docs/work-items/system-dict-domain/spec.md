---
documentId: DPS-WI-SYSTEM-DICT-DOMAIN
title: 数据字典基础设施域（类型与数据项管理 + 快照缓存 + 封闭枚举保护与防 ABA 门禁）
version: 1.0.0
status: Implemented
canonical: false
---

# 数据字典基础设施域

## 目标

为 DPS 构建工业级、全链路统一的数据字典基础设施域（Work Item: `system-dict-domain`）：

1. **统一持久化与迁移 (`0019`)**：在 `production.db` 中建立 `sys_dict_types` 与 `sys_dict_data`，原子注入合法 UUID 种子（`MaterialKind` 封闭枚举与 `UnitOfMeasure` 基础计量单位）。
2. **防 ABA 与单事实源并发控制**：写命令通过信封 `ExpectedVersion` 进行单事实源乐观锁校验；引入领域公开字段 `TypeInstanceId`（类型实例 GUID），所有针对类型的更新、删除与明细增改删均强校验实例一致性，彻底杜绝类型“删除后同名重建”产生的 ABA 误操作风险。
3. **封闭枚举与核心项防护**：
   - 字典类型支持 `is_closed` 属性，`MaterialKind` 设为封闭集合，禁止前端增删明细，保护强类型领域枚举；
   - 数据项支持 `is_core` 属性，内置核心项禁止停用；
   - 计量单位物理删除前执行物料业务引用检查（`materials.unit_of_measure`），被引用项严禁删除。
4. **并发快照缓存与双层世代隔离**：
   - 后端快照读写缓存维护版本水位与实例世代；写操作只清空数据保留水位与实例；读回填执行三方比对原子防污染；
   - 前端 Store 维护全局世代（`globalEpoch`）与类型级世代（`typeEpochs`），拦截滞后 GET 响应回填；请求合并（Promise Deduplication）杜绝网络风暴；
   - Outbox 事务原子发布 `SystemDictUpdated` 实时事件，SignalR 广播触发前端实时失效与重新挂载拉取。
5. **前端看板与通用组件**：
   - 提供标准通用组件 `<DictSelect />` 与 `<DictTag />`，支持停用项降级展示、未知值警告与多语言；
   - 交付 `/system/dicts` 工业看板，支持类型与数据项维护、封闭标记展示与引用拦截提示。

## 门禁语义（与 operation-gate-matrix 一致）

| 命令 | 权限 | 风险 | Reauth | Reason | ExpectedVersion | targetStateEvidence | 运行态 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| DictType.Save | System.Configure | High | 是 | 是 | 更新时通过 Payload/Evidence 校验 | 是 | Ready/Paused/Maintenance |
| DictType.Delete | System.Configure | High | 是 | 是 | 是 | 是（存在且非系统内置） | Ready/Paused/Maintenance |
| DictData.Save | System.Configure | High | 是 | 是 | 更新时通过 Payload/Evidence 校验 | 是 | Ready/Paused/Maintenance |
| DictData.Delete | System.Configure | High | 是 | 是 | 是 | 是（存在且非系统内置） | Ready/Paused/Maintenance |

## 业务规则

- 字典类型 `code` 与数据项 `value`（同一类型下）唯一且创建后不可变；
- `is_system=1`（系统内置）：禁止物理删除（`SystemDictTypeCannotBeDeleted` / `SystemDictItemCannotBeDeleted`）；
- `is_closed=1`（封闭集合）：禁止新增或删除明细数据项（`DictTypeIsClosed`）；
- `is_core=1`（核心项）：禁止停用（`CoreDictItemCannotBeDisabled`）；
- 计量单位 `UnitOfMeasure` 存储值 `Value` 限制最大 16 字符，删除时强校验物料表引用（`DictItemReferencedByMaterial`）；
- 写命令携带 `TypeInstanceId`，Single Writer 比对当前实例 ID，不一致拒绝执行（`TypeInstanceMismatch`）；
- 字典变更与 Outbox 在同一事务原子写入并广播 `SystemDictUpdated`。

## 构件

1. Contracts: `DictTypeSavePayload`, `DictTypeDeletePayload`, `DictDataSavePayload`, `DictDataDeletePayload`, `DictTypeResponse`, `DictTypesResponse`, `DictDataResponse`, `DictSnapshotResponse`, `SystemDictUpdated`.
2. Persistence: 迁移 `0019`（表结构、索引与合法固定 UUID 种子）；`SqlSugarDictStore`（并发快照缓存与防污染机制）；`SqlSugarRealtimeOutboxStore`（`SystemDictUpdated` 解码接线）。
3. Server: `DictCommandExecutors`（4 个 Single Writer 命令执行器）+ `DictGateEvidenceProviders` + `DictEndpoints`（GET `/api/v1/system/dict-types` 与 GET `/api/v1/system/dicts/{typeCode}/snapshot`）+ DI 与 OpenAPI 登记。
4. Machine Contracts: `operation-gate-matrix.json`（1 route, 2 queries, 4 commands）+ `contract-manifest.json`（realtime eventTypes）+ `system-dict-updated.schema.json` + `traceability.json`（`TRACE-SYSTEM-DICT`）。
5. Frontend: `dict.store.ts`（双层世代防滞后回填缓存与单飞合并）+ `DictSelect.vue` + `DictTag.vue` + `DictsView.vue` + 路由与二级导航 + i18n 多语言 + 模拟器适配。
6. 测试: `Server.IntegrationTests`（门禁、并发冲突、防 ABA、封闭字典拦截、引用保护、快照读写缓存、Outbox 实时事件）+ `Contract.Tests`（矩阵、目录、OpenAPI、Realtime Schema）+ 前端组件与单元测试。

## 验收

- 管理员可在 HMI 查看字典类型及明细，新增、修改与删除字典项（全门禁与审计闭环）；
- 封闭类型 `MaterialKind` 禁止新增或删除明细；核心项禁止停用；
- 携带旧 `TypeInstanceId` 的写命令被安全拒绝（`TypeInstanceMismatch`），杜绝同名重建 ABA 风险；
- 尝试删除已被物料引用的计量单位被安全拒绝（`DictItemReferencedByMaterial`）；
- 并发快照读写在写操作后读到最新快照，跨实例与过时读请求不污染最新缓存；
- 前端通用组件 `<DictSelect />` 和 `<DictTag />` 正常工作（停用项置灰、未知代码报警、多语言正确回落）；
- `eng/evidence.ps1`（Full Profile）全绿并生成正式 Evidence。

## 状态

Implemented —— 经过完整的后端集成测试、前端单元与组件测试、契约漂移检查及端到端编译验证，本规格已完整实现。
