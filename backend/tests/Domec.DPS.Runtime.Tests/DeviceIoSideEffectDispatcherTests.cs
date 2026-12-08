using Domec.DPS.Runtime.Devices.InteractionLogs;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Devices.Camera;

namespace Domec.DPS.Runtime.Tests;

public sealed class DeviceIoSideEffectDispatcherTests
{
    [Theory]
    [InlineData(DeviceTransportStatus.Queued, null, SideEffectOutcome.NotDispatched)]
    [InlineData(DeviceTransportStatus.Sending, null, SideEffectOutcome.DispatchedButUnknown)]
    [InlineData(DeviceTransportStatus.TimedOut, null, SideEffectOutcome.DispatchedButUnknown)]
    [InlineData(DeviceTransportStatus.ConnectionLost, null, SideEffectOutcome.DispatchedButUnknown)]
    [InlineData(DeviceTransportStatus.Unknown, null, SideEffectOutcome.DispatchedButUnknown)]
    [InlineData(DeviceTransportStatus.ProtocolRejected, DeviceIoFaultKind.ProtocolError, SideEffectOutcome.ProtocolRejected)]
    [InlineData(DeviceTransportStatus.ProtocolRejected, DeviceIoFaultKind.RemoteRejected, SideEffectOutcome.RemoteRejected)]
    [InlineData(DeviceTransportStatus.ProtocolRejected, DeviceIoFaultKind.RemoteFailed, SideEffectOutcome.RemoteFailed)]
    public void TransportAndTypedFaultMapToExactSideEffectOutcome(
        DeviceTransportStatus transportStatus,
        DeviceIoFaultKind? faultKind,
        SideEffectOutcome expected)
    {
        Assert.Equal(
            expected,
            DeviceIoSideEffectDispatcher.MapTransportOutcome(transportStatus, faultKind));
    }

    [Fact]
    public void SuccessCannotEnterTheFailureMapper()
    {
        Assert.Throws<InvalidOperationException>(() =>
            DeviceIoSideEffectDispatcher.MapTransportOutcome(DeviceTransportStatus.ProtocolSucceeded));
    }

    [Fact]
    public async Task MalformedPayloadIsDeterministicallyNotDispatched()
    {
        var dispatcher = new DeviceIoSideEffectDispatcher(new StubDeviceIo());

        var result = await dispatcher.DispatchAsync(
            Dispatch("PlcHandshake.V1:Operation.WriteQrResult", "{"),
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("InvalidSideEffectPayload", result.ProtocolCode);
    }

    [Fact]
    public async Task PreQueueDeviceRejectionIsNotDispatched()
    {
        var io = new StubDeviceIo
        {
            InvokeHandler = () => throw new DeviceCommandNotDispatchedException(
                DeviceIoFaultKind.ConfigurationError,
                "device binding is missing"),
        };
        var dispatcher = new DeviceIoSideEffectDispatcher(io);

        var result = await dispatcher.DispatchAsync(
            Dispatch("CodeReader.V1:Operation.Trigger", "{}"),
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal(nameof(DeviceIoFaultKind.ConfigurationError), result.ProtocolCode);
    }

    [Fact]
    public async Task QueueCapacityFailureBeforeFirstIoIsNotDispatched()
    {
        var io = new StubDeviceIo
        {
            InvokeHandler = () => throw new DeviceQueueCapacityExceededException(
                new DeviceId("CAM-01"),
                8,
                "queue full"),
        };
        var dispatcher = new DeviceIoSideEffectDispatcher(io);

        var result = await dispatcher.DispatchAsync(
            Dispatch("CodeReader.V1:Operation.Trigger", "{}"),
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("DeviceQueueCapacityExceeded", result.ProtocolCode);
    }

    [Fact]
    public async Task PreQueueFailureAfterEarlierWriteRemainsDispatchedButUnknown()
    {
        var writes = 0;
        var io = new StubDeviceIo
        {
            WriteHandler = () => ++writes == 1
                ? new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "Good", DateTimeOffset.UtcNow)
                : throw new DeviceCommandNotDispatchedException(DeviceIoFaultKind.Disconnected, "runtime stopped"),
        };
        var dispatcher = new DeviceIoSideEffectDispatcher(io);

        var result = await dispatcher.DispatchAsync(
            Dispatch(
                "PlcHandshake.V1:Operation.WriteWeightResult",
                "{\"resultSeq\":1,\"decision\":\"OK\",\"reason\":\"\"}"),
            CancellationToken.None);

        Assert.Equal(2, writes);
        Assert.Equal(SideEffectOutcome.DispatchedButUnknown, result.Outcome);
        Assert.Equal(nameof(DeviceIoFaultKind.Disconnected), result.ProtocolCode);
    }

    [Fact]
    public async Task Cam01_WhenLocalSimulation_BypassesPhysicalDriver_AndReturnsSimulatedBarcode()
    {
        var stubDriver = new StubCameraDriver();
        var camEntry = new DeviceCatalogEntry(
            new DeviceId("CAM-01"),
            "CAM-01-Conn",
            null!,
            new ProtocolConnectionOptions(
                new DeviceId("CAM-01"),
                new ConnectionProfileDescriptor("ModbusTcp", "127.0.0.1", 502, new Dictionary<string, string?> { ["unitId"] = "1" }),
                new TimingProfile(null, null, null, 100, 1, 3)),
            DeviceCriticality.Normal,
            1);

        var catalog = DeviceCatalog.CreateForTesting(camEntry);
        var dispatcher = new DeviceIoSideEffectDispatcher(
            new StubDeviceIo(),
            cameraDriver: stubDriver,
            deviceCatalog: catalog);

        var result = await dispatcher.DispatchAsync(
            Dispatch("CodeReader.V1:Operation.Trigger", "{\"qrReqSeq\":1}"),
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.NotNull(result.ResponseJson);
        Assert.StartsWith("DPS", result.ResponseJson);
        Assert.Null(stubDriver.LastHost); // 验证根本没有调用物理驱动
    }

    [Theory]
    [InlineData("CAM-01", "{\"qrCycleId\":\"00000000-0000-0000-0000-000000000001\"}", "3011", "192.168.105.77", CameraExecutionStatus.Success)]
    [InlineData("CAM-02", "{\"routingCycleId\":\"00000000-0000-0000-0000-000000000002\"}", "3022", "192.168.105.78", CameraExecutionStatus.Success)]
    [InlineData("CAM-02", "{\"routingCycleId\":\"00000000-0000-0000-0000-000000000002\"}", "3022", "192.168.105.78", CameraExecutionStatus.OpticalNoRead)]
    public async Task PhysicalCamera_UsesSameDriverAndReturnsCurrentResult(
        string deviceId, string payload, string stationId, string host, CameraExecutionStatus status)
    {
        var stubDriver = new StubCameraDriver { Status = status };
        var registry = new TraceRegistry();
        using var request = System.Text.Json.JsonDocument.Parse(payload);
        var cycleId = request.RootElement.GetProperty(stationId == "3011" ? "qrCycleId" : "routingCycleId").GetGuid();
        var traceId = registry.CreateTraceId(stationId, cycleId);
        var log = new DeviceInteractionLogger(registry);
        var camEntry = new DeviceCatalogEntry(
            new DeviceId(deviceId),
            "camera-connection",
            null!,
            new ProtocolConnectionOptions(
                new DeviceId(deviceId),
                new ConnectionProfileDescriptor("ModbusTcp", host, 502, new Dictionary<string, string?> { ["unitId"] = "3" }),
                new TimingProfile(null, null, null, 100, 1, 3)),
            DeviceCriticality.Normal,
            1);

        var catalog = DeviceCatalog.CreateForTesting(camEntry);
        var dispatcher = new DeviceIoSideEffectDispatcher(
            new StubDeviceIo(),
            cameraDriver: stubDriver,
            interactionLogger: log,
            activeCatalog: () => catalog);

        var result = await dispatcher.DispatchAsync(
            Dispatch("CodeReader.V1:Operation.Trigger", payload) with { DeviceId = deviceId },
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.Equal(status.ToString(), result.ProtocolCode);
        Assert.Equal(status == CameraExecutionStatus.Success ? "TEST-PHYSICAL-BARCODE" : "NoRead", result.ResponseJson);
        Assert.Equal(host, stubDriver.LastHost);
        Assert.Equal(3, stubDriver.LastUnitId);
        Assert.True(log.Reader.TryRead(out var entry));
        Assert.Equal(stationId, entry.StationId);
        Assert.Equal(traceId, entry.CorrelationId);
    }

    private sealed class StubCameraDriver : ICameraDriver
    {
        public string DriverProtocol => "ModbusTcp";
        public string? LastHost { get; private set; }
        public int LastUnitId { get; private set; }
        public CameraExecutionStatus Status { get; init; } = CameraExecutionStatus.Success;

        public ValueTask<CameraExecutionResult> TriggerAndReadAsync(
            DeviceId deviceId,
            string host,
            int unitId,
            CancellationToken cancellationToken)
        {
            LastHost = host;
            LastUnitId = unitId;
            return ValueTask.FromResult(new CameraExecutionResult(
                Status,
                Status == CameraExecutionStatus.Success ? "TEST-PHYSICAL-BARCODE" : "NoRead",
                15,
                "OK"));
        }
    }

    private static DeviceSideEffectDispatch Dispatch(string operationKey, string payloadJson) => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        Guid.NewGuid(),
        "CAM-01",
        operationKey,
        payloadJson,
        Guid.NewGuid().ToString("N"),
        1,
        "test-epoch",
        DateTimeOffset.UtcNow);

    private sealed class StubDeviceIo : IDeviceIo
    {
        public Func<DeviceWriteResult> WriteHandler { get; init; } = () =>
            throw new InvalidOperationException("Unexpected write.");

        public Func<object> InvokeHandler { get; init; } = () =>
            throw new InvalidOperationException("Unexpected invoke.");

        public DeviceValue<T> Read<T>(DeviceId device, DevicePoint<T> point, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<DeviceValue<T>> ReadAsync<T>(DeviceId device, DevicePoint<T> point, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<DeviceValue<T>>(new NotSupportedException());

        public ValueTask<DeviceValue<T>> ReadAsync<T>(DeviceId device, DevicePoint<T> point, DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<DeviceValue<T>>(new NotSupportedException());

        public DeviceWriteResult Write<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) =>
            WriteHandler();

        public ValueTask<DeviceWriteResult> WriteAsync<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, CancellationToken cancellationToken = default) =>
            InvokeWrite();

        public ValueTask<DeviceWriteResult> WriteAsync<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            InvokeWrite();

        public IDisposable Observe(DeviceId device, IReadOnlyCollection<DevicePointKey> points, Action<DeviceChange> callback, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<DeviceChange> ObserveAsync(DeviceId device, IReadOnlyCollection<DevicePointKey> points, CancellationToken cancellationToken = default) =>
            EmptyChanges();

        public IAsyncEnumerable<DeviceChange> ObserveAsync(DeviceId device, IReadOnlyCollection<DevicePointKey> points, DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            EmptyChanges();

        public DeviceInvokeResult<TResponse> Invoke<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) =>
            InvokeResult<TResponse>();

        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, CancellationToken cancellationToken = default) =>
            InvokeResultAsync<TResponse>();

        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            InvokeResultAsync<TResponse>();

        private ValueTask<DeviceWriteResult> InvokeWrite()
        {
            try
            {
                return ValueTask.FromResult(WriteHandler());
            }
            catch (Exception exception)
            {
                return ValueTask.FromException<DeviceWriteResult>(exception);
            }
        }

        private DeviceInvokeResult<TResponse> InvokeResult<TResponse>() =>
            (DeviceInvokeResult<TResponse>)InvokeHandler();

        private ValueTask<DeviceInvokeResult<TResponse>> InvokeResultAsync<TResponse>()
        {
            try
            {
                return ValueTask.FromResult(InvokeResult<TResponse>());
            }
            catch (Exception exception)
            {
                return ValueTask.FromException<DeviceInvokeResult<TResponse>>(exception);
            }
        }

        private static async IAsyncEnumerable<DeviceChange> EmptyChanges()
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
