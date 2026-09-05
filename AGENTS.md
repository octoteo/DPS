# DPS Agent 工程规则

## 架构不变量

1. `backend` 是生产 Runtime 与业务事实所有者；`frontend` 只保存可重建 Projection，不得直接访问设备、SQLite、PLC 或散落的 HTTP endpoint。
2. 所有副作用必须经过 Command Contract；HTTP `202` 只表示已受理。外部调用必须区分未派发、已派发但结果未知、协议拒绝、远端拒绝、远端失败与成功。
3. Runtime 生产写入必须经过 Single Writer；Identity 独立使用 `identity.db`；活动 WAL 不得用普通文件复制备份。
4. SignalR 断线、`streamSeq` 缺口或 `serverEpoch` 变化后必须重新 Bootstrap/Snapshot。
5. `Domec.DPS.Domain` 不依赖 Framework、Persistence、Identity 或设备 Driver。
6. Contract 变更必须同步 Schema/Contract Test、兼容策略和 `contracts/traceability.json`。
7. Production build 不得包含 Simulator、演示凭据、CDN、Service Worker 或现场秘密。
8. LAN HTTP 是已登记偏离 `SEC-RISK-001`；不得将其描述为满足 Web Security P0。

## 事实源优先级

1. 用户最新明确决策。
2. 主 PRD；功能 PRD 只在委托能力域内细化。
3. SAD 与 ADR。
4. Contract Schema/Manifest。
5. 源码、Migration 与测试只作为当前实现证据。
6. Work Item 不得覆盖 canonical facts；同级冲突返回 `SPEC_CONFLICT`。

## 文档表达

1. 中文业务概念优先；English 仅用于代码、API、Schema、协议与必要行业专名映射。
2. 先用流程图、状态图、时序图或关系图表达整体，再给规则、异常与验收表。
3. 使用短段落、决策表和状态转换表；图示不能替代可测试 Contract。
4. 同一概念只允许一个中文 canonical name；详细规范见 `docs/engineering/document-style.md`。

## Work Item 与 TBC

- 高风险、跨层、Contract、Migration、Persistence、Security、Recovery 或 Release 变更必须创建 `docs/work-items/<id>/spec.md`；任务状态由当前 Agent 计划管理，不创建 `tasks.md` 或 `checklist.md`。
- Work Item 完成后只提交小型 `evidence.json`；原始日志写入 ignored `artifacts/evidence/`。
- 未知现场事实保持 `TODO_SITE_CONFIRMATION`、`Unknown` 或 `Unconfigured`，并登记到 `contracts/tbc-register.json`；不得猜测生产值。
- Evidence 状态只允许 `PASS`、`FAIL`、`NOT_RUN`、`BLOCKED_TBC`、`BLOCKED_ENVIRONMENT`、`SPEC_CONFLICT`。

## 验证与交付

- 验证范围必须与风险匹配；不得删除、跳过或放宽 P0 测试来获得成功结果。
- 可交付变更先创建实现 commit，再在 clean commit 上执行 canonical verify，最后用独立 Evidence commit 引用 `testedCommit`。
- Production TBC 未关闭时软件验证可以完成，但 Release 必须 fail-closed。
- 未取得真实环境证据时，不得宣称 HIL、FAT、SAT、72h 长稳或 Production Ready。

<!-- gitnexus:start -->
# GitNexus — Code Intelligence

This project is indexed by GitNexus as **DPS** (14592 symbols, 36223 relationships, 300 execution flows). Use the GitNexus MCP tools to understand code, assess impact, and navigate safely.

> If any GitNexus tool warns the index is stale, run `npx gitnexus analyze` in terminal first.

## Always Do

- **MUST run impact analysis before editing any symbol.** Before modifying a function, class, or method, run `gitnexus_impact({target: "symbolName", direction: "upstream"})` and report the blast radius (direct callers, affected processes, risk level) to the user.
- **MUST run `gitnexus_detect_changes()` before committing** to verify your changes only affect expected symbols and execution flows.
- **MUST warn the user** if impact analysis returns HIGH or CRITICAL risk before proceeding with edits.
- When exploring unfamiliar code, use `gitnexus_query({query: "concept"})` to find execution flows instead of grepping. It returns process-grouped results ranked by relevance.
- When you need full context on a specific symbol — callers, callees, which execution flows it participates in — use `gitnexus_context({name: "symbolName"})`.

## Never Do

- NEVER edit a function, class, or method without first running `gitnexus_impact` on it.
- NEVER ignore HIGH or CRITICAL risk warnings from impact analysis.
- NEVER rename symbols with find-and-replace — use `gitnexus_rename` which understands the call graph.
- NEVER commit changes without running `gitnexus_detect_changes()` to check affected scope.

## Resources

| Resource | Use for |
|----------|---------|
| `gitnexus://repo/DPS/context` | Codebase overview, check index freshness |
| `gitnexus://repo/DPS/clusters` | All functional areas |
| `gitnexus://repo/DPS/processes` | All execution flows |
| `gitnexus://repo/DPS/process/{name}` | Step-by-step execution trace |

## CLI

| Task | Read this skill file |
|------|---------------------|
| Understand architecture / "How does X work?" | `.claude/skills/gitnexus/gitnexus-exploring/SKILL.md` |
| Blast radius / "What breaks if I change X?" | `.claude/skills/gitnexus/gitnexus-impact-analysis/SKILL.md` |
| Trace bugs / "Why is X failing?" | `.claude/skills/gitnexus/gitnexus-debugging/SKILL.md` |
| Rename / extract / split / refactor | `.claude/skills/gitnexus/gitnexus-refactoring/SKILL.md` |
| Tools, resources, schema reference | `.claude/skills/gitnexus/gitnexus-guide/SKILL.md` |
| Index, status, clean, wiki CLI commands | `.claude/skills/gitnexus/gitnexus-cli/SKILL.md` |

<!-- gitnexus:end -->
