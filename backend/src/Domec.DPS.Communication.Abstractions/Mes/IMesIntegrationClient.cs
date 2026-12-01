namespace Domec.DPS.Communication.Abstractions.Mes;

/// <summary>
/// 通用 MES 条码解析响应。
/// 包含 MES 系统返回的关联物料编码、物料名称、外箱尺寸规格及标称重量。
/// </summary>
public sealed record MesBarcodeResolution(
    string Barcode,
    string MaterialCode,
    string? MaterialName = null,
    decimal? LengthMm = null,
    decimal? WidthMm = null,
    decimal? HeightMm = null,
    decimal? GrossWeightKg = null,
    decimal? NetWeightKg = null,
    bool Success = true,
    string? Message = null);

/// <summary>
/// MES 工单条码标签查询明细项。
/// </summary>
public sealed record MesWorkOrderLabelItem(
    string Barcode,
    string? WorkOrderCode = null,
    string? FinishedMaterialCode = null,
    string? FinishedMaterialName = null,
    decimal? GrossWeightKg = null,
    decimal? NetWeightKg = null,
    DateTimeOffset? ProducedAt = null,
    string? Remark = null);

/// <summary>
/// MES 工单条码标签查询结果。
/// </summary>
public sealed record MesWorkOrderLabelsResult(
    bool Success,
    int StatusCode,
    string Message,
    IReadOnlyList<MesWorkOrderLabelItem> Items);

/// <summary>
/// 工业断路器（Circuit Breaker）状态机枚举。
/// </summary>
public enum CircuitBreakerState
{
    /// <summary>闭合状态：正常通信。</summary>
    Closed = 0,

    /// <summary>熔断开启状态：快速失败，不发起外部网络 I/O。</summary>
    Open = 1,

    /// <summary>半开试探状态：冷却期过后允许试探请求，成功则闭合自愈，失败则继续熔断并退避。</summary>
    HalfOpen = 2
}

/// <summary>
/// MES 相关告警代码常量。
/// </summary>
public static class MesAlarmCodes
{
    /// <summary>MES 通信降级或断路器熔断（Warning 级非阻塞告警）。</summary>
    public const string MesCommunicationDegraded = "MES-COMM-DEGRADED";
}

/// <summary>
/// 通用 MES 系统集成客户端。
/// 支持在 S1 扫码时实时与工厂 MES/ERP 交互，富化物料事实并一步到位入库。
/// 同时组合了称重上报与托盘完工报工契约。
/// </summary>
public interface IMesIntegrationClient : IMesWeightReporter, IMesPalletReporter
{
    /// <summary>当前断路器运行状态。</summary>
    CircuitBreakerState State => CircuitBreakerState.Closed;

    /// <summary>
    /// 调用 MES 接口解析单箱二维码信息。
    /// </summary>
    /// <param name="barcode">CAM-01 采集并解析出的物理条码。</param>
    /// <param name="grossWeightKg">二维码携带的标称毛重（若有）。</param>
    /// <param name="netWeightKg">二维码携带的标称净重（若有）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>若 MES 启用且解析成功返回对应物料实体；若未启用、连接失败或未知物料则返回 null。</returns>
    ValueTask<MesBarcodeResolution?> ResolveBarcodeAsync(
        string barcode,
        decimal? grossWeightKg = null,
        decimal? netWeightKg = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 按生产单号从 MES 查询生产单条码标签清单（标准适配器契约）。
    /// </summary>
    ValueTask<MesWorkOrderLabelsResult> QueryWorkOrderLabelsAsync(
        string workOrderCode,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new MesWorkOrderLabelsResult(false, 501, "当前 MES 客户端未实现生产单条码查询。", []));

    /// <summary>
    /// 检查 MES 当前集成连接健康状态。
    /// </summary>
    ValueTask<bool> PingAsync(CancellationToken cancellationToken = default);
}
