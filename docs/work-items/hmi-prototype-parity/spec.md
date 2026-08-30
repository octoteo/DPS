---
documentId: DPS-WI-HMI-PROTOTYPE-PARITY
title: HMI 原型对齐与功能收口（trace/reports/roles/profile/manual/settings/calibration/backups/upgrade）
version: 1.0.0
status: InProgress
canonical: false
---

# HMI 原型对齐与功能收口

## 目标

以 `reference/prototype/rc3/index.html` 为页面信息架构（IA）基准，把 HMI 中仍为占位/壳状态的 9 个页面收敛为原型对齐页面：真实数据优先，无后端能力的动作保持 fail-closed 禁用并给出真实边界原因（原型验收基线明确允许："禁用按钮均用于表达未满足的权限、前置条件或原型边界"）。

## 页面对齐矩阵

| 原型页 | HMI 路由 | R12 交付 | 数据来源 |
|---|---|---|---|
| trace | /traceability | **真实数据** | 新增 `GET /api/v1/trace/{barcode}`（Trace.Read）：BoxFlow + Pick/Place 任务 + 命令审计 |
| reports | /reports | **真实数据** | 既有 Query（batches/box-flows/runtime）客户端聚合 KPI + 批次报表；导出/打印 fail-closed |
| roles/permissions | /system/permissions | **真实数据（只读）** | 新增 `GET /api/v1/system/roles`（Role.Manage）：角色 + 权限声明；编辑/授权/新增 fail-closed |
| profile | /profile | **真实数据** | 会话身份卡 + 修改密码入口 + 安全说明；登录历史/资料编辑 fail-closed |
| manual | /manual | **原型 IA + fail-closed** | 模式条、安全 LED、点动矩阵、命令语义；全部动作按前置条件禁用（无手动设备命令 Contract） |
| settings | /system/settings | **原型 IA + 只读边界** | 工艺基准/调度策略/工艺容差分区展示；保存 fail-closed（部署配置文件为事实源） |
| calibration | /system/calibration | **原型 IA + fail-closed** | 示教/保存偏移需手动设备命令与安全回路，v2.2 无该 Contract |
| backups | /system/backups | **原型 IA + fail-closed** | 备份/恢复为受控安装流程（eng/package.ps1 + Updater）；恢复需停机双重确认 |
| upgrade | /system/upgrade | **原型 IA + fail-closed** | 升级由外部 Updater 接管（FT-008）；HMI 无升级命令 Contract |

## 契约扩展（新增 2 个只读查询）

- `GET /api/v1/trace/{barcode}` — 权限 `Trace.Read`；响应：`TraceDetailResponse { flow, pickTasks, placeTasks }`；未命中 404。
- `GET /api/v1/system/roles` — 权限 `Role.Manage`；响应：角色列表（含权限声明集合）。
- 同步：C# Contract、OpenAPI、frontend generated types、`QUERY_POLICIES`、operation-gate-matrix `queryPolicies`、Contract Test、`check:contract-drift`。

## 失败语义（必须保留）

1. 追溯未命中条码 → 404（不返回空壳成功）。
2. 角色/权限为只读投影：任何变更动作在 v2.2 保持 fail-closed（User/Role 写 API 不存在，不伪造）。
3. 手动/标定/备份/升级动作的禁用原因必须真实（引用缺失的 Contract 或外部流程边界），不得伪造可点状态。
4. 所有新端点 RequireAuthorization；匿名 401、无权限 403。

## 验收标准（可测试）

1. Server 集成测试：trace 命中（含任务聚合）与 404、roles 401/403/200。
2. Contract Test：Realtime/Query schema 与 C# 契约一致；`check:contract-drift` 零漂移。
3. 前端组件测试：TraceView（搜索→逐箱详情）、RolesView（只读 + 禁用动作）、ReportsView（真实 KPI）、ProfileView、ManualView/SettingsView/CalibrationView/BackupsView/UpgradeView（IA 对齐 + 禁用原因真实）。
4. canonical Full verify PASS（`eng/evidence.ps1 -WorkItemId hmi-prototype-parity -Profile Full`）。
