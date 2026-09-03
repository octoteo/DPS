using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Abstractions.Io;

/// <summary>
/// 写操作结果：传输状态 + 协议层状态 + 完成时间。
/// 写成功（ProtocolSucceeded）不等于机械动作完成（文档 #33）。
/// </summary>
public sealed record DeviceWriteResult(
    DeviceTransportStatus TransportStatus,
    string? ProtocolStatus,
    DateTimeOffset CompletedAt,
    DeviceIoFaultKind? FaultKind = null);

/// <summary>
/// 调用操作结果：传输状态 + 类型化响应 + 协议层状态 + 完成时间。
/// </summary>
public sealed record DeviceInvokeResult<TResponse>(
    DeviceTransportStatus TransportStatus,
    TResponse? Response,
    string? ProtocolStatus,
    DateTimeOffset CompletedAt,
    DeviceIoFaultKind? FaultKind = null);
