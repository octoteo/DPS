using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Tcp.Codecs;
using Domec.DPS.Communication.Tcp.Framing;
using Domec.DPS.Communication.Tcp.Transport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Communication.Tcp;

/// <summary>CustomTcp 连接 ExtraOptions 键名（TODO_SITE_CONFIRMATION：具体取值待现场签署确认）。</summary>
public static class CustomTcpOptionKeys
{
    /// <summary>Codec 标识（默认 LineDelimitedJson）。</summary>
    public const string CodecId = "codecId";

    /// <summary>分帧方式（当前仅支持 "line" 行分帧）。</summary>
    public const string Framing = "framing";

    /// <summary>建连超时毫秒（默认 5000）。</summary>
    public const string ConnectTimeoutMs = "connectTimeoutMs";

    /// <summary>单帧最大字节数（默认 1 MiB）。</summary>
    public const string MaxFrameBytes = "maxFrameBytes";

    /// <summary>主机名（ConnectionProfile.Host 为空时的回退）。</summary>
    public const string Host = "host";

    /// <summary>端口（ConnectionProfile.Port 无效时的回退）。</summary>
    public const string Port = "port";
}

/// <summary>
/// Custom TCP Driver（文档 #10/#26）：协议扩展核心入口。
/// 能力声明：Read/Write/Observe/Invoke/Quality——Observe 依赖设备主动推送（无 NativeSubscription/NativeMethod/SourceTimestamp）；
/// Read 语义经 Codec 约定的查询命令实现（LineDelimitedJson 约定 cmd="read" / Source 推送，文档 #12）。
/// 重连由 Runtime 驱动；Driver 每次成功建连递增连接 Epoch（文档 #23）。
/// </summary>
public sealed class CustomTcpDriver : IProtocolDriver
{
    /// <summary>协议标识。</summary>
    public const string DriverProtocolId = "CustomTcp";

    private const string LineFraming = "line";
    private const int DefaultConnectTimeoutMs = 5000;

    private readonly CodecRegistry _codecRegistry;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly object _epochGate = new();
    private long _epochCounter;

    /// <summary>创建 Driver。</summary>
    public CustomTcpDriver(CodecRegistry codecRegistry, ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(codecRegistry);

        _codecRegistry = codecRegistry;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<CustomTcpDriver>();
    }

    /// <inheritdoc />
    public string ProtocolId => DriverProtocolId;

    /// <inheritdoc />
    public ProtocolCapabilities Capabilities =>
        ProtocolCapabilities.Read | ProtocolCapabilities.Write |
        ProtocolCapabilities.Observe | ProtocolCapabilities.Invoke |
        ProtocolCapabilities.Quality;

    /// <inheritdoc />
    public CompiledDeviceBindings Compile(BindingProfile profile, DeviceProfileDescriptor deviceProfile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(deviceProfile);

        var pointDefinitions = deviceProfile.Points.ToDictionary(p => p.Key, StringComparer.Ordinal);
        var operationDefinitions = deviceProfile.Operations.ToDictionary(o => o.Key, StringComparer.Ordinal);
        var errors = new List<string>();

        var points = new Dictionary<string, CompiledPointBinding>(StringComparer.Ordinal);
        foreach (var (key, entry) in profile.Points)
        {
            if (!pointDefinitions.TryGetValue(key, out var definition))
            {
                errors.Add($"[缺少绑定] Profile 未定义的点位 {key}");
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.Source))
            {
                errors.Add($"[类型不兼容] CustomTcp 点位 {key} 缺少数据源（Source）");
                continue;
            }

            points[key] = new CompiledPointBinding(key, definition, entry, entry.Source);
        }

        foreach (var requiredPoint in pointDefinitions.Keys)
        {
            if (!points.ContainsKey(requiredPoint))
            {
                errors.Add($"[缺少绑定] Profile {deviceProfile.ProfileId} 要求点位 {requiredPoint}，但 Binding Profile {profile.ProfileId} 缺少该 Binding");
            }
        }

        var operations = new Dictionary<string, CompiledOperationBinding>(StringComparer.Ordinal);
        foreach (var (key, entry) in profile.Operations)
        {
            if (!operationDefinitions.TryGetValue(key, out var definition))
            {
                errors.Add($"[缺少绑定] Profile 未定义的操作 {key}");
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.Command))
            {
                errors.Add($"[Codec 缺失] CustomTcp 操作 {key} 未引用 Codec 命令（Command 为空）");
                continue;
            }

            operations[key] = new CompiledOperationBinding(key, definition, entry, entry.Command);
        }

        foreach (var requiredOperation in operationDefinitions.Keys)
        {
            if (!operations.ContainsKey(requiredOperation))
            {
                errors.Add($"[缺少绑定] Profile {deviceProfile.ProfileId} 要求操作 {requiredOperation}，但 Binding Profile {profile.ProfileId} 缺少该 Binding");
            }
        }

        if (errors.Count > 0)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"CustomTcp 绑定编译失败（设备 Profile {deviceProfile.ProfileId}）：{string.Join("；", errors)}");
        }

        return new CompiledDeviceBindings(
            new DeviceId("<compiler-backfill>"),
            DriverProtocolId,
            deviceProfile.ProfileId,
            points,
            operations);
    }

    /// <inheritdoc />
    public async ValueTask<IProtocolConnection> ConnectAsync(
        ProtocolConnectionOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        var profile = options.ConnectionProfile;
        var host = ResolveHost(profile);
        var port = ResolvePort(profile);
        var codec = ResolveCodec(profile);
        var frameOptions = ResolveFrameOptions(profile);
        var connectTimeoutMs = ResolveIntOption(profile, CustomTcpOptionKeys.ConnectTimeoutMs, DefaultConnectTimeoutMs);
        var requestTimeoutMs = options.Timing.RequestTimeoutMs ?? CustomTcpConnectionOptions.DefaultRequestTimeoutMs;
        if (requestTimeoutMs < 1)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"RequestTimeoutMs 必须为正数（当前 {requestTimeoutMs}）");
        }

        var session = new TcpSession(new TcpSessionOptions
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(connectTimeoutMs),
        }, _loggerFactory.CreateLogger<TcpSession>());
        try
        {
            await session.ConnectAsync(host, port, TimeSpan.FromMilliseconds(connectTimeoutMs), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        long epoch;
        lock (_epochGate)
        {
            epoch = ++_epochCounter;
        }

        var connectionLogger = _loggerFactory.CreateLogger<CustomTcpConnection>();
        var connection = new CustomTcpConnection(
            session,
            codec,
            new CustomTcpConnectionOptions(options.DeviceId.Value, epoch, requestTimeoutMs, frameOptions),
            connectionLogger);
        TcpCommunicationLog.ConnectionEstablished(_logger, options.DeviceId.Value, epoch, codec.CodecId, $"{host}:{port}");
        return connection;
    }

    private static string ResolveHost(ConnectionProfileDescriptor profile)
    {
        var host = profile.Host;
        if (string.IsNullOrWhiteSpace(host) &&
            profile.ExtraOptions.TryGetValue(CustomTcpOptionKeys.Host, out var fallback) &&
            !string.IsNullOrWhiteSpace(fallback))
        {
            host = fallback;
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            throw new DeviceIoException(DeviceIoFaultKind.ConfigurationError, "CustomTcp 连接缺少 host（ConnectionProfile.Host / ExtraOptions.host 均为空）");
        }

        return host;
    }

    private static int ResolvePort(ConnectionProfileDescriptor profile)
    {
        var port = profile.Port;
        if (port is < 1 or > 65535)
        {
            if (profile.ExtraOptions.TryGetValue(CustomTcpOptionKeys.Port, out var fallback) &&
                int.TryParse(fallback, out var parsed) && parsed is >= 1 and <= 65535)
            {
                port = parsed;
            }
        }

        if (port is < 1 or > 65535)
        {
            throw new DeviceIoException(DeviceIoFaultKind.ConfigurationError, $"CustomTcp 连接 port 非法（当前 {port}）");
        }

        return port;
    }

    private ICustomTcpCodec ResolveCodec(ConnectionProfileDescriptor profile)
    {
        var codecId = profile.ExtraOptions.TryGetValue(CustomTcpOptionKeys.CodecId, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : LineDelimitedJsonCodec.CodecIdValue;

        // 未注册的 CodecId → ConfigurationError（文档 #17 d 类）。
        return _codecRegistry.Resolve(codecId);
    }

    private static FrameBufferOptions ResolveFrameOptions(ConnectionProfileDescriptor profile)
    {
        var framing = profile.ExtraOptions.TryGetValue(CustomTcpOptionKeys.Framing, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : LineFraming;

        if (!string.Equals(framing, LineFraming, StringComparison.OrdinalIgnoreCase))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"CustomTcp 不支持的分帧方式：{framing}（当前仅支持 {LineFraming}）");
        }

        var maxFrameBytes = ResolveLongOption(profile, CustomTcpOptionKeys.MaxFrameBytes, FrameBufferOptions.DefaultMaxFrameLength);
        if (maxFrameBytes < 1)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"maxFrameBytes 必须为正数（当前 {maxFrameBytes}）");
        }

        return new FrameBufferOptions { MaxFrameLength = maxFrameBytes };
    }

    private static int ResolveIntOption(ConnectionProfileDescriptor profile, string key, int fallback)
    {
        if (profile.ExtraOptions.TryGetValue(key, out var value) &&
            int.TryParse(value, out var parsed))
        {
            return parsed;
        }

        return fallback;
    }

    private static long ResolveLongOption(ConnectionProfileDescriptor profile, string key, long fallback)
    {
        if (profile.ExtraOptions.TryGetValue(key, out var value) &&
            long.TryParse(value, out var parsed))
        {
            return parsed;
        }

        return fallback;
    }
}
