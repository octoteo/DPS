# Generated Contracts

此目录只接收可复现生成的 OpenAPI、Realtime JSON Schema 和 TypeScript Client 工件。C# `Domec.DPS.Contracts` 是当前实现源；生成物必须由 Contract Test 校验且不得手工漂移。

- `openapi.json`：从真实 Development Server `/openapi/v1.json` 导出。
- `realtime/*.schema.json`：SignalR `RuntimeEvent` envelope 的闭集 JSON Schema，由 Contract Test 与 C# enum 对齐。

Phase 0 未冻结前生成物标记为 Draft，不能用于声明 Production Candidate compatibility。
