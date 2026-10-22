---
documentId: DPS-WI-ALARM-CENTER-REBUILD
title: 报警中心重构、原型对齐与消除链路自愈闭环
version: 1.0.0
status: Implemented
canonical: false
---

# 报警中心重构与消除链路自愈闭环

## 1. 目标

1. **对齐权威工业原型**：按照 `reference/prototype/rc3/index.html` 像素级重构前端 `AlarmsView.vue`，还原 4 大 KPI 态势指标卡、活动报警实时表格（持续时长、设备源、单条确认、高危复位、定位跳转、详情抽屉）、顶部全部确认/批量确认与历史报警多维组合筛选。
2. **修复硬件自愈持久化断层**：修复 `PalletizerAlarmParserService.cs` 下降沿（`!curr && prev`）持久化脱节缺陷，确保 PLC 硬件点位恢复低电平时同步更新持久层 `_alarmStore`，杜绝孤儿活动数据。
3. **补齐投影契约与门禁闭环**：在 `AlarmProjectionResponse` 中增补 `Version`（乐观并发版本号）与 `Source`（所属设备标识）字段；前端命令服务层在提交 `Alarm.Reset` 时注入 `expectedVersion` 满足安全门禁；**UI 界面严禁向操作员展示内部技术版本号**（恪守 `AGENTS.md` 规则 9 与 `DESIGN.md`）。
4. **历史报警查询支持**：在 `IAlarmStore`、`QueryPort` 与 `PlatformEndpoints` 中增加历史报警分页与多维条件查询接口。
5. **解除顶部横幅死锁**：安全清理修复滞留的 101 条测试停机报警，使全局顶部警示栏恢复正常。

---

## 2. 告警生命周期与自愈状态机

```mermaid
stateDiagram-v2
    [*] --> Active: 硬件故障上升沿 / 软件异常 Raise (Version=1)
    
    state "活动状态 (Active)" as Active
    state "已确认状态 (Acknowledged)" as Ack
    state "已复位终态 (Reset / Cleared)" as Reset

    Active --> Ack: 操作员知悉：Alarm.Acknowledge (Version+1)
    Active --> Reset: 硬件自愈下降沿且属于自动恢复类型 (Version+1)
    Ack --> Reset: 操作员排故复位：Alarm.Reset (校验 expectedVersion & 二次认证)
    Reset --> [*]: 离开活动快照，归档入历史库
```

- **确认（Acknowledged）**：操作员知悉故障，不消除硬件故障事实。
- **复位（Reset）**：仅允许对已确认的报警执行（未确认直接复位由门禁 `AlarmNotAcknowledged` 拦截），复位为终态，从活动快照消失。
- **硬件自愈（Hardware Cleared）与安全防线**：
  - Warning 工艺预警（kind != "Stop"）：PLC 信号低电平时自动自愈归档（标记 `ResetBy = "PLC-HARDWARE-AUTO-CLEARED"`）；
  - Stop 严重停机联锁（kind == "Stop"）：硬件低电平仅代表电气条件恢复，严禁自动复位，必须保持活动状态等待操作员现场知悉并在 HMI 进行二次认证复位（`Alarm.Reset`）。
- **二次发生防失显（Reactivate）**：同一点位故障在复位终态后若再次发生，存储层自动将其重新激活为 Active，版本递增并清空历史复位时间，杜绝生产失显事故。

---

## 3. 门禁与契约规范

### 3.1 契约扩展（RuntimeContracts.cs 与 runtime.ts）
- `AlarmProjectionResponse` 扩展字段：
  - `string Source`：所属设备源编码（如 `ROBOT-01`、`CONVEYOR-01`），用于活动/历史表格展示；
  - `long Version`：实体内部乐观锁版本号，仅保留在底座通信与内存中，用于命令派发。
- **界面禁令**：根据 `AGENTS.md` 规则 9，页面表格与抽屉中严禁渲染“实体版本”或英文版本标签。

### 3.2 门禁交互
- `Alarm.Acknowledge`：Standard 风险，不要求 expectedVersion，任意登录角色可执行。
- `Alarm.Reset`：High 风险，强制要求 expectedVersion（传入 `alarm.version`），需要近期二次身份鉴权（密码验证）。

---

## 4. 详细构件改动计划

1. **Contracts**：
   - 后端 `backend/src/Domec.DPS.Contracts/Runtime/RuntimeContracts.cs`：更新 `AlarmProjectionResponse`；
   - 前端 `frontend/src/contracts/runtime.ts` 与 `schemas.ts`：更新 `AlarmProjection` 与快照类型，新增 `AlarmHistoryResponseSchema`；
   - 前端 `QueryPort` 与 `query-client.ts`：规范增补 `alarmHistory` 接口。
2. **Backend Persistence & Endpoints**：
   - `backend/src/Domec.DPS.Application/Commands/AlarmStore.cs`：在 `IAlarmStore` 增加历史查询接口 `QueryHistoryAsync(...)`；
   - `backend/src/Domec.DPS.Persistence.SqlSugar/Alarms/SqlSugarAlarmStore.cs` & `InMemoryAlarmStore.cs`：实现历史多维条件查询与关键词匹配；
   - `backend/src/Domec.DPS.Server/Endpoints/PlatformEndpoints.cs`：更新 `GetActiveAlarmsAsync` 投影，增加 `GetAlarmHistoryAsync`。
3. **Backend Hardware Runtime**：
   - `backend/src/Domec.DPS.Runtime/Devices/PalletizerAlarmParserService.cs`：下降沿捕获时调用 `_alarmStore` 同步持久层状态为 Reset（标记 `ResetBy = "PLC-HARDWARE-AUTO-CLEARED"`）。
4. **Frontend HMI**：
   - `frontend/src/modules/alarms/AlarmsView.vue`：按照原型 RC3 深度重构；
   - 接入 `useServices()` 派发 `Alarm.Acknowledge` 与 `Alarm.Reset`；
   - 增加定位联动与详情抽屉；
   - 增加 4 大 KPI 卡片与历史多维组合过滤，严格遵守 36px 控件高度阶梯与零水平滚动条规范。
5. **Data Repair & Verification**：
   - 数据库 101 条滞留测试停机记录已安全推进为 Reset，解除锁定；
   - 完成单元测试（`PalletizerAlarmParserServiceTests`、`SqlSugarAlarmStoreTests`）、集成测试（`AlarmApiTests`）、组件测试（`alarms-view.spec.ts`）以及 Playwright 多分辨率真实视口与盒模型尺寸验证（`alarms-view-viewport.spec.ts`）。

---

## 5. 验收标准

- [x] 后端快照接口返回 `version` 与 `source`，契约与 Schemas 一致。
- [x] 下降沿事件触发后，持久层不再滞留孤儿 `Active` 记录。
- [x] 前端 `AlarmsView.vue` 完整呈现 4 大 KPI 卡片，活动报警与历史报警多维过滤。
- [x] 前端单条与全部确认正常派发 `Alarm.Acknowledge` 并流转状态。
- [x] 复位操作正确弹出二次认证，携带 `expectedVersion` 且被后端成功受理。
- [x] 顶部红色强提示报警横幅在报警消除后彻底解除。
- [x] 界面无任何内部技术 Version 泄漏，文案全中文，通过视口盒模型尺寸校验（无多余横向滚动条）。
- [x] 契约矩阵一致性对齐：补齐 `contracts/operation-gate-matrix.json` 的 `AlarmHistory` 查询策略。
- [x] 闭环二次发生防失显与硬件停机安全防线，测试全量 PASS。
- [x] 通过 Profile 验证并生成正式 Evidence。
