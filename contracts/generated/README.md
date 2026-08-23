# 生成的 Contract

此目录只接收可复现生成的 OpenAPI、Realtime JSON Schema 与 TypeScript Client 工件。C# `Domec.DPS.Contracts` 是实现源，生成物不得手工漂移。

| 工件 | 来源 | 校验 |
|---|---|---|
| `openapi.json` | 真实 Development Server 的 `/openapi/v1.json` | OpenAPI Contract Test |
| `realtime/*.schema.json` | `RuntimeEvent` 闭集 | Schema 与 C# enum 对齐测试 |

Draft 工件只用于 Development。是否具备 Production Candidate 资格由 Release profile、Manifest、Compatibility Diff、TBC 与 Evidence 共同决定。
