namespace Domec.DPS.Contracts;

public static class ContractVersions
{
    // 2.1.0-candidate 表示公共 Contract 正在以兼容新增方式扩展：
    // OpenAPI / Realtime JSON Schema / Command/Error/Event Catalog 已与 Contract Test 对齐，
    // Schema/Test、兼容性门禁和 Production blocking TBC 全部闭合后，
    // 才能将版本提升为正式 2.1.0。candidate 期间兼容性约束等同已冻结版本：
    // 任何破坏性变更必须形成新版本和 Change Record，并同步 Schema/Contract Test 与追踪矩阵。
    public const string Api = "2.1.0-candidate";
    public const string Realtime = "2.1.0-candidate";
}
