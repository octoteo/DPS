using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Runtime.Devices.InteractionLogs;

/// <summary>
/// 设备交互日志记录器实现：
/// 1. 基于 Channel(10000, DropOldest) 提供零阻塞有界内存队列，极端瞬时洪峰丢弃最旧日志，永不阻塞核心生产；
/// 2. 内存常驻环形缓冲 (ConcurrentQueue 200 条)，为前端监控面板秒级直读和 SignalR 实时广播提供零 SQL 负担支撑。
/// </summary>
public sealed class DeviceInteractionLogger : IDeviceInteractionLogger
{
    private const int ChannelCapacity = 10000;
    private const int HotRingBufferCapacity = 200;

    private readonly Channel<DeviceInteractionEntry> _channel;
    private readonly ConcurrentQueue<DeviceInteractionEntry> _hotBuffer = new();
    private readonly SlidingFingerprintDeduplicator _deduplicator = new();
    private static readonly TimeSpan DeduplicateWindow = TimeSpan.FromMilliseconds(300);
    private long _idSequence;

    public DeviceInteractionLogger()
    {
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
        string? detail = null)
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
            DateTimeOffset.UtcNow);

        Log(entry);
    }

    public void Log(DeviceInteractionEntry entry)
    {
        // 0. 滑动窗口指纹去重：短时间（300ms）内的同设备同工位完全相同事件予以抑制丢弃
        if (_deduplicator.ShouldSuppress(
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

        // 1. 尝试无锁推入落库通道
        _channel.Writer.TryWrite(entry);

        // 2. 推入内存常驻热区环形缓冲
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
}
