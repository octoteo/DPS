# ADR-0003：LAN HTTP 安全偏离

- 状态：Accepted with Risk
- 签署状态：待站点具名签署（见 docs/governance/sec-risk-001-sign-off-template.md）
- 风险编号：SEC-RISK-001
- 日期：2026-08-11

## 决策

现场客户端允许在隔离 LAN 内通过 HTTP 访问 DPS，远端与本机在相同 RBAC 权限下拥有相同功能。不采用 mTLS、Device Trust、Control Lease 或物理使能作为平台级前置条件。

## 已知风险

HTTP 无法保护登录凭据、Cookie、命令内容和设备状态的机密性与完整性。离线网络本身不能防止同网段监听、篡改、Session Hijack 或恶意终端接入。因此该决定与 PRD/SAD 的 HTTPS P0 要求冲突，发布证据必须明确标记，不得宣称通过该门禁。

## 最低补偿控制

- 独立 OT VLAN，不与办公网或互联网路由互通。
- Firewall 仅允许批准的客户端地址访问服务器端口。
- Cookie 使用 HttpOnly、SameSite=Strict；HTTP 模式无法启用 Secure，必须在风险报告中持续可见。
- 所有副作用使用 Anti-forgery、RBAC、`commandId`、`expectedVersion`、审计和 Server/PLC Interlock。
- Manual/Jog 仍要求 Server Hold Watchdog，并在连接丢失时自动 Stop。
- 保留切换同源 HTTPS 的配置与部署能力。

> 详见 docs/governance/sec-risk-001-compensating-controls.md（每项控制的必需证据、检查方法与当前覆盖状态）。
