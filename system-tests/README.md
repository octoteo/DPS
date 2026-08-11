# System Tests

本目录承载不能由单进程 Unit/Integration Test 代替的系统证据：

- Server 强杀点：Tx A 前后、设备发送前后、Accepted/Completed、Tx B 前后。
- HMI F5、SignalR 断线、`serverEpoch` 变化、`streamSeq` 缺口和 Snapshot 重建。
- SQLite read-only、磁盘满、WAL/Checkpoint、Backup/Restore 和 Schema mismatch。
- PLC/Camera/Scale/Robot/Conveyor HIL 与协议故障注入。
- Edge/Kiosk、Windows Service Recovery、升级/回滚和 ReleaseId mismatch。
- 8/24/72 小时资源曲线、内存/Handle/WebSocket/GPU/监听器泄漏。

真实 HIL/FAT/SAT 证据必须引用签署的现场 ICD；Simulator 结果只能作为开发证据。
