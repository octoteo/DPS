using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Runtime.Runtime;

/// <summary>
/// 单个物理连接会话内的 Observation Hub。相同物理绑定集合只建立一个协议观察流，
/// 再按 Logical Device 的 PointKey 映射扇出。受控轮询协议通过连接级 Scheduler 执行。
/// </summary>
internal sealed class ConnectionObservationHub : IAsyncDisposable
{
    private readonly IProtocolConnection _connection;
    private readonly long _epoch;
    private readonly ConnectionOperationScheduler _scheduler;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _lifetime;
    private readonly object _gate = new();
    private readonly Dictionary<string, SharedObservation> _observations = new(StringComparer.Ordinal);
    private bool _disposed;

    public ConnectionObservationHub(
        IProtocolConnection connection,
        long epoch,
        ConnectionOperationScheduler scheduler,
        TimeProvider timeProvider,
        CancellationToken sessionToken)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _epoch = epoch;
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
    }

    public int SubscriptionCount
    {
        get
        {
            lock (_gate)
            {
                return _observations.Values.Sum(observation => observation.SubscriptionCount);
            }
        }
    }

    public async IAsyncEnumerable<ProtocolNotification> ObserveAsync(
        DeviceId logicalDevice,
        IReadOnlyCollection<CompiledPointBinding> bindings,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        if (bindings.Count == 0)
        {
            yield break;
        }

        SharedObservation shared;
        ObservationSubscription subscription;
        var key = BuildObservationSetKey(bindings);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_observations.TryGetValue(key, out shared!))
            {
                shared = new SharedObservation(
                    logicalDevice,
                    bindings,
                    _connection,
                    _epoch,
                    _scheduler,
                    _timeProvider,
                    _lifetime.Token);
                _observations.Add(key, shared);
            }

            subscription = shared.Subscribe(bindings);
        }

        using var registration = cancellationToken.Register(subscription.Cancel);
        try
        {
            await foreach (var notification in subscription.Reader.ReadAllAsync(cancellationToken))
            {
                yield return notification;
            }
        }
        finally
        {
            shared.Unsubscribe(subscription.Id);
        }
    }

    public async ValueTask DisposeAsync()
    {
        SharedObservation[] observations;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _lifetime.Cancel();
            observations = [.. _observations.Values];
            _observations.Clear();
        }

        foreach (var observation in observations)
        {
            await observation.DisposeAsync().ConfigureAwait(false);
        }

        _lifetime.Dispose();
    }

    private static string BuildObservationSetKey(IReadOnlyCollection<CompiledPointBinding> bindings) =>
        string.Join('\u001f', bindings.Select(BuildPhysicalBindingKey).OrderBy(value => value, StringComparer.Ordinal));

    private static string BuildPhysicalBindingKey(CompiledPointBinding binding)
    {
        var entry = binding.Entry;
        return string.Concat(
            Encode(entry.Kind),
            Encode(entry.NodeId),
            Encode(entry.Area?.ToString()),
            Encode(entry.Address?.ToString(CultureInfo.InvariantCulture)),
            Encode(entry.DataType),
            Encode(entry.WordOrder),
            Encode(entry.Source),
            Encode(binding.Definition.Type.AssemblyQualifiedName));
    }

    private static string Encode(string? value) => value is null ? "-1:" : $"{value.Length}:{value}";

    private sealed class SharedObservation : IAsyncDisposable
    {
        private readonly DeviceId _schedulerDevice;
        private readonly IReadOnlyList<CompiledPointBinding> _bindings;
        private readonly Dictionary<string, string> _sourcePointToPhysicalKey;
        private readonly IProtocolConnection _connection;
        private readonly long _epoch;
        private readonly ConnectionOperationScheduler _scheduler;
        private readonly TimeProvider _timeProvider;
        private readonly CancellationTokenSource _lifetime;
        private readonly Dictionary<long, ObservationSubscription> _subscriptions = [];
        private readonly object _gate = new();
        private Task? _pump;
        private long _subscriptionSequence;
        private bool _completed;
        private Exception? _completionFailure;

        public SharedObservation(
            DeviceId schedulerDevice,
            IReadOnlyCollection<CompiledPointBinding> bindings,
            IProtocolConnection connection,
            long epoch,
            ConnectionOperationScheduler scheduler,
            TimeProvider timeProvider,
            CancellationToken sessionToken)
        {
            _schedulerDevice = schedulerDevice;
            _bindings = [.. bindings.OrderBy(BuildPhysicalBindingKey, StringComparer.Ordinal)];
            _sourcePointToPhysicalKey = BuildPointMap(_bindings);
            _connection = connection;
            _epoch = epoch;
            _scheduler = scheduler;
            _timeProvider = timeProvider;
            _lifetime = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
        }

        public int SubscriptionCount
        {
            get
            {
                lock (_gate)
                {
                    return _subscriptions.Count;
                }
            }
        }

        public ObservationSubscription Subscribe(IReadOnlyCollection<CompiledPointBinding> bindings)
        {
            var targetPoints = BuildTargetMap(bindings);
            var id = Interlocked.Increment(ref _subscriptionSequence);
            var subscription = new ObservationSubscription(id, targetPoints, Math.Max(16, bindings.Count * 2));
            lock (_gate)
            {
                _subscriptions.Add(id, subscription);
                if (_completed)
                {
                    subscription.Complete(_completionFailure);
                }
                else
                {
                    _pump ??= Task.Run(PumpAsync, CancellationToken.None);
                }
            }

            return subscription;
        }

        public void Unsubscribe(long id)
        {
            ObservationSubscription? subscription;
            lock (_gate)
            {
                _subscriptions.Remove(id, out subscription);
            }

            subscription?.Complete();
        }

        public async ValueTask DisposeAsync()
        {
            Task? pump;
            lock (_gate)
            {
                _lifetime.Cancel();
                pump = _pump;
            }

            if (pump is not null)
            {
                try
                {
                    await pump.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
                {
                    // 会话关闭。
                }
            }

            _lifetime.Dispose();
        }

        private async Task PumpAsync()
        {
            Exception? failure = null;
            try
            {
                if (_connection is IRuntimePolledObservationConnection polling)
                {
                    await PumpPollingAsync(polling.ObservationPollInterval, _lifetime.Token).ConfigureAwait(false);
                }
                else
                {
                    await foreach (var notification in _connection.StartObservationAsync(_bindings, _lifetime.Token))
                    {
                        Publish(notification);
                    }
                }
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
                // 会话关闭。
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                CompleteAll(failure);
            }
        }

        private async Task PumpPollingAsync(TimeSpan pollInterval, CancellationToken cancellationToken)
        {
            var interval = pollInterval > TimeSpan.Zero ? pollInterval : TimeSpan.FromSeconds(1);
            while (!cancellationToken.IsCancellationRequested)
            {
                var cycleStartedAt = _timeProvider.GetUtcNow();
                var opTimeout = TimeSpan.FromMilliseconds(Math.Max(interval.TotalMilliseconds, 3000));
                foreach (var binding in _bindings)
                {
                    using var operationTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    operationTimeout.CancelAfter(opTimeout);
                    try
                    {
                        var result = await _scheduler.ScheduleAsync(
                            _schedulerDevice,
                            DeviceIoRequestClass.Observation,
                            (connection, token) => connection.ReadPointAsync(binding, token),
                            operationTimeout.Token).ConfigureAwait(false);
                        var receivedAt = _timeProvider.GetUtcNow();
                        Publish(new ProtocolNotification(
                            binding.PointKey,
                            result.Value,
                            result.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                                ? result.Quality
                                : DeviceQuality.Bad,
                            _epoch,
                            result.SourceTimestamp,
                            receivedAt,
                            result.ProtocolStatus ?? result.TransportStatus.ToString()));
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        var receivedAt = _timeProvider.GetUtcNow();
                        Publish(new ProtocolNotification(
                            binding.PointKey,
                            null,
                            DeviceQuality.Bad,
                            _epoch,
                            null,
                            receivedAt,
                            "ObservationTimedOut"));
                    }
                }

                var remaining = interval - (_timeProvider.GetUtcNow() - cycleStartedAt);
                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining, _timeProvider, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private void Publish(ProtocolNotification source)
        {
            if (!_sourcePointToPhysicalKey.TryGetValue(source.PointKey, out var physicalKey))
            {
                return;
            }

            ObservationSubscription[] subscribers;
            lock (_gate)
            {
                subscribers = [.. _subscriptions.Values];
            }

            foreach (var subscriber in subscribers)
            {
                if (subscriber.TargetPoints.TryGetValue(physicalKey, out var targetPoint))
                {
                    subscriber.TryWrite(source with
                    {
                        PointKey = targetPoint,
                        ConnectionEpoch = _epoch,
                    });
                }
            }
        }

        private void CompleteAll(Exception? failure)
        {
            ObservationSubscription[] subscribers;
            lock (_gate)
            {
                _completed = true;
                _completionFailure = failure;
                subscribers = [.. _subscriptions.Values];
                _subscriptions.Clear();
            }

            foreach (var subscriber in subscribers)
            {
                subscriber.Complete(failure);
            }
        }

        private static Dictionary<string, string> BuildPointMap(
            IReadOnlyCollection<CompiledPointBinding> bindings)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var binding in bindings)
            {
                result.Add(binding.PointKey, BuildPhysicalBindingKey(binding));
            }

            return result;
        }

        private static Dictionary<string, string> BuildTargetMap(
            IReadOnlyCollection<CompiledPointBinding> bindings)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var binding in bindings)
            {
                if (!result.TryAdd(BuildPhysicalBindingKey(binding), binding.PointKey))
                {
                    throw new DeviceIoException(
                        DeviceIoFaultKind.ConfigurationError,
                        $"观察绑定 {binding.PointKey} 与同一物理地址重复，无法确定扇出目标");
                }
            }

            return result;
        }
    }

    private sealed class ObservationSubscription
    {
        private readonly Channel<ProtocolNotification> _channel;

        public ObservationSubscription(long id, IReadOnlyDictionary<string, string> targetPoints, int capacity)
        {
            Id = id;
            TargetPoints = targetPoints;
            _channel = Channel.CreateBounded<ProtocolNotification>(new BoundedChannelOptions(capacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest,
            });
        }

        public long Id { get; }

        public IReadOnlyDictionary<string, string> TargetPoints { get; }

        public ChannelReader<ProtocolNotification> Reader => _channel.Reader;

        public bool TryWrite(ProtocolNotification notification) => _channel.Writer.TryWrite(notification);

        public void Cancel() => _channel.Writer.TryComplete(new OperationCanceledException());

        public void Complete(Exception? failure = null) => _channel.Writer.TryComplete(failure);
    }
}
