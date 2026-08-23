# DPS 系统验证

```mermaid
flowchart LR
    Fault[故障注入] --> Software[Engineering Evidence]
    Simulator[Simulator] --> Software
    Software --> HIL[真实设备 HIL]
    HIL --> FAT[FAT / SAT]
    Soak[目标硬件长稳] --> FAT
```

本目录承载不能由单进程 Unit/Integration Test 代替的系统证据：

- Server 强杀、在途 Command、Outcome 与 Recovery。
- HMI 刷新、SignalR 断线、`serverEpoch` 变化、`streamSeq` 缺口和 Snapshot 重建。
- SQLite read-only、磁盘满、WAL/Checkpoint、Backup/Restore 与 Schema mismatch。
- PLC、Camera、Scale、Robot、Conveyor HIL 与协议故障注入。
- Edge/Kiosk、Windows Service Recovery、升级/回滚与 `ReleaseId` mismatch。
- 8/24/72 小时资源、内存、Handle、WebSocket、GPU 与监听器趋势。

Simulator 只能形成 Engineering Evidence。真实 HIL、FAT、SAT 与长稳状态由 [TBC Register](../contracts/tbc-register.json) 和对应 Evidence 决定。
