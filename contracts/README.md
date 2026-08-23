# DPS 机器 Contract

```mermaid
flowchart LR
    DTO[Backend DTO] --> OpenAPI[OpenAPI / Realtime Schema]
    OpenAPI --> Client[Frontend Generated Types]
    OpenAPI --> Tests[Contract Tests]
    TBC[TBC Register] --> Gate[Release Gate]
    Trace[Traceability] --> Tests
```

`contracts/` 保存跨进程、跨语言和工程门禁使用的版本化 Contract。Domain Entity、ORM Entity、协议 SDK 类型与真实现场地址不属于公共 Contract。

## 工件地图

| 工件 | 职责 |
|---|---|
| `contract-manifest.json` | API、Realtime、Release 与事实源入口 |
| `versioning-policy.md` | 版本、兼容、Command 与 Realtime 规则 |
| `tbc-register.json` | SITE、安全偏离与真实环境 Evidence |
| `traceability.json` | Requirement、实现、测试与 TBC 引用 |
| `operation-gate-matrix.json` | Route、Query、Command 的权限与 fail-closed 门禁 |
| `schemas/*.schema.json` | TBC、Traceability 与 Work Item Evidence Schema |
| `generated/openapi.json` | 从真实 Development Server 导出的 OpenAPI |
| `generated/realtime/*.schema.json` | SignalR Event JSON Schema |
| `device/*.schema.json` | OPC UA、Modbus TCP 与 Custom TCP Binding Schema |

## 编写源（Authoring Source）

```mermaid
flowchart LR
    CSharp[Domec.DPS.Contracts] --> Server[Server OpenAPI / Realtime]
    Server --> Generated[contracts/generated]
    Generated --> Frontend[frontend generated client/types]
    Generated --> ContractTests[Contract Tests]
```

公共 DTO 的 Authoring Source 是 `backend/src/Domec.DPS.Contracts`。`Domec.DPS.Server` 负责 endpoint 与 DTO 映射；Domain/Application 不依赖 HTTP DTO。

## 变更规则

- Contract 变更同步 Schema、Contract Test、兼容策略和 `traceability.json`。
- 未知现场值保持 `TODO_SITE_CONFIRMATION`、`Unknown` 或 `Unconfigured`。
- Development 可用 Simulator 验证工程边界；Production Release 按 `tbc-register.json` fail-closed。
- 机器 Contract 不保存人员、Owner、Approver 或签字状态。
