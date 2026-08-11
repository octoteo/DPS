# ADR-0005：持久化 Identity Session 作为认证会话权威

- 状态：Accepted
- 日期：2026-08-11

## 决策

- `identity.db.sessions` 是登录 Session、工作站锁定、近期再认证、到期和撤销状态的权威来源。
- `DPS.Session` HttpOnly Cookie 只携带服务端签名投影；每次 HTTP/SignalR 握手都必须从 `identity.db` 重新验证，不得仅信任 Cookie 中的 Permission、Lock 或 Reauthentication Claim。
- 用户禁用、SecurityStamp 变化、Session 到期或撤销后，旧 Cookie 立即失效。
- Role/Permission Claim 每次请求从 Identity 重新投影；权限降低不等待旧 Cookie 到期。
- 已建立的 Runtime Hub 由后台 Revalidation 周期检查；锁屏和注销仍执行同步定向断连。
- 升级前遗留且没有持久化 Session 记录的 Cookie 不兼容，用户必须重新登录。

## 生产约束

- Session Timeout 尚未由现场签署，保持 `TODO_SITE_CONFIRMATION`；Production 配置缺失时 Server 必须启动失败。
- Development/Test 的 480 分钟仅为工程测试值，不得作为现场默认策略交付。
- Session 表属于双库 Backup/Restore、Schema Manifest、Upgrade Dry Run 和回滚范围。
- 当前是 Single-node High Reliability；若未来多 Server，Session Authority 必须迁移到可共享且具备一致性保证的存储。

## 验证

- SQLite Migration/Required Table/Integrity Test。
- 登录创建、注销撤销、到期、禁用用户、SecurityStamp 变化和 Permission 降低 Integration Test。
- 服务重启后使用锁屏前 Cookie 重放，仍必须得到 Locked/Forbidden。
- Runtime Hub Revalidation 对禁用用户和 Permission 降低执行强制断连。
