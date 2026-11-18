using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace Domec.DPS.Runtime.Devices.InteractionLogs;

/// <summary>
/// 工位周期时序与条码别名追踪注册中心（Trace Registry）：
/// 解决四步握手全时序在纸箱未识读前（到位请求）与完成清零时因缺失条码而导致链路断裂的问题。
/// 无论是否发生 NoRead，均赋予独立的工位周期追踪号（TraceId），并在识别出条码后建立双向别名索引。
/// </summary>
public sealed class TraceRegistry
{
    private const int MaxCacheSize = 2000;
    private long _sequence;

    // TraceId -> 关联条码列表
    private readonly ConcurrentDictionary<string, List<string>> _traceToAliases = new();
    // 别名 (如 Barcode) -> TraceId
    private readonly ConcurrentDictionary<string, string> _aliasToTrace = new();
    // FIFO 淘汰队列
    private readonly ConcurrentQueue<string> _orderedTraceKeys = new();

    /// <summary>
    /// 为工位上升沿生成全局唯一的工位周期追踪号。
    /// 格式：TRC-{stationId}-{yyMMddHHmmss}-{seq:D4}
    /// </summary>
    public string CreateTraceId(string stationId)
    {
        var seq = Interlocked.Increment(ref _sequence) % 10000;
        var traceId = $"TRC-{stationId}-{DateTime.UtcNow:yyMMddHHmmss}-{seq:D4}";

        _traceToAliases.TryAdd(traceId, []);
        _orderedTraceKeys.Enqueue(traceId);

        // 超过上限淘汰老旧条目
        while (_orderedTraceKeys.Count > MaxCacheSize && _orderedTraceKeys.TryDequeue(out var oldKey))
        {
            if (_traceToAliases.TryRemove(oldKey, out var aliases))
            {
                foreach (var alias in aliases)
                {
                    _aliasToTrace.TryRemove(alias, out _);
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
        if (string.IsNullOrWhiteSpace(traceId) || string.IsNullOrWhiteSpace(aliasKey)) return;

        var cleanAlias = aliasKey.Trim();
        _aliasToTrace[cleanAlias] = traceId;

        _traceToAliases.AddOrUpdate(
            traceId,
            _ => [cleanAlias],
            (_, list) =>
            {
                lock (list)
                {
                    if (!list.Contains(cleanAlias))
                    {
                        list.Add(cleanAlias);
                    }
                }
                return list;
            });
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
