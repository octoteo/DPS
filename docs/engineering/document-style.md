---
documentId: DPS-DOC-STYLE
title: DPS 文档设计规范
version: 1.0.0
status: Active
canonical: true
documentType: engineering-standard
---

# DPS 文档设计规范

## 一页规则图

```mermaid
flowchart LR
    业务概念[中文业务概念] --> 图示[先展示整体图]
    图示 --> 规则[短规则 / 决策表]
    规则 --> 异常[异常与恢复]
    异常 --> 验收[可测试验收]
    验收 --> 映射[Code / API Mapping]
```

| 中文概念 | Code / API 映射 | 用途 |
|---|---|---|
| 事实源 | `canonical source` | 定义当前有效产品或架构事实 |
| 工作项 | `Work Item` | 记录一次高风险或跨层变更的目标与验收 |
| 待确认项 | `TBC` | 记录不可由 Agent 猜测的现场或外部事实 |
| 验证证据 | `Evidence` | 记录命令、结果、commit 与阻断 |

## 表达原则

1. 中文业务名称是主要表达。English 仅用于代码标识、API、Schema、协议和必要行业专名。
2. 先展示流程图、状态图、时序图或关系图，再给规则、异常与验收。
3. 业务规则优先使用短条目、决策表、状态转换表和验收表。
4. 一个普通段落只表达一个结论，长度不超过 240 个字符。
5. PRD 不承载类、方法或数据库实现；实现细节进入 SAD、Contract 或映射附录。
6. 图不能成为唯一 Contract；图后必须有规则表、状态表或验收条件。
7. 同一概念只允许一个中文 canonical name，代码名称通过术语表映射。

`.NET`、ASP.NET Core、Vue、SignalR、SQLite、OPC UA、Modbus TCP、HTTP 与 JSON Schema 等专名可直接保留。

## 文档 metadata

Canonical 文档必须使用 YAML front matter：

```yaml
---
documentId: DPS-PRD
title: DPS 产品需求
version: 2.2.0
status: Active
canonical: true
documentType: product-overview
---
```

版本只写在 metadata。稳定路径不包含版本号、阶段号或“最终版”等状态词。

## Canonical 文档结构

### 主 PRD

```text
一页业务全景 → 中文业务概念 → 用户与目标 → 端到端业务流程
→ 能力域索引 → 跨域业务规则 → 异常与恢复 → 验收标准 → Code/API Mapping
```

### 主 SAD

```text
一页系统上下文 → 架构边界与依赖 → 核心组件关系
→ Command/Query/Realtime 数据流 → Runtime 状态与恢复
→ Persistence/Device/Security → 部署与发布 → Failure Mode
→ Architecture Gate → Code/API Mapping
```

### 功能 PRD

```text
能力摘要图 → 中文术语表 → 主流程 → 生命周期状态图
→ 决策规则 → 异常/冲突/恢复 → HMI 行为 → 验收矩阵 → Code/API Mapping
```

## 图示选择

| 需要表达的关系 | Mermaid 类型 |
|---|---|
| 业务主流程、操作路径、恢复分支 | `flowchart` |
| Recipe、Batch、Task、Pallet、Lease 生命周期 | `stateDiagram-v2` |
| 设备握手、Command lifecycle、Realtime 恢复 | `sequenceDiagram` |
| 关键业务实体关系 | `erDiagram` |

架构节点使用中文名称，必要时在第二行标注 code name。`erDiagram` 只表达关键业务关系，不复制完整数据库 Schema。

## 状态与映射示例

```mermaid
stateDiagram-v2
    [*] --> 草稿
    草稿 --> 已校验
    已校验 --> 已发布
    已发布 --> 已停用
```

| 中文状态 | Code / API 值 | 允许操作 |
|---|---|---|
| 草稿 | `Draft` | 编辑、校验 |
| 已校验 | `Validated` | 发布、继续编辑 |
| 已发布 | `Published` | 用于生产、停用 |

## Code 与 API 书写

- 文件、类型、方法、状态值、配置键、endpoint 和字段名使用反引号。
- Heading 使用中文业务概念；仅映射附录可使用 `Code/API Mapping`。
- 同一 Requirement ID 只能在其定义位置出现一次；其他位置使用链接或 Traceability 引用。
- 跨系统交互应包含 `sequenceDiagram`；若由独立 Contract 定义，必须明确引用该 Contract。
- 不涉及生命周期的能力应写明“生命周期：不涉及”，不能仅省略状态说明。

## 自动检查范围

`eng/check-docs.ps1` 检查 metadata、摘要图、术语映射、生命周期、跨系统交互、段落长度、Heading、反引号、Mermaid fence、相对链接、Requirement ID 和 canonical path。

检查器动态发现全部 `canonical: true` 文档，并对其执行严格阻断。历史冻结参考集与 `canonical: false` 的一次性 Work Item 不冒充事实源。
