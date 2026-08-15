namespace Domec.DPS.Contracts;

public static class ContractVersions
{
    // 2.0.0-candidate 表示公共 Contract 工程已准备冻结：
    // OpenAPI / Realtime JSON Schema / Command/Error/Event Catalog 已与 Contract Test 对齐，
    // 但仍需 PRD/SAD 评审批准、SITE-001~016 签署以及 Phase 0 Freeze Gate 闭合后，
    // 才能将版本提升为正式 2.0.0。candidate 期间兼容性约束等同已冻结版本：
    // 任何破坏性变更必须形成新版本和 Change Record，并同步 Schema/Contract Test 与追踪矩阵。
    public const string Api = "2.0.0-candidate";
    public const string Realtime = "2.0.0-candidate";
}
