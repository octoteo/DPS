namespace Domec.DPS.Communication.Abstractions.Mes;

/// <summary>
/// 称重回传请求契约值对象。
/// 记录单箱在 SCALE-01 检重台的物理实测数据与判定结论。
/// </summary>
public sealed record WeightReportRequest(
    string Barcode,
    decimal MeasuredWeightKg,
    string Result, // "OK" 或 "NG"
    DateTimeOffset Timestamp,
    string? MaterialCode = null,
    decimal? GrossWeightDeviationKg = null,
    string? DeviceId = "SCALE-01");

/// <summary>
/// 托盘完工报工请求契约值对象。
/// 记录托盘在指定工位码垛完成或叉车下线时的工单与满垛账目事实。
/// </summary>
public sealed record PalletReportRequest(
    string PalletStationId,
    string? BatchId,
    string? RecipeId,
    int CompletedBoxes,
    string PalletCode,
    DateTimeOffset Timestamp,
    IReadOnlyList<string>? BoxBarcodes = null,
    decimal? TotalWeightKg = null,
    string? ClearedBy = null);

/// <summary>
/// MES 报工通用响应结果值对象。
/// </summary>
public sealed record MesReportResult(
    bool Success,
    int ResponseCode, // HTTP 状态码或业务错误码 (如 200, 400, 409, 500)
    string? Message,
    DateTimeOffset Timestamp)
{
    public static MesReportResult Ok(int responseCode = 200, string message = "Success") =>
        new(true, responseCode, message, DateTimeOffset.UtcNow);

    public static MesReportResult Failed(int responseCode, string message) =>
        new(false, responseCode, message, DateTimeOffset.UtcNow);
}
