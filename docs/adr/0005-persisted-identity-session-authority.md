---
documentId: ADR-0005
title: 持久化身份 Session 权威
version: 1.0.0
status: Accepted
canonical: true
documentType: architecture-decision
---

# ADR-0005：持久化身份 Session 权威

## 决策摘要图

```mermaid
sequenceDiagram
    participant C as Client
    participant S as Server
    participant I as identity.db
    C->>S: Cookie / SignalR handshake
    S->>I: 校验 Session、用户与权限
    I-->>S: 当前权威状态
    S-->>C: Allow / Locked / Forbidden
```

| 中文概念 | Code / API 映射 | 含义 |
|---|---|---|
| 身份会话权威 | `identity.db.sessions` | 登录、锁定、再认证、到期与撤销事实 |
| 会话 Cookie | `DPS.Session` | 服务端签名投影，不是权限事实源 |
| 运行时连接复核 | `Runtime Hub Revalidation` | 周期检查已建立连接 |

## 决策

- 每次 HTTP 与 SignalR 握手都从 `identity.db` 验证，不仅信任 Cookie Claim。
- 用户禁用、SecurityStamp 变化、Session 到期或撤销后，旧 Cookie 立即失效。
- Role/Permission 每次请求重新投影；权限降低不等待 Cookie 到期。
- 遗留但没有持久化 Session 记录的 Cookie 不兼容，用户必须重新登录。

## 生产约束与验证

| 项目 | 要求 |
|---|---|
| Session Timeout | 未冻结时保持 `TODO_SITE_CONFIRMATION`，Production 配置缺失则启动失败 |
| Development 值 | 480 分钟仅用于工程测试，不得作为现场默认值 |
| Backup/Upgrade | Session 表属于双库备份、Migration 与回滚范围 |
| 验证 | 覆盖登录、注销、到期、禁用、Stamp/Permission 变化、重启与 Hub 断连 |
