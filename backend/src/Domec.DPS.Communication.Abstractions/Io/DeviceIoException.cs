namespace Domec.DPS.Communication.Abstractions.Io;

/// <summary>
/// 统一故障分类（文档 #52）。
/// </summary>
public enum DeviceIoFaultKind
{
    /// <summary>绑定/配置错误（如 Profile 不完整、Binding 缺失）。</summary>
    ConfigurationError = 0,

    /// <summary>建连失败。</summary>
    ConnectionFailed = 1,

    /// <summary>认证/授权失败。</summary>
    AuthenticationFailed = 2,

    /// <summary>请求超时。</summary>
    Timeout = 3,

    /// <summary>协议层错误。</summary>
    ProtocolError = 4,

    /// <summary>数据质量 Bad。</summary>
    BadQuality = 5,

    /// <summary>数据过期（超过 maxDataAge）。</summary>
    Stale = 6,

    /// <summary>解码失败（如 TCP Codec DecodeError）。</summary>
    DecodeError = 7,

    /// <summary>设备端拒绝。</summary>
    RemoteRejected = 8,

    /// <summary>连接已断开。</summary>
    Disconnected = 9,

    /// <summary>调用已取消。</summary>
    Cancelled = 10,

    /// <summary>未知故障（Unknown 必须是一等状态，文档 #53）。</summary>
    Unknown = 11,

    /// <summary>设备端已受理但执行失败。</summary>
    RemoteFailed = 12,
}

/// <summary>
/// 设备 I/O 统一异常：FaultKind 分类 + RawProtocolError 原始诊断信息
/// （OPC UA StatusCode / Modbus ExceptionCode / TCP Codec ErrorCode，文档 #52），
/// 不得因统一模型而丢失原始信息。
/// </summary>
public class DeviceIoException : Exception
{
    /// <summary>初始化统一设备 I/O 异常。</summary>
    public DeviceIoException(
        DeviceIoFaultKind faultKind,
        string message,
        string? rawProtocolError = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        FaultKind = faultKind;
        RawProtocolError = rawProtocolError;
    }

    /// <summary>故障分类。</summary>
    public DeviceIoFaultKind FaultKind { get; }

    /// <summary>原始协议错误码/描述（保留诊断信息）。</summary>
    public string? RawProtocolError { get; }
}

/// <summary>
/// 设备命令在进入 Runtime 命令队列前已被确定性拒绝。
/// 调用方仅可在没有更早物理派发证据时，将该异常归类为 NotDispatched。
/// </summary>
public sealed class DeviceCommandNotDispatchedException : DeviceIoException
{
    /// <summary>初始化一个具有确定性“未派发”证据的设备异常。</summary>
    public DeviceCommandNotDispatchedException(
        DeviceIoFaultKind faultKind,
        string message,
        string? rawProtocolError = null,
        Exception? innerException = null)
        : base(faultKind, message, rawProtocolError, innerException)
    {
    }
}
