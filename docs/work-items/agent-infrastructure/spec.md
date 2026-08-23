---
documentId: DPS-WI-AGENT-INFRASTRUCTURE
title: Agent 基础设施与文档表达体系收敛
version: 1.0.0
status: Active
canonical: false
---

# Agent 基础设施与文档表达体系收敛

## 目标变化图

```mermaid
flowchart LR
    当前[重复文档 / 人工状态 / 分散命令] --> 目标[Canonical 文档 / 机器 Contract / 统一门禁]
    目标 --> 入口[AGENTS + README]
    目标 --> 验证[eng/verify.ps1]
    目标 --> 证据[evidence.json]
```

| 中文概念 | Code / API 映射 | 本工作项定义 |
|---|---|---|
| 统一验证入口 | `eng/verify.ps1` | `Build / Full / Release` 三个 Profile |
| 待确认登记 | `contracts/tbc-register.json` | 无人员和签字字段的机器事实 |
| 追踪关系 | `contracts/traceability.json` | Requirement、实现、测试与 TBC 的引用 |
| 验证证据 | `evidence.json` | 引用 clean `testedCommit` 的小型提交文件 |

## 事实源

- 用户确认的 Agent 基础设施收敛计划。
- `AGENTS.md` 的架构不变量与事实源优先级。
- `docs/engineering/document-style.md` 与 `docs/engineering/agent-workflow.md`。
- 现有源码、Migration、测试和构建脚本仅作为当前状态证据。

## Current → Target

| 范围 | Current | Target |
|---|---|---|
| 文档路径 | 文件名携带版本、重复历史与状态文档 | 稳定 canonical path，版本只在 metadata |
| 工程状态 | Markdown 勾选、人工批准和分散追踪 | Agent 计划 + TBC/Traceability JSON |
| 工作项 | 多文件任务包 | `spec.md` + `evidence.json` |
| 验证 | 根脚本职责重叠 | `eng/verify.ps1 -Profile ...` |
| Evidence | 原始日志与结论混杂 | ignored raw logs + committed summary |

## 范围

- 重设计 Agent 与仓库入口。
- 迁移五份 canonical 产品/架构文档并建立文档地图。
- 新增 TBC、Traceability 与 Evidence Schema/Test。
- 新增 PowerShell 5.1/7 兼容的本地验证与打包门禁。
- 删除已迁移的重复历史、人工治理和任务包资料。

## Non-goals

- 不修改业务 Runtime、数据库行为或设备通信实现。
- 不改变现有 HTTP/API/Realtime wire contract。
- 不新增 CI 平台。
- 不生成真实设备、HIL、FAT、SAT 或现场签署结论。

生命周期：不涉及。本工作项的状态由 Agent 当前计划和 Git commit 表达。

## Contract 与兼容影响

| Contract | 影响 |
|---|---|
| HTTP/API/Realtime | 无 wire change，版本保持不变 |
| `contract-manifest.json` | 仅更新 canonical sources 与工程状态语义 |
| TBC/Traceability/Evidence | 新增 JSON Schema 与自动验证 |
| 根构建脚本 | 保留参数兼容，内部委托 `eng/` |

## TBC 与失败路径

- 未提供现场事实时 Development/Full 可以完成，Release 返回 `BLOCKED_TBC`。
- 需要真实设备或现场环境的验证返回 `BLOCKED_ENVIRONMENT`。
- Work Item 与 canonical source 冲突返回 `SPEC_CONFLICT`。
- SDK、lockfile、Schema、链接或测试不匹配时 fail-fast，不降级成功。

## 验收条件

| ID | 条件 | Evidence |
|---|---|---|
| `WI-AI-001` | 五份 canonical 文档使用稳定路径和 metadata | 文档检查 |
| `WI-AI-002` | 无人工治理和重复任务包依赖 | repository scan |
| `WI-AI-003` | TBC/Traceability/Evidence 通过 Schema 与引用测试 | Contract gate |
| `WI-AI-004` | PowerShell 5.1/7 可执行 Bootstrap、Build、Full | command results |
| `WI-AI-005` | Release 对阻断 TBC fail-closed | TBC gate negative test |
| `WI-AI-006` | 实现 commit clean 验证，Evidence 独立提交 | `testedCommit` |
