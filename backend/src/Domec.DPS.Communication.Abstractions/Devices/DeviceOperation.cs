namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 逻辑操作键：ProfileId + 操作名（如 "Command.Reset"、"Operation.Trigger"）。
/// </summary>
public readonly record struct DeviceOperationKey(string ProfileId, string Key);

/// <summary>
/// 无负载操作的请求/响应占位类型。
/// </summary>
public sealed record Unit;

/// <summary>
/// 强类型逻辑操作（文档 #6.1）：
/// 表达 Trigger/Reset/Zero/Tare/Start/Stop 等动作语义。
/// </summary>
public sealed record DeviceOperation<TRequest, TResponse>(
    string ProfileId,
    string Key);
