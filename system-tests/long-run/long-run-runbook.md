# DPS 8/24/72h 长稳测试执行 Runbook

- 适用范围：DPS Single-node High Reliability 部署形态（ADR-0004）下的 8 / 24 / 72 小时长稳测试。
- 文档定位：本 Runbook 描述现场执行步骤、负载参数、检查点与判定标准，配合 `LongRun-Harness.psm1`、`Run-LongRunTest.ps1`、`Collect-ResourceMetrics.ps1` 与 `long-run-thresholds.json` 使用。
- 规则提醒：未经现场签署的配置保持 `TODO_SITE_CONFIRMATION`、`Unknown` 或 `Unconfigured`；Simulator 结果只能作为开发证据，不能替代 FAT/SAT 现场 HIL 证据。

---

## 1. 目标硬件要求

> 所有具体型号、规格、电源与散热要求均为 `TODO_SITE_CONFIRMATION`，等待 SITE 团队根据现场 ICD 与 PRD/SAD v2.0.0 现场评审冻结。

| 项目 | 要求 | 备注 |
| --- | --- | --- |
| 机型与 CPU | `TODO_SITE_CONFIRMATION` | PRD v2.0.0 §15 建议 Windows 10/11 x64、N100/N95 同级四核起；现场目标机以 ICD 为准 |
| 内存 | `TODO_SITE_CONFIRMATION` | PRD v2.0.0 §15 建议 ≥ 8 GB；72h 测试建议 ≥ 16 GB |
| 系统盘 | `TODO_SITE_CONFIRMATION` | SSD，剩余空间应能容纳 dps.db 增长 + WAL/Backup + 72h metrics CSV |
| 数据盘 | `TODO_SITE_CONFIRMATION` | 含 `dps.db`、`identity.db`、`data-protection-keys`，需独立 I/O 队列 |
| 网络 | `TODO_SITE_CONFIRMATION` | OT VLAN 隔离、PLC/Camera/Scale/Robot 独占 Session，无互联网出口 |
| GPU（可选） | `TODO_SITE_CONFIRMATION` | 3D 视图可选；如启用则 `nvidia-smi` 必须可用 |
| UPS 与断电保持 | `TODO_SITE_CONFIRMATION` | ADR-0004 待冻结指标 |
| 时间同步 | `TODO_SITE_CONFIRMATION` | PLC 与 Windows 时间同步策略在现场明确 |

---

## 2. 测试前置条件

执行长稳测试前必须确认：

1. **目标硬件已就位**：上表全部硬件要求已由 SITE 团队签字冻结。
2. **DPS Release 已签署安装**：通过 `Domec.DPS.Updater initialize` 在受 ACL 保护的 ProgramData 下创建 `dps.db` / `identity.db` 与初始管理员账户；现场 ICD 上 ReleaseId 已对齐。
3. **数据库初始化**：`DatabaseStartup__Mode=ValidateOnly` 启动校验通过；Schema 版本与 `Release.ApiContractVersion` / `Release.RealtimeContractVersion` 一致。
4. **Simulator 配置（开发证据用）**：若运行在开发环境，`Domec.DPS.Simulation` 必须以 `Production=false` 启动；Production build 不得包含 Simulator（参见 AGENTS.md 第 10 条）。
5. **现场 HIL 配置（FAT/SAT 用）**：PLC/Camera/Scale/Robot 的 OPC UA / Modbus TCP / Custom TCP 端点按现场 ICD 接线与配置；信号对账通过 Bootstrap/Snapshot 验证 `serverEpoch` 与 `streamSeq` 连续。
6. **数据根目录权限**：`dps.db`、`identity.db`、`data-protection-keys` 目录的 ACL 仅授予 DPS Service 账户与本地 Administrator；测试账户具备读取 metrics CSV 与 longrun.log 的权限。
7. **LAN HTTP 安全偏离确认**：现场已签署 `SEC-RISK-001` 风险接受记录；OT VLAN、Firewall allowlist 与可审计的风险接受齐备，未隐瞒为满足 Web Security P0。
8. **测试脚本就绪**：`system-tests/long-run/` 下 `LongRun-Harness.psm1`、`Run-LongRunTest.ps1`、`Collect-ResourceMetrics.ps1`、`long-run-thresholds.json` 与本 Runbook 已通过 Parser 校验与 DryRun。
9. **观测通道就绪**：`/health/live`、`/health/operational`、`/health/version`、`/api/v1/bootstrap`、`/api/v1/observability/runtime`（如启用 DeviceRead 权限）可在 OT VLAN 内访问；测试账户已具备提交 `System.Ping` 与 `Material.Save` 的最小权限。
10. **现场回退方案就绪**：Backup/Restore 演练已通过（参见 `system-tests/backup-restore/Run-BackupRestoreDrill.ps1`）；ReleaseId mismatch、SQLite 只读、设备 timeout 等 fault 已通过 CrashPoint 测试。

---

## 3. 负载参数

| 参数 | 默认值 | 说明 |
| --- | --- | --- |
| Command 提交速率 | `CommandIntervalSeconds=5`（≈720 次/小时） | 轮转 `System.Ping` 与 `Material.Save`；前者覆盖命令管线，后者覆盖 Single Writer + SQLite WAL + Outbox |
| 并发数 | 1（单 session，单线程） | ADR-0004 单写者；不允许多客户端并行写命令 |
| 故障注入间隔 | `FaultIntervalMinutes=10` | 轮转 `SignalRReconnect`（Bootstrap 重新获取 stub）与 `DiskDelay`（256 MiB 临时文件写入删除） |
| 指标采样间隔 | `MetricsIntervalSeconds=60` | 由 `Collect-ResourceMetrics.ps1` 后台执行，写入 `metrics-LongRun-{duration}h.csv` |
| 健康快照间隔 | `MetricsIntervalSeconds=60` | 与指标同步，写入 `longrun-health.jsonl` |
| 负载类型 | `System.Ping` + `Material.Save`（FinishedGoods, `enabledForPalletizing=false`） | 不依赖 Operational Capability；不触发设备 dispatch；现场 HIL 时应替换为实际生产 Command |
| 信号 | `TODO_SITE_CONFIRMATION` | 现场 HIL 负载 Command 的速率、并发与目标状态需要 SITE 团队按 ICD 冻结 |

> `SignalRReconnect` 当前为 stub：调用 `Get-Bootstrap` 重新获取 `serverEpoch` / `streamSeq`，并未实际驱动 SignalR client。完整 SignalR 断线重连需要 HMI / Kiosk 在场运行，列为 `TODO_SITE_CONFIRMATION`。

---

## 4. 执行步骤

按 8h → 24h → 72h 递进执行。每阶段必须独立完成、独立生成报告、独立归档；不允许跨阶段共享 Server 进程。

### 4.1 前置准备（每阶段开始前）

1. SSH / Console 登录目标机，确认 DPS Release 已安装、数据根目录权限正确。
2. 在 PowerShell 5.1 或 PowerShell 7 中切换到 `system-tests\long-run` 目录。
3. 语法 / DryRun 校验：
   ```powershell
   .\Run-LongRunTest.ps1 -DryRun -DurationHours 8
   ```
4. 确认 `long-run-thresholds.json` 存在且为有效 JSON；确认 `Collect-ResourceMetrics.ps1` 在 `dotnet` 进程不存在时能写出 N/A 行。

### 4.2 8 小时长稳测试

```powershell
.\Run-LongRunTest.ps1 -DurationHours 8 `
    -ReleaseId <site-signed-release-id> `
    -Configuration Release `
    -Port 5043 `
    -CommandIntervalSeconds 5 `
    -MetricsIntervalSeconds 60 `
    -FaultIntervalMinutes 10
```

- 目的：捕获首批资源曲线，验证 Server 在持续负载下无崩溃、无内存泄漏。
- 退出条件：脚本返回 exit 0；`longrun-*.json` 报告 `status=Pass`；`crashCount=0`、`oomCount=0`。

### 4.3 24 小时长稳测试

- 前置：8h 测试 PASS 且 metrics CSV 显示资源曲线无单调上升。
- 命令：`.\Run-LongRunTest.ps1 -DurationHours 24 -ReleaseId <id> -Configuration Release ...`
- 目的：覆盖单日昼夜温差与值班交接；验证 SQLite WAL Checkpoint、Outbox backpressure 与 SignalR Delivery 健康曲线稳定。

### 4.4 72 小时长稳测试

- 前置：24h 测试 PASS，Backup/Restore 演练已通过。
- 命令：`.\Run-LongRunTest.ps1 -DurationHours 72 -ReleaseId <id> -Configuration Release ...`
- 目的：覆盖完整 3 天，验证 Windows Service Recovery、Single Writer 长稳、Outbox backpressure、Bootstrap/Snapshot 重建（如触发）与磁盘增长曲线在阈值内。

---

## 5. 检查点

### 5.1 每 1 小时检查项

由现场值班人员执行（无脚本依赖）：

1. `longrun.log` 末尾无 `WARNING` / `Failed` / `unexpected exit`。
2. `metrics-*.csv` 行数 ≈ 60（每分钟一行）；`mem_mb`、`handles`、`db_size_mb` 无单调上升迹象。
3. `longrun-health.jsonl` 末尾 `serviceReady=true`、`operationalReady=true`、`serverEpoch` 未变化（除非已记录 Bootstrap 重建）。
4. HMI（Edge Kiosk）当前页面正常显示生产总览；F5 刷新可重新 Bootstrap。
5. PLC 侧无未确认报警、无 DPR 与 DPS 通信中断告警。

### 5.2 每 8 小时检查项

1. 累计命令数与预期速率（720/h）误差 ≤ 10%；若偏差 > 10%，记录为 `TODO_SITE_CONFIRMATION`。
2. 累计 fault 注入次数 = `Floor(elapsedHours * 6)`（每 10 分钟一次）；SignalRReconnect 与 DiskDelay 交替。
3. `metrics-*.csv` 中 `cpu_avg_pct` 与 `cpu_max_pct` 在阈值内。
4. `db_size_mb` 增量曲线在阈值内（参见 §6）。
5. `dps.db-wal` / `dps.db-shm` 文件大小回到基线，无未 Checkpoint 残留。
6. Windows Event Viewer 中 `Application` / `System` 无 DPS 相关 Error / Critical。
7. 备份演练（24h 与 72h 阶段）：阶段结束后立刻执行 `Run-BackupRestoreDrill.ps1`，验证可恢复。

### 5.3 结束检查项

1. 脚本 exit 0；`status=Pass`。
2. `crashCount=0`、`oomCount=0`。
3. metrics CSV 行数 ≈ `DurationHours * 60 / MetricsIntervalSeconds`。
4. metrics summary（`mem_max_mb`、`handles_max`、`cpu_max_pct`、`db_size_growth_mb`）在 `long-run-thresholds.json` 阈值内（阈值解冻后）。
5. `longrun-health.jsonl` 全量扫描，确认无 `serviceReady=false` 持续 > 30s 的窗口。
6. 故障日志 `faultLog` 中 SignalRReconnect 与 DiskDelay 状态均为 `OK`。
7. 报告 JSON 与 metrics CSV 已归档（参见 §8）。

---

## 6. 判定标准

判定阈值统一存放于 `system-tests/long-run/long-run-thresholds.json`。当前所有资源阈值字段为 `TODO_SITE_CONFIRMATION`，等待 SITE 团队按现场 ICD 与硬件能力冻结。脚本本身只对 `crashCount` 与 `oomCount`（均为 0）做硬判定，资源阈值留待人工对照：

| 字段 | 含义 | 当前值 | 说明 |
| --- | --- | --- | --- |
| `duration` | 测试目标时长 | `TODO_SITE_CONFIRMATION` | 8/24/72 三档分别冻结 |
| `memoryGrowthMaxMb` | Working Set 增量上限 | `TODO_SITE_CONFIRMATION` | 终值 - 起始值 |
| `handleCountMax` | Handle 数上限 | `TODO_SITE_CONFIRMATION` | 反映资源句柄泄漏 |
| `websocketAccumulationMax` | WebSocket 累积上限 | `TODO_SITE_CONFIRMATION` | 当前 metrics 列为 TODO_SITE_CONFIRMATION，待 Server 暴露 API 后冻结 |
| `cpuAvgMaxPct` | 平均 CPU% 上限 | `TODO_SITE_CONFIRMATION` | 反映稳态资源占用 |
| `dbSizeGrowthMaxMb` | 数据库增长上限 | `TODO_SITE_CONFIRMATION` | dps.db + WAL/SHM 总和 |
| `crashCount` | Server 进程崩溃次数 | 0 | 硬判定：>0 即 FAIL |
| `oomCount` | OOM 触发次数 | 0 | 硬判定：>0 即 FAIL |

> 在 SITE 解冻阈值前，长稳 PASS 仅代表“Server 在持续负载下未崩溃、未 OOM”，不构成资源泄漏与容量验收结论。

---

## 7. 异常处理

### 7.1 Server 进程崩溃

- 脚本检测到 `ServerProcess.HasExited=true` 即自增 `crashCount` 并尝试自动重启；自动重启失败时退出循环并写入 `status=Fail` 报告。
- 现场处置：
  1. 抓取 `server-stdout.log` / `server-stderr.log` 末尾 5MB 归档。
  2. 不删除 `dps.db` / `identity.db`；让 Recovery Service 在重启后完成 in-flight → Unknown 收敛。
  3. 联系 DPS 后端负责人；禁止在未签字情况下手工删除 WAL/SHM。
- 若 `crashCount > 0`，本阶段直接 FAIL；不进入下一阶段。

### 7.2 磁盘满 / SQLite 只读

- 表现：`/health/operational` 返回 503；`/api/v1/bootstrap` 中 `serviceReady=false`，`operationalDisabledReasons` 包含 `DpsDatabaseUnavailable`。
- 现场处置：
  1. 立即停止 `Run-LongRunTest.ps1`（Ctrl+C），保留数据现场。
  2. 检查 `dps.db` 所在卷剩余空间；删除 metrics 临时文件 / 旧备份归档。
  3. 确认 `dps.db` / `identity.db` 的只读属性已清除（参见 `Set-DatabaseReadWrite`）。
  4. 重启 Server 并通过 `Get-Bootstrap` 验证 `serviceReady=true`。
- 不允许在磁盘满状态下重启测试，以免污染下一阶段 metrics 曲线。

### 7.3 网络断开 / SignalR 中断

- 表现：`/health/live` 仍 200；HMI 显示 Live 中断或 Snapshot 重建提示。
- 现场处置：
  1. 不重启 Server；让 SignalR Delivery 在网络恢复后自动收敛。
  2. 在 `longrun-health.jsonl` 中确认 `serverEpoch` 在恢复后保持稳定。
  3. 若 `streamSeq` 出现缺口，必须等待 Bootstrap/Snapshot 重建完成（参见 AGENTS.md 第 6 条）。
- `Invoke-LightFault SignalRReconnect` stub 不会真正模拟 SignalR 断线；完整验证需 HMI/Kiosk 在场，列为 `TODO_SITE_CONFIRMATION`。

### 7.4 GPU / nvidia-smi 缺失

- `gpu_pct` 列记录为 `N/A`；不影响 PASS 判定。
- 若 PRD/SAD 中 3D 视图为 P0，需现场补充 GPU 监控并解冻阈值。

### 7.5 Windows Service 重启

- 若 OS / Windows Service Manager 触发非预期重启，按 §7.1 处理。
- ADR-0004 中 Windows Service Recovery 次数与退避参数为 `TODO_SITE_CONFIRMATION`；现场应记录每次恢复的发生时间、恢复次数与最终退出码。

---

## 8. 报告归档要求

每阶段结束后 24 小时内必须完成以下归档（命名约定：`<site>-<releaseId>-<duration>h-<yyyyMMdd>`）：

1. **JSON 报告**：`Run-LongRunTest.ps1` 输出的 `longrun-{duration}h-{stamp}.json`，包含 `status`、`commandCount`、`faultCount`、`crashCount`、`oomCount`、`metricsSummary`、`faultLog`、`thresholds`。
2. **Metrics CSV**：`metrics-LongRun-{duration}h.csv`，全量保留，不得编辑。
3. **Health 日志**：`longrun-health.jsonl`，JSON Lines 格式，按需切片归档。
4. **Server 日志**：`server-stdout.log` / `server-stderr.log`，按需切片为每 24h 一个文件。
5. **运行日志**：`longrun.log` + `test.log`（CrashPoint-Harness 共享）。
6. **现场记录**：值班人员每 1h / 每 8h / 结束检查项签字表（电子或纸质），含 `TODO_SITE_CONFIRMATION` 的现场观察与签字冻结结论。
7. **回归链接**：将本阶段 JSON 报告路径登记到追踪矩阵（与 fault-matrix.md 中 FT-003/FT-004/FT-006/FT-007/FT-008 的现场证据相互引用）。

> 未经 SITE 团队签字的资源阈值，归档报告的 PASS 结论仅覆盖 `crashCount=0` / `oomCount=0` 与现场观察项；资源容量结论待阈值解冻后追加。
