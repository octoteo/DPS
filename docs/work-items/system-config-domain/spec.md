---
documentId: DPS-WI-SYSTEM-CONFIG-DOMAIN
title: 系统参数域（完整参数配置 + 部署参数只读投影 + 登录热消费）
version: 1.0.0
status: InProgress
canonical: false
---

# 系统参数域

## 目标

对标成熟后台管理框架（Admin.NET SysConfig 模式）补齐 DPS 缺失的"参数配置"域：

1. **系统参数**：在线可改的运行时参数（编码/名称/值/分组/内置保护/排序/备注），
   全部写操作走 Command 管道（审计、幂等、reason+再认证门禁、乐观并发）。
2. **部署参数**：appsettings 生效值只读投影（Security/Runtime/Communication/Persistence/
   Release/Recipes:SiteConstraints），明确"由部署配置持有，修改走受控变更流程"。
3. **热消费**：登录流程消费两个内置参数（会话时长覆盖、单设备登录撤销旧会话），
   读取 fail-closed（缺失/非法回落 appsettings 默认）。
4. SettingsView 从 Unconfigured 占位重构为两区真实数据页。

取代 `System.UpdateSettings`（PlannedDisabled 占位，保持不激活）。

## 门禁语义（与 operation-gate-matrix 一致）

| 命令 | 权限 | 风险 | Reauth | Reason | ExpectedVersion | targetStateEvidence | 运行态 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| SystemConfig.Save | System.Configure | High | 是 | 是 | 更新时必须命中 RowVersion | 是 | Ready/Paused/Maintenance |
| SystemConfig.Delete | System.Configure | High | 是 | 是 | 否（按 code 删除） | 是（存在且非内置） | Ready/Paused/Maintenance |

## 业务规则

- code 唯一且创建后不可变；value 以字符串存储，消费方按类型解析，解析失败回落默认。
- is_system=true（内置参数）：禁止删除（`SystemConfigIsProtected`）；值可改（走全门禁）。
- 内置种子（迁移 0018，仅含真实消费者）：
  - `security.session.lifetimeMinutes`（int，默认 480）：登录时覆盖会话时长。
  - `security.login.singleDeviceEnabled`（bool，默认 false）：登录时撤销该用户其余活动会话
    并中断其 SignalR 连接。
- 自定义参数（is_system=false）可增改删。
- 部署参数只读：不接受任何在线写。

## 构件

1. Contracts：`SystemConfigResponse`/`SystemConfigsResponse`/`DeploymentSettingsResponse`；
   `SystemConfigSavePayload`/`SystemConfigDeletePayload`。
2. Application：`ISystemConfigStore`（CRUD+乐观版本）+ `ISystemConfigReader`（缓存读取+写透失效）。
3. Persistence：迁移 0018（system_configs 表+内置种子）；`SqlSugarSystemConfigStore`。
4. Server：`SystemConfigSaveCommandExecutor`/`SystemConfigDeleteCommandExecutor` +
   门禁证据提供者 + Policy Catalog + DI + OpenAPI 登记；`SystemConfigEndpoints`
   （GET /api/v1/system/configs 分页、GET /api/v1/system/deployment-settings）。
5. Identity：`IDpsSessionStore.RevokeAllForUserAsync`（单设备登录消费）+ 登录端点接线两个热参数。
6. 前端：contracts+zod+query-client+query-access；command-gates +2；SettingsView 两区重构。
7. 机器契约：operation-gate-matrix commandPolicies +2（Active 29→31）；openapi/api-types 重生成；
   traceability 同步。
8. 测试：Server.IntegrationTests SystemConfigCommandTests（保存/版本冲突/内置保护/403/
   分页/部署投影/单设备登录撤销/会话时长热覆盖）+ Contract 矩阵计数 + 前端 SettingsView 组件测试。

## 验收

- 管理员可在 HMI 查看分组参数列表，新增/编辑/删除自定义参数（全门禁+审计）；
  内置参数值可改、不可删。
- 修改 `security.session.lifetimeMinutes` 后新登录会话时长即时生效（无需重启）。
- 开启 `security.login.singleDeviceEnabled` 后同一账号二次登录撤销旧会话并中断其连接。
- 部署参数区展示 appsettings 真实生效值且无写入口。
- 门禁：无 System.Configure 403、缺 reason/再认证拒绝、版本冲突 409、删除内置拒绝。
- `eng/evidence.ps1`（Full）全绿后生成 Evidence。

## 待决策项跟踪

- PRD 回写：已在 PRD 补齐"系统参数与配置"能力域验收条目（`CFG-001..004`）及 Code/API Mapping，并在 `contracts/traceability.json` 建立 `TRACE-SYSTEM-CONFIG` 映射，消除长期规格缺失。
- 后续键扩展：日志保留天数（`audit.retentionDays`）等更多内置键随 log-center 波次引入（坚持有真实消费者才建键原则）。

## 状态

ReadyForVerification —— 实现、集成测试、组件测试及长期规范回写已全部就绪，执行 Canonical Verify 与 Evidence 验证。
