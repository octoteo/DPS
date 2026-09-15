---
documentId: DPS-WI-IDENTITY-ADMIN-COMPLETION
title: 身份管理补全（用户/角色管理闭环 + 前端接线）
version: 1.0.0
status: InProgress
canonical: false
---

# 身份管理补全

## 目标

`identity-admin-commands` 已交付 `User.ResetPassword` / `Role.SavePermissions` 后端
（执行器、门禁证据、RowVersion 乐观并发），但前端 UsersView/RolesView 按钮仍写死禁用，
且缺少新增用户、角色指派、新增角色命令。本 Work Item 完成系统管理域身份管理的完整闭环：

1. **前端接线**：UsersView 重置密码（临时密码 + 再认证 + 原因）；RolesView 授权编辑器
   （权限勾选矩阵 + expectedVersion 乐观并发）。
2. **新命令**：`User.Create`（临时密码 + 强制首登改密 + 角色指派）、
   `User.AssignRoles`（角色整体替换）、`Role.Create`（非系统角色）。
3. **契约补齐**：`SystemUserResponse` 增加 `version`（RowVersion）、
   `SystemRoleResponse` 增加 `rowVersion`——ResetPassword/SavePermissions/AssignRoles
   的 expectedVersion 证据依赖该字段。
4. **权限目录**：RolesView 内嵌原子权限分组只读目录（来源 `Permissions.All`），
   供授权时查阅。

## 门禁语义（与 operation-gate-matrix 一致）

| 命令 | 权限 | 风险 | Reauth | Reason | ExpectedVersion | 模式 | 运行态 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| User.Create | User.Manage | High | 是 | 是 | 否 | 全部 | Ready/Paused/Maintenance |
| User.AssignRoles | User.Manage | High | 是 | 是 | 是（用户 RowVersion） | 全部 | Ready/Paused/Maintenance |
| Role.Create | Role.Manage | High | 是 | 是 | 否 | 全部 | Ready/Paused/Maintenance |
| User.ResetPassword（既有） | User.Manage | High | 是 | 是 | 证据提供者校验 RowVersion | 全部 | Ready/Paused/Maintenance |
| Role.SavePermissions（既有） | Role.Manage | High | 是 | 是 | 是（角色 RowVersion） | 全部 | Ready/Paused/Maintenance |

## 业务规则

- 新用户必须设置临时密码且 `RequiresPasswordChange=true`；用户名唯一且不可改名。
- `User.AssignRoles` 整体替换角色集（角色必须存在）；管理员不得移除自身全部管理角色
  （防止锁定管理面，证据提供者 fail-closed）。
- `Role.Create` 只能创建非系统角色；角色名唯一；系统角色永久冻结。
- 全部写入走 Command 管道：审计、幂等 CommandId、202 受理后经查询对账终态。

## 构件

1. Contracts：3 个新 Payload；`SystemUserResponse.version`、`SystemRoleResponse.rowVersion`。
2. Server：`UserCreateCommandExecutor` / `UserAssignRolesCommandExecutor` /
   `RoleCreateCommandExecutor` + 3 个门禁证据提供者 + Policy Catalog + DI + OpenAPI 登记。
3. 查询：`TraceSystemEndpoints` 映射 RowVersion/Version。
4. 前端：command-gates +3、UsersView（重置密码/新增用户/角色指派对话框）、
   RolesView（新增角色 + 权限矩阵编辑器 + 权限目录）。
5. 机器契约：operation-gate-matrix.json commandPolicies +3；openapi/api-types 重生成；
   traceability 同步。
6. 测试：IdentityAdminCommandTests 增补（创建/指派/建角色/门禁拒绝路径）+
   前端 users-view / roles-view 组件测试。

## 验收

- 管理员可在 HMI 完成：新增用户 → 用户首登强制改密；重置密码 → 旧会话全部撤销；
  角色指派变更；新增角色 → 编辑权限集并保存。
- 门禁：无权限 403、缺再认证/原因拒绝、版本冲突 409、系统角色拒绝、未知权限拒绝、
  移除自身全部管理角色拒绝。
- `eng/verify.ps1 -Profile Full` 全绿后生成 Evidence。

## 状态

InProgress —— 实现+测试通过后执行 Evidence。
