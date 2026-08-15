namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 非泛型逻辑点定义，用于 Profile 的枚举与 Binding 编译校验。
/// </summary>
public sealed record DevicePointDefinition(
    string Key,
    DeviceAccess Access,
    Type Type);

/// <summary>
/// 非泛型逻辑操作定义，用于 Profile 的枚举与 Binding 编译校验。
/// </summary>
public sealed record DeviceOperationDefinition(
    string Key,
    Type RequestType,
    Type ResponseType);

/// <summary>
/// Device Profile 描述符（文档 #5）：
/// 描述某一类设备向 DPS 提供的稳定能力集合（点 + 操作），不含任何协议概念。
/// </summary>
public sealed record DeviceProfileDescriptor(
    string ProfileId,
    string Version,
    IReadOnlyList<DevicePointDefinition> Points,
    IReadOnlyList<DeviceOperationDefinition> Operations);
