using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Runtime.Devices.InteractionLogs;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

public sealed class TelemetryDeviceIoDecoratorTests
{
    [Fact]
    public async Task ReadAsync_OnlyRecordsScopedReadsAndRetainsEachPointSnapshot()
    {
        var registry = new TraceRegistry();
        var logger = new DeviceInteractionLogger(registry);
        var io = new TelemetryDeviceIoDecorator(new FakeDeviceIo(), logger, registry);
        var device = new DeviceId("CONVEYOR-01");
        var barcode = new DevicePoint<string>(new DevicePointKey("Conveyor.V1", "Station3012.Barcode"), DeviceAccess.Read);
        var flag = new DevicePoint<bool>(new DevicePointKey("Conveyor.V1", "Station3012.ScaleDone"), DeviceAccess.Read);
        var options = new DeviceIoOptions { ReadMode = ReadMode.RequireFresh };

        await io.ReadAsync(device, barcode, options);
        Assert.False(logger.Reader.TryRead(out _));

        var traceId = registry.CreateTraceId("3012");
        await io.ReadAsync(device, flag, options);
        Assert.False(logger.Reader.TryRead(out _));
        var result = await io.ReadAsync(device, barcode, options with { InteractionTraceId = traceId });
        await io.ReadAsync(device, flag, options with { InteractionTraceId = traceId });

        registry.Close("3012", traceId);
        await io.ReadAsync(device, barcode, options with { InteractionTraceId = traceId });

        var entries = logger.GetRecentInMemory();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, item => Assert.Equal(traceId, item.CorrelationId));
        using var flagData = System.Text.Json.JsonDocument.Parse(entries[0].RawData!);
        Assert.Equal("Station3012.ScaleDone", flagData.RootElement.GetProperty("pointKey").GetString());
        Assert.False(flagData.RootElement.GetProperty("value").GetBoolean());
        using var barcodeData = System.Text.Json.JsonDocument.Parse(entries[1].RawData!);
        Assert.Equal(FakeDeviceIo.PaddedBarcode, result.Value);
        Assert.Equal(result.Value, barcodeData.RootElement.GetProperty("value").GetString());
        Assert.Equal("BOX-3012", entries[1].Barcode);
        Assert.Equal("Good", barcodeData.RootElement.GetProperty("quality").GetString());
        Assert.Equal("Fresh", barcodeData.RootElement.GetProperty("freshness").GetString());
        Assert.Equal(result.SourceTimestamp, barcodeData.RootElement.GetProperty("sourceTimestampUtc").GetDateTimeOffset());
        Assert.Equal(result.ReceivedAt, barcodeData.RootElement.GetProperty("receivedAtUtc").GetDateTimeOffset());
        Assert.Equal("GoodClamped", barcodeData.RootElement.GetProperty("protocolStatus").GetString());
    }

    [Fact]
    public async Task WriteAsync_WithHeartbeat_ShouldFilterOutAndNotEmit()
    {
        // Arrange
        var fakeIo = new FakeDeviceIo();
        var fakeLogger = new FakeInteractionLogger();
        var decorator = new TelemetryDeviceIoDecorator(fakeIo, fakeLogger);

        var point = new DevicePoint<short>(new DevicePointKey("Robot.V1", "Watchdog.Heartbeat"), DeviceAccess.WriteOnly);

        // Act
        var result = await decorator.WriteAsync(
            new DeviceId("ROBOT-01"),
            point,
            (short)1,
            new DeviceIoContext { CorrelationId = "TEST-CORR" },
            CancellationToken.None);

        // Assert
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
        Assert.Empty(fakeLogger.LoggedEntries); // 心跳被过滤，不产生遥测
    }

    [Fact]
    public async Task WriteAsync_WithRobotCommand_ShouldEmitRobotCommandLog()
    {
        // Arrange
        var fakeIo = new FakeDeviceIo();
        var fakeLogger = new FakeInteractionLogger();
        var decorator = new TelemetryDeviceIoDecorator(fakeIo, fakeLogger);

        var point = new DevicePoint<float>(new DevicePointKey("Robot.V1", "Task.B.PickCoordX"), DeviceAccess.WriteOnly);

        // Act
        var result = await decorator.WriteAsync(
            new DeviceId("ROBOT-02"),
            point,
            1250.5f,
            new DeviceIoContext { CorrelationId = "BOX-8899" },
            CancellationToken.None);

        // Assert
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
        Assert.Single(fakeLogger.LoggedEntries);

        var entry = fakeLogger.LoggedEntries[0];
        Assert.Equal("ROBOT-02", entry.DeviceId);
        Assert.Equal(DeviceInteractionType.RobotCommand, entry.InteractionType);
        Assert.Equal(InteractionDirection.Outbound, entry.Direction);
        Assert.Equal(InteractionStatus.Success, entry.Status);
        Assert.Equal("BOX-8899", entry.CorrelationId);
        Assert.Equal("ZoneB", entry.StationId);
    }

    [Fact]
    public async Task InvokeAsync_WithCameraTrigger_ShouldEmitTriggerReadLog()
    {
        // Arrange
        var fakeIo = new FakeDeviceIo();
        var fakeLogger = new FakeInteractionLogger();
        var decorator = new TelemetryDeviceIoDecorator(fakeIo, fakeLogger);

        var op = new DeviceOperation<string, string>("Camera.V1", "TriggerRead");

        // Act
        var result = await decorator.InvokeAsync(
            new DeviceId("CAM-01"),
            op,
            "SOFT_TRIGGER",
            new DeviceIoContext { CorrelationId = "BARCODE-001" },
            CancellationToken.None);

        // Assert
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
        Assert.Single(fakeLogger.LoggedEntries);

        var entry = fakeLogger.LoggedEntries[0];
        Assert.Equal("CAM-01", entry.DeviceId);
        Assert.Equal(DeviceInteractionType.TriggerRead, entry.InteractionType);
        Assert.Equal(InteractionDirection.Outbound, entry.Direction);
        Assert.Equal(InteractionStatus.Success, entry.Status);
        Assert.Equal("BARCODE-001", entry.CorrelationId);
    }

    [Fact]
    public async Task WriteAsync_WhenUnderlyingThrows_ShouldEmitFailedLogAndRethrow()
    {
        // Arrange
        var fakeIo = new FakeDeviceIo { ThrowOnWrite = true };
        var fakeLogger = new FakeInteractionLogger();
        var decorator = new TelemetryDeviceIoDecorator(fakeIo, fakeLogger);

        var point = new DevicePoint<bool>(new DevicePointKey("Conveyor.V1", "Conveyor.Divert.Arm1"), DeviceAccess.WriteOnly);

        // Act & Assert: 异常透明传播
        var ex = await Assert.ThrowsAsync<IOException>(async () =>
        {
            await decorator.WriteAsync(
                new DeviceId("CONVEYOR-01"),
                point,
                true,
                new DeviceIoContext { CorrelationId = "BOX-ERROR" },
                CancellationToken.None);
        });

        Assert.Equal("PLC 硬件连接超时", ex.Message);
        Assert.Single(fakeLogger.LoggedEntries);

        var entry = fakeLogger.LoggedEntries[0];
        Assert.Equal("CONVEYOR-01", entry.DeviceId);
        Assert.Equal(DeviceInteractionType.ConveyorDivert, entry.InteractionType);
        Assert.Equal(InteractionDirection.Outbound, entry.Direction);
        Assert.Equal(InteractionStatus.Failed, entry.Status);
        Assert.Contains("写入点位失败", entry.Detail);
    }

    [Fact]
    public void AddDeviceIoTelemetryDecorator_ShouldWrapRegisteredService()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo, FakeDeviceIo>();
        services.AddSingleton<IDeviceInteractionLogger, FakeInteractionLogger>();
        services.AddSingleton<TraceRegistry>();

        // Act
        services.AddDeviceIoTelemetryDecorator();
        var provider = services.BuildServiceProvider();
        var resolvedIo = provider.GetRequiredService<IDeviceIo>();

        // Assert
        Assert.IsType<TelemetryDeviceIoDecorator>(resolvedIo);
    }

    private sealed class FakeInteractionLogger : IDeviceInteractionLogger
    {
        public List<LoggedRecord> LoggedEntries { get; } = [];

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
            LoggedEntries.Add(new LoggedRecord(deviceId, interactionType, direction, status, durationMs, stationId, correlationId, payloadSummary, detail));
        }

        public void Log(DeviceInteractionEntry entry) => throw new NotImplementedException();
        public IReadOnlyList<DeviceInteractionEntry> GetRecentInMemory(int count = 50) => Array.Empty<DeviceInteractionEntry>();
        public System.Threading.Channels.ChannelReader<DeviceInteractionEntry> Reader => throw new NotImplementedException();
        public long SuppressedCount => 0;

        public sealed record LoggedRecord(
            string DeviceId,
            DeviceInteractionType InteractionType,
            InteractionDirection Direction,
            InteractionStatus Status,
            int DurationMs,
            string? StationId,
            string? CorrelationId,
            string? PayloadSummary,
            string? Detail);
    }

    private sealed class FakeDeviceIo : IDeviceIo
    {
        public const string PaddedBarcode = "BOX-3012    ";

        public bool ThrowOnWrite { get; set; }

        public DeviceValue<T> Read<T>(DeviceId device, DevicePoint<T> point, DeviceIoOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public ValueTask<DeviceValue<T>> ReadAsync<T>(DeviceId device, DevicePoint<T> point, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public ValueTask<DeviceValue<T>> ReadAsync<T>(DeviceId device, DevicePoint<T> point, DeviceIoOptions options, CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(new DeviceValue<T>(
                PaddedBarcode is T value ? value : default,
                DeviceQuality.Good,
                DeviceFreshness.Fresh,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                1,
                1,
                "GoodClamped"));
        }

        public DeviceWriteResult Write<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, DeviceIoOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public ValueTask<DeviceWriteResult> WriteAsync<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, CancellationToken cancellationToken = default)
            => WriteAsync(device, point, value, context, DeviceIoOptions.Default, cancellationToken);

        public ValueTask<DeviceWriteResult> WriteAsync<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, DeviceIoOptions options, CancellationToken cancellationToken = default)
        {
            if (ThrowOnWrite)
            {
                throw new IOException("PLC 硬件连接超时");
            }

            return ValueTask.FromResult(new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "OK", DateTimeOffset.UtcNow));
        }

        public DeviceInvokeResult<TResponse> Invoke<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, DeviceIoOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, CancellationToken cancellationToken = default)
            => InvokeAsync(device, operation, request, context, DeviceIoOptions.Default, cancellationToken);

        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, DeviceIoOptions options, CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(new DeviceInvokeResult<TResponse>(
                DeviceTransportStatus.ProtocolSucceeded,
                default,
                "OK",
                DateTimeOffset.UtcNow));
        }

        public IDisposable Observe(DeviceId device, IReadOnlyCollection<DevicePointKey> points, Action<DeviceChange> callback, DeviceIoOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public IAsyncEnumerable<DeviceChange> ObserveAsync(DeviceId device, IReadOnlyCollection<DevicePointKey> points, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public IAsyncEnumerable<DeviceChange> ObserveAsync(DeviceId device, IReadOnlyCollection<DevicePointKey> points, DeviceIoOptions options, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }
}
