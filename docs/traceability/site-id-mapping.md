# SITE / WEB 待确认项统一映射

- 文档状态：Draft
- 日期：2026-08-11
- 权威编号：`SITE-001`～`SITE-016`
- 默认状态：`TODO_SITE_CONFIRMATION`

> 本映射只统一编号和责任，不代表任何现场值已经确认。实际值只有在对应 Contract/ICD 由责任方签字并形成 Version/Hash 后，才能进入 Production Configuration。

## 1. 编号规则

1. PRD v2.0.0-DRAFT 的 `SITE-001`～`SITE-016` 是唯一 Canonical ID。
2. SAD 中 `WEB-001`～`WEB-003` 仅作为历史 Alias，不再创建新的 `WEB-*` 待确认项。
3. 已分配 ID 不删除、不复用；取消项标记 `Withdrawn` 并保留原因。
4. 一个 SITE 项可以拆成多份签署附件，但必须共享 Canonical ID 和明确的版本关系。
5. 所有未签署值使用 `TODO_SITE_CONFIRMATION`、`Unconfigured` 或 `Unknown`，不得写入 RC3 演示值。

## 2. Canonical Mapping

| Canonical ID | SAD 历史 Alias | 待确认项 | 责任方 | 必需签署工件 | 主要受影响 Contract | 当前状态 |
| --- | --- | --- | --- | --- | --- | --- |
| `SITE-001` | — | S1 重量参考源、公差类型与数值 | 工艺/客户 | Weight Policy Sign-off | S1 Decision、Recipe Weight | `TODO_SITE_CONFIRMATION` |
| `SITE-002` | — | CAM-01/02、SCALE-01 品牌、IP/Port、DPS Client/Server 角色、协议 | 设备供应商 | Device ICD / Network Sheet | TCP Adapter、Device Ledger | `TODO_SITE_CONFIRMATION` |
| `SITE-003` | — | S1/S2/Pick1/Pick2/Robot OPC UA NodeId、类型、时序、权限和错误码 | PLC | PLC OPC UA ICD | LogicalPoint、Req/Result/Done | `TODO_SITE_CONFIRMATION` |
| `SITE-004` | — | 一箱唯一 TrackingId / Barcode 唯一性 | PLC/工艺 | Box Identity Contract | BoxFlow 关联与 Recovery | `TODO_SITE_CONFIRMATION` |
| `SITE-005` | — | S2 双域同时可用时 UPPER/LOWER 优先级 | 产品/工艺 | Routing Policy Sign-off | RoutingTransaction | `TODO_SITE_CONFIRMATION` |
| `SITE-006` | — | Robot1/2 服务 PalletStation 集合与共享可达区 | 机械/PLC | Reachability Matrix | Pallet Selection / Interlock | `TODO_SITE_CONFIRMATION` |
| `SITE-007` | — | 历史尺寸范围的真实机械语义 | 机械/工艺 | Mechanical Capability Sheet | Packaging Capability | `TODO_SITE_CONFIRMATION` |
| `SITE-008` | — | 抓具尺寸、最大箱重、旋转限制、标签方向 | 机械/机器人 | Gripper/Robot Constraint Sheet | Recipe Validation | `TODO_SITE_CONFIRMATION` |
| `SITE-009` | — | PalletType、有效区域、最大高度/载荷 | 工艺/机械 | Pallet Specification | Recipe / Geometry | `TODO_SITE_CONFIRMATION` |
| `SITE-010` | — | Barcode → FinishedMaterial/PackagingMaterial 正式映射 | 工艺/IT | Material Mapping Contract | Material Resolver | `TODO_SITE_CONFIRMATION` |
| `SITE-011` | — | 下层输送与人工码垛区域最终关系 | 机械/工艺 | Line Flow Sign-off | Layout / Bypass Flow | `TODO_SITE_CONFIRMATION` |
| `SITE-012` | — | S1/S2/Pick 端到端节拍预算 | 设备/PLC/软件 | Timing Budget | Timeout / Performance Gate | `TODO_SITE_CONFIRMATION` |
| `SITE-013` | `WEB-001` | Edge/Windows 目标版本、更新策略、企业策略 | 客户 IT/交付 | Client Compatibility Matrix | Kiosk / Browser Support | `TODO_SITE_CONFIRMATION` |
| `SITE-014` | `WEB-002` | HTTPS 证书发行/轮换方案 | 客户 IT/交付 | PKI/TLS Runbook | Cookie/TLS/Deployment | `TODO_SITE_CONFIRMATION` |
| `SITE-015` | SAD v2 缺项 | 日志、追溯、审计、原始帧保留周期 | 客户/产品 | Retention Policy | Capacity / Archive / Compliance | `TODO_SITE_CONFIRMATION` |
| `SITE-016` | `WEB-003` | HMI 不可用时是否允许继续新自动事务 | 工艺/PLC/客户 | HMI Offline Production Policy | Runtime Gate / Recovery | `TODO_SITE_CONFIRMATION` |

## 3. Alias 处理

| 历史 ID | Canonical ID | 处理 |
| --- | --- | --- |
| `WEB-001` | `SITE-013` | 文档、Issue、Test Case 和配置迁移到 Canonical ID；历史记录保留 Alias。 |
| `WEB-002` | `SITE-014` | 文档、Issue、Test Case 和配置迁移到 Canonical ID；历史记录保留 Alias。 |
| `WEB-003` | `SITE-016` | 文档、Issue、Test Case 和配置迁移到 Canonical ID；历史记录保留 Alias。 |

`SEC-RISK-001` 是安全偏离，不属于 SITE 编号，不得改名为 `SITE-014` 或其他 SITE ID。

## 4. 状态机

```text
TODO_SITE_CONFIRMATION
→ Drafted
→ Reviewed
→ Signed
→ Activated
→ Superseded
```

- `Signed`：责任方完成签字，工件具备 Version/Hash。
- `Activated`：Server 完成 Schema/Binding 校验、受影响测试和受控激活。
- 签字不自动等于激活；激活失败必须保持上一 Active Version。
- 现场值发生变化必须形成新版本，不能原地覆盖已签署工件。

## 5. Gate

进入相关生产功能前必须满足：

- 代码、数据库 Seed、Simulation 和前端不包含对应 SITE 项的演示生产默认值。
- Contract/ICD 使用 `docs/icd/site-contract-icd-template.md` 或经批准的等价模板。
- 签署工件进入 Release Evidence，并记录 SHA256、Owner 和生效日期。
- Contract Test/HIL/FAT Test Case 明确引用 Canonical SITE ID。
- 配置导入执行 Dry Run、Diff、Validation 和 Activation Audit。
