---
documentId: DPS-WI-IDENTITY-ADMIN-COMMANDS
title: 身份管理命令激活（User.ResetPassword / Role.SavePermissions）
version: 1.0.0
status: InProgress
canonical: false
---

# R14-b：身份管理命令激活

## 目标

将 `User.ResetPassword` 与 `Role.SavePermissions` 从 `PlannedDisabled` 激活为 `Active`：
管理员可对目标用户执行密码重置（临时密码 + 强制首登改密 + 撤销全部会话），
并可整体替换非系统角色的权限声明集。

## 门禁语义（operation-gate-matrix HighRiskAdmin profile）

| 命令 | 权限 | Reauth | Reason | ExpectedVersion | TargetStateEvidence |
| --- | --- | --- | --- | --- | --- |
| User.ResetPassword | User.Manage | 是 | 是 | 否（override） | 否（override） |
| Role.SavePermissions | Role.Manage | 是 | 是 | 是（角色 RowVersion） | 否 |

## 构件

1. Identity schema：Users/Roles 增加 RowVersion 乐观并发列（EF migration AddIdentityVersionColumns）。
2. `UserResetPasswordCommandExecutor`：ResetPassword token 流程 + 强制首登改密 + 会话撤销 + SignalR 断连。
3. `RoleSavePermissionsCommandExecutor`:整体替换 permission 声明集；系统角色冻结（SystemRoleImmutable）。
4. 门禁证据提供者：UserNotFound/UserAlreadyDisabled/UserVersionConflict、RoleNotFound/SystemRoleImmutable/RoleVersionConflict/UnknownPermission。
5. OpenAPI 载荷 schema + api-types 重生成 + 门禁矩阵/清单测试对齐。

## 验收

- ResetPassword：目标用户旧密码失效、临时密码首登强制改密、会话全部撤销。
- SavePermissions：权限集整体替换幂等；系统角色拒绝；未知权限拒绝；版本冲突拒绝。
- 门禁：403 无权限 / 403 reauth / 400 reason 缺失绑定 / 409 目标态拒绝。

## 状态

InProgress —— Calibration.Save 因 PRD 无需求定义且校准值属 TBC 未冻结事实，保持 PlannedDisabled（登记于 tbc-register）。
