namespace Domec.DPS.Application.Production;

/// <summary>
/// MES 事务性发件箱事件状态。
/// </summary>
public static class MesOutboxStatus
{
    public const string Pending = "Pending";
    public const string Processing = "Processing";
    public const string Succeeded = "Succeeded";
    public const string DeadLetter = "DeadLetter";
}

/// <summary>
/// MES 事务性发件箱事件类型常量。
/// </summary>
public static class MesOutboxEventType
{
    public const string WeightReport = "WeightReport";
    public const string PalletReport = "PalletReport";
}

/// <summary>
/// MES 事务性发件箱事件模型。
/// </summary>
public sealed record MesOutboxEvent(
    string Id,
    string EventType,
    string AggregateId,
    string PayloadJson,
    string Status,
    int RetryCount,
    DateTimeOffset NextRetryAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ProcessedAt = null,
    string? LastError = null)
{
    public static MesOutboxEvent CreateWeightReport(string barcode, string payloadJson, DateTimeOffset now, string? id = null) =>
        new(
            id ?? Guid.NewGuid().ToString("N"),
            MesOutboxEventType.WeightReport,
            barcode,
            payloadJson,
            MesOutboxStatus.Pending,
            0,
            now,
            now);

    public static MesOutboxEvent CreatePalletReport(string palletCode, string payloadJson, DateTimeOffset now, string? id = null) =>
        new(
            id ?? Guid.NewGuid().ToString("N"),
            MesOutboxEventType.PalletReport,
            palletCode,
            payloadJson,
            MesOutboxStatus.Pending,
            0,
            now,
            now);
}

/// <summary>
/// MES 发件箱数据存储契约接口。
/// 确保报工事件在断网或网络抖动时不丢失，本地 SQLite 落盘后由后台异步可靠投递。
/// </summary>
public interface IMesOutboxStore
{
    /// <summary>将报工事件持久化推入本地发件箱（初始为 Pending）。</summary>
    Task EnqueueAsync(MesOutboxEvent outboxEvent, CancellationToken cancellationToken = default);

    /// <summary>拉取待重试的未决事件（按时间排序，限制批次数量）。</summary>
    Task<IReadOnlyList<MesOutboxEvent>> FetchPendingAsync(
        int batchSize,
        DateTimeOffset asOf,
        CancellationToken cancellationToken = default);

    /// <summary>标记事件投递成功。</summary>
    Task MarkSucceededAsync(
        string id,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken = default);

    /// <summary>投递失败，更新重试次数、下次重试时间与错误详情（若超限则转入 DeadLetter）。</summary>
    Task MarkFailedAsync(
        string id,
        int retryCount,
        DateTimeOffset nextRetryAt,
        string errorMessage,
        bool isDeadLetter,
        CancellationToken cancellationToken = default);
}
