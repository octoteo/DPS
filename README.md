# DPS 生产调度与 HMI

DPS 是面向工业现场的生产调度与 HMI 系统，采用 ASP.NET Core 10、Vue 3、SignalR 与 SQLite。`backend` 持有生产 Runtime 和业务事实，`frontend` 是可重建的操作 Projection。

```mermaid
flowchart LR
    操作员 --> HMI[Web HMI\nVue]
    HMI -->|Command / Query| Runtime[生产 Runtime\nASP.NET Core]
    Runtime -->|Realtime Projection| HMI
    Runtime --> 数据库[(SQLite)]
    Runtime --> 设备[PLC / Camera / Scale]
```

## 仓库目录

| 路径 | 职责 |
|---|---|
| `backend/` | Domain、Application、Runtime、Persistence、Identity 与设备适配 |
| `frontend/` | Vue HMI、Projection、UI 测试 |
| `contracts/` | API、Realtime、TBC、追踪与机器 Schema |
| `system-tests/` | 跨进程、故障恢复、Simulator 与长稳验证 |
| `deploy/` | Windows Service、Kiosk、升级与部署配置 |
| `eng/` | Bootstrap、验证、Evidence 与确定性打包入口 |
| `docs/` | 产品、架构、ADR、工程规范与 Work Item |
| `reference/` | 只读原型和视觉参考 |

## 事实源入口

- [文档地图](docs/README.md)
- [Agent 工程规则](AGENTS.md)
- `contracts/contract-manifest.json`
- `contracts/tbc-register.json`
- `contracts/traceability.json`

事实冲突按 `AGENTS.md` 的优先级处理。源码和测试说明当前实现，不反向覆盖产品或架构目标。

## 环境与 Bootstrap

| 工具 | 要求 |
|---|---|
| PowerShell | Windows PowerShell 5.1 或 PowerShell 7 |
| .NET SDK | `10.0.400`，以 `global.json` 为准 |
| Node.js | `>=22` |
| pnpm | `10.26.1`，通过 Corepack 调用 |

Bootstrap 只验证工具并执行 locked restore，不安装系统软件：

```powershell
pwsh -NoProfile -File .\eng\bootstrap.ps1
```

## 统一验证

```powershell
pwsh -NoProfile -File .\eng\verify.ps1 -Profile Build
pwsh -NoProfile -File .\eng\verify.ps1 -Profile Full
pwsh -NoProfile -File .\eng\verify.ps1 -Profile Release
```

| Profile | 结论 |
|---|---|
| `Build` | locked restore、0-warning backend build、frontend typecheck/build |
| `Full` | `Build` 加全量软件测试、Contract、架构、Migration、Simulator、文档、secret 与 TBC 检查 |
| `Release` | `Full` 加 Production TBC、SBOM、漏洞/许可证、确定性 package 与 release verification |

根目录 `build.ps1`、`test.ps1`、`pack.ps1` 是兼容包装器。未来 CI 只需调用 `eng/verify.ps1`。

## Engineering Smoke 与 Production Release

Engineering Smoke 用于验证软件和打包链，不代表真实设备或现场就绪。Production Release 还必须通过阻断 TBC、真实环境证据和发布完整性门禁；缺失时返回 `BLOCKED_TBC` 或 `BLOCKED_ENVIRONMENT`，不得伪造通过。

## Work Item 与 Evidence

高风险或跨层变更使用 `docs/work-items/<id>/spec.md`。实现先提交，再在 clean commit 上验证，随后单独提交引用该 commit 的 `evidence.json`。原始日志保存在 ignored `artifacts/evidence/`。

TBC 与发布影响见 `contracts/tbc-register.json`，Requirement 到代码和测试的关系见 `contracts/traceability.json`。
