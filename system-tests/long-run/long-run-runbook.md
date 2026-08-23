---
documentId: DPS-RUNBOOK-LONG-RUN
title: 8/24/72 小时长稳验证
version: 1.0.0
status: Active
canonical: false
documentType: verification-runbook
---

# 8/24/72 小时长稳验证 Runbook

## 一页验证流程

```mermaid
flowchart LR
    Gate[目标环境与 Release 门禁] --> Dry[Dry Run]
    Dry --> H8[8h]
    H8 -->|通过| H24[24h]
    H24 -->|通过| H72[72h]
    H72 --> Collect[报告与原始指标]
    Collect --> Evidence[evidence.json]
    Gate -->|事实缺失| Blocked[BLOCKED_TBC / BLOCKED_ENVIRONMENT]
```

| 中文概念 | Code / API 映射 | 含义 |
|---|---|---|
| 长稳执行器 | `Run-LongRunTest.ps1` | 驱动负载、故障注入与报告 |
| 资源采集器 | `Collect-ResourceMetrics.ps1` | 采集 CPU、内存、Handle 与磁盘趋势 |
| 阈值配置 | `long-run-thresholds.json` | 版本化硬件与容量判定 |
| 环境门禁 | `ENV-SOAK-001` | 目标硬件 72h Evidence |

本 Runbook 适用于 [单节点高可靠 Profile](../../docs/adr/0004-availability-profile.md)。Simulator 结果只形成 Engineering Evidence，不能替代目标硬件、HIL、FAT 或 SAT。

## 目标环境

| 项目 | 当前要求 | 缺失行为 |
|---|---|---|
| CPU、内存、系统盘与数据盘 | `TODO_SITE_CONFIRMATION` | `BLOCKED_TBC` |
| OT 网络与设备连接 | `TODO_SITE_CONFIRMATION` | `BLOCKED_ENVIRONMENT` |
| UPS 与断电保持 | `TODO_SITE_CONFIRMATION` | 不声明断电恢复能力 |
| Windows 与 Runtime 版本 | 由 Release Manifest 与 TBC 冻结 | 不列入支持矩阵 |
| GPU | 仅启用 3D 时要求 | 未启用时记录 `NOT_RUN` |
| 时间同步 | PLC 与 Windows 策略需明确 | 不声明跨系统时间精度 |

具体阻断状态与 Evidence 要求由 [TBC Register](../../contracts/tbc-register.json) 的 `ENV-SOAK-001` 管理。

## 执行前门禁

| 门禁 | 可验证条件 |
|---|---|
| Release | `ReleaseId`、Contract Version 与 Hash 复验通过 |
| 数据库 | ValidateOnly、Schema 与 Migration 门禁通过 |
| 数据目录 | 生产数据库、身份数据库与 Data Protection Key ACL 正确 |
| 观测 | Health、Bootstrap 与 Runtime Observability 可访问 |
| 恢复 | Backup/Restore 与 Crash-point Engineering Test 已通过 |
| 环境 | Production 不包含 Simulator；Development Simulator 明确标记 |
| 安全 | `SEC-RISK-001` 与网络补偿控制状态真实可见 |
| 脚本 | Parser、Dry Run 与配置 JSON 校验通过 |

任何一项失败都停止当前阶段，并保存诊断。不得通过修改阈值、删除指标或切换演示配置获得 PASS。

## 默认工程负载

| 参数 | 默认值 | 覆盖 |
|---|---|---|
| Command 间隔 | `CommandIntervalSeconds=5` | `System.Ping` 与 `Material.Save` |
| 并发 | 1 个 Session、单线程 | Single Writer 主路径 |
| 故障间隔 | `FaultIntervalMinutes=10` | SignalR reconnect stub 与 DiskDelay |
| 指标间隔 | `MetricsIntervalSeconds=60` | 资源 CSV 与 Health JSONL |
| Material | FinishedGoods、`enabledForPalletizing=false` | 不触发设备 Dispatch |

该默认负载不等于现场生产节拍。HIL 的 Command、速率、并发和目标状态保持 `TODO_SITE_CONFIRMATION`。

SignalR reconnect 当前只重新请求 Bootstrap，不驱动真实 SignalR Client。完整断线恢复必须由 HMI/Kiosk E2E 或现场环境提供 Evidence。

## 递进执行

每个阶段使用独立 Server 进程、独立输出目录和独立报告；不得跨阶段复用进程状态。

### 演练检查（Dry Run）

```powershell
Set-Location .\system-tests\long-run
.\Run-LongRunTest.ps1 -DryRun -DurationHours 8
```

### 8 小时阶段

```powershell
.\Run-LongRunTest.ps1 -DurationHours 8 `
  -ReleaseId '<RELEASE_ID>' `
  -Configuration Release `
  -Port 5043 `
  -CommandIntervalSeconds 5 `
  -MetricsIntervalSeconds 60 `
  -FaultIntervalMinutes 10
```

8h 阶段验证初始资源趋势、持续负载、故障注入与无崩溃基线。

### 24 与 72 小时阶段

```powershell
.\Run-LongRunTest.ps1 -DurationHours 24 -ReleaseId '<RELEASE_ID>' -Configuration Release
.\Run-LongRunTest.ps1 -DurationHours 72 -ReleaseId '<RELEASE_ID>' -Configuration Release
```

只有前一阶段满足当前可判定门禁时才能进入下一阶段。72h 前还必须确认 Backup/Restore 演练已完成。

## 自动与人工可观察检查

| 频率 | 检查 |
|---|---|
| 每分钟 | Health、CPU、Memory、Handle、数据库与 WAL 大小 |
| 每小时 | 日志异常、指标连续性、ServiceReady、OperationalReady、Epoch |
| 每 8 小时 | Command/Fault 数量、资源趋势、WAL Checkpoint、Windows Event |
| 阶段结束 | Report、CSV、JSONL、Crash/OOM、持续 Unready 窗口与恢复结果 |

检查记录由原始日志与结构化报告形成，不需要人员签字字段。现场观察可作为 Evidence attachment 引用，但不能覆盖机器结果。

## 判定状态

```mermaid
stateDiagram-v2
    [*] --> NOT_RUN
    NOT_RUN --> PASS: 当前门禁全部可判定且通过
    NOT_RUN --> FAIL: 软件或已冻结阈值失败
    NOT_RUN --> BLOCKED_TBC: 阈值或配置未冻结
    NOT_RUN --> BLOCKED_ENVIRONMENT: 目标硬件或外部设备缺失
```

| 字段 | 当前门禁 |
|---|---|
| `crashCount` | 必须为 0，否则 `FAIL` |
| `oomCount` | 必须为 0，否则 `FAIL` |
| `memoryGrowthMaxMb` | `TODO_SITE_CONFIRMATION` |
| `handleCountMax` | `TODO_SITE_CONFIRMATION` |
| `websocketAccumulationMax` | `TODO_SITE_CONFIRMATION` |
| `cpuAvgMaxPct` | `TODO_SITE_CONFIRMATION` |
| `dbSizeGrowthMaxMb` | `TODO_SITE_CONFIRMATION` |

资源阈值未冻结时，即使 `crashCount=0` 且 `oomCount=0`，也只能证明对应软件基线；不得声明容量、无泄漏或 Production Ready。

## 异常恢复

| 异常 | 立即动作 | 禁止 |
|---|---|---|
| Server 崩溃 | 保存日志与 Dump；保留数据库；重启后将在途命令收敛到 Unknown | 删除 WAL/SHM 或重跑覆盖现场 |
| 磁盘满/SQLite 只读 | 停止负载、保留现场、修复容量或 ACL、重新 Bootstrap | 在故障未清除时继续阶段 |
| 网络/SignalR 中断 | 不重启 Server；等待恢复并验证 Snapshot 重建 | 继续使用旧 Projection |
| Windows Service 重启 | 记录时间、次数、退出码与 Recovery | 把非预期重启当作正常 |
| GPU 不可用 | 3D 未启用则 `NOT_RUN`；启用则按门禁失败 | 伪造 GPU 指标 |

发生 `crashCount > 0` 或 `oomCount > 0` 时当前阶段直接 FAIL。修复后必须使用新的 Evidence 执行，不覆盖原报告。

## 报告与 Evidence

每阶段保留：

- `longrun-<duration>h-<stamp>.json`；
- `metrics-LongRun-<duration>h.csv`；
- `longrun-health.jsonl`；
- Server stdout/stderr 与 `longrun.log`；
- Release Manifest、硬件/OS 摘要、阈值配置 Hash；
- Backup/Restore、故障注入与恢复结果引用。

原始文件写入 ignored `artifacts/evidence/`。Git 中只提交引用 tested commit、命令、状态和摘要 Hash 的 Work Item `evidence.json`。
