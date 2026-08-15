namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 逻辑点访问级别（文档 #6）。
/// </summary>
public enum DeviceAccess
{
    /// <summary>只读。</summary>
    Read = 0,

    /// <summary>读写。</summary>
    ReadWrite = 1,

    /// <summary>只读，且建议以观察（订阅/周期轮询）方式获取。</summary>
    ReadObserve = 2,

    /// <summary>只写。</summary>
    WriteOnly = 3,
}

/// <summary>
/// 逻辑点键：ProfileId + 点名（如 "Status.Ready"、"Position.X"）。
/// </summary>
public readonly record struct DevicePointKey(string ProfileId, string Key);

/// <summary>
/// 强类型逻辑点（文档 #6.1）：
/// 表达状态、数值、设置值；完全不含 NodeId/Register/IP 等协议概念。
/// </summary>
public sealed record DevicePoint<T>(
    DevicePointKey Key,
    DeviceAccess Access);
