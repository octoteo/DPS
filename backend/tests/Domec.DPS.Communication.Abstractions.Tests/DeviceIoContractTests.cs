using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Abstractions.Tests;

public sealed class DeviceIoContractTests
{
    [Fact]
    public void DeviceIoContextDefaultsToNullIdsAndControlPriority()
    {
        var context = new DeviceIoContext();

        Assert.Null(context.CommandId);
        Assert.Null(context.CorrelationId);
        Assert.Null(context.User);
        Assert.Equal(DeviceIoPriority.P1Control, context.Priority);
    }

    [Fact]
    public void ReadModeAndDeviceIoOptionsExposeTheCanonicalThreeModeContract()
    {
        Assert.Equal(
            ["CacheOnly", "PreferCache", "RequireFresh"],
            Enum.GetNames<ReadMode>());

        var defaults = DeviceIoOptions.Default;
        Assert.Equal(ReadMode.CacheOnly, defaults.ReadMode);
        Assert.Null(defaults.Timeout);
        Assert.Null(defaults.MaxDataAge);

        var fresh = defaults with
        {
            ReadMode = ReadMode.RequireFresh,
            Timeout = TimeSpan.FromSeconds(2),
            MaxDataAge = TimeSpan.Zero,
        };
        Assert.Equal(ReadMode.RequireFresh, fresh.ReadMode);
        Assert.Equal(TimeSpan.FromSeconds(2), fresh.Timeout);
    }

    [Fact]
    public void DeviceIoContractProvidesAlignedSyncAndAsyncOperations()
    {
        var methods = typeof(IDeviceIo).GetMethods().Select(method => method.Name).ToArray();

        Assert.Contains("Read", methods);
        Assert.Contains("ReadAsync", methods);
        Assert.Contains("Write", methods);
        Assert.Contains("WriteAsync", methods);
        Assert.Contains("Observe", methods);
        Assert.Contains("ObserveAsync", methods);
        Assert.Contains("Invoke", methods);
        Assert.Contains("InvokeAsync", methods);
    }

    [Fact]
    public void ContractRecordsAreImmutableAndSupportValueEquality()
    {
        var commandId = Guid.NewGuid();
        var context = new DeviceIoContext(commandId, "corr-1", "operator-01", DeviceIoPriority.P0System);
        Assert.Equal(context, context with { });
        Assert.NotEqual(context, context with { Priority = DeviceIoPriority.P2ConfirmRead });

        var completedAt = DateTimeOffset.UtcNow;
        var write = new DeviceWriteResult(DeviceTransportStatus.ProtocolSucceeded, "Good", completedAt);
        Assert.Equal(write, write with { });
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, write.TransportStatus);
        Assert.Equal("Good", write.ProtocolStatus);
        Assert.Equal(completedAt, write.CompletedAt);

        var invoke = new DeviceInvokeResult<double>(DeviceTransportStatus.ProtocolSucceeded, 12.5, null, completedAt);
        Assert.Equal(invoke, invoke with { });
        Assert.Equal(12.5, invoke.Response);
        Assert.Equal(completedAt, invoke.CompletedAt);
    }

    [Fact]
    public void DeviceChangeCarriesUnifiedStateModel()
    {
        var receivedAt = DateTimeOffset.UtcNow;
        var change = new DeviceChange(
            new DeviceId("ROBOT-01"),
            GantryRobotProfile.Status.Ready.Key,
            true,
            DeviceQuality.Good,
            DeviceFreshness.Fresh,
            SourceTimestamp: null,
            receivedAt,
            ConnectionEpoch: 7,
            Version: 42);

        Assert.Equal(new DeviceId("ROBOT-01"), change.DeviceId);
        Assert.Equal(GantryRobotProfile.Status.Ready.Key, change.Point);
        Assert.Equal(true, change.Value);
        Assert.Equal(DeviceQuality.Good, change.Quality);
        Assert.Equal(DeviceFreshness.Fresh, change.Freshness);
        Assert.Null(change.SourceTimestamp);
        Assert.Equal(receivedAt, change.ReceivedAt);
        Assert.Equal(7, change.ConnectionEpoch);
        Assert.Equal(42, change.Version);
    }

    [Fact]
    public void DeviceIoExceptionPreservesFaultKindAndRawProtocolError()
    {
        var inner = new InvalidOperationException("socket closed");
        var exception = new DeviceIoException(
            DeviceIoFaultKind.Timeout,
            "读取 Request.Seq 超时",
            "Modbus ExceptionCode=0x06",
            inner);

        Assert.Equal(DeviceIoFaultKind.Timeout, exception.FaultKind);
        Assert.Equal("Modbus ExceptionCode=0x06", exception.RawProtocolError);
        Assert.Same(inner, exception.InnerException);

        var minimal = new DeviceIoException(DeviceIoFaultKind.Unknown, "未知故障");
        Assert.Null(minimal.RawProtocolError);
    }

    [Fact]
    public void FaultKindCoversDocumentedThirteenCategories()
    {
        var expected = new[]
        {
            "ConfigurationError", "ConnectionFailed", "AuthenticationFailed", "Timeout",
            "ProtocolError", "BadQuality", "Stale", "DecodeError",
            "RemoteRejected", "Disconnected", "Cancelled", "Unknown", "RemoteFailed",
        };

        Assert.Equal(expected, Enum.GetNames<DeviceIoFaultKind>());
    }

    [Fact]
    public void PriorityQueueCoversDocumentedFiveLevels()
    {
        var expected = new[] { "P0System", "P1Control", "P2ConfirmRead", "P3Observation", "P4Diagnostic" };

        Assert.Equal(expected, Enum.GetNames<DeviceIoPriority>());
    }

    [Fact]
    public void TransportStatusCoversDocumentedCommunicationStates()
    {
        var expected = new[]
        {
            "Queued", "Sending", "ProtocolSucceeded", "ProtocolRejected",
            "TimedOut", "ConnectionLost", "Unknown",
        };

        Assert.Equal(expected, Enum.GetNames<DeviceTransportStatus>());
    }

    [Fact]
    public void DeviceAccessCoversDocumentedAccessLevels()
    {
        var expected = new[] { "Read", "ReadWrite", "ReadObserve", "WriteOnly" };

        Assert.Equal(expected, Enum.GetNames<DeviceAccess>());
    }

    [Fact]
    public void ProtocolCapabilitiesMatchDocumentedFlagValues()
    {
        Assert.Equal(1, (int)ProtocolCapabilities.Read);
        Assert.Equal(2, (int)ProtocolCapabilities.Write);
        Assert.Equal(4, (int)ProtocolCapabilities.Observe);
        Assert.Equal(8, (int)ProtocolCapabilities.Invoke);
        Assert.Equal(16, (int)ProtocolCapabilities.SourceTimestamp);
        Assert.Equal(32, (int)ProtocolCapabilities.Quality);
        Assert.Equal(64, (int)ProtocolCapabilities.NativeSubscription);
        Assert.Equal(128, (int)ProtocolCapabilities.NativeMethod);

        var opcUa = ProtocolCapabilities.Read | ProtocolCapabilities.Write | ProtocolCapabilities.Observe
            | ProtocolCapabilities.Invoke | ProtocolCapabilities.SourceTimestamp | ProtocolCapabilities.Quality
            | ProtocolCapabilities.NativeSubscription | ProtocolCapabilities.NativeMethod;
        Assert.True(opcUa.HasFlag(ProtocolCapabilities.NativeSubscription));
        Assert.Equal(255, (int)opcUa);
    }

    [Fact]
    public void DomainQualityAndFreshnessCoverDocumentedStateModel()
    {
        // 文档 #28.1：Quality 五值（Domain 是所有者，Communication.Abstractions 复用）。
        var quality = new HashSet<string>(Enum.GetNames<DeviceQuality>());
        Assert.Superset(quality, new HashSet<string> { "Unknown", "Good", "Uncertain", "Bad", "Stale" });

        // Freshness 语义：Unknown/Fresh/Aging/Stale。
        var freshness = new HashSet<string>(Enum.GetNames<DeviceFreshness>());
        Assert.Superset(freshness, new HashSet<string> { "Unknown", "Fresh", "Aging", "Stale" });
    }

    [Fact]
    public void DeviceValueAlignsWithDocumentedUnifiedModel()
    {
        var receivedAt = DateTimeOffset.UtcNow;
        var value = new DeviceValue<uint>(
            7,
            DeviceQuality.Good,
            DeviceFreshness.Fresh,
            SourceTimestamp: null,
            receivedAt,
            ConnectionEpoch: 3,
            Version: 11,
            ProtocolStatus: null);

        Assert.Equal((uint?)7, value.Value);
        Assert.Equal(DeviceQuality.Good, value.Quality);
        Assert.Equal(DeviceFreshness.Fresh, value.Freshness);
        Assert.Null(value.SourceTimestamp);
        Assert.Equal(receivedAt, value.ReceivedAt);
        Assert.Equal(3, value.ConnectionEpoch);
        Assert.Equal(11, value.Version);
        Assert.Null(value.ProtocolStatus);

        var withProtocolStatus = value with
        {
            Quality = DeviceQuality.Bad,
            Freshness = DeviceFreshness.Stale,
            ProtocolStatus = "BadNodeIdUnknown",
        };
        Assert.Equal(DeviceQuality.Bad, withProtocolStatus.Quality);
        Assert.Equal("BadNodeIdUnknown", withProtocolStatus.ProtocolStatus);
    }

    [Fact]
    public void DeviceOperationRequestAlignsWithDocumentedContract()
    {
        var commandId = Guid.NewGuid();
        var requestedAt = DateTimeOffset.UtcNow;
        var request = new DeviceOperationRequest(
            new DeviceId("ROBOT-01"),
            new DeviceOperationKey(GantryRobotProfile.ProfileId, "Command.Reset"),
            "{}",
            commandId,
            "corr-42",
            requestedAt);

        Assert.Equal(new DeviceId("ROBOT-01"), request.DeviceId);
        Assert.Equal(new DeviceOperationKey("GantryRobot.V1", "Command.Reset"), request.OperationKey);
        Assert.Equal("{}", request.PayloadJson);
        Assert.Equal(commandId, request.CommandId);
        Assert.Equal("corr-42", request.CorrelationId);
        Assert.Equal(requestedAt, request.RequestedAt);
    }
}
