---
documentId: DPS-HANDOFF-ZCODE-DEVELOPMENT
title: DPS v2.2 ZCode Agent 开发交接
version: 1.0.0
status: Active
canonical: false
documentType: engineering-handoff
snapshotAt: 2026-08-29
---

# DPS v2.2 ZCode Agent 开发交接

## 一页交接关系

```mermaid
flowchart LR
    事实源[PRD / SAD / Contract] --> ZCode[ZCode Agent\n规格与实现]
    ZCode --> 实现提交[clean implementation commit]
    实现提交 --> Codex[Codex\n代码审查]
    Codex -->|有缺陷| ZCode
    Codex -->|审查通过| 验证[canonical Full verify]
    验证 --> Evidence[evidence.json\n独立 Evidence commit]
    Evidence --> 下一项[下一个 Work Item]
```

| 责任 | Owner | 交付边界 |
|---|---|---|
| 后续开发 | ZCode Agent | R4 收口及 R5～R11 的规格、实现、测试、Contract、Migration、HMI 和实现提交 |
| 代码审查 | Codex | 基于 commit 给出 findings；发现缺陷时退回 ZCode Agent，不直接修改实现 |
| 独立验收 | Codex | 在 clean implementation commit 上执行 canonical verify，确认 Traceability 与 Evidence |
| 产品决策与现场事实 | 用户 | 解决 `SPEC_CONFLICT`，确认 TBC、Release 与真实环境 Evidence |

本交接自 2026-08-29 生效。除非用户再次明确授权，Codex 不继续编写生产代码、Migration、Contract 或 HMI；验收所需的小型 `evidence.json` 与审查记录属于验收范围。

## 文档定位与事实源

本文件只记录交接时点的工程状态，不覆盖以下事实源：

1. 用户最新明确决策与仓库根目录 `AGENTS.md`。
2. [主 PRD](../../product/prd.md)与[配方功能 PRD](../../product/features/recipe.md)。
3. [主 SAD](../../architecture/sad.md)、[核心业务架构](../../architecture/core-business.md)与[设备通讯架构](../../architecture/device-communication.md)。
4. `contracts/` 下的 Schema、Manifest、Gate Matrix、Traceability 与 TBC Register。
5. 源码、Migration 与测试只作为当前实现证据。

若 Work Item 与 canonical facts 冲突，受影响能力返回 `SPEC_CONFLICT`，不得由 Agent 自行选择更方便的语义。

## 当前总目标

总目标仍是交付高可用、可扩展、稳定的 DPS v2.2 底层框架，并实现以下完整生产闭环：

```text
Recipe → Batch → S1 → S2 → Pick → HeldByRobot
→ Replan → Place → Pallet → Recovery
```

闭环还必须包含 `TerminalTrust`、`RemoteControlPolicy` 与 `ControlLease`。当前只达到部分能力的 `Feature Verified`，完整闭环尚未实现，也不满足 `Production Ready`。

## Work Item 状态快照

| 顺序 | Work Item | 当前状态 | 交接结论 |
|---|---|---|---|
| R0 | `runtime-contract-rebaseline` | Feature Verified | 已完成；Full Evidence `PASS` |
| R1 | `device-runtime-convergence` | Feature Verified | 已完成；Full Evidence `PASS` |
| R2 | `production-single-writer-kernel` | Feature Verified | 已完成；Full Evidence `PASS` |
| R3 | `recipe-engine` | Feature Verified | 已完成；Full Evidence `PASS` |
| R4 | `batch-pallet-runtime` | Code Complete candidate | 实现位于 dirty worktree；尚无 implementation commit 与 `evidence.json` |
| R5 | `s1-inspection-runtime` | Not Started | ZCode Agent 在 R4 正式验收后创建 Work Item 并实施 |
| R6 | `s2-routing-runtime` | Not Started | 尚未创建独立 Work Item |
| R7 | `pick-place-runtime` | Not Started | 尚未创建独立 Work Item |
| R8 | `production-recovery` | Not Started | 尚未创建独立 Work Item |
| R9 | `terminal-control-authority` | Not Started | 尚未创建独立 Work Item |
| R10 | `production-hmi-convergence` | Not Started | 尚未创建独立 Work Item |
| R11 | `runtime-feature-verification` | Not Started | 仅在 R0～R10 收口后执行完整闭环验收 |

`agent-infrastructure` 与 `document-convergence` 也已完成 Full Evidence，可作为 Agent 工作流和文档体系基线。

## 已验证基线与提交

| 能力 | 实现提交 | Evidence 提交 | Evidence 结论 |
|---|---|---|---|
| R0 Contract 基线 | `f1c95fe`、`b5513ca`、`39fd0ab` | `0f19f23` | Full `PASS`，`testedCommit=39fd0ab...` |
| R1 统一设备 Runtime | `17f8426`、`89673d4` | `8004efe` | Full `PASS`，`testedCommit=89673d4...` |
| R2 Production Single Writer | `72b92ae`、`8902e99` | `699637c` | Full `PASS`，`testedCommit=8902e99...` |
| R3 配方引擎 | `47916df` | `1a2426d` | Full `PASS`，`testedCommit=47916df...` |

交接时分支为 `main`，R4 候选代码基于 `1a2426d` 展开；后续交接文档提交不改变这项代码基线。不得把 dirty worktree 的测试结果描述为上述提交已经包含的能力。

## R4 当前工作树

交接时工作树包含 45 个 modified path 和 17 个 untracked path，全部属于 R4 批次与托盘运行时候选实现。禁止通过 `git reset --hard`、`git checkout --`、清理 untracked path 或重建平行实现来接手。

### 已实现候选范围

| 层 | 当前候选实现 |
|---|---|
| Domain | `Batch`、`PalletStation`、`PalletCycle`、`PalletPlacement` 与冻结的 `RecipeProductionSnapshot` |
| Application | Production repository、intent 与 `BatchChanged` / `PalletStationChanged` 通知 |
| Persistence | Migration `0009`、P01～P20 固定工位、批次/周期/占位表与唯一性边界 |
| Command Runtime | `Batch.Create/Start/Complete` 与 `Pallet.StartCycle/RequestClear/ConfirmCleared` |
| API / Realtime | Batch、Pallet Query Projection、六个 Command policy、两个 Realtime Event |
| HMI | 批次页面、20 工位纯 2D 托盘页面、Query/Command/Realtime projection |
| Contract | C# Contract、OpenAPI、Realtime Schema、frontend generated types、Manifest、Gate Matrix 与 Traceability |
| Test | Domain、Persistence、Contract、API、Frontend Unit/Component/Integration/E2E |

R4 规格入口为 [批次与托盘周期运行时](../../work-items/batch-pallet-runtime/spec.md)。Migration 必须继续追加在 `0009` 之后，不得修改 `0000`～`0009` 的已发布语义或 checksum。

### 已执行验证与限制

`artifacts/evidence/verify-20260828T063830Z/summary.json` 记录了一次 dirty worktree 上的 Full `PASS`，覆盖 backend、frontend、documents、contracts、architecture、migration、system、secrets 与 TBC engineering lane。

该结果只能作为 R4 候选实现健康度参考，不能成为正式 R4 Evidence：

- `testedCommit` 仍是 `1a2426d...`，该 commit 不包含 R4 变更。
- R4 尚未形成 clean implementation commit。
- `docs/work-items/batch-pallet-runtime/evidence.json` 尚不存在。
- System fault test `FT-006` 因 `System.Ping` 没有 device phase 而跳过，不能宣称已经证明真实设备派发超时语义。

`Pallet.ConfirmCleared` 当前必须 fail-closed。客户端自报布尔值或结果文本不构成可信的 Good/Fresh PLC 清托证据；R5/R7 接入可信设备 Projection 前，不得放宽 Server Gate 或启用 HMI 确认按钮。

## ZCode Agent 接手顺序

```mermaid
flowchart TD
    保全[保全当前 dirty worktree] --> 对照[对照 R4 spec 审查 diff]
    对照 --> 修复[修复缺陷并补齐测试]
    修复 --> 实现提交[R4 implementation commit]
    实现提交 --> CodexReview[交给 Codex 独立审查]
    CodexReview -->|有 finding| 修复
    CodexReview -->|通过| Full[clean commit Full verify]
    Full --> Evidence[R4 Evidence commit]
    Evidence --> R5[创建并实施 R5 Work Item]
```

| 门禁 | ZCode Agent 必须交付的状态 | Codex 验收动作 |
|---|---|---|
| R4 代码收口 | 工作树只包含 R4 范围，规格状态仍保持 `InProgress` | 审查 Domain 不变量、Migration、Contract、授权、fail-closed 和测试完整性 |
| 实现提交 | clean worktree 与唯一 implementation commit hash | 以该 hash 为审查和测试基线 |
| 审查修复 | 每个 finding 有代码、测试或明确 `SPEC_CONFLICT` 结果 | 复审新 commit，不在旧 commit 上生成 Evidence |
| Full 验证 | `eng/evidence.ps1 -WorkItemId batch-pallet-runtime -Profile Full` 实际成功 | 核对 `testedCommit`、lane、原始日志和 Traceability |
| Evidence 提交 | 仅提交小型 `evidence.json`，R4 spec 改为 `Completed` | 确认 Evidence commit 不混入实现变更 |

R5～R11 继续使用相同闭环。高风险、跨层、Contract、Migration、Persistence、Security、Recovery 或 Release 变更必须先创建 `docs/work-items/<id>/spec.md`，不得创建 `plan.md`、`tasks.md` 或 `checklist.md`。

## 剩余开发边界

| Work Item | 核心交付 | 必须保留的失败语义 |
|---|---|---|
| R5 S1 | QR 工位、称重工位、`BoxFlowId=Barcode`、NG 与完成握手 | 重复、错配、Stale、Unknown、Unstable 全部 fail-closed |
| R6 S2 | 二次读码、身份恢复、UPPER/LOWER 路由 | PLC Barcode 与 CAM-02 Barcode 冲突不得自动推进 |
| R7 Pick/Place | 独立任务序列、`HeldByRobot`、Place 前重规划、原子占位与计数 | Dispatch 后不能证明结果时进入 `DispatchedButUnknown` |
| R8 Recovery | `RecoveryCase`、启动对账、任务/设备/托盘一致性 | 恢复不删除原任务、Audit 或 Evidence |
| R9 Control Authority | `TerminalTrust`、`RemoteControlPolicy`、`ControlLease`、Dead-man | Client 自报 TerminalId 不可信；ForceTakeover 先阻断旧 Owner |
| R10 HMI | 全线纯 2D、配方/批次/托盘/恢复/控制权 Projection | HMI 不持有生产事实，不绕过 Query/Command/Realtime |
| R11 Verification | 全流程 Simulator、性能基线、Crash/Fault Matrix 与 Evidence | Simulator 不替代 HIL、FAT、SAT 或 72h Evidence |

## 跨层不变量

ZCode Agent 的任何实现都必须保持以下边界：

1. `backend` 是生产 Runtime 与业务事实所有者；`frontend` 只保存可重建 Projection。
2. 所有副作用经过 Command Contract；HTTP `202` 只表示已受理。
3. Production 写入经过 Single Writer；Single Writer 内不得等待设备网络 I/O。
4. Dispatch 后结果无法证明时进入 `DispatchedButUnknown`，不得伪装为失败或成功。
5. SignalR 断线、`streamSeq` 缺口或 `serverEpoch` 变化后重新 Bootstrap/Snapshot。
6. `Domec.DPS.Domain` 不依赖 Framework、Persistence、Identity 或设备 Driver。
7. wire change 同步 C# Contracts、OpenAPI/Realtime Schema、frontend generated types、Contract Test、Manifest、Gate Matrix 与 Traceability。
8. Production build 不包含 Simulator、演示凭据、CDN、Service Worker 或现场秘密。
9. `identity.db` 只承载 Identity 与 `TerminalTrust`；生产控制状态进入 `production.db`。
10. 未知现场事实登记为 TBC，不得使用演示默认值或推测值激活生产能力。

## TBC 与 Release 边界

交接时 `SITE-001`～`SITE-021` 均为 Open；`ENV-AVAILABILITY-001`、`ENV-HIL-001`、`ENV-SITE-ACCEPTANCE-001` 与 `ENV-SOAK-001` 也为 Open。`SEC-RISK-001` 只是带补偿控制的已接受 LAN HTTP 偏离，不等于满足 Web Security P0。

因此软件可以逐项达到 `Feature Verified`，但 Release Profile 必须按具体条件返回 `BLOCKED_TBC` 或 `BLOCKED_ENVIRONMENT`。任何 Agent 都不得宣称 HIL、FAT、SAT、72h 或 `Production Ready`。

## 验收交付格式

ZCode Agent 每次请求 Codex 审查时至少提供：

| 字段 | 内容 |
|---|---|
| Work Item | `docs/work-items/<id>/spec.md` |
| Implementation commit | clean commit 的完整 SHA |
| 变更摘要 | Contract、Domain、Persistence、Adapter、API、HMI 的实际变化 |
| 风险摘要 | Unknown、Crash、Concurrency、Migration、Authorization、Compatibility |
| 已运行测试 | 命令、结果与未运行原因 |
| TBC / Conflict | 新增或仍阻断的 TBC，以及是否存在 `SPEC_CONFLICT` |

Codex 验收输出以 findings 为先；无 finding 时再确认验证范围。只有 `evidence.json` 的 `testedCommit` 精确指向被审查 implementation commit，且 canonical Full 验证通过，Work Item 才能标记为 `Completed`。

## 关键入口

| 用途 | 稳定路径 |
|---|---|
| 文档地图 | [DPS 文档地图](../../README.md) |
| 总重构 Work Item | [DPS v2.2 Runtime 与完整生产闭环重构](../../work-items/dps-v220-runtime-refactor/spec.md) |
| Agent 工作流 | [DPS Agent 工作流](../agent-workflow.md) |
| 文档规范 | [DPS 文档设计规范](../document-style.md) |
| Contract Traceability | `contracts/traceability.json` |
| Operation Gate Matrix | `contracts/operation-gate-matrix.json` |
| TBC Register | `contracts/tbc-register.json` |
| Canonical Full verify | `eng/evidence.ps1 -WorkItemId <id> -Profile Full` |
