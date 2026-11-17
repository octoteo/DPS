---
documentId: DPS-WI-S1-INSPECTION-RUNTIME
title: S1 检测运行时（读码与称重）
version: 1.0.0
status: Completed
canonical: false
---

# S1 检测运行时（读码与称重）

> [!NOTE] 现场工业硬件协议演进说明 (Site Hardware Protocol Evolution)
> 本工作项早期规划与单机验证基于软件仿真器（`PlcHandshake.V1`）的 `QrReqSeq` / `ScaleReqSeq` 序列号握手协议。  
> 现场对接真实西门子 S7-1500 PLC（`CONVEYOR-01`，`Conveyor.V1`）时，输送线通信已全面重构为符合工业现场规范的**电平边沿到位请求（`Station3011.ScanRequest` / `Station3012.ScaleRequest` 上升沿）**、**数据先行写入（`Barcode`、`GrossWeight`、`NetWeight`、`QualityFlag`）**、**标志在后置位（`ScanDone` / `ScanFailed` / `ScaleDone`）**及**下降沿自动复位清零自愈**的工业级四步握手状态机。上位机不再向真实输送线 PLC 发送任何 `ReqSeq` / `ResultSeq` 序列号。

## 目标领域图

```mermaid
flowchart LR
    PLC[PLC QrReqSeq 到位] --> 触发器[Inspection Trigger Worker]
    触发器 --> 相机副作用[device_outbox\nCAM-01 Trigger]
    相机副作用 --> 相机[CAM-01 LastCode]
    相机 --> 身份[BoxFlow\nBoxFlowId = Barcode]
    身份 --> PLC回写[QrBarcode + QrResultSeq]
    PLC[PLC ScaleReqSeq + Barcode] --> 校验[身份先验证]
    校验 --> 秤副作用[device_outbox\nSCALE-01 ReadStable]
    秤副作用 --> 重量[Weight + Stable + Quality]
    重量 --> 判定[版本化重量策略判定]
    判定 --> 结果[CONTINUE / NG + 原因]
    结果 --> PLC结果回写[WeightResultSeq]
    PLC完成证据[PLC Done 证据] --> 事实提交[业务完成事实]
```

| 中文概念 | Code / Contract | 不变量 |
|---|---|---|
| 单箱流程 | `BoxFlow` | `BoxFlowId = Barcode`，同一活动生产窗口内身份唯一 |
| 读码阶段 | QR Station Stage | 只在二维码到位请求有效时触发 CAM-01；身份持久化后才能回写 PLC |
| 称重阶段 | Scale Station Stage | 必须先验证身份一致，才允许触发 SCALE-01 |
| 重量证据 | `DeviceValue Weight` | `Good + Fresh + Stable` 之外的质量不可作为有效重量 |
| 判定 | `WeightJudgment` | 版本化策略；基准必须唯一解析，歧义即 fail-closed |
| 序列幂等 | `QrReqSeq` / `ScaleReqSeq` / Result Seq | 重复 Seq 不重复触发设备、不产生第二个业务效果 |

## 范围

- 新增 `BoxFlow` Domain 聚合与 S1 阶段状态机（已识别、称重中、已称重、NG、身份异常阻断）。
- 新增 PLC 握手逻辑点契约（`QrReqSeq`、`ScaleReqSeq`、Result Seq、完成证据）与 Inspection Trigger Worker：观察 PLC 点位变化，经 `RuntimeConsistencyGate` 提交业务意图，设备副作用一律走 `device_outbox` 异步派发。
- 提供 `IDeviceSideEffectDispatcher` 真实现（基于 `IDeviceIo` + CodeReader/Scale Profile），替换 `UnavailableDeviceSideEffectDispatcher`；Dispatch 超时或异常进入 `DispatchedButUnknown`，不得伪装成败。
- 读码：`Good/Fresh` 的 CAM-01 结果才可建立 `BoxFlowId = Barcode` 并持久化，之后经 OPC UA 回写 PLC；读码失败、空码、重复身份全部 fail-closed。
- 称重：先验证 PLC Barcode 与 `BoxFlow` 身份一致，再触发 `SCALE-01`；重量必须同时满足新鲜度、`Stable`、`Quality` 与唯一解析基准；按版本化策略输出 `CONTINUE/NG` 及原因，经独立 Result Seq 回写 PLC。
- 完成握手：消费 PLC 物理继续/NG 完成证据后才提交业务完成事实；重复完成反馈幂等。
- 重启恢复：已识别未称重的 BoxFlow 重启后恢复为等待称重到位，不得重复触发 CAM-01（INS-012）。
- 新增 BoxFlow Query Projection、`BoxFlowChanged` Realtime Event 与只读 S1 HMI 视图（重量、偏差、规则版本、判定依据，INS-011）。
- `RecipeProductionSnapshot` 增补发布配方中的标称包装单元重量，使重量基准随批次/周期冻结；wire 变更按契约链同步。
- 在 `0009` 后追加 Migration `0010`（box flows、S1 检测阶段事实、Seq 幂等唯一索引），不修改历史 Migration。

## 非目标

- S2 二次读码与 UPPER/LOWER 路由由 R6 实现；本工作项不触发 CAM-02。
- PickTask、PlaceTask、`HeldByRobot` 与托盘码放由 R7 实现。
- `RecoveryCase`、启动对账与异常人工处置由 R8 实现；R5 的异常路径只阻断并保留事实。
- PLC ICD 的点位 NodeId、位宽、回绕与错误码映射冻结属 `SITE-003`；R5 只实现 DPS 侧逻辑点语义与 Simulator 验证。
- 相机/秤的真实网络与协议参数属 `SITE-002`；Barcode 唯一性现场规则属 `SITE-004`；Barcode 到物料映射属 `SITE-010`。
- 重量判定策略现场公差属 `SITE-001`：策略 `Unconfigured` 时判定 fail-closed，不得输出正常 `CONTINUE`。
- 不把 Simulator Evidence 描述为 HIL、FAT、SAT、72h 或 Production Ready。

## 状态机

```mermaid
stateDiagram-v2
    state BoxFlow {
        [*] --> Identified: 读码 Good/Fresh 且身份持久化
        Identified --> Weighing: ScaleReqSeq 到位且身份一致
        Weighing --> Weighed: 重量有效且判定 CONTINUE 且完成证据已消费
        Weighing --> RejectedNg: 重量有效且判定 NG 且完成证据已消费
        Identified --> IdentityBlocked: 重复 / 错配 / 读码失败
        Weighing --> IdentityBlocked: 身份不一致或结果 Unknown
        Weighed --> [*]
        RejectedNg --> [*]
    }
```

| 状态 | 事实证据 | 禁止推断 |
|---|---|---|
| `Identified` | Barcode 已写入生产数据库且 `QrResultSeq` 已回写 | 相机通信成功即身份有效 |
| `Weighing` | 身份校验通过且 SCALE-01 副作用已登记 outbox | 触发读数即已有重量事实 |
| `Weighed` | 重量、单位、质量、策略版本、判定依据与完成证据齐全 | 单一数值无质量信息即可放行 |
| `RejectedNg` | 判定原因、策略版本与完成证据齐全 | 重量不合格等同设备故障 |
| `IdentityBlocked` | 阻断码（重复/错配/失败/Unknown）与原始证据 | 自动重试或默认 OK |

## 触发、幂等与失败语义

| 输入 | 幂等规则 | 失败语义（全部 fail-closed） |
|---|---|---|
| `QrReqSeq` 变化 | Seq ≤ 已处理游标忽略；同一 Seq 只触发一次 CAM-01 | 无 Active Batch / 工位不可用 → 回写拒绝原因，不触发相机 |
| CAM-01 结果 | 相机结果只消费与本次 Trigger 关联的 Correlation | 空码、`Bad/Stale` 质量 → 回写读码失败，不创建 BoxFlow |
| Barcode 建立 | `BoxFlowId = Barcode` 唯一索引；活动窗口内重复 → `IdentityBlocked` | 不创建并行同身份活动流程（INS-013） |
| `ScaleReqSeq` 变化 | Seq 幂等；先验证 PLC Barcode 与 BoxFlow 一致 | 错配 → 回写 `IdentityMismatch`，不触发秤（INS-004） |
| SCALE-01 重量 | 读数与本次 ReadStable 关联 | `Bad/Stale/Unstable` → 不判定，进入明确失败（INS-005） |
| 重量判定 | 策略版本 + 基准快照一起落库 | 基准歧义或策略 `Unconfigured` → 不输出 `CONTINUE`（INS-008/010） |
| PLC 完成证据 | Done Seq 与 Result Seq 匹配，重复反馈幂等 | 未收到证据不提交业务完成事实（INS-006/007） |
| Dispatch 超时/断线 | Outbox 保留并按 `DispatchedButUnknown` 记账 | 对账前禁止自动重发（INS-008） |

## 命令与并发

| 通道 | 规则 | 结果 |
|---|---|---|
| PLC 触发（系统意图） | Inspection Trigger Worker 以系统身份经 `RuntimeConsistencyGate` 提交 | 业务事实由 Production Single Writer 串行提交 |
| 设备副作用 | 一律 `DeviceSideEffectIntent` → `device_outbox` → Dispatch Worker | Single Writer 内不等待设备网络 I/O |
| 用户查询 | BoxFlow Query Projection（按批次/状态/工位过滤） | 只读；S1 无用户 Command |
| Realtime | `BoxFlowChanged` 事件（阶段、重量、判定、原因） | 经既有 Realtime Outbox 发布 |

## 验收矩阵

| ID | 条件 | Evidence |
|---|---|---|
| `WI-S1INS-001` | 相同 `QrReqSeq` 重复上报不重复触发相机、不产生第二个业务效果 | Domain / Persistence Test |
| `WI-S1INS-002` | 读码结果非 `Good/Fresh` 时不创建 BoxFlow 且回写明确拒绝原因 | Domain / API Test |
| `WI-S1INS-003` | `BoxFlowId = Barcode` 持久化后才回写 PLC；Server 重启后无需重复读码 | Persistence / Migration Test |
| `WI-S1INS-004` | PLC Barcode 与 BoxFlow 不一致时不触发 SCALE-01 并回写 `IdentityMismatch` | Domain / API Test |
| `WI-S1INS-005` | 重量 `Bad/Stale/Unstable` 或质量缺失时不判定、不放行 | Domain Test |
| `WI-S1INS-006` | 判定基准唯一解析；歧义或策略 `Unconfigured` 时 fail-closed | Domain / Configuration Test |
| `WI-S1INS-007` | `CONTINUE/NG` 与原因、策略版本、判定依据同事务提交 | Persistence Test |
| `WI-S1INS-008` | 未收到 PLC 完成证据不提交业务完成事实；重复完成反馈幂等 | Domain / Persistence Test |
| `WI-S1INS-009` | NG 业务结果与设备故障报警分离，错误码独立 | Contract / API Test |
| `WI-S1INS-010` | Dispatch 超时/断线进入 `DispatchedButUnknown`，不伪装成败且不自动重发 | Runtime / API Test |
| `WI-S1INS-011` | 重启后已识别未称重流程恢复为等待称重，不重复触发 CAM-01 | Recovery / Persistence Test |
| `WI-S1INS-012` | Query、Realtime、权限与兼容 Contract 同步（含 Gate Matrix / Traceability / Manifest） | Contract Test |
| `WI-S1INS-013` | `0009` 原地升级到 `0010`，历史 checksum 不变 | Migration Test |
| `WI-S1INS-014` | HMI S1 视图展示上游 Barcode、PLC Barcode、重量、偏差、规则版本与判定依据 | HMI Component Test |

## 预期实现映射

| 边界 | 实现位置 |
|---|---|
| Public Contract | `Domec.DPS.Contracts/Production`、generated OpenAPI / Realtime Schema |
| Domain | `Domec.DPS.Domain/Production`（BoxFlow 与判定） |
| Application | `Domec.DPS.Application/Production`（意图、仓储端口、判定策略端口） |
| Persistence | `Domec.DPS.Persistence.SqlSugar/Production`、Migration `0010` |
| Device Dispatch | `Domec.DPS.Runtime/Devices`（`IDeviceSideEffectDispatcher` 真实现） |
| Trigger Runtime | `Domec.DPS.Runtime/Inspection`（Inspection Trigger Worker / 恢复） |
| HTTP / Realtime | `Domec.DPS.Server/Endpoints/ProductionEndpoints.cs`、Realtime Publisher |
| HMI Projection | `frontend/src/modules/inspection`（只读 S1 视图；完整 HMI 收敛归 R10） |

## TBC 依赖

| TBC | 影响 | R5 行为 |
|---|---|---|
| `SITE-001` | 重量判定策略与公差未配置 | 判定 fail-closed，不输出正常 `CONTINUE` |
| `SITE-002` | CAM-01 / SCALE-01 网络与协议参数 | Simulator 验证语义；真实设备不可用时不激活生产 |
| `SITE-003` | PLC 点位、位宽、回绕、错误码 ICD 未冻结 | 逻辑点契约 + Simulator 验证；真实 Binding 不可激活 |
| `SITE-004` | Barcode 唯一性现场规则 | 以活动生产窗口内唯一为缺省硬约束 |
| `SITE-010` | Barcode 到物料映射 | R5 不解析物料事实，未映射不阻断身份建立 |
