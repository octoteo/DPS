# DPS Public Contracts

> 状态：Draft。此目录中的 Contract 工件用于 Phase 0 评审与实现对齐，不表示 PRD/SAD 已批准，也不表示 Production Candidate 已冻结。

## 目录职责

`contracts/` 保存前后端、运行时和交付工具之间可版本化、可测试的公共 Contract。生产事实、Domain Entity、ORM Entity、OPC UA SDK 类型、Modbus Address 和厂商 TCP Command 不属于公共 Contract。

| 工件 | 当前状态 | 说明 |
| --- | --- | --- |
| `contract-manifest.json` | Draft | 当前 API、Realtime、Release 和 SITE Contract 的版本入口。 |
| `versioning-policy.md` | Draft | 兼容性、破坏性变更、ReleaseId 和升级门禁。 |
| `operation-gate-matrix.json` | Draft / Machine Verified | Route/Query/Command → Permission/Risk/Mode/State/Readiness 的 fail-closed 矩阵。 |
| `generated/openapi.json` | Draft / Generated | 从真实 Development Server 导出并由 Contract Test 校验。 |
| `generated/realtime/*.schema.json` | Draft / Generated | SignalR Event JSON Schema，由 Contract Test 与 C# enum 对齐。 |
| `generated/typescript/` | 尚未生成 | 由已冻结 OpenAPI/JSON Schema 生成的 TypeScript Client/Types。 |
| `device/*.schema.json` | Draft / Schema Verified | L2 Binding Profile JSON Schema（OpcUa/ModbusTcp/CustomTcp），由 `Domec.DPS.Contract.Tests` 与 `Communication.Abstractions` C# 模型对齐；区域/地址/命令字等现场值保持 `TODO_SITE_CONFIRMATION`。 |

## Authoring Source

后端建立后，公共 DTO 的 Authoring Source 固定为 `backend/src/Domec.DPS.Contracts`。`Domec.DPS.Server` 只负责协议适配、Endpoint 和 DTO 映射；Domain/Application 不依赖 HTTP DTO。

生成链路固定为：

```text
Domec.DPS.Contracts
→ Server OpenAPI / Realtime Schema
→ contracts/generated
→ frontend generated client/types
→ Contract Tests
```

## Phase 0 Gate

在 Contract Freeze 前必须同时满足：

- PRD/SAD 仍以 `v2.0.0-DRAFT` 标识，不得被此目录隐式改成 Approved。
- `docs/traceability/phase-0-requirement-matrix.md` 中 P0 Contract 行有明确 Owner、Schema 和 Verification。
- `docs/traceability/site-id-mapping.md` 中所有现场值保持 `TODO_SITE_CONFIRMATION`，直到责任方签字。
- HTTP 和双数据库偏离按 `docs/governance/phase-0-deviations-and-gates.md` 处理。
- OpenAPI、Realtime Schema、TypeScript 生成物通过兼容性检查与 Contract Test。
