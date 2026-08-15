namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 设备操作请求（L1 语义，协议无关）：
/// 目标设备 + 逻辑操作键 + JSON 负载 + 命令/关联标识。
/// </summary>
public sealed record DeviceOperationRequest(
    DeviceId DeviceId,
    DeviceOperationKey OperationKey,
    string PayloadJson,
    Guid CommandId,
    string? CorrelationId,
    DateTimeOffset RequestedAt);

/// <summary>
/// 设备操作结果（通信层视角，文档 #34）。
/// 与 Application 层命令状态是两个独立状态机，不得混用。
/// </summary>
public sealed record DeviceOperationResult(
    DeviceTransportStatus TransportStatus,
    string? ProtocolCode,
    string? Detail,
    DateTimeOffset CompletedAt);
