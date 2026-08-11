# 源码收敛报告

## 1. 目标

V2.5.0-RC 将单文件原型从“多轮追加覆盖”收敛为可供 WPF 工程映射的唯一实现，避免 Agent 或开发人员读取到旧 Renderer、旧状态模型或失效动作。

## 2. 收敛前后

| 指标 | 收敛前快照 | V2.5.0-RC |
|---|---:|---:|
| HTML 大小 | 385,788 bytes | 331,005 bytes |
| 函数声明 | 147 | 140 |
| 重复函数声明 | `renderAudit` 2份 | 0 |
| 赋值式函数覆盖 | 15处 | 0 |
| Renderer 注册表 | 多轮覆盖 | 1份、23项 |
| `Math.random()` | 已移除 | 0 |
| “半自动”关键字 | 已移除 | 0 |
| 旧 Renderer 版本标记 | 存在 | 0 |

收敛前观察到的赋值覆盖包括：`renderManual`、`renderOverview`、`renderLayout`、`renderAssets`、`renderCalibration`、`renderSettings`、`renderRecipes`、`traceDetail`、`pageHead`、`plantLegend`、`plantSvg`、`handleAction`、`queueCommand` 和 `advanceProductionStep` 等。

## 3. 当前权威注册表

```text
overview, layout, products, recipes, batches, pallets, manual,
assets, diagnostics, observability, alarm, trace, reports, audit,
users, roles, permissions, menus, settings, calibration, backups,
upgrade, profile
```

每个页面只映射一个最终 Renderer。

## 4. 动作处理结构

- `handleAction`：V2.5显式产品动作；
- `handleCoreAction`：稳定的基础页面动作；
- 未绑定的普通可见按钮由初始化过程禁用并说明原因；
- 不再通过通用成功消息将占位操作冒充为完成；
- 高风险动作统一进入确认、原因、状态和审计流程。

## 5. 状态源

当前原型仍使用内存状态，但已明确划分：

- 会话和权限；
- 生产与调度；
- PLC请求和机器人任务槽；
- 控制命令；
- 配方工作区和版本；
- 设备、连接、点位和通信质量；
- 报警、追溯和五类日志；
- 备份和升级状态。

WPF不得复制原型的全局内存对象，应映射为领域聚合、查询模型、状态机和持久化服务。
