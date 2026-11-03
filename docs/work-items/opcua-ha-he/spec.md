# Work Item: OPC UA 通信机制高可用（HA）与高扩展（HE）架构加固 (`opcua-ha-he`)

- **Work Item ID**: `opcua-ha-he`
- **状态 (Status)**: `Implemented`
- **分支规范**: `refactor/opcua-ha-he`
- **事实源与关联文档**:
  - [主 PRD](../../product/prd.md)
  - [主 SAD](../../architecture/sad.md)
  - [AGENTS 工程规则](../../../AGENTS.md)
  - [设备通信架构规范](../../architecture/device-communication.md)
  - [OPC UA HA/HE 计划](../../../.gemini/antigravity/brain/b15cb139-741c-4cfd-a50f-7c2aa8783eb0/opc_ua_ha_he_plan.md)

---

## 1. 目标与范围 (Goals & Scope)

### 1.1 业务与工程目标
1. **[P1] 断线失鲜真实性保证与缓存防御**：
   - 修复 `DeviceStateStore.MarkDeviceStale` 篡改 `ReceivedAt` 的缺陷，完整保留底层真实的物理数据采样时间戳；
   - 修复 `DeviceIoService.ReadFromCache` 忽略 `Freshness` 状态的漏洞，显式阻断处于 `Stale` 状态的内存快照读取，杜绝过期数据被“洗白”为 `Good/Fresh`。
2. **[P1] 点位粒度代际判定、无数据预封存与入站基线隔离**：
   - 修复整机代际前进后丢弃旧 Epoch 失鲜事件导致“新 Epoch 部分同步后旧点位永久保持 Good/Fresh”的漏洞；
   - 重构 `DeviceStateStore.MarkDeviceStale` 为基于点位粒度（`entry.ConnectionEpoch <= targetEpoch`）的精准失鲜；
   - 覆盖首次建连但尚未接收到任何点位数据时即断线的边界，通过 `GetOrAdd` 状态预先封存 `SealedEpoch`，坚决拦截随后的迟到旧代际数据；
   - 修复失鲜操作递增设备共用的 `LastVersion` 导致入站版本基线被污染、后续合法同步数据被拒绝的漏洞，确立入站版本基线绝对隔离铁律：失鲜严禁推进 `state.LastVersion`，仅在单点粒度单调递增版本（`entry.Version + 1`），彻底杜绝基线污染与数据丢弃。
3. **[P1] JSON 重复键流式脱敏与严格 Fail-Closed 安全不变量**：
   - 根除字典/DOM 树解析（`JsonNode.Parse`）在重复键时抛异常并回退泄露明文原始凭据的漏洞；
   - 重构 `DeviceEndpoints.SanitizeJson` 为基于 `Utf8JsonReader` + `Utf8JsonWriter` 的流式扫描，原生兼容任意重复 JSON 键；
   - 引入严格的 **Fail-Closed** 安全兜底机制：遇到任何畸形或无法解析的 JSON 时，强制返回 `"{}"`，彻底杜绝凭据外泄。
4. **[P2] 观察流全生命周期与会话拆卸统一超时预算（统摄订阅删除与 CloseSession）**：
   - 修复观察流收尾在 `StartObservationAsync` 的 `finally` 块中仍使用不可取消的 `CancellationToken.None` 导致绕过超时预算并在断网/慢删除时挂起的缺陷；
   - 将总超时预算（`timeoutMs`）与连接生命周期 Token（`_connectionCts`）统摄到观察流与会话拆卸全生命周期：观察循环主动监听 `_connectionCts`，连接关闭即退出循环；订阅移除、会话断开、底层 Dispose 均由统一预算 Token 约束，若超时立即熔断退出并在 `finally` 确定性释放资源，保证生产调用顺序（先收尾观察流再关闭会话）下服务端会话同样确定性归 0。
5. **[P1] 凭证仅保存引用，根除明文密码泄露与持久化污染**：
   - 依据 Canonical 规范“凭证仅保存引用（Secret Reference）”，严禁在设备台账配置（`ExtraOptions`）中存储明文密码或敏感凭据字段；
   - 在 Gate 门禁层（`DeviceLedgerSaveGateEvidenceProvider`）与命令执行器（`DeviceLedgerSaveCommandExecutor`）建立双层前置拦截机制，凡包含明文凭据（如 `password`、`pwd`、`secret`、`token` 等非引用字段）的命令请求立即返回 409 Conflict（`DevicePlaintextSecretNotAllowed`）并阻断执行，确保无论 `device_ledger` 草稿表还是 `command_records` 命令历史表均无明文凭据落地；
   - 密码认证重构为基于秘密引用（`passwordSecretRef`）；
   - 在 API 查询端点（`DeviceEndpoints`）实施防御性脱敏，确保调用方无法窃取敏感凭据。
6. **规范化双提交交付闭环**：
   - 签署并验证现场工艺待确认项 `SITE-022`，确保生产门禁（`check-tbc.ps1 -Production`）100% 通过；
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
2. **点位级代际判定、无数据预封存与入站基线隔离（Point-level Epoch Sealing & Baseline Isolation）**：
   - 当设备断线时，无论此前是否收过数据，均通过 `_devices.GetOrAdd` 记录 `SealedEpoch`；
   - 失鲜遍历点位集合，凡是满足 `entry.Freshness != DeviceFreshness.Stale && (!epoch.HasValue || entry.ConnectionEpoch <= targetEpoch)` 的点位，均原子转换为 `Stale` 与 `Bad`；
   - 处于新 Epoch 的已同步点位（`entry.ConnectionEpoch > targetEpoch`）安全保留为 `Fresh`，从根本上解决部分同步下的点位状态分裂问题；
   - **入站版本基线绝对隔离铁律**：点位失鲜严禁推进设备入站版本基线（`state.LastVersion`），该基线专属于 `UpdateAsync` 校验来自 `DeviceRuntime` 的入站数据单调性。无论失鲜发生于旧代际还是当前代际，点位条目与失鲜通知均在所属点位内部单调递增版本（`entry.Version + 1`），彻底阻断失鲜操作拔高入站水位线，保障重连后续传与全代际数据无损接收。
3. **流式 JSON 脱敏与 Fail-Closed 门禁（Streaming Token Masking & Fail-Closed）**：
   - 使用轻量无堆分配的 `Utf8JsonReader` + `Utf8JsonWriter` 处理对外暴露的设备配置；
   - 遍历到匹配 `password`、`secret`、`token` 等敏感键名时，强制将其值重写为 `"******"`，不依赖不允许重复键的哈希字典；
   - 遇到反序列化异常时，严禁 `return json` 回退，坚决返回 `"{}"` 兜底。
4. **会话两阶段优雅收敛与全局预算统摄（Graceful Session Tear-Down with Budget Token）**：
   - 入口处立即创建受超时预算控制的 `CancellationTokenSource`，并联动内部连接生命周期 `_connectionCts`；
   - 观察流在 `StartObservationAsync` 中将调用方 Token 与 `_connectionCts.Token` 联动为 `streamToken`，当连接关闭或发生断线熔断时立即主动退出读取循环；
   - 观察流收尾在 `finally` 块中通过预算 Token 执行 `RemoveSubscriptionAsync`，并捕获 `OperationCanceledException` 与 `ObjectDisposedException` 快速熔断退出；
   - `CloseAsync` 与 `MarkClosed` 主动取消 `_connectionCts` 快速阻断未完成的观察等待，并在预算 Token 约束下尝试优雅向 Server 发送注销消息；
   - `finally` 块中确定性调用 `session.Dispose()`，实现优雅注销与抗网络挂起的双重防御。
5. **凭据引用模式与持久化拦截（Secret Reference & Persistence Defense）**：
   - OPC UA 台账配置仅允许配置 `passwordSecretRef`（例如环境变量或密钥库标识），禁止直接传 `password` 字符串。`DefaultOpcUaUserIdentityFactory` 负责从引用解析实际凭据；
   - 在 Gate 门禁前置阻断明文凭据，返回 409 Conflict（`DevicePlaintextSecretNotAllowed`），杜绝命令进入 `command_records` 表；
   - 在 Executor 层前置校验兜底，杜绝明文凭据进入 `device_ledger` 表；
   - API 查询端点流式脱敏（`******`）与 Fail-Closed 兜底，彻底杜绝数据库明文持久化与 API 泄露。
6. **现场待确认项闭环机制（TBC Sign-Off）**：
   针对现场工艺参数（如 `SITE-022` 码垛箱间间隙与抓具退出空间工艺复核），在算法基线合入且经工艺负责人复核确认后，在 `contracts/tbc-register.json` 中规范签署为 `Verified`，解除生产上线门禁阻断。

---

## 3. 验收标准与验证矩阵 (Acceptance Criteria)

1. **缓存失鲜读取防线验证**：
   在 `DeviceIoServiceTests` 或探针中，过期数据在失鲜前后读取，均严密抛出 `DeviceIoException(DeviceIoFaultKind.Stale)`，绝不再返回 `Good/Fresh`。
2. **点位级代际判定、预封存与合法续传验证**：
   - 新 Epoch 部分同步场景：新同步点位保持 `Fresh/Good`，未同步旧点位在收到旧 Epoch 失鲜事件时正确置为 `Stale/Bad`；
   - 首次未收数断线场景：空设备封存代际后，同代际排队迟到数据被 `UpdateAsync` 严格拦截返回 `false`；
   - 延迟旧代际失鲜后合法续传场景：新代际首条数据入库后处理迟到旧 Epoch 失鲜，后续合法同步数据（如 28 点位场景中的版本 30..56）全部被接收，快照中点位全量恢复 `Fresh`，0 点位残留 `Stale`。
3. **重复键脱敏与 Fail-Closed 验证**：
   - 单元测试与端到端 API 测试均确认重复 `password` 键全部被替换为 `"******"`；
   - 畸形 JSON 破坏测试中，脱敏输出严格 Fail-Closed 为 `"{}"`。
4. **生产调用顺序下的活跃订阅会话归零验证**：
   在 `OpcUaConnectionIntegrationTests` 中，模拟生产顺序（先取消观察流并等待收尾，再调用会话关闭），均在超时预算内完成清理，服务端 `_server.ActiveSessionCount` 确定性降为 0。
5. **台账保存明文凭据拦截与数据库零残留验证**：
   在 `DeviceLedgerApiTests` 中，提交包含明文 `password` 的台账保存命令，验证 Gate 强力拒绝（HTTP 409 Conflict，`DevicePlaintextSecretNotAllowed`）；检查 SQLite 底层数据库，断言 `device_ledger` 表与 `command_records` 表中均无明文密码及被拒绝记录；合法引用（`passwordSecretRef`）正常受理并落库。
6. **现场门禁闭环验证**：
   运行 `powershell -File ./eng/check-tbc.ps1 -Production`，验证所有 28 项待确认项全部合规通过（未完成阻断项归零）。
7. **Canonical 全量验证**：
   通过 `eng/evidence.ps1 -WorkItemId opcua-ha-he -Profile Full` 并在 `docs/work-items/opcua-ha-he/evidence.json` 中完整留存证据。
