# DPS 前端

```mermaid
flowchart LR
    HMI[Vue HMI] -->|Command / Query| Server[DPS Server]
    Server -->|Bootstrap / Snapshot| HMI
    Server -->|SignalR Projection| HMI
    Simulator[Contract Simulator] -. Development only .-> HMI
```

前端是可重建的操作 Projection，不持有生产事实，不直接访问设备、SQLite 或散落的 endpoint。当前 Contract 与 `ReleaseId` 从 [Contract Manifest](../contracts/contract-manifest.json) 和构建环境读取，不在本文硬编码。

## 设计体系与组件契约

前端 HMI 视觉风格、触控阶梯与排版盒模型严格遵守根目录 [`DESIGN.md`](../DESIGN.md)：

- **盒模型与排版隔离**：原子通用组件（Button、Input、NumericKeypad 等）根节点严禁声明针对外部容器的排版样式（如 `margin`、`flex-basis` 或写死尺寸）；
- **高度标尺阶梯**：触控级 `--dps-touch` (46px)、紧凑级 `--dps-input-height` (36px)、致密级 `--dps-control-height-dense` (28px)；同一网格行表单项强制对齐；
- **防溢出契约**：所有 Flex/Grid 子项必须声明 `min-width: 0`，1024 视口下严禁产生非预期的横向滚动条；
- **工控操作员不变量**：严禁向操作员暴露技术内部乐观锁版本号（Version），界面文案全量强制规范简体中文。

## 开发与统一验证

在仓库根目录优先执行：

```powershell
pwsh -NoProfile -File .\eng\verify.ps1 -Profile Build
pwsh -NoProfile -File .\eng\verify.ps1 -Profile Full
```

前端局部开发命令：

```powershell
corepack pnpm --dir frontend install --frozen-lockfile
corepack pnpm --dir frontend typecheck
corepack pnpm --dir frontend lint
corepack pnpm --dir frontend lint:style
corepack pnpm --dir frontend test:unit
corepack pnpm --dir frontend test:integration
corepack pnpm --dir frontend build:draft
```

`build:draft` 生成 Development 工件，不能声明 Production Candidate。只有 Release profile 可以在 TBC、Contract 与发布门禁通过后生成候选包。

## 同源认证与实时恢复

```mermaid
sequenceDiagram
    participant H as HMI
    participant A as HTTP API
    participant R as SignalR
    H->>A: GET /api/v1/security/antiforgery
    H->>A: POST /api/v1/auth/login
    H->>A: GET /api/v1/bootstrap
    H->>R: 连接并缓冲 RuntimeEvent
    H->>A: GET /api/v1/runtime/snapshot
    A-->>H: lastStreamSeq / serverEpoch
    R-->>H: 连续回放后进入 Live
```

登录后重新获取绑定当前 Session 的 Anti-forgery Token。任一 API 返回 `401` 时，客户端清空 Session 与 Runtime Projection、停止 Realtime Coordinator 并回到登录页。

SignalR 断线、`streamSeq` 缺口或 `serverEpoch` 变化后必须重新 Bootstrap/Snapshot。浏览器不持久化生产事实或长期 Token。

Contract Simulator 仅在 Development 动态导入。Production 工件扫描拒绝 Simulator、演示账号、外部 CDN、Service Worker、Source Map 与设备直连特征。
