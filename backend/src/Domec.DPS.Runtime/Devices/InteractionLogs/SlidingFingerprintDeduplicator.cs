using System;
using System.Threading;

namespace Domec.DPS.Runtime.Devices.InteractionLogs;

/// <summary>
/// 滑动窗口内容指纹去重抑制器（Sliding Fingerprint Deduplicator）：
/// 针对高频轮询抖动、网络超时重试与重复握手信号。
/// 在指定的短滑动窗口（如 300ms）内，若收到设备、工位、交互类型、关联标识与状态完全一致的重复日志，
/// 判定为瞬态抖动并就地抑制，避免高频刷爆 Channel 缓冲区与底层数据库。
/// </summary>
public sealed class SlidingFingerprintDeduplicator
{
    private const int SlotCount = 1024;
    private const int SlotMask = SlotCount - 1;

    private readonly struct Slot
    {
        public readonly ulong Fingerprint;
        public readonly long TimestampTicks;

        public Slot(ulong fingerprint, long timestampTicks)
        {
            Fingerprint = fingerprint;
            TimestampTicks = timestampTicks;
        }
    }

    private readonly Slot[] _slots = new Slot[SlotCount];
    private long _suppressedCount;

    /// <summary>
    /// 累计抑制的重复事件计数。
    /// </summary>
    public long SuppressedCount => Interlocked.Read(ref _suppressedCount);

    /// <summary>
    /// 检查指定事件在滑动窗口内是否属于重复抖动。若属于重复则予以抑制并返回 true。
    /// </summary>
    public bool ShouldSuppress(
        string deviceId,
        string? stationId,
        string interactionType,
        string? correlationId,
        string status,
        DateTimeOffset now,
        TimeSpan window)
    {
        var fp = ComputeFingerprint(deviceId, stationId, interactionType, correlationId, status);
        int slotIndex = (int)(fp & SlotMask);

        var currentTicks = now.UtcTicks;
        var windowTicks = window.Ticks;

        var existing = _slots[slotIndex];
        if (existing.Fingerprint == fp && (currentTicks - existing.TimestampTicks) < windowTicks)
        {
            Interlocked.Increment(ref _suppressedCount);
            return true;
        }

        _slots[slotIndex] = new Slot(fp, currentTicks);
        return false;
    }

    /// <summary>
    /// 64 位 FNV-1a 高性能无分配指纹哈希算法。
    /// </summary>
    private static ulong ComputeFingerprint(
        string deviceId,
        string? stationId,
        string interactionType,
        string? correlationId,
        string status)
    {
        const ulong FnvOffsetBasis = 14695981039346656037UL;
        const ulong FnvPrime = 1099511628211UL;

        ulong hash = FnvOffsetBasis;

        hash = AppendString(hash, deviceId);
        hash = AppendString(hash, stationId);
        hash = AppendString(hash, interactionType);
        hash = AppendString(hash, correlationId);
        hash = AppendString(hash, status);

        return hash;

        static ulong AppendString(ulong currentHash, string? value)
        {
            if (string.IsNullOrEmpty(value)) return currentHash * FnvPrime;

            for (int i = 0; i < value.Length; i++)
            {
                currentHash ^= value[i];
                currentHash *= FnvPrime;
            }
            return currentHash;
        }
    }
}
