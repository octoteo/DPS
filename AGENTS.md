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
12. 开发模式：Agent 以 spec 为目标全自动开发，人工治理签署（PRD/SAD 批准、SITE 现场值、SEC-RISK-001、Availability Claim）不作为开发前置条件；`docs/governance/` 待签署项保持原样不勾选、不删除，作为验收评审的已知偏离背景。
13. 不强制为每个业务垂片创建 `spec.md` / `tasks.md` / `checklist.md` 三件套；跨层、Contract 或高风险变更应在 `docs/work-items/<id>/spec.md` 记录范围、事实源、验收标准和兼容策略，简单变更可直接以清晰 commit 与测试证据交付。
14. Task 状态由当前执行计划管理；Evidence 只记录实际执行的命令、结果、commit 和已知阻断，不得以手工勾选代替可复现验证，也不得把计划项描述为已完成事实。
15. 每个可交付变更必须包含实现 commit、与风险相称的回归证据和必要的事实源/追踪文档同步；真实设备依赖项可由测试与 Simulator 验证到工程边界，但不得伪造 HIL、FAT、SAT 或现场签署结论。
