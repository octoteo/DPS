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
/// 通用 MES 系统集成客户端。
/// 支持在 S1 扫码时实时与工厂 MES/ERP 交互，富化物料事实并一步到位入库。
/// </summary>
public interface IMesIntegrationClient
{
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
    /// 检查 MES 当前集成连接健康状态。
    /// </summary>
    ValueTask<bool> PingAsync(CancellationToken cancellationToken = default);
}
