# DPS 文档地图

```mermaid
flowchart LR
    Entry[README / AGENTS] --> Product[产品事实]
    Entry --> Architecture[架构事实]
    Product --> Contracts[机器 Contract]
    Architecture --> Contracts
    Contracts --> Work[Work Item / Evidence]
```

本目录只保存当前有效的产品、架构、工程和交付资料。版本记录由 Git 保存，文档版本只写在 metadata。

## 事实源

| 类型 | 稳定入口 |
|---|---|
| 主 PRD | [产品需求](product/prd.md) |
| 功能 PRD | [配方能力](product/features/recipe.md) |
| 功能 PRD | [纸箱规格与码垛物理约束](product/features/carton-specification.md) |
| 主 SAD | [系统架构](architecture/sad.md) |
| 业务架构 | [核心业务](architecture/core-business.md) |
| 集成架构 | [设备通讯](architecture/device-communication.md) |
| 架构决策 | [ADR 索引](adr/README.md) |
| 行业对标 | [工业边缘架构对标](architecture/industrial-edge-benchmarks.md) |
| 排布规则架构 | [码垛排布引擎核心规则与一等公民规范](architecture/pallet-layout-engine-rules.md) |
| Contract 策略 | [版本与兼容策略](../contracts/versioning-policy.md) |

## 待评审需求

| 能力 | 草案入口 |
|---|---|
| OPC UA 订阅可靠性与可视化管理 | [功能需求草案](product/features/opcua-subscription-management.md) |

草案用于需求评审，不覆盖当前有效事实源，也不表示已实施或完成生产验收。

## 工程入口

| 资料 | 入口 |
|---|---|
| 文档表达 | [文档设计规范](engineering/document-style.md) |
| Agent 交付 | [Agent 工作流](engineering/agent-workflow.md) |
| Agent 交接 | [交接资料索引](engineering/handoffs/README.md) |
| 变更规格 | `work-items/<id>/spec.md` |
| 机器状态 | [TBC Register](../contracts/tbc-register.json) |
| 追踪关系 | [Traceability](../contracts/traceability.json) |

从本地图进入，不按文件名猜测最新版本。历史方案与会议状态不作为事实源；需要历史时使用 Git。
