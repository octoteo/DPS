# DPS Frontend Platform Skeleton

当前前端与 Server 对齐的权威 Contract Version 是 `2.0.0-candidate`，ReleaseId 是
`0.1.0-dev`。这是 Phase 0 期间的 Development/CI 集成基线，标记为 candidate 表示
工程候选的 Schema/Test 与兼容性门禁通过，并关闭 Production 阻断 TBC 后，才能正式提升为 2.0.0。

## 开发与验证

```powershell
pnpm install --frozen-lockfile
pnpm typecheck
pnpm lint
pnpm lint:style
pnpm test:unit
pnpm test:integration
pnpm build:draft
```

`build:draft` 会显式设置 `DPS_ARTIFACT_CLASS=Development` 与
`DPS_ALLOW_DRAFT_CONTRACT=true`，生成可供开发和 CI
联调的 `dist/`。产物中的 `release-manifest.json` 会将其标记为 `Development`；
该产物不能作为 Production Candidate 发布。

默认构建身份始终是 `Development`，不能自行宣称 Production Candidate。Phase 0
正式版本就绪后，仅发布门禁可以显式提供 `DPS_ARTIFACT_CLASS=ProductionCandidate`、
非 Draft 的 `DPS_CONTRACT_VERSION` 和正式 `DPS_RELEASE_ID`；同时不得设置
`DPS_ALLOW_DRAFT_CONTRACT`。`dev`、`draft`、`smoke`（包括 `_dev`/`_smoke`）
ReleaseId 均会被 Production Candidate 门禁拒绝。

## 同源认证流程

登录核心顺序固定为：

```text
GET /api/v1/security/antiforgery
POST /api/v1/auth/login
GET /api/v1/bootstrap
SignalR /hubs/runtime（先订阅并缓冲）
GET /api/v1/runtime/snapshot
丢弃 streamSeq <= lastStreamSeq 的缓冲，连续回放后进入 Live
```

登录完成后会重新获取绑定当前认证 Session 的 Anti-forgery Token，供后续 Command
和 Logout 使用。任一 API 返回 `401` 时，客户端清空 Session 与 Runtime Projection、
停止 Realtime Coordinator，并回到 Login。浏览器不持久化生产事实或长期 Token。

Contract Simulator 仅通过开发期动态导入启用；产物扫描会拒绝 Simulator、演示账号、
外部 CDN、Service Worker、Source Map 和设备直连特征进入构建产物。
