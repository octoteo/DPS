namespace Domec.DPS.Communication.Abstractions.Mes;

/// <summary>
/// MES 称重结果回传契约接口（遵循接口隔离原则 ISP）。
/// 负责将单箱实际称重与检验结论上报至工厂制造/质量系统。
/// </summary>
public interface IMesWeightReporter
{
    /// <summary>
    /// 上报单箱称重实测数据（提供默认非破坏性实现）。
    /// </summary>
    Task<MesReportResult> ReportWeightAsync(
        WeightReportRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(MesReportResult.Ok());
}
