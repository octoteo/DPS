using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Abstractions.Devices;

public sealed record DeviceValue<T>(
    T? Value,
    DeviceQuality Quality,
    DeviceFreshness Freshness,
    DateTimeOffset? SourceTimestamp,
    DateTimeOffset ReceivedAt,
    long ConnectionEpoch,
    long Version,
    string? ProtocolStatus);

public sealed record DeviceOperationRequest(
    string DeviceId,
    string OperationKey,
    string PayloadJson,
    Guid CommandId,
    DateTimeOffset RequestedAt);

public sealed record DeviceOperationResult(
    DeviceTransportStatus TransportStatus,
    string? ProtocolCode,
    string? Detail,
    DateTimeOffset CompletedAt);

public enum DeviceTransportStatus
{
    Queued,
    Sending,
    ProtocolSucceeded,
    ProtocolRejected,
    TimedOut,
    ConnectionLost,
    Unknown,
}

public interface ILogicalDevice
{
    string DeviceId { get; }

    DeviceRuntimeState RuntimeState { get; }

    ValueTask<DeviceValue<T>> ReadAsync<T>(string pointKey, CancellationToken cancellationToken);

    IAsyncEnumerable<DeviceValue<T>> ObserveAsync<T>(string pointKey, CancellationToken cancellationToken);

    ValueTask<DeviceOperationResult> InvokeAsync(
        DeviceOperationRequest request,
        CancellationToken cancellationToken);
}
