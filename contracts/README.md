# DPS 机器 Contract

`contracts/` 保存跨进程、跨语言和工程门禁使用的版本化 Contract。Domain Entity、ORM Entity、协议 SDK 类型与真实现场地址不属于公共 Contract。

| 工件 | 职责 |
|---|---|
| `contract-manifest.json` | API、Realtime、Release 和 canonical sources 入口 |
| `tbc-register.json` | SITE、安全偏离与真实环境 Evidence 的机器登记 |
| `traceability.json` | Requirement、实现、测试和 TBC 引用关系 |
| `operation-gate-matrix.json` | Route/Query/Command 的权限与 fail-closed 门禁 |
| `schemas/*.schema.json` | TBC、Traceability 与 Work Item Evidence Schema |
| `generated/openapi.json` | 从真实 Development Server 导出的 OpenAPI |
| `generated/realtime/*.schema.json` | SignalR Event JSON Schema |
| `device/*.schema.json` | OPC UA、Modbus TCP 与 Custom TCP Binding Schema |

## Authoring source

公共 DTO 的 Authoring Source 是 `backend/src/Domec.DPS.Contracts`。`Domec.DPS.Server` 负责协议适配、endpoint 与 DTO 映射；Domain/Application 不依赖 HTTP DTO。

```text
Domec.DPS.Contracts
→ Server OpenAPI / Realtime Schema
→ contracts/generated
→ frontend generated client/types
→ Contract Tests
```

## 变更规则

- Contract 变更同步 Schema、Contract Test、兼容策略和 `traceability.json`。
- 未知现场值保持 `TODO_SITE_CONFIRMATION`、`Unknown` 或 `Unconfigured`。
- Development 可以使用 Simulator 验证工程边界；Production Release 按 `tbc-register.json` fail-closed。
- 机器 Contract 不保存人员、Owner、Approver 或签字状态。
