# DPS 文档地图

本目录只保存当前有效的产品、架构、工程和交付资料。版本记录由 Git 保存，文档版本写在 metadata，不写入文件名。

## Canonical facts

| 类型 | 稳定路径 | 当前迁移来源 |
|---|---|---|
| 主 PRD | `product/prd.md` | `DPS_PRD_v2.2.0_正式版.md` |
| 配方能力 PRD | `product/features/recipe.md` | `prds/DPS配方引擎PRD.md` |
| 主 SAD | `architecture/sad.md` | `DPS_SAD_v2.2.0_正式版.md` |
| 核心业务架构 | `architecture/core-business.md` | `DPS_核心业务流程与整体系统架构_正式版_v2.1.1.md` |
| 设备通讯架构 | `architecture/device-communication.md` | `DPS_统一多协议设备通讯架构_正式版_v1.2.0.md` |

稳定路径将在 canonical 文档迁移提交中替换来源文件；迁移前以“当前迁移来源”列为读取入口。

## 工程资料

- [文档设计规范](engineering/document-style.md)
- [Agent 工作流](engineering/agent-workflow.md)
- [架构决策](adr/)
- `work-items/`：高风险或跨层变更的 spec 与 Evidence。
- `../contracts/`：Schema、Manifest、TBC 与 Traceability 机器 Contract。

## 使用规则

- 从本地图进入，不按文件名猜测最新版本。
- 历史方案、会议记录和批准模板不作为事实源；需要历史时使用 Git。
- 源码、Migration 与测试用于核对当前实现，不覆盖 canonical 目标。
