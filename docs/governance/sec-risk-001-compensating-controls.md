# SEC-RISK-001 补偿控制证据清单

- 文档状态：Draft / Evidence Collection
- 风险编号：SEC-RISK-001
- 关联 ADR：[ADR-0003 LAN HTTP 安全偏离](../adr/0003-lan-http-security-deviation.md)
- 关联签署模板：[sec-risk-001-sign-off-template.md](./sec-risk-001-sign-off-template.md)
- 关联门禁：[Phase 0 偏离登记与门禁 §3.2 最低补偿控制证据](./phase-0-deviations-and-gates.md)
- 默认占位符：`TODO_SITE_CONFIRMATION`
- 日期：2026-08-14

> 本清单细化 [phase-0-deviations-and-gates.md](./phase-0-deviations-and-gates.md) §3.2 的 9 项最低补偿控制证据要求。每项控制必须提供证据工件、检查方法和当前状态。所有现场相关证据在签署完成前保持 `TODO_SITE_CONFIRMATION`；测试覆盖类证据已实际核查现有测试文件并标注覆盖情况。

## 1. 证据状态定义

| 状态 | 含义 |
| --- | --- |
| `TODO_SITE_CONFIRMATION` | 需现场采集与签署，未签署前不得进入 Production。 |
| `Pass` | 证据已采集并通过检查，可进入签署。 |
| `SITE Blocked` | 现场条件不满足，需附缓解措施并由 `RiskOwner` 确认。 |
| `覆盖不足，需补充` | 现有测试覆盖不完整，需补充测试用例后才能作为签署证据。 |
| `需验证现有覆盖` | 已有相关测试，但需进一步核查覆盖完整性。 |

## 2. 补偿控制证据矩阵

| # | 控制 | 必需证据 | 检查方法 | 当前状态 |
| --- | --- | --- | --- | --- |
| CC-01 | 独立 OT VLAN | 网络拓扑图、交换机/路由 ACL 配置、现场检查记录 | 现场检查记录、端口扫描；OT VLAN 不与办公网或互联网路由互通 | `TODO_SITE_CONFIRMATION` |
| CC-02 | Windows Firewall Allowlist | 导出规则、端口扫描结果、批准客户端清单 | `netsh advfirewall export`、`nmap` 扫描；仅允许批准客户端地址访问服务器端口 | `TODO_SITE_CONFIRMATION` |
| CC-03 | HttpOnly + SameSite=Strict Cookie | Integration Test、浏览器 Cookie 审计 | 现有测试 `SecurityHardeningTests.cs` | 覆盖不足，需补充 |
| CC-04 | Anti-forgery | 跨站/缺 Token/错误 Token 测试 | 现有测试覆盖 | 覆盖不足，需补充 |
| CC-05 | RBAC 与后端逐命令授权 | 角色矩阵、直接 API 越权测试 | `operation-gate-matrix.json` + 现有测试 | 覆盖不足，需补充 |
| CC-06 | CommandId/ExpectedVersion/Audit | Idempotency、Conflict、Audit Contract Test | 现有测试覆盖 | 覆盖不足，需补充 |
| CC-07 | PLC/Server Mode、Quality、State、Interlock | HIL/FAT 负向测试 | HIL 证据 | `SITE Blocked` |
| CC-08 | Manual/Jog Hold Watchdog | Disconnect、PointerCancel、WindowBlur、Server Timeout 测试 | 现有测试覆盖 | 覆盖不足，需补充 |
| CC-09 | 可切换 HTTPS | 配置验证、证书 Runbook 或 PoC | 配置文件验证 | `TODO_SITE_CONFIRMATION` |

## 3. 控制详细要求

### CC-01 独立 OT VLAN

- **必需证据**：
  1. 网络拓扑图（标注 OT VLAN、办公网、互联网边界）。
  2. 交换机/路由 ACL 配置导出文件（Version/SHA256）。
  3. 现场检查记录（检查人、日期、签名）。
- **检查方法**：
  1. 现场检查 OT VLAN 与办公网/互联网无路由互通。
  2. 端口扫描验证 OT VLAN 边界隔离（从办公网扫描 OT VLAN 应不可达）。
- **当前状态**：`TODO_SITE_CONFIRMATION`
- **签署前要求**：证据 Version/SHA256 进入签署工件 `CompensatingControlEvidence` 字段。

### CC-02 Windows Firewall Allowlist

- **必需证据**：
  1. Windows Firewall 规则导出（`netsh advfirewall export`）。
  2. 端口扫描结果（`nmap` 或等价工具）。
  3. 批准客户端清单（IP/CIDR，与签署模板 `ApprovedClientRange` 一致）。
- **检查方法**：
  1. 比对 Firewall 规则与批准客户端清单一致。
  2. 从非批准客户端地址扫描服务器端口应被拒绝。
- **当前状态**：`TODO_SITE_CONFIRMATION`
- **签署前要求**：Firewall 规则 Hash 与 `ApprovedClientRange` 双向校验通过。

### CC-03 HttpOnly + SameSite=Strict Cookie

- **必需证据**：
  1. Integration Test 验证 Cookie 属性（`HttpOnly`、`SameSite=Strict`）。
  2. 浏览器 Cookie 审计记录（DevTools 或自动化抓包）。
- **检查方法**：核查 `backend/tests/Domec.DPS.Server.IntegrationTests/SecurityHardeningTests.cs`。
- **现有覆盖核查**：
  - `SecurityHardeningTests.cs` 使用 `TestCookieJar` 捕获和处理 Cookie（如 `DPS.Session`、Antiforgery Cookie），并验证会话生命周期、撤销、过期、SecurityStamp 失效等行为。
  - **缺口**：测试用例未显式断言 Cookie 的 `HttpOnly` 或 `SameSite=Strict` 属性。`TestCookieJar.Capture` 仅解析 `name=value`，未解析 `HttpOnly`/`SameSite` 属性字段。
- **当前状态**：覆盖不足，需补充
- **补充建议**：新增测试用例，断言登录与 Antiforgery 响应的 `Set-Cookie` 头包含 `HttpOnly` 和 `SameSite=Strict`（HTTP 模式下 `Secure` 缺失需在风险报告中持续可见）。

### CC-04 Anti-forgery

- **必需证据**：
  1. 跨站请求测试（CSRF 防护生效）。
  2. 缺 Token 请求被拒绝测试。
  3. 错误 Token 请求被拒绝测试。
- **检查方法**：核查 `backend/tests/Domec.DPS.Server.IntegrationTests/SecurityHardeningTests.cs`。
- **现有覆盖核查**：
  - `SecurityHardeningTests.cs` 在多个用例中调用 `SetAntiforgeryAsync` 获取并设置 Antiforgery token（`/api/v1/security/antiforgery`），表明 Antiforgery 中间件已启用。
  - **缺口**：测试未包含缺 Token、错误 Token 或跨站 Origin 的负向测试用例。所有命令/敏感操作用例都先调用了 `SetAntiforgeryAsync`，没有验证缺失或篡改 token 时的 `400`/`403` 响应。
- **当前状态**：覆盖不足，需补充
- **补充建议**：新增测试用例，覆盖：缺 Antiforgery header 的 POST 命令应被拒绝；错误 token 应被拒绝；跨 Origin 请求应被拒绝。

### CC-05 RBAC 与后端逐命令授权

- **必需证据**：
  1. 角色矩阵（`operation-gate-matrix.json`）。
  2. 直接 API 越权测试（低权限用户访问高权限命令应被 `403` 拒绝）。
- **检查方法**：核查 `backend/tests/Domec.DPS.Contract.Tests/OperationGateMatrixTests.cs` 与 `SecurityHardeningTests.cs`。
- **现有覆盖核查**：
  - `OperationGateMatrixTests.cs` 验证矩阵草稿版本、权限在公共原子目录中、Active 命令与 Server 策略目录精确匹配、High 风险 profile 要求重新认证和原因。这是**矩阵结构一致性**测试，非越权测试。
  - `SecurityHardeningTests.cs` 含 `RuntimeHubRejectsUserWithoutProductionRead`、`PermissionRemovalIsReprojectedWithoutReLogin`、`HubRevalidationAbortsConnectionAfterProductionPermissionRemoval`，覆盖了 Hub/Snapshot 层级的权限拒绝与权限移除投影。
  - **缺口**：缺少逐命令（`commandPolicies` 中每条 Active 命令）的直接 API 越权测试，即低权限用户调用 `System.Ping`/`MaterialSave`/`CapabilitySaveDraft`/`CapabilityActivate` 应被 `403` 拒绝的参数化测试。
- **当前状态**：覆盖不足，需补充
- **补充建议**：新增参数化越权测试，遍历 `operation-gate-matrix.json` 中 Active 命令，对每条命令以无权限用户调用并断言 `403`。

### CC-06 CommandId/ExpectedVersion/Audit

- **必需证据**：
  1. Idempotency 测试（重复 `commandId` 不重复执行）。
  2. Conflict 测试（`expectedVersion` 不匹配时拒绝）。
  3. Audit Contract Test（每条命令产生审计记录）。
- **检查方法**：核查 `backend/tests/Domec.DPS.Contract.Tests/OperationGateMatrixTests.cs` 与 `SecurityHardeningTests.cs`。
- **现有覆盖核查**：
  - `OperationGateMatrixTests.cs` 只验证矩阵中 `requiresExpectedVersion` 字段与 Server 策略目录一致，不执行实际命令。
  - `SecurityHardeningTests.cs` 在 `WorkstationLockIsServerEnforcedUntilPasswordUnlock` 中发送了 `CommandRequest`（含 `Guid.NewGuid()` 作为 `commandId`），但仅验证锁定状态下的 `403`，未验证 Idempotency、Conflict 或 Audit。
  - **缺口**：两个文件均未覆盖 `commandId` 重复执行的 Idempotency、`expectedVersion` 冲突的 `409`、以及审计记录写入的 Contract Test。
- **当前状态**：覆盖不足，需补充
- **补充建议**：在 Contract Tests 或 Integration Tests 中新增 Idempotency（同 `commandId` 二次提交返回原结果）、Conflict（错误 `expectedVersion` 返回 `409`）、Audit（命令执行后审计表/流有对应记录）测试。

### CC-07 PLC/Server Mode、Quality、State、Interlock

- **必需证据**：HIL/FAT 负向测试证据（PLC Mode 不允许时拒绝命令、Quality 非 Good 时拒绝、State 不匹配时拒绝、Interlock 触发时拒绝）。
- **检查方法**：HIL 证据 + FAT 报告。
- **当前状态**：`SITE Blocked`
- **缓解措施要求**：在 HIL/FAT 环境就绪前，`RiskOwner` 必须确认现场不接受无 HIL 证据的 Production 激活；如需临时放行，必须在 `ResidualRisk` 中明确标注并设置更短的 `Expiry/ReviewDate`。

### CC-08 Manual/Jog Hold Watchdog

- **必需证据**：
  1. Disconnect 测试（连接丢失时自动 Stop）。
  2. PointerCancel 测试。
  3. WindowBlur 测试。
  4. Server Timeout 测试。
- **检查方法**：核查现有测试覆盖。
- **现有覆盖核查**：
  - `SecurityHardeningTests.cs` 含 Hub 连接相关测试（`HubRevalidationAbortsConnectionForDisabledAccount`、`HubRevalidationAbortsConnectionAfterProductionPermissionRemoval`、`HubRevalidationAbortsAllConnectionsWhenRealtimeDeliveryIsUnavailable`），覆盖 Hub 连接在中止回调下的行为。
  - **缺口**：未覆盖 Manual/Jog 模式下的 Hold Watchdog 语义——连接丢失自动 Stop、PointerCancel、WindowBlur、Server Timeout 触发 Watchdog 释放/停止的负向测试。
- **当前状态**：覆盖不足，需补充
- **补充建议**：新增 Manual/Jog Hold Watchdog 测试，模拟 Disconnect/PointerCancel/WindowBlur/Server Timeout，断言命令自动 Stop 且审计记录可观察。

### CC-09 可切换 HTTPS

- **必需证据**：
  1. 配置验证（HTTP/HTTPS 切换配置项存在且可生效）。
  2. 证书 Runbook 或 PoC（关联 `SITE-014` HTTPS 证书发行/轮换方案）。
- **检查方法**：配置文件验证 + Runbook 演练。
- **当前状态**：`TODO_SITE_CONFIRMATION`
- **签署前要求**：Runbook 引用 `SITE-014` 签署工件；PoC 演练记录进入 Release Evidence。

## 4. 证据归档要求

1. 每项控制的证据工件必须具备 Version、SHA256、采集人、采集日期。
2. `Pass` 状态证据进入签署模板 `CompensatingControlEvidence` 字段。
3. `SITE Blocked` 项必须在 `ResidualRisk` 中标注缓解措施。
4. `覆盖不足，需补充` 项必须在签署前完成测试补充并重新核查。
5. 证据 Hash 与 Release Manifest 双向关联，进入 Traceability 矩阵。

## 5. 签署前置检查清单

- [ ] CC-01 独立 OT VLAN：`Pass`
- [ ] CC-02 Windows Firewall Allowlist：`Pass`
- [ ] CC-03 HttpOnly + SameSite=Strict Cookie：测试补充后 `Pass`
- [ ] CC-04 Anti-forgery：测试补充后 `Pass`
- [ ] CC-05 RBAC 与后端逐命令授权：测试补充后 `Pass`
- [ ] CC-06 CommandId/ExpectedVersion/Audit：测试补充后 `Pass`
- [ ] CC-07 PLC/Server Mode、Quality、State、Interlock：`Pass` 或 `SITE Blocked` 附缓解措施
- [ ] CC-08 Manual/Jog Hold Watchdog：测试补充后 `Pass`
- [ ] CC-09 可切换 HTTPS：`Pass`

> 以上全部 `Pass`（或 `SITE Blocked` 附缓解措施并经 `RiskOwner` 确认）后，方可进入 [sec-risk-001-sign-off-template.md](./sec-risk-001-sign-off-template.md) §4 签署流程。
