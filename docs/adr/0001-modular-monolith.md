---
documentId: ADR-0001
title: 模块化单体与 Monorepo
version: 1.0.0
status: Accepted
canonical: true
documentType: architecture-decision
---

# ADR-0001：模块化单体与 Monorepo

## 决策摘要图

```mermaid
flowchart LR
    Repo[DPS Monorepo] --> Frontend[frontend]
    Repo --> Backend[backend]
    Backend --> Server[单一 Server 进程]
    Server --> Modules[模块化边界]
    Modules --> Domain[Domain]
```

| 中文概念 | Code / API 映射 | 含义 |
|---|---|---|
| 模块化单体 | `Modular Monolith` | 单进程部署、模块边界清晰 |
| 组合根 | `Domec.DPS.Server` | 唯一依赖装配入口 |
| 领域层 | `Domec.DPS.Domain` | 不依赖 Infrastructure |

## 决策

- 仓库根命名为 `DPS`，前端位于 `frontend/`，后端位于 `backend/`。
- 后端 Solution 固定为 `backend/DPS.slnx`，程序集与 Namespace 保留 `Domec.DPS.*`。
- 首个生产版本使用单进程 ASP.NET Core Modular Monolith。
- 只有吞吐、部署或组织边界证据充分时才拆分服务。

## 架构约束

| 约束 | 结果 |
|---|---|
| Domain 依赖方向 | `Domain` 不依赖 Infrastructure |
| Runtime 入口 | `Server` 是唯一 Composition Root |
| 设备接入 | Driver 只实现 Logical Device Contract |
| HMI | 不持有生产事实，不直连设备 |
