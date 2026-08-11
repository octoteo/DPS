# Frontend Requirements Traceability

| Requirement | SAD | Vue Module | Verification |
| --- | --- | --- | --- |
| TECH-003/004/006/007 | 6, 10, 23, 28 | app/api/realtime | production build、ReleaseId、refresh E2E |
| HMI-001～016 | 9, 10, 22, 23 | layout/modules/stores | component、E2E、visual、storage audit |
| PRD 28.3 / HMI-006/009/015 | 9、23 | `RuntimeStatusRail`、`WorkstationLayout` | `runtime-status-rail.spec.ts`、1366×768 Simulator visual check |
| HMI-006/008/009/015/016、ALM-001 | 9、23、26 | `RecoveryBanner`、`AlarmBanner`、Shell priority stack | VersionMismatch/Offline/Recovery/Service Block/Critical Alarm Component Test、1366/1920 Light/Dark Edge visual |
| API-001～008 | 10, 22, 37 | api/commands | contract、idempotency、security tests |
| HMI-007/008/012、API-002/003/004、SEC-004/013 | 10、22、30、36 | `operation-gate-matrix.json`、Route/Query/Command Catalog、`CommandGateEvaluator` | C#/TypeScript matrix parity、Direct API Permission/Reauth/Reason/ExpectedVersion、fail-closed client tests |
| RTM-001～005 | 10 | realtime/stores | disconnect、gap、epoch、resync tests |
| SEC-004～008/011/012 | 22 | auth/api/components | re-auth、anti-forgery、XSS、CSP review |
| SEC-003/004/013、SAD 22.1 | 22、32 | `AuthClient`、`WorkstationLockOverlay`、`HighRiskConfirmDialog`、Session Store | Server Integration、Auth/Component/Coordinator tests、1366/1920 visual |
| RTM-001～007、HMI-015/016、NFR-REL | 10、23、27 | `RealtimeCoordinator`、Runtime Store、Status Rail | Delivery Unready → Stale、5s Bootstrap Retry、Snapshot → Live Integration |
| MIG-UI-001～005 | 23, 30 | modules/simulator | architecture、2D/3D fallback、production scan |
| NFR-PERF-002/003 | 26 | layout/virtual-table | interaction、10万级分页 projection |
| NFR-UX-001～003 | 9, 23 | styles/components | 1366/1920、100/125/150%、touch visual |

## Phase 0 Gate

- PRD/SAD 状态：`v2.0.0-DRAFT`，尚未宣称 Production Candidate 冻结。
- SITE-001～016：全部保持 `TODO_SITE_CONFIRMATION`，不得引入演示默认值。
- 前端 Contract：本仓库当前实现 Draft v2.0.0，Server 提供 OpenAPI/SignalR schema 后执行兼容审查。
