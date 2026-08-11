# DPS 工程规则

1. 默认使用简体中文交流，代码标识与专业术语保留 English。
2. `backend` 是生产 Runtime 与事实所有者；`frontend` 只保存可重建 Projection。
3. 页面不得直接访问设备、SQLite、PLC、SignalR connection 或散落的 HTTP endpoint。
4. 所有副作用必须经过 Command Contract；HTTP `202` 不等于机械完成。
5. Runtime 生产写入必须经过 Single Writer；Identity 使用独立 `identity.db`。
6. SignalR 断线、`streamSeq` 缺口或 `serverEpoch` 变化后必须重新 Bootstrap/Snapshot。
7. 未经现场签署的配置保持 `TODO_SITE_CONFIRMATION`、`Unknown` 或 `Unconfigured`。
8. `Domec.DPS.Domain` 不依赖 Framework、Persistence、Identity 或设备 Driver。
9. Contract 变更必须同步 Schema/Contract Test、追踪矩阵与兼容策略。
10. Production build 不得包含 Simulator、演示凭据、CDN、Service Worker 或现场秘密。
11. 当前 LAN HTTP 是已接受的安全偏离 `SEC-RISK-001`，不得隐瞒为满足 Web Security P0。
