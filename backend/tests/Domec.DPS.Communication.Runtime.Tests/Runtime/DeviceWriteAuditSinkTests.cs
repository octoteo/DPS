using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Auditing;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Auditing;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Communication.Runtime.Tests.Fakes;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging.Abstractions;
using DeviceRuntimeState = Domec.DPS.Communication.Runtime.Runtime.DeviceRuntimeState;

namespace Domec.DPS.Communication.Runtime.Tests.Runtime;

/// <summary>
/// 写操作审计埋点测试（文档 #47 / #30）：DeviceRuntime 在 Write/Invoke 完成后
/// 于队列消费任务上下文调用 IDeviceWriteAuditSink（非协议回调线程）。
/// </summary>
public sealed class DeviceWriteAuditSinkTests : IAsyncLifetime, IDisposable
{
    private readonly FakeProtocolDriver _driver = new();
    private readonly RecordingAuditSink _sink = new();
    private DeviceRuntime _runtime = null!;

    public async Task InitializeAsync()
    {
        var bindings = _driver.Compile(TestKit.RobotFakeBinding(), GantryRobotProfile.Descriptor)
            with { DeviceId = TestKit.RobotId };
        var connectionOptions = new ProtocolConnectionOptions(
            TestKit.RobotId,
            TestKit.ConnectionProfile(),
            new TimingProfile(null, null, null, 200, 1, 4));
        _runtime = new DeviceRuntime(
            bindings,
            _driver,
            connectionOptions,
            NullLogger.Instance,
            TimeProvider.System,
            new DeviceRuntimeOptions { QueueCapacity = 8, ReconnectMinMs = 1, ReconnectMaxMs = 4, SyncTimeoutMs = 2000 },
            _sink);
        _runtime.Enable();
        await _runtime.StartAsync();
        await TestKit.WaitForAsync(() => _runtime.State == DeviceRuntimeState.Ready);
    }

    public async Task DisposeAsync()
    {
        await _runtime.StopAsync();
    }

    public void Dispose() => _runtime.Dispose();

    [Fact]
    public async Task WriteRecordsAuditEntryWithOutcomeInConsumerContext()
    {
        var commandId = Guid.NewGuid();
        var work = new DeviceCommandWork(
            commandId,
            DeviceCommandKind.Write,
            DeviceIoPriority.P1Control,
            point: _runtime.Bindings.Points["Position.X"],
            operation: null,
            42.5,
            correlationId: "corr-audit-1",
            DateTimeOffset.UtcNow,
            user: "engineer-a");

        var outcome = await _runtime.ExecuteCommandAsync(work, TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, outcome.Status);
        var entry = await _sink.WaitForEntryAsync();
        Assert.Equal(TestKit.RobotId.Value, entry.DeviceId);
        Assert.Equal("Position.X", entry.LogicalKey);
        Assert.Equal("Write", entry.OperationKind);
        Assert.Equal("42.5", entry.ValueSummary);
        Assert.Equal("Fake", entry.Protocol);
        Assert.Equal("corr-audit-1", entry.CorrelationId);
        Assert.Equal(commandId.ToString("D"), entry.CommandId);
        Assert.Equal("engineer-a", entry.User);
        Assert.Equal("ProtocolSucceeded", entry.ResultTransportStatus);
        Assert.True(entry.DurationMs >= 0);
        Assert.True(entry.CompletedAtUtc >= entry.RequestedAtUtc);
    }

    [Fact]
    public async Task InvokeRecordsAuditEntry()
    {
        var work = new DeviceCommandWork(
            Guid.NewGuid(),
            DeviceCommandKind.Invoke,
            DeviceIoPriority.P1Control,
            point: null,
            operation: _runtime.Bindings.Operations["Command.Reset"],
            "reset-request",
            correlationId: null,
            DateTimeOffset.UtcNow,
            user: null);

        var outcome = await _runtime.ExecuteCommandAsync(work, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, outcome.Status);
        var entry = await _sink.WaitForEntryAsync();
        Assert.Equal(TestKit.RobotId.Value, entry.DeviceId);
        Assert.Equal("Command.Reset", entry.LogicalKey);
        Assert.Equal("Invoke", entry.OperationKind);
        Assert.Equal("reset-request", entry.ValueSummary);
        Assert.Null(entry.User);
    }

    private sealed class RecordingAuditSink : IDeviceWriteAuditSink
    {
        private readonly ConcurrentQueue<DeviceWriteAuditEntry> _entries = new();

        public ValueTask RecordAsync(DeviceWriteAuditEntry entry, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _entries.Enqueue(entry);
            return ValueTask.CompletedTask;
        }

        public async Task<DeviceWriteAuditEntry> WaitForEntryAsync()
        {
            await TestKit.WaitForAsync(() => !_entries.IsEmpty, context: "等待写审计条目");
            return _entries.First();
        }
    }
}
