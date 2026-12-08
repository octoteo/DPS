using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Domec.DPS.Runtime.Devices.InteractionLogs;

/// <summary>
/// 工位周期时序与条码别名追踪注册中心（Trace Registry）：
/// 解决四步握手全时序在纸箱未识读前（到位请求）与完成清零时因缺失条码而导致链路断裂的问题。
/// 无论是否发生 NoRead，均赋予独立的工位周期追踪号（TraceId），并在识别出条码后建立双向别名索引。
/// </summary>
public sealed class TraceRegistry
{
    private const int MaxCacheSize = 2000;

    // TraceId -> 关联条码列表
    private readonly ConcurrentDictionary<string, List<string>> _traceToAliases = new();
    // 别名 (如 Barcode) -> TraceId
    private readonly ConcurrentDictionary<string, string> _aliasToTrace = new();
    // 每个工位仅解析到最近一次有效到位请求创建的追踪周期。
    private readonly ConcurrentDictionary<string, string> _stationToTrace = new(StringComparer.OrdinalIgnoreCase);
    // FIFO 淘汰队列
    private readonly ConcurrentQueue<string> _orderedTraceKeys = new();

    /// <summary>
    /// 为工位上升沿生成全局唯一的工位周期追踪号。
    /// </summary>
    public string CreateTraceId(string stationId, Guid? cycleId = null)
    {
        var traceId = FormatTraceId(stationId, cycleId ?? Guid.NewGuid());

        _traceToAliases.TryAdd(traceId, []);
        _stationToTrace[stationId] = traceId;
        _orderedTraceKeys.Enqueue(traceId);

        // 超过上限淘汰老旧条目
        while (_orderedTraceKeys.Count > MaxCacheSize && _orderedTraceKeys.TryDequeue(out var oldKey))
        {
            if (_traceToAliases.TryRemove(oldKey, out var aliases))
            {
                lock (aliases)
                {
                    foreach (var alias in aliases)
                    {
                        _aliasToTrace.TryRemove(new KeyValuePair<string, string>(alias, oldKey));
                    }
                }
            }
        }

        return traceId;
    }

    /// <summary>
    /// 将业务标识（如相机拍读出的 Barcode）绑定到该工位周期追踪号。
    /// </summary>
    public void BindAlias(string traceId, string aliasKey)
    {
        if (string.IsNullOrWhiteSpace(traceId) || string.IsNullOrWhiteSpace(aliasKey) ||
            !_traceToAliases.TryGetValue(traceId, out var aliases)) return;

        var cleanAlias = aliasKey.Trim();
        lock (aliases)
        {
            if (!_traceToAliases.ContainsKey(traceId)) return;
            if (!aliases.Contains(cleanAlias))
            {
                aliases.Add(cleanAlias);
            }
            _aliasToTrace[cleanAlias] = traceId;
        }
    }

    /// <summary>
    /// 根据业务条码或别名查找对应的工位周期追踪号。
    /// </summary>
    public string? GetTraceIdByAlias(string aliasKey)
    {
        if (string.IsNullOrWhiteSpace(aliasKey)) return null;
        return _aliasToTrace.TryGetValue(aliasKey.Trim(), out var traceId) ? traceId : null;
    }

    /// <summary>
    /// 将调用方标识解析为已存在的到位追踪周期。工位当前周期优先于跨工位条码别名，
    /// 避免同一纸箱流经多个工位时把新日志回写到上一工位。
    /// </summary>
    public string? ResolveTraceId(string? correlationId, string? stationId)
    {
        var cleanCorrelationId = correlationId?.Trim();
        if (!string.IsNullOrWhiteSpace(cleanCorrelationId) && _traceToAliases.ContainsKey(cleanCorrelationId))
        {
            return IsActive(cleanCorrelationId) ? cleanCorrelationId : null;
        }

        if (cleanCorrelationId?.StartsWith("TRC-", StringComparison.Ordinal) == true)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(stationId))
        {
            return _stationToTrace.TryGetValue(stationId.Trim(), out var traceId) &&
                _traceToAliases.ContainsKey(traceId) ? traceId : null;
        }

        var aliasTraceId = cleanCorrelationId is null ? null : GetTraceIdByAlias(cleanCorrelationId);
        return aliasTraceId is not null && IsActive(aliasTraceId) ? aliasTraceId : null;
    }

    public static string FormatTraceId(string stationId, Guid cycleId) => $"TRC-{stationId}-{cycleId:N}";

    public bool IsActive(string traceId) => GetActiveStationId(traceId) is not null;

    internal string? GetActiveStationId(string traceId)
    {
        foreach (var (stationId, activeTraceId) in _stationToTrace)
        {
            if (string.Equals(activeTraceId, traceId, StringComparison.Ordinal))
            {
                return stationId;
            }
        }
        return null;
    }

    public void Close(string stationId, string traceId) =>
        _stationToTrace.TryRemove(new KeyValuePair<string, string>(stationId, traceId));

    /// <summary>
    /// 根据工位周期追踪号查找绑定的所有业务标识。
    /// </summary>
    public IReadOnlyList<string> GetAliasesByTraceId(string traceId)
    {
        if (string.IsNullOrWhiteSpace(traceId)) return Array.Empty<string>();
        if (_traceToAliases.TryGetValue(traceId.Trim(), out var list))
        {
            lock (list)
            {
                return list.ToArray();
            }
        }
        return Array.Empty<string>();
    }
}
