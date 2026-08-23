---
documentId: DPS-WI-RUNTIME-CONTRACT-REBASELINE
title: Runtime Contract 与部署基线收敛
version: 1.0.0
status: Completed
canonical: false
---

# Runtime Contract 与部署基线收敛

## 目标变化图

```mermaid
flowchart LR
    偏差[文档 / Contract / 实现偏差] --> 收敛[兼容收敛]
    收敛 --> 实时[Canonical SignalR Path]
    收敛 --> 数据[Production Database Identity]
    收敛 --> 版本[2.1 Candidate Contract]
```

| 中文概念 | Code / API 映射 | 目标 |
|---|---|---|
| 实时入口 | `/hubs/dps` | 成为 canonical SignalR endpoint |
| 兼容入口 | `/hubs/runtime` | 临时映射同一 Hub，不形成第二套 Runtime |
| 生产数据库 | `production.db` | 新安装默认文件名 |
| 旧数据库 | `dps.db` | 仅作为既有部署兼容路径 |

## 事实源

- `docs/architecture/sad.md`
- `docs/product/features/recipe.md`
- `docs/architecture/core-business.md`
- `contracts/versioning-policy.md`
- 当前 Contract、源码与测试作为实现证据。

## 当前状态与目标状态

| 范围 | Current | Target |
|---|---|---|
| Recipe Document ID | 架构映射使用旧 ID | 统一为 `DPS-PRD-RECIPE` |
| SignalR | `/hubs/runtime` | `/hubs/dps` canonical，旧路径兼容 |
| 生产数据库默认名 | `dps.db` | 新安装 `production.db`，旧部署不丢失 |
| Contract Version | `2.0.0-candidate` | `2.1.0-candidate` |

## 范围

- 同步 Contract Version、Manifest、Operation Gate、Server 与 HMI build 默认值。
- 将 HMI 切换到 `/hubs/dps`，Server 同时映射兼容旧路径。
- 新安装创建 `production.db`；若 canonical 默认路径不存在但数据根存在旧 `dps.db`，继续使用旧库并等待受控迁移。
- 更新 Contract、Server、Frontend 与 Updater 测试。

## 非目标

- 不在本工作项实现 Recipe、Batch 或 Production Runtime。
- 不自动复制、移动或重命名现有 SQLite/WAL 文件。
- 不删除 `/hubs/runtime` 兼容入口。

生命周期：不涉及。

## Contract 与兼容影响

- 新增兼容 endpoint，现有客户端不失效，SemVer 为 Minor。
- 公共 DTO 与 Command 状态机不变。
- 数据库逻辑身份改为 Production Database；已有显式路径继续有效。
- 若 `production.db` 与 `dps.db` 同时存在，canonical `production.db` 优先，禁止自动合并。

## 失败与恢复

- 旧库存在时不得静默创建空 `production.db` 覆盖生产事实。
- SQLite 文件迁移必须由后续 Maintenance/Updater 工作项使用一致性备份和完整性校验完成。
- Hub 两个路径必须使用相同 Authorization 与 Realtime Readiness Policy。

## 验收矩阵

| ID | 条件 | Evidence |
|---|---|---|
| `WI-RCR-001` | canonical Recipe Document ID 引用唯一 | 文档门禁 |
| `WI-RCR-002` | `/hubs/dps` 与兼容路径使用同一 Hub 门禁 | Server Integration Test |
| `WI-RCR-003` | 新安装创建 `production.db` | Updater Integration Test |
| `WI-RCR-004` | 旧 `dps.db` 自动作为兼容路径使用且不创建空新库 | Path Bootstrap Test |
| `WI-RCR-005` | API/Realtime/Operation Gate 版本统一为 `2.1.0-candidate` | Contract Test |
| `WI-RCR-006` | Full 验证通过并形成独立 Evidence | `evidence.json` |
