# 故障验证矩阵

| ID | 故障 | 必须保持的不变量 | 自动化覆盖 | 真实环境状态 |
|---|---|---|---|---|
| FT-001 | HMI 刷新或 Edge 崩溃 | Server Runtime 继续；重连必须 Bootstrap/Snapshot | Frontend E2E | `BLOCKED_ENVIRONMENT` |
| FT-002 | SignalR 序列缺口 | UI 离开 Live，不提交危险命令 | Unit / Integration | `NOT_RUN` |
| FT-003 | Server 进程终止 | 已提交 Command 不重复执行 | Crash-point script | `BLOCKED_ENVIRONMENT` |
| FT-004 | SQLite 不可写 | 不产生新生产事实；`OperationalReady=false` | Fault script | `BLOCKED_ENVIRONMENT` |
| FT-005 | 重复 `commandId` | 同一意图返回旧状态，不同意图返回 `409` | Backend Integration | `NOT_RUN` |
| FT-006 | 设备超时或断线 | 进入 TimedOut/Unknown，不隐式成功 | Communication Integration | `BLOCKED_ENVIRONMENT` |
| FT-007 | `ReleaseId` 不一致 | VersionMismatch；高风险动作被阻断 | Release script | `BLOCKED_ENVIRONMENT` |
| FT-008 | Restore/Upgrade 中断 | 回滚与恢复 Evidence 可审计 | Upgrade script | `BLOCKED_ENVIRONMENT` |

表内状态是允许的 Evidence 语义，不代表本次执行结果。每次验证的真实结论写入 Work Item `evidence.json`，本矩阵只定义覆盖关系。
