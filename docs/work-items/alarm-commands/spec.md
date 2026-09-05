---
documentId: DPS-WI-ALARM-COMMANDS
title: 报警确认与复位命令（Alarm.Acknowledge / Alarm.Reset 激活）
version: 1.0.0
status: InProgress
canonical: false
---

# R14 第一批：报警命令激活

## 目标

将 `operation-gate-matrix.json` 中 `Alarm.Acknowledge` 与 `Alarm.Reset` 从 `PlannedDisabled`
激活为 `Active`：补齐告警事实存储、命令执行器、门禁证据提供者、Runtime Snapshot 报警投影，
使操作员可以在 HMI 报警中心完成 确认（Acknowledge）→ 复位（Reset） 的报警生命周期闭环。

## 告警生命周期

```mermaid
stateDiagram-v2
    [*] --> Active: 设备/运行时故障事实 Raise（幂等，AlarmId 确定性派生）
    Active --> Acknowledged: Alarm.Acknowledge（操作员确认知悉）
    Acknowledged --> Reset: Alarm.Reset（故障已处理，允许复位）
    Active --> Active: Reset 被拒绝（AlarmNotAcknowledged，fail-closed）
    Reset --> [*]
```

- **AlarmId**：确定性派生（如 `ALM-{effectId}-{outcome}`），重复 Raise 幂等忽略。
- **确认（Acknowledged）**：仅表示操作员知悉，不消除故障事实。
- **复位（Reset）**：仅允许对已确认的报警执行（未确认先复位 → `AlarmNotAcknowledged` 拒绝），
  复位为终态，报警从活动投影中消失。

## 门禁语义（与 operation-gate-matrix 一致）

| 命令 | 权限 | 风险 | Reason | Reauth | ExpectedVersion | GoodFreshDeviceEvidence | 模式 | 运行态 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Alarm.Acknowledge | Alarm.Acknowledge | Standard | 是 | 否 | 否 | 否 | 全部 | 全部 |
| Alarm.Reset | Alarm.Reset | High | 是 | 是 | 是（报警 Version） | 是 | Manual | Ready/Paused/Faulted |

## 构件

1. **Migration 0017**：`alarms` 表（alarm_id PK、code、severity、message、source、raised_at、
   acknowledged_at/by、reset_at/by、state、version）。
2. **`IAlarmStore`**（Application）：Raise（幂等）/ Find / ListActive（Active+Acknowledged）/ Update（乐观版本）。
3. **执行器**：`AlarmAcknowledgeCommandExecutor`、`AlarmResetCommandExecutor`（Single Writer）。
4. **门禁证据提供者**：AlarmNotFound / AlarmAlreadyReset / AlarmNotAcknowledged / AlarmVersionConflict。
5. **报警来源（本批）**：设备副作用派发产生 `DispatchedButUnknown`（Critical）与 `RemoteFailed`（Warning）
   操作事实时确定性 Raise（`ALM-{effectId}-{outcome}`）——未知设备类确定性 `NotDispatched` 不产生报警（无设备事实）。
6. **Snapshot 投影**：Runtime Snapshot `ActiveAlarms` 从真实 store 读取（替换硬编码空数组）。

## 验收

- 副作用派发失败产生报警，Snapshot `activeAlarms` 可见。
- Acknowledge：Active → Acknowledged，操作员记录落库；重复确认幂等。
- Reset：Acknowledged → Reset；对 Active 报警 Reset 被 `AlarmNotAcknowledged` 拒绝。
- 门禁：无权限 403、缺 reason 403、Reset 缺/错 expectedVersion 403、Manual 之外模式 409。
- 契约：OpenAPI 载荷 schema、门禁矩阵、traceability 同步。

## 状态

InProgress —— 实现+测试通过后执行 Evidence。
