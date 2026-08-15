using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Simulation.Tcp;

/// <summary>Custom TCP 设备预置剧本（点位对齐 Communication.Abstractions 的 CodeReader.V1 / Scale.V1）。</summary>
public enum CustomTcpPreset
{
    /// <summary>通用应答：read/write 操作内存值字典，其余命令空应答。</summary>
    Echo,

    /// <summary>读码器：Trigger 返回递增 code（CodeReader.V1）。</summary>
    CodeReader,

    /// <summary>电子秤：Read 返回当前重量+噪声，ReadStable 返回稳定重量（Scale.V1）。</summary>
    Scale,
}

/// <summary>Custom TCP 设备模拟器选项。</summary>
public sealed class CustomTcpDeviceSimulatorOptions
{
    /// <summary>设备 Id（日志与控制台命令寻址用）。</summary>
    public string DeviceId { get; init; } = "CUSTOMTCP-SIM";

    public string Host { get; init; } = "127.0.0.1";

    /// <summary>监听端口；0 = 随机端口。</summary>
    public int Port { get; init; }

    /// <summary>预置剧本。</summary>
    public CustomTcpPreset Preset { get; init; } = CustomTcpPreset.Echo;

    /// <summary>主动推送周期毫秒；0 = 不推送。CodeReader 推 Data.LastCode 递增，Scale 推 Data.Weight 漂移。</summary>
    public int PushIntervalMs { get; init; }

    /// <summary>点位初值（source → JSON 值），覆盖预置默认。</summary>
    public IReadOnlyDictionary<string, JsonElement> InitialValues { get; init; } =
        new Dictionary<string, JsonElement>();
}

/// <summary>
/// Custom TCP 设备模拟器（Task 12.3，自 TestTcpDeviceServer 提升）：
/// LineDelimitedJson 协议对端——响应 read/write/operation 命令（帧格式对齐
/// Domec.DPS.Communication.Tcp 的 LineDelimitedJsonCodec 约定，工程规则：复制提升不共享依赖）；
/// 主动推送（per config 周期推送 Data.LastCode/Data.Weight 变化，cmd = source、无 id）；
/// 故障注入——粘包发送/半包延迟拼装/非法帧/不应答 N 次/重复响应/延迟/主动断连；
/// 预置 CodeReader/Scale 剧本（Trigger 返回递增 code；ReadStable 返回稳定重量+噪声）。
/// 仅用于 Development/CI，不进 Production build（AGENTS.md 规则 10）。
/// </summary>
public sealed class CustomTcpDeviceSimulator : IAsyncDisposable
{
    private const string ReadCommand = "read";
    private const string WriteCommand = "write";

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<int, SimulatedTcpSession> _sessions = new();
    private readonly object _idGate = new();
    private readonly ILogger _logger;
    private readonly CustomTcpDeviceSimulatorOptions _options;
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);
    private readonly Random _random = Random.Shared;
    private readonly object _scriptGate = new();
    private readonly object _faultGate = new();
    private Task _acceptLoop = Task.CompletedTask;
    private Task? _pushLoop;
    private int _clientIdSeed;
    private int _noReplyCount;
    private TimeSpan? _replyDelay;
    private TimeSpan? _splitFrameDelay;
    private volatile bool _duplicateNextReply;
    private volatile bool _garbageNextReply;
    private volatile bool _stickyPushNextReply;
    private int _disposed;
    private int _codeSequence;
    private double _scaleTargetWeight = 25.0;

    private CustomTcpDeviceSimulator(CustomTcpDeviceSimulatorOptions options, ILogger logger)
    {
        _options = options;
        _logger = logger;
        _listener = new TcpListener(ParseHost(options.Host), options.Port);
        ApplyPresetDefaults();
        foreach (var (source, value) in options.InitialValues)
        {
            _values[source] = JsonElementToValue(value);
        }
    }

    /// <summary>实际监听端口。</summary>
    public int Port { get; private set; }

    /// <summary>设备 Id。</summary>
    public string DeviceId => _options.DeviceId;

    /// <summary>启动监听并按配置启动推送剧本。</summary>
    public static async Task<CustomTcpDeviceSimulator> StartAsync(
        CustomTcpDeviceSimulatorOptions options,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        logger ??= NullLogger.Instance;
        var simulator = new CustomTcpDeviceSimulator(options, logger);
        simulator._listener.Start();
        simulator.Port = ((IPEndPoint)simulator._listener.LocalEndpoint).Port;
        simulator._acceptLoop = Task.Run(() => simulator.AcceptLoopAsync(), cancellationToken);
        if (options.PushIntervalMs > 0 && options.Preset is CustomTcpPreset.CodeReader or CustomTcpPreset.Scale)
        {
            simulator._pushLoop = Task.Run(
                () => simulator.PushLoopAsync(TimeSpan.FromMilliseconds(options.PushIntervalMs), simulator._cts.Token), cancellationToken);
        }

        SimulationLog.CustomTcpStarted(
            logger, options.DeviceId, options.Host, simulator.Port,
            options.Preset.ToString(), options.PushIntervalMs);
        await Task.Yield();
        return simulator;
    }

    /// <summary>读取模拟设备当前点位值（测试与控制台 set 命令用）。</summary>
    public object? GetPointValue(string source)
    {
        lock (_scriptGate)
        {
            return _values.TryGetValue(source, out var value) ? value : null;
        }
    }

    /// <summary>写入模拟设备点位值（控制台 set 命令用）。</summary>
    public void SetPointValue(string source, object? value)
    {
        lock (_scriptGate)
        {
            _values[source] = value;
        }
    }

    /// <summary>读取剧本内部状态（如递增 code 序号）。</summary>
    public int ScriptSequence => Volatile.Read(ref _codeSequence);

    // ---- 故障注入 -----------------------------------------------------------

    /// <summary>不应答接下来 count 个请求（触发客户端请求超时）。</summary>
    public void InjectNoReply(int count)
    {
        Interlocked.Add(ref _noReplyCount, count);
        SimulationLog.CustomTcpNoReplyInjected(_logger, DeviceId, count);
    }

    /// <summary>应答延迟 delay（持续，直到 <see cref="ClearFaults"/>）。</summary>
    public void InjectReplyDelay(TimeSpan delay)
    {
        lock (_faultGate)
        {
            _replyDelay = delay;
        }

        SimulationLog.CustomTcpDelayInjected(_logger, DeviceId, delay.TotalMilliseconds);
    }

    /// <summary>下一个应答重复发送两次。</summary>
    public void InjectDuplicateReply()
    {
        _duplicateNextReply = true;
        SimulationLog.CustomTcpDuplicateInjected(_logger, DeviceId);
    }

    /// <summary>下一个应答前先发送一帧非法字节（破坏对端 JSON 解析）。</summary>
    public void InjectGarbageFrame()
    {
        _garbageNextReply = true;
        SimulationLog.CustomTcpGarbageInjected(_logger, DeviceId);
    }

    /// <summary>下一个应答拆成两半发送，中间延迟 midDelay（半包延迟拼装）。</summary>
    public void InjectSplitFrame(TimeSpan midDelay)
    {
        lock (_faultGate)
        {
            _splitFrameDelay = midDelay;
        }

        SimulationLog.CustomTcpSplitInjected(_logger, DeviceId, midDelay.TotalMilliseconds);
    }

    /// <summary>下一个应答与一帧主动推送拼接为一次发送（粘包）。</summary>
    public void InjectStickyPush()
    {
        _stickyPushNextReply = true;
        SimulationLog.CustomTcpStickyInjected(_logger, DeviceId);
    }

    /// <summary>主动断开全部会话。</summary>
    public void DisconnectAll()
    {
        foreach (var (_, session) in _sessions)
        {
            session.Disconnect();
        }

        SimulationLog.CustomTcpDisconnectInjected(_logger, DeviceId, _sessions.Count);
    }

    /// <summary>清除全部故障注入。</summary>
    public void ClearFaults()
    {
        Interlocked.Exchange(ref _noReplyCount, 0);
        lock (_faultGate)
        {
            _replyDelay = null;
            _splitFrameDelay = null;
        }

        _duplicateNextReply = false;
        _garbageNextReply = false;
        _stickyPushNextReply = false;
        SimulationLog.CustomTcpResumed(_logger, DeviceId);
    }

    // ---- 设备剧本 -----------------------------------------------------------

    private void ApplyPresetDefaults()
    {
        switch (_options.Preset)
        {
            case CustomTcpPreset.CodeReader:
                _values["Status.Ready"] = true;
                _values["Status.Fault"] = false;
                _values["Data.LastCode"] = string.Empty;
                _values["Data.LastReadTime"] = DateTimeOffset.MinValue;
                break;
            case CustomTcpPreset.Scale:
                _values["Status.Ready"] = true;
                _values["Status.Stable"] = false;
                _values["Status.Fault"] = false;
                _values["Data.Weight"] = 0d;
                _values["Data.Unit"] = "kg";
                break;
            case CustomTcpPreset.Echo:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(_options.Preset), _options.Preset, "未知预置剧本");
        }
    }

    /// <summary>执行操作命令剧本，返回应答 value（null = 空应答；string/数值由 SerializeValue 统一序列化）；返回 error 表示设备拒绝。</summary>
    private object? ExecuteOperationScript(string command, JsonElement? payload, out string? error)
    {
        error = null;
        lock (_scriptGate)
        {
            switch (_options.Preset, command)
            {
                case (CustomTcpPreset.CodeReader, "trigger"):
                {
                    var sequence = ++_codeSequence;
                    var code = $"DPS{sequence:D6}";
                    _values["Data.LastCode"] = code;
                    _values["Data.LastReadTime"] = DateTimeOffset.UtcNow;
                    return code;
                }

                case (CustomTcpPreset.CodeReader, "reset"):
                    _values["Data.LastCode"] = string.Empty;
                    _values["Status.Fault"] = false;
                    return null;

                case (CustomTcpPreset.CodeReader, "changeJob"):
                    _values["Job"] = ExtractValueText(payload);
                    return null;

                case (CustomTcpPreset.Scale, "read"):
                {
                    // 未稳定：围绕目标重量 ±0.5 抖动；稳定后 ±0.01。
                    var stable = _values.TryGetValue("Status.Stable", out var stableValue) && stableValue is true;
                    var amplitude = stable ? 0.01 : 0.5;
                    var weight = Math.Round(_scaleTargetWeight + ((_random.NextDouble() * 2) - 1) * amplitude, 3);
                    _values["Data.Weight"] = weight;
                    return weight;
                }

                case (CustomTcpPreset.Scale, "readStable"):
                {
                    // 模拟多次采样收敛：返回目标重量 ± 小噪声并置稳定。
                    _values["Status.Stable"] = true;
                    var weight = Math.Round(_scaleTargetWeight + ((_random.NextDouble() * 2) - 1) * 0.01, 3);
                    _values["Data.Weight"] = weight;
                    return weight;
                }

                case (CustomTcpPreset.Scale, "zero"):
                    _scaleTargetWeight = 0;
                    _values["Data.Weight"] = 0d;
                    return null;

                case (CustomTcpPreset.Scale, "tare"):
                case (CustomTcpPreset.Scale, "clearTare"):
                    _values["Status.Stable"] = false;
                    return null;

                default:
                    // Echo 剧本或未识别命令：空应答。
                    if (_options.Preset == CustomTcpPreset.Echo)
                    {
                        return null;
                    }

                    error = $"UnknownCommand:{command}";
                    return null;
            }
        }
    }

    /// <summary>推送剧本周期：产生主数据点变化并推送给全部会话。</summary>
    private async Task PushLoopAsync(TimeSpan period, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(period, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            string source;
            string valueJson;
            lock (_scriptGate)
            {
                if (_options.Preset == CustomTcpPreset.CodeReader)
                {
                    var sequence = ++_codeSequence;
                    var code = $"DPS{sequence:D6}";
                    _values["Data.LastCode"] = code;
                    source = "Data.LastCode";
                    valueJson = JsonSerializer.Serialize(code);
                }
                else
                {
                    var weight = Math.Round(_scaleTargetWeight + ((_random.NextDouble() * 2) - 1) * 0.5, 3);
                    _values["Data.Weight"] = weight;
                    source = "Data.Weight";
                    valueJson = InvariantNumber(weight);
                }
            }

            var frame = Encoding.UTF8.GetBytes($"{{\"cmd\":\"{source}\",\"payload\":{{\"value\":{valueJson}}}}}\n");
            foreach (var (_, session) in _sessions)
            {
                await session.SendRawAsync(frame, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    // ---- TCP 会话与帧处理 ---------------------------------------------------

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            int clientId;
            lock (_idGate)
            {
                clientId = ++_clientIdSeed;
            }

            var session = new SimulatedTcpSession(client);
            _sessions[clientId] = session;
            SimulationLog.CustomTcpSessionOpened(_logger, DeviceId, clientId);
            _ = HandleSessionAsync(session, clientId);
        }
    }

    private async Task HandleSessionAsync(SimulatedTcpSession session, int clientId)
    {
        try
        {
            var lineBuffer = new List<byte>();
            var chunk = new byte[4096];
            var stream = session.Stream;
            while (!_cts.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(chunk, _cts.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                for (var index = 0; index < read; index++)
                {
                    var b = chunk[index];
                    if (b != (byte)'\n')
                    {
                        lineBuffer.Add(b);
                        continue;
                    }

                    if (lineBuffer.Count > 0 && lineBuffer[^1] == (byte)'\r')
                    {
                        lineBuffer.RemoveAt(lineBuffer.Count - 1);
                    }

                    if (lineBuffer.Count > 0)
                    {
                        var text = Encoding.UTF8.GetString(lineBuffer.ToArray());
                        lineBuffer.Clear();
                        await HandleLineAsync(session, text).ConfigureAwait(false);
                    }
                    else
                    {
                        lineBuffer.Clear();
                    }
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // 对端断开或服务器关闭：正常结束。
        }
        finally
        {
            _sessions.TryRemove(clientId, out _);
            session.Dispose();
            SimulationLog.CustomTcpSessionClosed(_logger, DeviceId, clientId);
        }
    }

    private async Task HandleLineAsync(SimulatedTcpSession session, string text)
    {
        long? correlationId = null;
        string? command = null;
        JsonElement? payload = null;
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                SimulationLog.CustomTcpInvalidFrameDropped(_logger, DeviceId, text.Length);
                return;
            }

            command = root.TryGetProperty("cmd", out var cmdElement) && cmdElement.ValueKind == JsonValueKind.String
                ? cmdElement.GetString()
                : null;
            if (root.TryGetProperty("id", out var idElement) && idElement.ValueKind == JsonValueKind.Number &&
                idElement.TryGetInt64(out var id))
            {
                correlationId = id;
            }

            if (root.TryGetProperty("payload", out var payloadElement))
            {
                payload = payloadElement.Clone();
            }
        }
        catch (JsonException)
        {
            SimulationLog.CustomTcpInvalidFrameDropped(_logger, DeviceId, text.Length);
            return;
        }

        if (string.IsNullOrWhiteSpace(command) || correlationId is null)
        {
            // 设备不应收到无 cmd/无 id 的请求帧（主动推送无 id）：忽略。
            SimulationLog.CustomTcpUnaddressedFrameDropped(_logger, DeviceId);
            return;
        }

        if (Interlocked.Exchange(ref _noReplyCount, Math.Max(0, Volatile.Read(ref _noReplyCount) - 1)) > 0)
        {
            // 不应答注入生效：静默丢弃本请求。
            return;
        }

        TimeSpan? replyDelay;
        lock (_faultGate)
        {
            replyDelay = _replyDelay;
        }

        if (replyDelay is { } delay)
        {
            try
            {
                await Task.Delay(delay, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        var response = BuildResponse(command!, correlationId.Value, payload);
        var frame = Encoding.UTF8.GetBytes(response + "\n");

        if (_garbageNextReply)
        {
            _garbageNextReply = false;
            await session.SendRawAsync(new byte[] { 0xFF, 0xFE, 0x7B, 0x9C }, CancellationToken.None).ConfigureAwait(false);
        }

        TimeSpan? splitDelay;
        lock (_faultGate)
        {
            splitDelay = _splitFrameDelay;
            _splitFrameDelay = null;
        }

        if (splitDelay is { } midDelay)
        {
            var half = frame.Length / 2;
            await session.SendRawAsync(frame.AsMemory(0, half), CancellationToken.None).ConfigureAwait(false);
            try
            {
                await Task.Delay(midDelay, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await session.SendRawAsync(frame.AsMemory(half), CancellationToken.None).ConfigureAwait(false);
        }
        else if (_stickyPushNextReply)
        {
            _stickyPushNextReply = false;
            var push = BuildPushFrame();
            var sticky = new byte[frame.Length + push.Length];
            frame.AsSpan().CopyTo(sticky);
            push.AsSpan().CopyTo(sticky.AsSpan(frame.Length));
            await session.SendRawAsync(sticky, CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            await session.SendRawAsync(frame, CancellationToken.None).ConfigureAwait(false);
        }

        if (_duplicateNextReply)
        {
            _duplicateNextReply = false;
            await session.SendRawAsync(frame, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>构造请求应答帧：read/write/operation 命令分发。</summary>
    private string BuildResponse(string command, long correlationId, JsonElement? payload)
    {
        switch (command)
        {
            case ReadCommand:
            {
                var source = payload is { } element &&
                             element.ValueKind == JsonValueKind.Object &&
                             element.TryGetProperty("source", out var sourceElement) &&
                             sourceElement.ValueKind == JsonValueKind.String
                    ? sourceElement.GetString()
                    : null;
                if (source is null)
                {
                    return ErrorFrame(command, correlationId, "MissingSource");
                }

                object? value;
                lock (_scriptGate)
                {
                    _values.TryGetValue(source, out value);
                }

                return ValueFrame(command, correlationId, value);
            }

            case WriteCommand:
            {
                if (payload is { } element && element.ValueKind == JsonValueKind.Object &&
                    element.TryGetProperty("source", out var sourceElement) &&
                    sourceElement.ValueKind == JsonValueKind.String)
                {
                    var source = sourceElement.GetString()!;
                    var value = element.TryGetProperty("value", out var valueElement)
                        ? JsonElementToValue(valueElement.Clone())
                        : null;
                    SetPointValue(source, value);
                    return ValueFrame(command, correlationId, null);
                }

                return ErrorFrame(command, correlationId, "MissingSource");
            }

            default:
            {
                var scriptValue = ExecuteOperationScript(command, payload, out var error);
                return error is null
                    ? ValueFrame(command, correlationId, scriptValue)
                    : ErrorFrame(command, correlationId, error);
            }
        }
    }

    /// <summary>构造主动推送帧（无 id，cmd = 点位 source，LineDelimitedJsonCodec 约定 4）。</summary>
    private byte[] BuildPushFrame()
    {
        string source;
        object? value;
        lock (_scriptGate)
        {
            source = _options.Preset == CustomTcpPreset.CodeReader ? "Data.LastCode" : "Data.Weight";
            _values.TryGetValue(source, out value);
        }

        return Encoding.UTF8.GetBytes(PushFrameText(source, value) + "\n");
    }

    private static string ValueFrame(string command, long correlationId, object? value)
    {
        var valueJson = value is null ? "null" : SerializeValue(value);
        return $"{{\"cmd\":{JsonSerializer.Serialize(command)},\"id\":{correlationId.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"payload\":{{\"value\":{valueJson}}}}}";
    }

    private static string ErrorFrame(string command, long correlationId, string error) =>
        $"{{\"cmd\":{JsonSerializer.Serialize(command)},\"id\":{correlationId.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"error\":{JsonSerializer.Serialize(error)}}}";

    private static string PushFrameText(string source, object? value)
    {
        var valueJson = value is null ? "null" : SerializeValue(value);
        return $"{{\"cmd\":{JsonSerializer.Serialize(source)},\"payload\":{{\"value\":{valueJson}}}}}";
    }

    private static string SerializeValue(object value)
    {
        if (value is string text)
        {
            return JsonSerializer.Serialize(text);
        }

        if (value is bool flag)
        {
            return flag ? "true" : "false";
        }

        if (value is double number)
        {
            return InvariantNumber(number);
        }

        if (value is float single)
        {
            return InvariantNumber(single);
        }

        if (value is decimal exact)
        {
            return InvariantNumber((double)exact);
        }

        if (value is int or long or short or byte or uint or ulong or ushort or sbyte)
        {
            return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!;
        }

        if (value is DateTimeOffset timestamp)
        {
            return JsonSerializer.Serialize(timestamp);
        }

        if (value is JsonElement element)
        {
            return element.GetRawText();
        }

        return JsonSerializer.Serialize(value.ToString());
    }

    private static string InvariantNumber(double value) =>
        value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static object? JsonElementToValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number => element.TryGetInt64(out var integer)
            ? integer
            : element.GetDouble(),
        JsonValueKind.String => element.GetString(),
        _ => element.Clone(),
    };

    private static string? ExtractValueText(JsonElement? payload)
    {
        if (payload is not { } element || element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return element.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static IPAddress ParseHost(string host) =>
        IPAddress.TryParse(host, out var address)
            ? address
            : throw new InvalidOperationException($"模拟器不支持的主机地址（仅 IP）：{host}");

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        foreach (var (_, session) in _sessions)
        {
            session.Disconnect();
        }

        await _acceptLoop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_pushLoop is not null)
        {
            await _pushLoop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _cts.Dispose();
        _listener.Stop();
        SimulationLog.CustomTcpStopped(_logger, DeviceId);
    }
}

/// <summary>模拟设备 TCP 会话：串行化发送（粘包/半包字节级控制）+ 主动断连。</summary>
internal sealed class SimulatedTcpSession : IDisposable
{
    private readonly TcpClient _client;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public SimulatedTcpSession(TcpClient client)
    {
        _client = client;
        Stream = client.GetStream();
    }

    public NetworkStream Stream { get; }

    public async Task SendRawAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await Stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or SocketException or ObjectDisposedException)
        {
            // 会话已断开：丢弃发送。
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>主动断连（幂等）。</summary>
    public void Disconnect() => _client.Close();

    public void Dispose()
    {
        Disconnect();
        _sendLock.Dispose();
    }
}
