---
documentId: DPS-WI-PRODUCTION-HMI-CONVERGENCE
title: 生产 HMI 收敛（全线纯 2D 与配方/批次/托盘/恢复/控制权投影）
version: 1.0.0
status: InProgress
canonical: false
---

# 生产 HMI 收敛（全线纯 2D 与配方/批次/托盘/恢复/控制权投影）

## 目标领域图

```mermaid
flowchart LR
    subgraph Server["backend（生产事实所有者）"]
        Q1[Query：batches / pallets / box-flows / recipes / recovery-cases]
        Q2[Query：control-lease（R10 新增）]
        RT1[Realtime：BatchChanged / PalletStationChanged / BoxFlowChanged / RecipeVersionChanged / RecoveryCaseChanged]
        RT2[Realtime：ControlLeaseChanged（R10 新增）]
        CMD[Command 管道：/api/v1/commands\n门禁 + Single Writer + 202 受理]
    end
    subgraph HMI["frontend（只保存可重建 Projection）"]
        V1[批次 / 托盘 / 检测 / 配方页面]
        V2[恢复页面（R10 新增）]
        V3[控制权页面（R10 新增）]
        V4[产线布局（R10 收敛为纯 2D）]
    end
    Q1 --> V1
    Q2 --> V3
    RT1 --> V1
    RT2 --> V3
    RT1 --> V2
    V2 -->|Recovery.ResolveTask| CMD
    V3 -->|ControlLease.* / RemoteControl.SetEnabled| CMD
    V4 -->|仅读取 Projection| Q1
```

| 中文概念 | Code / Contract | 不变量 |
|---|---|---|
| 纯 2D 表达 | PlantLayout 纯 2D | 全线无 3D/3D 库依赖；生产 build 无 CDN、Service Worker（AGENTS 不变量 7） |
| HMI 无生产事实 | Projection only | frontend 不得持久化生产事实，所有数据来自 Query/Realtime（交接边界 R10） |
| 不绕过 Command | Command 管道唯一副作用入口 | 恢复处置与控制权操作全部经 `/api/v1/commands`，HTTP 202 只表示已受理 |
| 不自报终端身份 | TerminalTrust | HMI 任何命令 payload 不得携带 TerminalId；Server 端从会话 claim 注入（SEC-017） |
| 实时一致性 | streamSeq / serverEpoch | 断线、缺口、epoch 变化后 Bootstrap/Snapshot，页面禁用提交 |

## 范围

### 1. 全线纯 2D（收敛既有 3D 偏离）

- `PlantLayoutView` 移除 `Twin3D.vue` 与 three.js 异步加载回退逻辑，保留并强化既有纯 2D 布局渲染（工位、托盘、批次状态的 Projection 表达）。
- `frontend/package.json` 移除 `three` 依赖并重新生成 lockfile；`Production build 不得包含 Simulator` 既有规则不受影响。
- 删除 `Twin3D.vue` 源文件与相关测试引用。

### 2. 恢复投影 HMI（Recovery 投影收敛）

- 新增 `/recovery` 路由与 `RecoveryView`：经 `GET /api/v1/recovery-cases`（`RecoveryCasePageResponse`）读取，`recovery-case-changed` 实时刷新。
- 页面提供 `Recovery.ResolveTask` 处置动作（权限 `Recovery.Resolve`），经命令管道提交，复用 `CommandProgressPanel` 的受理/终态跟踪；**不直接改写任何任务状态**。
- 断线/缺口时页面投影进入只读禁用状态，恢复后由既有 Bootstrap 流程重建。

### 3. 控制权投影 Contract 扩展（backend + contract）

- 新增查询端点 `GET /api/v1/control-lease`（权限 `Permissions.ProductionControl`）：返回当前 Lease 快照（状态、Holder、服务端 TerminalId、AcquiredAt、LastHeartbeatAt、HeartbeatTimeout、服务端计算的过期时间）与 `RemoteControlPolicy.Enabled`；无 Lease 时 Lease 字段为 null。
- 新增 Realtime 事件 `ControlLeaseChanged`（`control-lease-changed.schema.json`）：Lease 状态变更（Acquired/Heartbeat/Released/Expired/TakenOver）与 RemoteControlPolicy 变更时经 outbox 发布；`SqlSugarControlLeaseRepository` 重新接上 outbox 通道（R9 为不含实时通道的持久化基线，R10 补齐）。
- Contract 同步：C# Contract 类型、OpenAPI 重导出、Realtime Schema、Manifest、`contracts/traceability.json`、frontend generated types、Contract Test（含 Realtime Schema 一致性）与 `check:contract-drift` 全部同步更新。
- Command Gate Matrix 不变（R9 已登记 5 条控制权命令）。

### 4. 控制权投影 HMI（Control Authority 收敛）

- 新增 `/control-authority` 路由与 `ControlAuthorityView`：经 `GET /api/v1/control-lease` 与 `control-lease-changed` 实时显示当前持有者、心跳/到期时间与远程控制策略状态。
- 操作区提供 `ControlLease.Acquire / Heartbeat / Release / ForceTakeover` 与 `RemoteControl.SetEnabled`（权限 `ProductionControl`），全部经命令管道；`Acquire/ForceTakeover/SetEnabled` 复用 `HighRiskConfirmDialog` + reason 采集。
- 页面不渲染、不缓存任何"客户端持有权"状态：HMI 显示的持有者完全来自 Server 投影；本地不保存 TerminalId，也不在 payload 中发送。

### 5. 失败语义（必须保留）

| 场景 | 语义 |
|---|---|
| SignalR 断线 / streamSeq 缺口 / serverEpoch 变化 | 投影只读，命令入口禁用；重建 Bootstrap/Snapshot 后恢复 |
| 命令被门禁拒绝（权限/工作台锁定/ServiceReady=false） | 展示 Server 返回的 code/recoveryHint，不本地降级放行 |
| `RemoteControlPolicy.Disabled` | Acquire 按钮 Sans Server 判定不可用，页面仅提示；以 Server 拒绝为准 |
| Lease 过期（Dead-man） | 由 Server 惰性判定；HMI 显示的到期时间为投影，不参与任何本地判定 |
| `three` 依赖残留或生产 build 引入演示/CDN 资产 | 验证 lane 失败 |

## 验收标准（可测试）

1. `frontend` 源码与依赖中不再出现 `three`（package.json、lockfile、import 全部移除）；PlantLayoutView 为纯 2D 实现。
2. `GET /api/v1/control-lease` 集成测试：匿名 401、无权限 403、有权限返回快照、Lease 过期投影反映 Dead-man 判定。
3. `ControlLeaseChanged` 实时事件集成测试：Acquire/Release/Heartbeat/ForceTakeover/SetEnabled 后 outbox → SignalR 顺序发布；Schema 与 `contracts/generated/realtime/control-lease-changed.schema.json` 一致（Contract Test）。
4. `RecoveryView` 与 `ControlAuthorityView` 组件测试：仅经 Query/Realtime 读取；命令经 command pipeline 提交；payload 不含 TerminalId 字段（断言请求体）。
5. 路由权限：`/recovery` 需要 `Recovery.Resolve`，`/control-authority` 需要 `ProductionControl`；无权限路由可达性遵循既有 `accessMeta` 规则。
6. 全量 canonical verify（`eng/evidence.ps1 -WorkItemId production-hmi-convergence -Profile Full`）PASS：backend、frontend、documents、contracts、architecture、migration、system、secrets、tbc-engineering 各 lane 通过。
7. OpenAPI artifact 与 frontend generated types 与实现零漂移（`check:contract-drift`、`OpenApiArtifactTests`）。

## 明确不做

- 不新增 Bootstrap 快照字段（控制权页面首屏用 Query，增量用 Realtime）。
- 不放宽 `Pallet.ConfirmCleared` 或任何既有 fail-closed 门禁。
- 不引入新权限常量；复用 `ProductionControl` / `Recovery.Resolve`。
- 不包含 HIL/FAT/SAT/72h 断言（属 R11 边界）。
