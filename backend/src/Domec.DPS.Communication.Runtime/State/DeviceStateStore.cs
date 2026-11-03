using System.Collections.Concurrent;
using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.Runtime.State;

/// <summary>
/// 非泛型设备状态条目（DeviceValue&lt;object?&gt; 概念，文档 #28）：
/// per-device per-point 的最后一次值快照 + 单调 Version。
/// </summary>
public sealed record DeviceStateEntry(
    string PointKey,
    object? Value,
    DeviceQuality Quality,
    DeviceFreshness Freshness,
    DateTimeOffset? SourceTimestamp,
    DateTimeOffset ReceivedAt,
    long ConnectionEpoch,
    long Version,
    string? ProtocolStatus,
    string? ProfileId = null);

/// <summary>单设备状态快照。</summary>
public sealed record DeviceSnapshot(
    DeviceId DeviceId,
    long ConnectionEpoch,
    long LastVersion,
    IReadOnlyDictionary<string, DeviceStateEntry> Points,
    DateTimeOffset CapturedAt)
{
    /// <summary>设备未知（尚无任何状态）时的空快照。</summary>
    public static DeviceSnapshot Empty(DeviceId deviceId, DateTimeOffset capturedAt) =>
        new(deviceId, 0, 0, new Dictionary<string, DeviceStateEntry>(), capturedAt);
}

/// <summary>慢消费者状态观测。</summary>
public sealed record DeviceSubscriptionStats(
    DeviceId DeviceId,
    int SubscriberCount,
    long DroppedCount);

/// <summary>
/// Device State Store（文档 #28/#30）：当前外部设备的内存快照。
/// 通信回调线程只写本存储，不碰业务库（业务事实必须进入 SQLite 业务事务，由 Application 层负责）。
///
/// 一致性规则（文档 #23）：
/// - Epoch 单调：旧 Epoch（&lt; 当前）通知直接丢弃；
/// - Version 单调：Version 不大于已见值的更新丢弃；
/// - Epoch 前进（新会话）时重置 Version 基线。
/// </summary>
public sealed class DeviceStateStore
{
    private const int SubscriberChannelCapacity = 128;

    private readonly ConcurrentDictionary<DeviceId, DeviceState> _devices = new();
    private readonly ConcurrentDictionary<DeviceSubscription, byte> _subscriptions = new();
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private long _droppedTotal;

    public DeviceStateStore(TimeProvider timeProvider, ILogger<DeviceStateStore> logger)
    {
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>累计因慢消费者而丢弃的通知数。</summary>
    public long DroppedTotal => Volatile.Read(ref _droppedTotal);

    /// <summary>
    /// 写入一条设备变化：校验 Epoch/Version 单调后更新快照，并分发到匹配订阅者
    /// （每订阅者独立有界通道；满则丢最旧保最新并计数）。
    /// 返回 false = 因旧 Epoch/Version 被拒绝。
    /// </summary>
    public ValueTask<bool> UpdateAsync(DeviceChange change, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        var state = _devices.GetOrAdd(change.DeviceId, _ => new DeviceState());
        DeviceStateEntry entry;
        lock (state.Gate)
        {
            if (change.ConnectionEpoch < state.Epoch)
            {
                return ValueTask.FromResult(false);
            }

            // 严禁已被失鲜封存的 Epoch 迟到数据覆盖失鲜状态
            if (state.SealedEpoch.HasValue && change.ConnectionEpoch <= state.SealedEpoch.Value)
            {
                return ValueTask.FromResult(false);
            }

            if (change.ConnectionEpoch == state.Epoch && change.Version <= state.LastVersion)
            {
                return ValueTask.FromResult(false);
            }

            if (change.ConnectionEpoch > state.Epoch)
            {
                state.Epoch = change.ConnectionEpoch;
                state.LastVersion = change.Version;
                if (state.SealedEpoch.HasValue && state.SealedEpoch.Value < change.ConnectionEpoch)
                {
                    state.SealedEpoch = null; // 新会话重连后自动解封
                }
            }
            else
            {
                state.LastVersion = change.Version;
            }
            entry = new DeviceStateEntry(
                change.Point.Key,
                change.Value,
                change.Quality,
                change.Freshness,
                change.SourceTimestamp,
                change.ReceivedAt,
                change.ConnectionEpoch,
                change.Version,
                null,
                change.Point.ProfileId);
            state.Points[change.Point.Key] = entry;
        }

        Dispatch(change);
        return ValueTask.FromResult(true);
    }

    /// <summary>读取单点快照。</summary>
    public DeviceStateEntry? GetEntry(DeviceId device, string pointKey) =>
        _devices.TryGetValue(device, out var state)
            ? state.Points.TryGetValue(pointKey, out var entry) ? entry : null
            : null;

    /// <summary>读取整设备快照。</summary>
    public DeviceSnapshot GetSnapshot(DeviceId device)
    {
        if (!_devices.TryGetValue(device, out var state))
        {
            return DeviceSnapshot.Empty(device, _timeProvider.GetUtcNow());
        }

        lock (state.Gate)
        {
            return new DeviceSnapshot(
                device,
                state.Epoch,
                state.LastVersion,
                new Dictionary<string, DeviceStateEntry>(state.Points, StringComparer.Ordinal),
                _timeProvider.GetUtcNow());
        }
    }

    /// <summary>
    /// 订阅设备点位变化：独立有界通道分发；慢消费者由通道 DropOldest 丢最旧保最新并计数（记 Stale）。
    /// </summary>
    public DeviceSubscription Subscribe(DeviceId device, IEnumerable<string> pointKeys)
    {
        var keys = pointKeys.ToHashSet(StringComparer.Ordinal);
        var subscription = new DeviceSubscription(device, keys, SubscriberChannelCapacity, this);
        _subscriptions[subscription] = 0;
        return subscription;
    }

    /// <summary>订阅统计（健康观测）。</summary>
    public IReadOnlyList<DeviceSubscriptionStats> GetSubscriptionStats() =>
        _subscriptions.Keys
            .GroupBy(subscription => subscription.DeviceId)
            .Select(group => new DeviceSubscriptionStats(
                group.Key,
                group.Count(),
                group.Sum(subscription => subscription.DroppedCount)))
            .ToArray();

    /// <summary>清除设备全部状态（catalog 重建时由 Host 调用，避免跨 Runtime 的 Epoch/Version 基线冲突）。</summary>
        /// <summary>
    /// 当设备断线（进入 Reconnecting/Faulted/Stopping/Stopped）时，原子将该设备所有点位标记为失鲜（Stale），
    /// 并向所有订阅者广播失鲜变更，杜绝操作员界面与业务层产生脏读（数据可信度防线）。
    /// </summary>
    public void MarkDeviceStale(DeviceId device, DateTimeOffset staleAt, string? reason = null, long? epoch = null)
    {
        // 覆盖“首次缓存尚未建立”的封存边界：即使该设备尚未接收过点位数据，也必须记录 DeviceState 并封存该 Epoch
        var state = _devices.GetOrAdd(device, _ => new DeviceState());

        List<DeviceChange> staleChanges = [];
        lock (state.Gate)
        {
            var targetEpoch = epoch ?? state.Epoch;
            if (!state.SealedEpoch.HasValue || targetEpoch > state.SealedEpoch.Value)
            {
                state.SealedEpoch = targetEpoch;
            }

            var isOldEpochStale = epoch.HasValue && epoch.Value < state.Epoch;

            // 按点位粒度的 ConnectionEpoch 判定失鲜，彻底解决“新 Epoch 部分点位同步后旧点位保持 Good/Fresh”的问题
            foreach (var (key, entry) in state.Points)
            {
                // 若指定了 epoch，则凡是该点位采样属于已失效的代际（entry.ConnectionEpoch <= targetEpoch）且未失鲜，必须执行失鲜
                if (entry.Freshness != DeviceFreshness.Stale && (!epoch.HasValue || entry.ConnectionEpoch <= targetEpoch))
                {
                    long staleVersion;
                    if (isOldEpochStale || entry.ConnectionEpoch < state.Epoch)
                    {
                        // 旧代际失鲜严禁推进当前/新代际的入站版本基线（state.LastVersion），
                        // 避免导致新代际后续合法同步数据因版本落后于被污染的基线而被全部拒绝。
                        // 点位条目与失鲜通知在所属旧代际内单调递增版本。
                        staleVersion = entry.Version + 1;
                    }
                    else
                    {
                        state.LastVersion++;
                        staleVersion = state.LastVersion;
                    }

                    var staleEntry = entry with
                    {
                        Freshness = DeviceFreshness.Stale,
                        Quality = DeviceQuality.Bad,
                        Version = staleVersion,
                    };
                    state.Points[key] = staleEntry;

                    staleChanges.Add(new DeviceChange(
                        device,
                        new DevicePointKey(entry.ProfileId ?? "Unknown", key),
                        entry.Value,
                        DeviceQuality.Bad,
                        DeviceFreshness.Stale,
                        entry.SourceTimestamp,
                        entry.ReceivedAt,
                        entry.ConnectionEpoch,
                        staleVersion));
                }
            }
        }

        foreach (var change in staleChanges)
        {
            Dispatch(change);
        }
    }

    public void ResetDevice(DeviceId device) =>
        _devices.TryRemove(device, out _);

    private void Dispatch(DeviceChange change)
    {
        foreach (var subscription in _subscriptions.Keys)
        {
            if (!subscription.DeviceId.Equals(change.DeviceId) ||
                !subscription.PointKeys.Contains(change.Point.Key))
            {
                continue;
            }

            var reader = subscription.Reader;
            if (reader.Count >= SubscriberChannelCapacity)
            {
                // 即将丢弃最旧通知：计数 + 记 Stale 日志（丢最旧保最新由通道 DropOldest 完成）。
                var dropped = subscription.RecordDrop();
                Interlocked.Increment(ref _droppedTotal);
                CommunicationRuntimeLog.SubscriberBackpressure(_logger, change.DeviceId.Value, dropped);
            }

            subscription.TryWrite(change);
        }
    }

    internal void Remove(DeviceSubscription subscription) => _subscriptions.TryRemove(subscription, out _);

    private sealed class DeviceState
    {
        public object Gate { get; } = new();

        public long Epoch;

        public long LastVersion;

        public long? SealedEpoch;

        public Dictionary<string, DeviceStateEntry> Points { get; } = new(StringComparer.Ordinal);
    }
}

/// <summary>设备变化订阅句柄；Dispose 取消订阅。</summary>
public sealed class DeviceSubscription : IDisposable
{
    private readonly DeviceStateStore _store;
    private readonly Channel<DeviceChange> _channel;
    private long _droppedCount;

    internal DeviceSubscription(
        DeviceId deviceId,
        IReadOnlySet<string> pointKeys,
        int capacity,
        DeviceStateStore store)
    {
        DeviceId = deviceId;
        PointKeys = pointKeys;
        _store = store;
        _channel = Channel.CreateBounded<DeviceChange>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
    }

    public DeviceId DeviceId { get; }

    public IReadOnlySet<string> PointKeys { get; }

    /// <summary>订阅者读取端。</summary>
    public ChannelReader<DeviceChange> Reader => _channel.Reader;

    /// <summary>该订阅者累计被丢弃的通知数。</summary>
    public long DroppedCount => Volatile.Read(ref _droppedCount);

    internal long RecordDrop() => Interlocked.Increment(ref _droppedCount);

    internal void TryWrite(DeviceChange change) => _channel.Writer.TryWrite(change);

    /// <inheritdoc />
    public void Dispose()
    {
        _channel.Writer.TryComplete();
        _store.Remove(this);
    }
}


