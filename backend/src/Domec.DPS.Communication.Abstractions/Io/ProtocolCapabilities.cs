namespace Domec.DPS.Communication.Abstractions.Io;

/// <summary>
/// 协议能力显式声明（文档 #15）：
/// 驱动能力必须显式声明，Binding 编译时据此校验（文档 #17 协议能力不支持）。
/// </summary>
[Flags]
public enum ProtocolCapabilities
{
    None = 0,

    /// <summary>支持 Read。</summary>
    Read = 1,

    /// <summary>支持 Write。</summary>
    Write = 2,

    /// <summary>支持 Observe（可由 Runtime 受控轮询实现）。</summary>
    Observe = 4,

    /// <summary>支持 Invoke（可由 Binding Strategy 实现）。</summary>
    Invoke = 8,

    /// <summary>能提供设备源时间戳。</summary>
    SourceTimestamp = 16,

    /// <summary>能提供数据质量。</summary>
    Quality = 32,

    /// <summary>原生订阅（如 OPC UA Subscription）。</summary>
    NativeSubscription = 64,

    /// <summary>原生方法调用（如 OPC UA Method）。</summary>
    NativeMethod = 128,
}
