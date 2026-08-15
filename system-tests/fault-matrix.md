# Fault Matrix

| ID | Fault | Expected invariant | Evidence status |
| --- | --- | --- | --- |
| FT-001 | HMI F5 / Edge crash | Server Runtime continues; reconnect must Bootstrap/Snapshot | Automated frontend pending full E2E |
| FT-002 | SignalR gap | UI leaves Live and performs no dangerous command | Unit/integration baseline present |
| FT-003 | Server process kill | committed Command is not executed twice | Automated script implemented (pending target hardware validation) |
| FT-004 | SQLite not writable | no new production fact; OperationalReady=false | Automated script implemented (pending target hardware validation) |
| FT-005 | Duplicate commandId | same request returns existing state; different intent returns 409 | Backend integration covered |
| FT-006 | Device timeout/connection loss | outcome becomes TimedOut/Unknown; never implicit success | In-process integration tests automated (`Domec.DPS.Communication.IntegrationTests/FaultInjectionMatrixTests`: TCP 断连重连/Modbus 静默超时/Modbus 异常码/CustomTcp 粘包半包非法帧/延迟孤儿/重复响应/宿主停止重启；pending target hardware validation) |
| FT-007 | ReleaseId mismatch | VersionMismatch; high-risk action blocked | Automated script implemented (pending target hardware validation) |
| FT-008 | Restore/Upgrade interruption | rollback/recovery evidence remains auditable | Automated script implemented (pending target hardware validation) |
