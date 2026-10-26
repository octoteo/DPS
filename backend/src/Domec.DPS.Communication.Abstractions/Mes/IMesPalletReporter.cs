namespace Domec.DPS.Communication.Abstractions.Mes;

/// <summary>
/// MES 托盘完工报工契约接口（遵循接口隔离原则 ISP）。
/// 负责将托盘满垛结案事实与箱码明细上报至工厂制造执行系统，驱动过账与入库。
/// </summary>
public interface IMesPalletReporter
{
    /// <summary>
    /// 上报托盘码垛完工结案数据（提供默认非破坏性实现）。
    /// </summary>
    Task<MesReportResult> ReportPalletCompletionAsync(
        PalletReportRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(MesReportResult.Ok());

    /// <summary>
    /// 便捷方法别名，保持与 ReportPalletCompletionAsync 完全等价。
    /// </summary>
    Task<MesReportResult> ReportPalletAsync(
        PalletReportRequest request,
        CancellationToken cancellationToken = default) =>
        ReportPalletCompletionAsync(request, cancellationToken);
}
