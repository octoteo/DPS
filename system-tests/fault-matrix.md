# Fault Matrix

| ID | Fault | Expected invariant | Evidence status |
| --- | --- | --- | --- |
| FT-001 | HMI F5 / Edge crash | Server Runtime continues; reconnect must Bootstrap/Snapshot | Automated frontend pending full E2E |
| FT-002 | SignalR gap | UI leaves Live and performs no dangerous command | Unit/integration baseline present |
| FT-003 | Server process kill | committed Command is not executed twice | Crash-point harness pending |
| FT-004 | SQLite not writable | no new production fact; OperationalReady=false | Fault injection pending |
| FT-005 | Duplicate commandId | same request returns existing state; different intent returns 409 | Backend integration covered |
| FT-006 | Device timeout/connection loss | outcome becomes TimedOut/Unknown; never implicit success | Driver/HIL pending |
| FT-007 | ReleaseId mismatch | VersionMismatch; high-risk action blocked | Frontend integration pending |
| FT-008 | Restore/Upgrade interruption | rollback/recovery evidence remains auditable | Updater implementation pending |
