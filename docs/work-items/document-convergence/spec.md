---
documentId: DPS-WI-DOCUMENT-CONVERGENCE
title: DPS 事实源与工程文档收敛
version: 1.0.0
status: Completed
canonical: false
---

# DPS 事实源与工程文档收敛

## 目标变化图

```mermaid
flowchart LR
    旧文档[巨型文档 / 历史状态 / 重复事实] --> 语义基线[Requirement / TBC / 失败语义基线]
    语义基线 --> 事实源[分层 canonical 文档]
    事实源 --> 机器合同[Contract / Traceability / TBC]
    机器合同 --> 门禁[全量文档门禁]
```

| 中文概念 | `Code/API` 映射 | 本工作项约束 |
|---|---|---|
| 需求定义 | `Requirement ID` | 只允许一个定义位置，其他位置使用链接或 Traceability |
| 待确认事实 | `TBC` | 只由 `contracts/tbc-register.json` 定义 |
| 事实冲突 | `SPEC_CONFLICT` | 不为压缩文档自行选择冲突语义 |
| 验证证据 | `Evidence` | clean commit 上执行 Full 后独立提交 |

## 事实源

- [文档设计规范](../../engineering/document-style.md)
- [产品需求](../../product/prd.md)
- [系统架构设计](../../architecture/sad.md)
- [机器 Contract](../../../contracts/README.md)
- 用户确认的文档审查结论与实施授权。

## 当前状态与目标状态

| 范围 | 当前状态 | 目标状态 |
|---|---|---|
| 主 PRD | 跨域细节、实现设计、历史版本和实施阶段混杂 | 产品全景、能力索引、跨域规则和验收入口 |
| 主 SAD | 业务流程、实现计划、Checklist 和历史继承混杂 | 系统上下文、边界、数据流、恢复和 Architecture Gate |
| 子域文档 | 业务、架构、Schema、测试与评审记录混杂 | 单一职责并显式链接相邻事实源 |
| 工程资料 | 存在旧 Phase、固定条款编号和人工状态 | 稳定路径、机器状态和可执行命令 |
| 文档门禁 | 只检查 5 个路径和关键词存在性 | 动态发现 canonical 文档并检查真实结构 |

## 范围

- 保留既有 Requirement ID、业务不变量、错误域和恢复语义。
- 重构主 PRD、配方 PRD、主 SAD、核心业务和设备通信文档。
- 规范 ADR、Contract Policy、README、Runbook 与 Work Item 状态。
- 扩展 `eng/check-docs.ps1`，并同步 Traceability 与文档地图。
- 保持 `reference/prototype/rc3/` 冻结文件字节不变。

## 非目标

- 不修改 DPS Runtime、数据库行为、HTTP/API 或 Realtime wire contract。
- 不猜测现场参数，不关闭缺少真实 Evidence 的 TBC。
- 不把历史原型重新认定为产品或架构事实源。

生命周期：不涉及。工作项状态由 metadata、Git commit 与 `evidence.json` 表达。

## 语义保留基线

| 来源 | 唯一 ID 数 | 迁移规则 |
|---|---:|---|
| 主 PRD | 227 | 迁入能力域验收表；跨域只保留索引 |
| 配方 PRD | 57 | 保留在配方验收矩阵 |
| 主 SAD | 52 | `ADR-*` 改为 ADR 链接；`SITE-*` 改为 TBC 引用 |
| 设备通信架构 | 40 | 保留 `COM-ADR-*` 决策目录并链接实现 Contract |
| 核心业务架构 | 0 | 保留业务状态、流程、身份和失败语义 |

`SITE-*` 不作为 PRD/SAD 的第二份定义；其 ID、状态、影响和 release impact 以 `contracts/tbc-register.json` 为准。

## Contract 与兼容影响

| Contract | 影响 |
|---|---|
| HTTP/API/Realtime | 无 wire change |
| Requirement ID | 保留原 ID；定义位置变化时同步 `contracts/traceability.json` |
| TBC | 不改变 ID 或状态，只改为 canonical 引用 |
| 文档 metadata | 增加 `documentType` 与必要的适用性标记 |
| 文档门禁 | 从固定路径升级为动态 canonical 检查 |

## 失败与恢复语义

- 无法确认要求是否已迁移时返回 `SPEC_CONFLICT`，保留原文直到定位唯一事实源。
- 文档结构通过但 Requirement/TBC 引用不完整时门禁失败。
- 冻结 RC3 文件 Hash 变化时门禁失败。
- Production TBC 保持 fail-closed，不因文档整理转为 `PASS`。

## 验收矩阵

| ID | 验收条件 | Evidence |
|---|---|---|
| `WI-DC-001` | 所有 `canonical: true` 文档被自动发现并验证 | 文档门禁 |
| `WI-DC-002` | canonical 文档不再保存正文版本历史、批准记录或实施进度 | repository scan |
| `WI-DC-003` | Requirement ID 无跨文档重复定义，TBC 只引用机器登记 | Contract 与文档门禁 |
| `WI-DC-004` | PRD、SAD、功能 PRD 符合规定结构顺序 | 文档门禁 |
| `WI-DC-005` | 旧 Phase、失效路径和固定条款编号从当前工程资料移除 | repository scan |
| `WI-DC-006` | RC3 冻结集完整性保持 | reference verification |
| `WI-DC-007` | Full 验证通过，Evidence 引用 clean `testedCommit` | `evidence.json` |
