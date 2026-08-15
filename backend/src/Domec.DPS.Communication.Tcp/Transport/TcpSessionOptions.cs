namespace Domec.DPS.Communication.Tcp.Transport;

/// <summary>TCP 会话事件（当前仅断线通知；保留扩展位）。</summary>
public sealed record TcpSessionEvent(DateTimeOffset Timestamp, string Reason);

/// <summary>
/// TCP 会话选项（文档 #26.1）：
/// ConnectTimeout 建连超时；TCP KeepAlive 为 socket 选项级保活；
/// IdleTimeout 为应用层空闲检测（超过时限未收到任何字节判定连接失效），null 表示关闭。
/// </summary>
public sealed record TcpSessionOptions
{
    /// <summary>默认建连超时（5s）。</summary>
    public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(5);

    /// <summary>建连超时；null 使用 <see cref="DefaultConnectTimeout"/>。</summary>
    public TimeSpan? ConnectTimeout { get; init; }

    /// <summary>是否启用 TCP keepalive socket 选项（默认启用，best-effort）。</summary>
    public bool TcpKeepAliveEnabled { get; init; } = true;

    /// <summary>keepalive 空闲探测间隔（秒）。</summary>
    public int KeepAliveTimeSeconds { get; init; } = 15;

    /// <summary>keepalive 探测重试间隔（秒）。</summary>
    public int KeepAliveIntervalSeconds { get; init; } = 5;

    /// <summary>应用层空闲检测阈值；null 关闭。</summary>
    public TimeSpan? IdleTimeout { get; init; }

    /// <summary>单次接收缓冲区大小（字节）。</summary>
    public int ReceiveBufferSize { get; init; } = 64 * 1024;

    /// <summary>默认选项。</summary>
    public static TcpSessionOptions Default { get; } = new();
}

/// <summary>Socket Health 快照（文档 #26.1）：连接标志 + 最后收发时间 + 累计字节数。</summary>
public sealed record TcpSessionHealth(
    bool IsConnected,
    DateTimeOffset? LastReceivedAt,
    DateTimeOffset? LastSentAt,
    long ReceivedBytes,
    long SentBytes);
