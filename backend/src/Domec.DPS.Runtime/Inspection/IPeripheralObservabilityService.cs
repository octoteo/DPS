using System.Collections.Concurrent;

namespace Domec.DPS.Runtime.Inspection;

/// <summary>外设单次历史流水记录（扫码/称重）。</summary>
public sealed record PeripheralRecord(
    long Sequence,
    string DeviceId,
    DateTimeOffset TimestampUtc,
    string? Barcode,
    double? Weight,
    string? Unit,
    bool? Stable,
    string Quality,
    string Freshness,
    string? Detail);

/// <summary>
/// 外围设备（扫码器、称重仪等）实时可观测性服务：
/// 维护各外设的最新采样结果与最近环形流水历史，支持 HMI 看板与在线调试端点读取。
/// </summary>
public interface IPeripheralObservabilityService
{
    /// <summary>记录一次外设读取流水。</summary>
    void RecordObservation(PeripheralRecord record);

    /// <summary>获取指定外设的最近流水历史（按时间倒序）。</summary>
    IReadOnlyList<PeripheralRecord> GetHistory(string deviceId);

    /// <summary>按分页获取指定外设的流水历史（按时间倒序）。</summary>
    (IReadOnlyList<PeripheralRecord> Items, int TotalCount) GetHistoryPaged(string deviceId, int page, int pageSize);

    /// <summary>获取指定外设的最新一次采样记录。</summary>
    PeripheralRecord? GetLatest(string deviceId);
}

/// <summary>
/// 内存环形缓冲区实现（保留各设备最近 100 条流水）。
/// </summary>
public sealed class PeripheralObservabilityService : IPeripheralObservabilityService
{
    private const int MaxHistoryPerDevice = 100;

    private readonly ConcurrentDictionary<string, ConcurrentQueue<PeripheralRecord>> _history =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, PeripheralRecord> _latest =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, long> _deviceSequences =
        new(StringComparer.OrdinalIgnoreCase);

    public void RecordObservation(PeripheralRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var autoSeq = _deviceSequences.AddOrUpdate(record.DeviceId, 1, (_, current) => current + 1);
        var effectiveRecord = record.Sequence > 0 ? record : record with { Sequence = autoSeq };

        _latest[effectiveRecord.DeviceId] = effectiveRecord;

        var queue = _history.GetOrAdd(effectiveRecord.DeviceId, _ => new ConcurrentQueue<PeripheralRecord>());
        queue.Enqueue(effectiveRecord);

        while (queue.Count > MaxHistoryPerDevice && queue.TryDequeue(out _))
        {
        }
    }

    public IReadOnlyList<PeripheralRecord> GetHistory(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return [];
        }

        if (_history.TryGetValue(deviceId, out var queue))
        {
            return queue.Reverse().ToArray();
        }

        return [];
    }

    public (IReadOnlyList<PeripheralRecord> Items, int TotalCount) GetHistoryPaged(string deviceId, int page, int pageSize)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return ([], 0);
        }

        if (_history.TryGetValue(deviceId, out var queue))
        {
            var all = queue.Reverse().ToArray();
            var totalCount = all.Length;
            var safePage = Math.Max(1, page);
            var safePageSize = Math.Clamp(pageSize, 1, 100);
            var pagedItems = all.Skip((safePage - 1) * safePageSize).Take(safePageSize).ToArray();
            return (pagedItems, totalCount);
        }

        return ([], 0);
    }

    public PeripheralRecord? GetLatest(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return null;
        }

        return _latest.TryGetValue(deviceId, out var record) ? record : null;
    }
}
