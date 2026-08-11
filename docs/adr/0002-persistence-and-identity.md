# ADR-0002：SqlSugar 业务库与 ASP.NET Core Identity 分库

- 状态：Accepted
- 日期：2026-08-11

## 决策

- 业务与 Runtime 数据使用 SqlSugar + SQLite，数据库文件为 `dps.db`。
- 用户、角色、Claims、Lockout、Security Stamp 使用 ASP.NET Core Identity + EF Core SQLite，数据库文件为 `identity.db`。
- 两个数据库不执行跨库事务；审计事件通过明确的 Application Contract 关联 `UserId`、`CommandId` 和 `CorrelationId`。

## 生产约束

- 生产环境禁止启动时 Auto CodeFirst。
- Schema 通过有版本、Checksum、Dry Run、Backup 和 Rollback 说明的 Migration 执行。
- `dps.db` 的生产写入必须进入 Single Writer/ProductionCoordinator。
- Identity 不开放 Public Registration，不内置默认密码；安装器创建一次性管理员并强制首次改密。
