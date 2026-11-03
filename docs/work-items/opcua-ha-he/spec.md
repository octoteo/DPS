# Work Item: OPC UA 通信机制高可用（HA）与高扩展（HE）架构加固 (`opcua-ha-he`)

- **Work Item ID**: `opcua-ha-he`
- **状态 (Status)**: `Implemented`
- **分支规范**: `refactor/opcua-ha-he`
- **事实源与关联文档**:
  - [主 PRD](../../product/prd.md)
  - [主 SAD](../../architecture/sad.md)
  - [AGENTS 工程规范](../../../AGENTS.md)
  - [OPC UA HA/HE 计划](../../../.gemini/antigravity/brain/b15cb139-741c-4cfd-a50f-7c2aa8783eb0/opc_ua_ha_he_plan.md)

---

## 1. 目标与范围 (Goals & Scope)

### 1.1 业务与工程目标
1. **[P1] 断线失鲜真实性保证与缓存防御**：
   - 修复 `DeviceStateStore.MarkDeviceStale` 篡改 `ReceivedAt` 的缺陷，完整保留底层真实的物理数据采样时间戳；
   - 修复 `DeviceIoService.ReadFromCache` 忽略 `Freshness` 状态的漏洞，显式阻断处于 `Stale` 状态的内存快照读取，杜绝过期数据被“洗白”为 `Good/Fresh`。
2. **[P1] 迟到数据屏障与失效 Epoch 封存**：
   - 在 `DeviceStateStore` 建立 Epoch 封存门禁机制（`SealedEpoch`）；
   - 设备发生断线失鲜时原子封存当前 Epoch，严格丢弃并发队列中残余的同 Epoch 迟到数据，彻底杜绝已断线设备点位被旧数据意外刷新为 `Fresh`。
3. **[P1] 有界异步安全会话清理，根除 PLC Session 残留**：
   - 修复故障熔断与直接 `Dispose` 导致绕过 OPC UA 协议级 `CloseSession` 的严重缺陷；
   - 在连接关闭路径中引入有界超时（Timeout-bounded）的异步优雅关闭流程，向服务端显式发送 `CloseSession` 请求注销 Session，最终兜底 `Dispose`，保证 Server 端活跃 Session 计数准确归零，杜绝打爆 PLC 资源配额。
4. **[P1] 凭证仅保存引用，根除明文密码泄露**：
   - 依据 Canonical 规范“凭证仅保存引用（Secret Reference）”，严禁在设备台账配置（`ExtraOptions`）中存储明文密码字段（检测到明文 `password` 直接配置报错拒绝）；
   - 密码认证重构为基于秘密引用（`passwordSecretRef`）；
   - 在 API 查询端点（`DeviceEndpoints`）实施防御性脱敏，确保调用方无法窃取敏感凭据。
5. **规范化双提交交付闭环**：
   - 依据工程规则第 5 条与第 6 条，完成正式 Work Item 规范与测试覆盖；
   - 通过 `eng/evidence.ps1 -WorkItemId opcua-ha-he -Profile Full` 在干净工作区生成可信 Evidence，执行纯粹的 Evidence Commit 交付。

### 1.2 非目标 (Non-Goals)
- 不废弃现场明确采用的 `Anonymous + None/None` 生产通信配置；
- 不改变现有的 Single Writer 写入与设备命令派发机制；
- 不改动与 OPC UA 通信无关的数据库 Migration 结构。

---

## 2. 关键决策与架构设计 (Key Decisions)

1. **缓存读取 Respect Freshness 铁律**：
   `DeviceIoService.ReadFromCache` 读取内存快照时，先校验 `entry.Freshness`。若为 `DeviceFreshness.Stale`，必须无条件抛出 `DeviceIoException(DeviceIoFaultKind.Stale, ...)`，严禁仅以时间差 `age` 覆盖计算出伪 `Fresh`。
2. **Epoch 封存与屏障（Epoch Sealing Barrier）**：
   当设备脱离正常运行态进入 `Reconnecting` 或 `Faulted` 时，调用 `_store.MarkDeviceStale(deviceId, staleAt, reason, epoch)`。`DeviceStateStore` 将该设备的当前 Epoch 记录为 `SealedEpoch`。后续所有版本数据只要其 `ConnectionEpoch <= SealedEpoch`，一律拒绝入库。新连接重新建连并递增 Epoch 后，自动解封。
3. **会话两阶段优雅收敛（Graceful Session Tear-Down）**：
   `OpcUaConnection` 在被标记为断开或调用 `CloseAsync` 时，首先安全移除订阅并注销 KeepAlive，然后在有限超时（1000ms）内尝试调用 `session.CloseAsync(...)` 向服务端告知会话销毁；在 `finally` 块中始终保证调用 `session.Dispose()`，实现优雅关闭与快速释放的统一。
4. **凭据引用模式（Secret Reference Paradigm）**：
   OPC UA 台账配置仅允许配置 `passwordSecretRef`（例如环境变量或密钥库标识），禁止直接传 `password` 字符串。`DefaultOpcUaUserIdentityFactory` 负责从引用解析实际凭据，彻底杜绝数据库明文持久化与 API 泄露。

---

## 3. 验收标准与验证矩阵 (Acceptance Criteria)

1. **缓存失鲜读取防线验证**：
   在 `DeviceIoServiceTests` 或探针中，过期数据在失鲜前后读取，均严密抛出 `DeviceIoException(DeviceIoFaultKind.Stale)`，绝不再返回 `Good/Fresh`。
2. **迟到数据封存验证**：
   在设备处于 `Faulted/Reconnecting` 期间，向数据通道投递当前 Epoch 的排队旧数据，`UpdateAsync` 严格返回 `false`，点位快照保持 `Stale`。
3. **Server Session 归零验证**：
   在 `OpcUaConnectionIntegrationTests` 中，模拟正常关闭与故障熔断清理，断言服务端 `_server.CurrentInstance.SessionManager.GetSessions().Count()` 确定性降为 0。
4. **凭证脱敏与安全门禁验证**：
   - 传入明文 `password` 时启动或配置报错拒绝；
   - 传入 `passwordSecretRef` 正常解析；
   - 查询 `/api/v1/devices` 接口无法获取明文凭据。
5. **Canonical 全量验证**：
   通过 `eng/evidence.ps1 -WorkItemId opcua-ha-he -Profile Full` 并在 `docs/work-items/opcua-ha-he/evidence.json` 中完整留存证据。
