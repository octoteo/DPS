using System.Collections.Concurrent;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Runtime.Realtime;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace Domec.DPS.Runtime.Tests;

public sealed class OutboxThroughputProfilingTests
{
    private readonly ITestOutputHelper _output;

    public OutboxThroughputProfilingTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task BatchDeliveryLatencyWithBatchSize128MeasuresP50P95P99()
    {
        var (dispatcher, outbox, publisher, healthState, timeProvider, versionClock) = CreateDispatcher();
        await dispatcher.StartAsync(CancellationToken.None);
        try
        {
            const int eventCount = 1_000;
            var writeTimes = new ConcurrentDictionary<Guid, DateTimeOffset>();

            for (var i = 0; i < eventCount; i++)
            {
                var now = timeProvider.GetUtcNow();
                var command = CreateCommand(i, now);
                var (snapshotVersion, streamSequence) = versionClock.Advance();
                var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
                outbox.Add(command, cursor);
                writeTimes[command.Id] = now;
            }

            await WaitForDeliveryAsync(publisher, eventCount, TimeSpan.FromSeconds(30));

            var latencies = ComputeLatenciesMs(writeTimes, publisher.DeliveryTimes);
            var p50 = Percentile(latencies, 0.50);
            var p95 = Percentile(latencies, 0.95);
            var p99 = Percentile(latencies, 0.99);

            _output.WriteLine("=== SubTask 6.1: Outbox 投递延迟基准 ===");
            _output.WriteLine("配置: OutboxBatchSize=128, PollInterval=50ms, StaleAfter=15s");
            _output.WriteLine($"事件数: {eventCount}");
            _output.WriteLine($"投递数: {publisher.PublishedCount}");
            _output.WriteLine($"P50: {p50:F3} ms");
            _output.WriteLine($"P95: {p95:F3} ms");
            _output.WriteLine($"P99: {p99:F3} ms");
            _output.WriteLine($"Min: {latencies[0]:F3} ms");
            _output.WriteLine($"Max: {latencies[^1]:F3} ms");
            _output.WriteLine($"理论批次数: {Math.Ceiling(eventCount / 128.0):F0}");
            _output.WriteLine($"Health Ready: {healthState.GetStatus().Ready}");

            Assert.Equal(eventCount, publisher.PublishedCount);
            Assert.True(healthState.GetStatus().Ready);
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task RateLatencyDepthCurveAcrossSustainedRates()
    {
        var rates = new[] { 10, 50, 100, 200 };
        var results = new List<RateProfileResult>();

        foreach (var rate in rates)
        {
            var result = await ProfileSustainedRateAsync(rate);
            results.Add(result);
        }

        _output.WriteLine("=== SubTask 6.2: 速率-延迟-深度曲线 ===");
        _output.WriteLine("配置: OutboxBatchSize=128, PollInterval=50ms, StaleAfter=15s");
        _output.WriteLine($"饱和理论上限: {128.0 / 0.050:F0} events/s (batch=128, 连续处理无 pollInterval 等待)");
        _output.WriteLine($"非饱和批频率: {1.0 / 0.050:F0} batches/s = 20 batches/s (pending<128 时每 50ms poll 一次)");
        _output.WriteLine(string.Empty);
        _output.WriteLine("Rate(e/s) | Delivered | P50(ms) | P95(ms) | P99(ms) | AvgDepth | MaxDepth");
        _output.WriteLine(new string('-', 74));
        foreach (var r in results)
        {
            _output.WriteLine(
                $"{r.Rate,8} | {r.Delivered,9} | {r.P50Ms,7:F2} | {r.P95Ms,7:F2} | {r.P99Ms,7:F2} | {r.AvgDepth,8:F1} | {r.MaxDepth,8}");
        }
    }

    private static async Task<RateProfileResult> ProfileSustainedRateAsync(int ratePerSecond)
    {
        var (dispatcher, outbox, publisher, healthState, timeProvider, versionClock) = CreateDispatcher();
        await dispatcher.StartAsync(CancellationToken.None);
        try
        {
            var duration = TimeSpan.FromSeconds(2);
            var interval = TimeSpan.FromSeconds(1.0 / ratePerSecond);
            var totalEvents = (int)(ratePerSecond * duration.TotalSeconds);
            var writeTimes = new ConcurrentDictionary<Guid, DateTimeOffset>();
            var depthSamples = new List<int>();
            var sequence = 0;

            var writeTask = Task.Run(async () =>
            {
                for (var i = 0; i < totalEvents; i++)
                {
                    var now = timeProvider.GetUtcNow();
                    var command = CreateCommand(sequence++, now);
                    var (snapshotVersion, streamSeq) = versionClock.Advance();
                    var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSeq);
                    outbox.Add(command, cursor);
                    writeTimes[command.Id] = now;
                    await Task.Delay(interval);
                }
            });

            var samplingTask = Task.Run(async () =>
            {
                while (!writeTask.IsCompleted)
                {
                    depthSamples.Add(outbox.PendingCount);
                    await Task.Delay(10);
                }
            });

            await writeTask;
            await samplingTask;

            await WaitForDeliveryAsync(publisher, totalEvents, TimeSpan.FromSeconds(30));

            var latencies = ComputeLatenciesMs(writeTimes, publisher.DeliveryTimes);
            return new RateProfileResult(
                ratePerSecond,
                publisher.PublishedCount,
                Percentile(latencies, 0.50),
                Percentile(latencies, 0.95),
                Percentile(latencies, 0.99),
                depthSamples.Count > 0 ? depthSamples.Average() : 0,
                depthSamples.Count > 0 ? depthSamples.Max() : 0);
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    private static (RealtimeOutboxDispatcher dispatcher, InMemoryRealtimeOutboxStore outbox,
        RecordingRealtimePublisher publisher, RealtimeDeliveryHealthState healthState,
        TimeProvider timeProvider, RuntimeVersionClock versionClock) CreateDispatcher()
    {
        var options = Options.Create(new RuntimeOptions
        {
            OutboxBatchSize = 128,
            OutboxPollIntervalMilliseconds = 50,
            OutboxHealthStaleAfterMilliseconds = 15_000,
        });
        var timeProvider = TimeProvider.System;
        var versionClock = new RuntimeVersionClock();
        var healthState = new RealtimeDeliveryHealthState(timeProvider, options);
        var appLifetime = new TestHostApplicationLifetime();
        var logger = NullLogger<RealtimeOutboxDispatcher>.Instance;
        var outbox = new InMemoryRealtimeOutboxStore();
        var publisher = new RecordingRealtimePublisher(timeProvider);
        var dispatcher = new RealtimeOutboxDispatcher(
            outbox, publisher, versionClock, timeProvider, options, healthState, appLifetime, logger);
        return (dispatcher, outbox, publisher, healthState, timeProvider, versionClock);
    }

    private static ProductionCommand CreateCommand(int index, DateTimeOffset now)
    {
        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            "System.Ping",
            $"{{\"index\":{index}}}",
            $"HASH-{index}",
            "profiling-test-user",
            Guid.NewGuid().ToString("N"),
            null,
            null,
            now);
        command.TransitionTo(ProductionCommandStatus.Validating, now);
        command.TransitionTo(ProductionCommandStatus.Accepted, now);
        return command;
    }

    private static async Task WaitForDeliveryAsync(
        RecordingRealtimePublisher publisher,
        int expectedCount,
        TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        while (publisher.PublishedCount < expectedCount)
        {
            await Task.Delay(10, cts.Token);
        }
    }

    private static double[] ComputeLatenciesMs(
        ConcurrentDictionary<Guid, DateTimeOffset> writeTimes,
        IReadOnlyDictionary<Guid, DateTimeOffset> deliveryTimes)
    {
        var latencies = new List<double>(deliveryTimes.Count);
        foreach (var (commandId, deliveryTime) in deliveryTimes)
        {
            if (writeTimes.TryGetValue(commandId, out var writeTime))
            {
                latencies.Add((deliveryTime - writeTime).TotalMilliseconds);
            }
        }
        latencies.Sort();
        return latencies.ToArray();
    }

    private static double Percentile(double[] sortedAsc, double percentile)
    {
        if (sortedAsc.Length == 0)
        {
            return 0;
        }
        var index = (int)Math.Ceiling(percentile * sortedAsc.Length) - 1;
        return sortedAsc[Math.Max(0, Math.Min(index, sortedAsc.Length - 1))];
    }

    private sealed record RateProfileResult(
        int Rate,
        int Delivered,
        double P50Ms,
        double P95Ms,
        double P99Ms,
        double AvgDepth,
        int MaxDepth);

    private sealed class RecordingRealtimePublisher(TimeProvider timeProvider) : IRealtimeEventPublisher
    {
        private readonly ConcurrentDictionary<Guid, DateTimeOffset> _deliveryTimes = new();
        private int _publishedCount;

        public IReadOnlyDictionary<Guid, DateTimeOffset> DeliveryTimes => _deliveryTimes;

        public int PublishedCount => Volatile.Read(ref _publishedCount);

        public ValueTask PublishCommandChangedAsync(
            CommandStateNotification notification,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _deliveryTimes[notification.CommandId] = timeProvider.GetUtcNow();
            Interlocked.Increment(ref _publishedCount);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TestHostApplicationLifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource _stoppingCts = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => _stoppingCts.Token;

        public CancellationToken ApplicationStopped => _stoppingCts.Token;

        public void StopApplication() => _stoppingCts.Cancel();

        public void Dispose() => _stoppingCts.Dispose();
    }
}
