# 架构决策记录索引

架构决策记录（ADR）保存已经稳定的工程取舍、背景和后果。跨域目标架构以 [系统架构设计](../architecture/sad.md) 为主，ADR 不覆盖 PRD、SAD 或机器 Contract。

| 决策 | 主题 |
|---|---|
| [0001](0001-modular-monolith.md) | 模块化单体与依赖方向 |
| [0002](0002-persistence-and-identity.md) | 生产持久化与身份隔离 |
| [0003](0003-lan-http-security-deviation.md) | LAN HTTP 安全偏离 |
| [0004](0004-availability-profile.md) | 可用性 Profile |
| [0005](0005-persisted-identity-session-authority.md) | 身份 Session 权威 |
| [0006](0006-realtime-delivery-readiness.md) | Realtime 交付就绪 |
| [0007](0007-command-execution-backpressure.md) | 命令执行与背压 |
| [0008](0008-device-communication-technology-choices.md) | 设备通讯技术选择 |
| [0009](0009-production-side-effect-journal.md) | Production Single Writer 与设备副作用日志 |
| [0010](0010-single-plc-dual-robot-partitioning.md) | 单物理PLC承载双码垛机械手架构决策与正交分区 |
