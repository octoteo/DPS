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

public sealed class OutboxHealthGateTests
{
    private readonly ITestOutputHelper _output;

    public OutboxHealthGateTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task PublishFailureMarksDeliveryUnreadyAndRecoveryRestoresHealthy()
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
        var publisher = new ToggleableRealtimePublisher(initiallyFailing: true);

        var dispatcher = new RealtimeOutboxDispatcher(
            outbox, publisher, versionClock, timeProvider, options, healthState, appLifetime, logger);

        var now = timeProvider.GetUtcNow();
        var command = CreateCommand(0, now);
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        var cursor = new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
        outbox.Add(command, cursor);

        await dispatcher.StartAsync(CancellationToken.None);
        try
        {
            await WaitForHealthAsync(healthState, ready: false, "RealtimeDeliveryPublishFailed", TimeSpan.FromSeconds(5));
            _output.WriteLine($"失败后 Health: Ready={healthState.GetStatus().Ready}, Reason={healthState.GetStatus().DisabledReason}");
            _output.WriteLine($"Publisher 尝试次数: {publisher.Attempts}");

            // Hub Gate 依据: Ready=false 时 RealtimeDeliveryReadyHandler 不 Succeed，阻止新连接
            // Bootstrap/Snapshot 依据: Ready=false 时 ServiceReady 不投影为 true
            Assert.False(healthState.GetStatus().Ready);
            Assert.Equal("RealtimeDeliveryPublishFailed", healthState.GetStatus().DisabledReason);
            Assert.True(publisher.Attempts >= 1);

            publisher.EnableDelivery();

            await WaitForHealthAsync(healthState, ready: true, null, TimeSpan.FromSeconds(10));
            _output.WriteLine($"恢复后 Health: Ready={healthState.GetStatus().Ready}, Reason={healthState.GetStatus().DisabledReason}");

            Assert.True(healthState.GetStatus().Ready);
            Assert.Null(healthState.GetStatus().DisabledReason);
            Assert.True(publisher.Delivered.TryDequeue(out var notification));
            Assert.Equal(command.Id, notification.CommandId);
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public void StaleAfterTransitionBlocksHubGateAndBootstrapSnapshot()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 14, 0, 0, 0, TimeSpan.Zero));
        var state = new RealtimeDeliveryHealthState(
            clock,
            Options.Create(new RuntimeOptions
            {
                OutboxBatchSize = 128,
                OutboxPollIntervalMilliseconds = 50,
                OutboxHealthStaleAfterMilliseconds = 15_000,
            }));

        var initial = state.GetStatus();
        Assert.False(initial.Ready);
        Assert.Equal("RealtimeDeliveryNotInitialized", initial.DisabledReason);
        _output.WriteLine($"初始: Ready={initial.Ready}, Reason={initial.DisabledReason}");

        state.MarkSuccessfulCycle(batchSize: 10, batchSaturated: false);
        var healthy = state.GetStatus();
        Assert.True(healthy.Ready);
        Assert.Null(healthy.DisabledReason);
        _output.WriteLine($"成功周期后: Ready={healthy.Ready}, Reason={healthy.DisabledReason}");

        // 14s < 15s: 仍然 Healthy
        clock.Advance(TimeSpan.FromSeconds(14));
        var beforeStale = state.GetStatus();
        Assert.True(beforeStale.Ready);
        _output.WriteLine($"14s 后: Ready={beforeStale.Ready} (StaleAfter=15s 未到)");

        // 16s > 15s: Stale
        clock.Advance(TimeSpan.FromSeconds(2));
        var stale = state.GetStatus();
        Assert.False(stale.Ready);
        Assert.Equal("RealtimeDeliveryStale", stale.DisabledReason);
        _output.WriteLine($"16s 后: Ready={stale.Ready}, Reason={stale.DisabledReason}");

        // Hub Gate: Ready=false -> RealtimeDeliveryReadyHandler 不 Succeed -> 阻止新连接
        // Bootstrap/Snapshot: Ready=false -> ServiceReady 不投影为 true -> 不误报 Ready
        Assert.False(stale.Ready);

        // 恢复: 新的成功周期后回到 Healthy
        state.MarkSuccessfulCycle(batchSize: 1, batchSaturated: false);
        var recovered = state.GetStatus();
        Assert.True(recovered.Ready);
        Assert.Null(recovered.DisabledReason);
        _output.WriteLine($"恢复后: Ready={recovered.Ready}, Reason={recovered.DisabledReason}");
    }

    [Fact]
    public void ConsecutiveFailuresKeepDeliveryUnreadyUntilSuccess()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 14, 0, 0, 0, TimeSpan.Zero));
        var state = new RealtimeDeliveryHealthState(
            clock,
            Options.Create(new RuntimeOptions
            {
                OutboxBatchSize = 128,
                OutboxPollIntervalMilliseconds = 50,
                OutboxHealthStaleAfterMilliseconds = 15_000,
            }));

        // 先成功一次，使 health 进入 Healthy
        state.MarkSuccessfulCycle(batchSize: 5, batchSaturated: false);
        Assert.True(state.GetStatus().Ready);

        // 连续失败
        state.MarkFailedCycle("RealtimeDeliveryPublishFailed");
        var firstFailure = state.GetStatus();
        Assert.False(firstFailure.Ready);
        Assert.Equal(1, firstFailure.ConsecutiveFailures);
        Assert.Equal("RealtimeDeliveryPublishFailed", firstFailure.DisabledReason);

        state.MarkFailedCycle("RealtimeDeliveryReadFailed");
        var secondFailure = state.GetStatus();
        Assert.False(secondFailure.Ready);
        Assert.Equal(2, secondFailure.ConsecutiveFailures);
        Assert.Equal("RealtimeDeliveryReadFailed", secondFailure.DisabledReason);

        // 推进时间超过 StaleAfter，但 ConsecutiveFailures > 0 仍然优先于 Stale 判定
        clock.Advance(TimeSpan.FromSeconds(20));
        var staleDuringFailure = state.GetStatus();
        Assert.False(staleDuringFailure.Ready);
        Assert.Equal("RealtimeDeliveryReadFailed", staleDuringFailure.DisabledReason);
        _output.WriteLine($"失败期间推进 20s: Ready={staleDuringFailure.Ready}, Reason={staleDuringFailure.DisabledReason} (ConsecutiveFailures 优先于 Stale)");

        // 恢复
        state.MarkSuccessfulCycle(batchSize: 1, batchSaturated: false);
        Assert.True(state.GetStatus().Ready);
        Assert.Equal(0, state.GetStatus().ConsecutiveFailures);
    }

    private static ProductionCommand CreateCommand(int index, DateTimeOffset now)
    {
        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            "System.Ping",
            $"{{\"index\":{index}}}",
            $"HASH-{index}",
            "health-gate-test-user",
            Guid.NewGuid().ToString("N"),
            null,
            null,
            now);
        command.TransitionTo(ProductionCommandStatus.Validating, now);
        command.TransitionTo(ProductionCommandStatus.Accepted, now);
        return command;
    }

    private static async Task WaitForHealthAsync(
        RealtimeDeliveryHealthState healthState,
        bool ready,
        string? expectedDisabledReason,
        TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        while (true)
        {
            var status = healthState.GetStatus();
            if (status.Ready == ready && status.DisabledReason == expectedDisabledReason)
            {
                return;
            }
            await Task.Delay(10, cts.Token);
        }
    }

    private sealed class ToggleableRealtimePublisher(bool initiallyFailing) : IRealtimeEventPublisher
    {
        private volatile bool _failing = initiallyFailing;
        private int _attempts;

        public int Attempts => Volatile.Read(ref _attempts);

        public ConcurrentQueue<CommandStateNotification> Delivered { get; } = new();

        public void EnableDelivery() => _failing = false;

        public ValueTask PublishCommandChangedAsync(
            CommandStateNotification notification,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _attempts);
            if (_failing)
            {
                throw new InvalidOperationException("Injected delivery failure.");
            }
            Delivered.Enqueue(notification);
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

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow = _utcNow.Add(duration);
    }
}
