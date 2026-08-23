---
documentId: ADR-0002
title: 生产持久化与身份分库
version: 1.0.0
status: Accepted
canonical: true
documentType: architecture-decision
---

# ADR-0002：生产持久化与身份分库

## 决策摘要图

```mermaid
flowchart LR
    Runtime[生产 Runtime] --> Writer[Single Writer]
    Writer --> Prod[(production.db)]
    Identity[ASP.NET Core Identity] --> IdentityDb[(identity.db)]
    Runtime --> Audit[Audit Contract]
    Identity --> Audit
```

| 中文概念 | Code / API 映射 | 含义 |
|---|---|---|
| 生产数据库 | `production.db` | 业务与 Runtime 事实 |
| 身份数据库 | `identity.db` | 用户、角色、Claims 与 Session |
| 单一写入者 | `Single Writer` | 串行提交生产写入 |

## 决策

- 业务与 Runtime 数据使用 SqlSugar + SQLite。
- 用户、角色、Claims、Lockout 与 Security Stamp 使用 ASP.NET Core Identity + EF Core SQLite。
- 两个数据库不执行跨库事务；审计通过 `UserId`、`CommandId` 与 `CorrelationId` 关联。

## 生产约束

| 约束 | 门禁 |
|---|---|
| Schema | 禁止启动时 Auto CodeFirst；必须使用版本化 Migration |
| Migration | 必须包含 Checksum、Dry Run、Backup 与 Rollback 说明 |
| 生产写入 | 必须经过 Single Writer / Production Coordinator |
| 初始化身份 | 不开放 Public Registration，不内置默认密码 |
