using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Runtime.Devices.InteractionLogs;

/// <summary>
/// 设备交互日志记录器实现：
/// 1. 基于 Channel(10000, DropOldest) 提供零阻塞有界内存队列，极端瞬时洪峰丢弃最旧日志，永不阻塞核心生产；
/// 2. 内存常驻环形缓冲 (ConcurrentQueue 200 条)，为前端监控面板秒级直读和 SignalR 实时广播提供零 SQL 负担支撑；
/// 3. 只记录已建立到位追踪周期的交互，并在统一入口分离追踪号与条码。
/// </summary>
public sealed class DeviceInteractionLogger : IDeviceInteractionLogger
{
    private const int ChannelCapacity = 10000;
    private const int HotRingBufferCapacity = 200;

    private readonly Channel<DeviceInteractionEntry> _channel;
    private readonly ConcurrentQueue<DeviceInteractionEntry> _hotBuffer = new();
    private readonly SlidingFingerprintDeduplicator _deduplicator = new();
    private readonly TraceRegistry _traceRegistry;
    private static readonly TimeSpan DeduplicateWindow = TimeSpan.FromMilliseconds(300);
    private long _idSequence;

    public DeviceInteractionLogger(TraceRegistry? traceRegistry = null)
    {
        _traceRegistry = traceRegistry ?? new TraceRegistry();
        var options = new BoundedChannelOptions(ChannelCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleWriter = false,
            SingleReader = true,
        };
        _channel = Channel.CreateBounded<DeviceInteractionEntry>(options);
    }

    public ChannelReader<DeviceInteractionEntry> Reader => _channel.Reader;

    public long SuppressedCount => _deduplicator.SuppressedCount;

    public void Log(
        string deviceId,
        DeviceInteractionType interactionType,
        InteractionDirection direction,
        InteractionStatus status,
        int durationMs = 0,
        string? stationId = null,
        string? correlationId = null,
        string? payloadSummary = null,
        string? detail = null,
        string? barcode = null,
        string? rawData = null)
    {
        var logId = Interlocked.Increment(ref _idSequence);
        var entry = new DeviceInteractionEntry(
            logId,
            correlationId,
            deviceId,
            stationId,
            interactionType,
            direction,
            status,
            durationMs,
            payloadSummary,
            detail,
            DateTimeOffset.UtcNow,
            barcode,
            rawData);

        Log(entry);
    }

    public void Log(DeviceInteractionEntry entry)
    {
        // 未检测到到位请求时没有可归属的追踪周期，设备操作照常执行但不记录日志。
        var traceId = _traceRegistry.ResolveTraceId(entry.CorrelationId, entry.StationId);
        if (traceId is null)
        {
            return;
        }

        var barcode = NormalizeBarcode(entry.Barcode) ?? ExtractBarcode(entry.PayloadSummary);
        if (barcode is null && !string.IsNullOrWhiteSpace(entry.CorrelationId) &&
            !string.Equals(entry.CorrelationId.Trim(), traceId, StringComparison.Ordinal) &&
            string.Equals(_traceRegistry.GetTraceIdByAlias(entry.CorrelationId), traceId, StringComparison.Ordinal))
        {
            barcode = NormalizeBarcode(entry.CorrelationId);
        }

        if (barcode is not null)
        {
            _traceRegistry.BindAlias(traceId, barcode);
        }
        else
        {
            var aliases = _traceRegistry.GetAliasesByTraceId(traceId);
            barcode = aliases.Count == 0 ? null : aliases[^1];
        }

        entry = entry with { CorrelationId = traceId, Barcode = barcode };

        // 滑动窗口指纹去重：短时间（300ms）内的同设备同工位完全相同事件予以抑制丢弃。
        if (entry.RawData is null && _deduplicator.ShouldSuppress(
            entry.DeviceId,
            entry.StationId,
            entry.InteractionType.ToString(),
            entry.CorrelationId,
            entry.Status.ToString(),
            entry.OccurredAtUtc,
            DeduplicateWindow))
        {
            return;
        }

        _channel.Writer.TryWrite(entry);

        _hotBuffer.Enqueue(entry);
        while (_hotBuffer.Count > HotRingBufferCapacity && _hotBuffer.TryDequeue(out _))
        {
        }
    }

    public IReadOnlyList<DeviceInteractionEntry> GetRecentInMemory(int count = 50)
    {
        var safeCount = Math.Clamp(count, 1, HotRingBufferCapacity);
        return _hotBuffer.Reverse().Take(safeCount).ToList();
    }

    private static string? ExtractBarcode(string? payloadSummary)
    {
        if (string.IsNullOrWhiteSpace(payloadSummary)) return null;
        try
        {
            using var document = JsonDocument.Parse(payloadSummary);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!property.Name.Equals("barcode", StringComparison.OrdinalIgnoreCase)) continue;
                return property.Value.ValueKind switch
                {
                    JsonValueKind.String => NormalizeBarcode(property.Value.GetString()),
                    JsonValueKind.Number => NormalizeBarcode(property.Value.GetRawText()),
                    _ => null,
                };
            }
        }
        catch (JsonException)
        {
            // 非 JSON 概要不是条码事实来源。
        }
        return null;
    }

    private static string? NormalizeBarcode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var barcode = value.Trim();
        return string.Equals(barcode, "NoRead", StringComparison.OrdinalIgnoreCase) ? null : barcode;
    }
}
