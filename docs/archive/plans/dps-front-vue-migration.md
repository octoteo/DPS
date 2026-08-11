# dps-front 生产级 Vue HMI 实施计划

状态：执行中  
业务基线：`DPS_PRD_v2.0.0_ASPNETCore_Vue_生产级产品需求文档.md`  
架构基线：`DPS_SAD_v2.0.0_ASPNETCore_Vue_生产级架构设计.md`

## 决策

- 新 PRD v2.0.0 是唯一业务语义候选基线；旧 v1.3.0 仅保留历史追踪价值。
- Vue 是本地 Edge Kiosk HMI；生产事实由 ASP.NET Core Server/SQLite/PLC 持有。
- 生产通信固定为同源 REST Query/Command + SignalR State Push。
- 2D 是 P0；3D 是可完全卸载的增强能力。
- 本项目不依赖 ASH/Superpowers，工程约束通过代码、测试、CI 与审查门禁固化。

## 阶段

1. 基线冻结、原型归档、需求追踪。
2. Platform Skeleton、Bootstrap/Snapshot、SignalR、Contract Simulator。
3. Industrial Shell、Auth、Design System、Live/Stale/Recovery 门禁。
4. 业务模块、2D/3D、系统管理与高风险命令 UX。
5. Contract、Unit、Integration、E2E、Visual、安全与生产构建门禁。

完整验收条件以 PRD v2.0.0 第 36、40、44 章和 SAD v2.0.0 第 29、34、39 章为准。

