---
documentId: ADR-0003
title: LAN HTTP 安全偏离
version: 1.0.0
status: AcceptedWithRisk
canonical: true
documentType: architecture-decision
---

# ADR-0003：LAN HTTP 安全偏离

## 决策摘要图

```mermaid
flowchart LR
    Client[隔离 LAN 客户端] -->|HTTP| DPS[DPS Server]
    Risk[SEC-RISK-001] --> Gate[Release Gate]
    Controls[补偿控制] --> Gate
    Gate -->|证据不足| Blocked[保持风险可见]
```

| 中文概念 | Code / API 映射 | 含义 |
|---|---|---|
| 安全偏离 | `SEC-RISK-001` | LAN HTTP 与 HTTPS P0 的明确冲突 |
| 补偿控制 | `Compensating Controls` | VLAN、Firewall、Anti-forgery、Audit 与 Interlock |
| 发布门禁 | `Release Gate` | 验证偏离状态与所需 Evidence |

## 决策

现场客户端允许在隔离 LAN 内通过 HTTP 访问 DPS。该决定不代表 HTTP 满足 HTTPS、终端可信或传输机密性要求。

## 风险与补偿控制

| 风险 | 最低控制 |
|---|---|
| 凭据、Cookie 与命令可被监听或篡改 | 独立 OT VLAN 与 Firewall allowlist |
| 恶意终端接入 | RBAC、Anti-forgery、审计与 Server/PLC Interlock |
| Session Hijack | HttpOnly、SameSite=Strict，并持续披露 HTTP 无法启用 Secure |
| Manual/Jog 失联 | Server Hold Watchdog 与断线 Stop |
| 后续收敛 | 保留切换同源 HTTPS 的部署能力 |

`SEC-RISK-001` 的状态与 Evidence 要求由 [TBC Register](../../contracts/tbc-register.json) 管理。不得因为软件测试通过而宣称该安全门禁已关闭。
