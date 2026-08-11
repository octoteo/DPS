# ADR-0001：采用模块化 Monolith Monorepo

- 状态：Accepted
- 日期：2026-08-11

## 决策

仓库根命名为 `DPS`，前端位于 `frontend/`，后端位于 `backend/`。后端 Solution 固定为 `backend/DPS.slnx`，程序集与 Namespace 保留 `Domec.DPS.*`。

首个生产版本使用单进程 ASP.NET Core Modular Monolith。模块以 Project Reference 和 Contract 隔离，可在有明确吞吐、部署或组织边界证据时拆分；不预先引入分布式系统复杂度。

## 约束

- `Domain` 不依赖 Infrastructure。
- `Server` 是唯一 Composition Root。
- 设备 Driver 只实现 Logical Device Contract。
- Vue 不持有生产事实，不直接连接设备。
