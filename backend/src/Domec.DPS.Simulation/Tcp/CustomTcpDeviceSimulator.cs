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

    /// <summary>每 N 箱注入一次 NG 重量（0 = 不注入）；条码序号命中周期时秤读数严重偏离标称。</summary>
    public int NgEvery { get; init; }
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
    private readonly object _runGate = new();
    private CancellationTokenSource _stopCts = new();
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
    private volatile bool _running = true;
    private long _lifecycleEpoch;
    private int _disposed;
    private int _codeSequence;

    /// <summary>设备是否处于运行监听状态。</summary>
    public bool IsRunning => _running;

    /// <summary>最近一次 QR 触发的请求序号（同序号重试不递增读码计数器）。</summary>
    private long _lastQrTriggerSeq;

    /// <summary>NG 注入周期（来自 options.NgEvery）。</summary>
    private int NgEveryBox => _options.NgEvery;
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
            if (_options.Preset == CustomTcpPreset.Scale &&
                source == "Data.Weight" &&
                JsonElementToValue(value) is double target)
            {
                // 配置的初始秤值即目标重量（推送/读数抖动围绕它合成）。
                _scaleTargetWeight = target;
            }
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

    /// <summary>写入模拟设备点位值（控制台 set 命令用）。停机时返回失败。</summary>
    public bool TrySetPointValue(string source, object? value, out string message)
    {
        lock (_scriptGate)
        {
            if (!_running)
            {
                message = $"设备 {DeviceId} 当前处于停机状态，无法设值。";
                return false;
            }

            _values[source] = value;
            message = $"设备 {DeviceId} 点位 {source} 已设置。";
            return true;
        }
    }

    /// <summary>写入模拟设备点位值（静默设置，兼容旧测试和代码）。</summary>
    public void SetPointValue(string source, object? value)
    {
        TrySetPointValue(source, value, out _);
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

    /// <summary>主动断开全部会话（单次网络瞬断注入）。</summary>
    public void DisconnectAll()
    {
        foreach (var (_, session) in _sessions)
        {
            session.Disconnect();
        }

        SimulationLog.CustomTcpDisconnectInjected(_logger, DeviceId, _sessions.Count);
    }

    /// <summary>持续停止设备（模拟断电/停机）：断开所有现有连接并持续拒绝新连接，停止主动推送，直到 <see cref="Resume"/>。</summary>
    public void Stop()
    {
        lock (_runGate)
        {
            lock (_scriptGate)
            {
                _running = false;
                _lifecycleEpoch++;
            }
            _stopCts.Cancel();
        }
        DisconnectAll();
    }

    /// <summary>恢复设备运行：允许新连接建立并清除全部故障注入。</summary>
    public void Resume()
    {
        lock (_runGate)
        {
            if (_stopCts.IsCancellationRequested)
            {
                _stopCts.Dispose();
                _stopCts = new CancellationTokenSource();
            }
            lock (_scriptGate)
            {
                _running = true;
            }
        }
        ClearFaults();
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

    /// <summary>
    /// 读取当前已注入且尚未被请求消费的一次性故障 kind 列表（garbage/duplicate/split/sticky/noreply）。
    /// 供状态查询在查询时刻合并展示"待触发"工况；一次性故障不写入持久标签。
    /// </summary>
    public IReadOnlyList<string> GetArmedOneShotFaults()
    {
        var armed = new List<string>(capacity: 5);
        if (_garbageNextReply)
        {
            armed.Add("garbage");
        }

        if (_duplicateNextReply)
        {
            armed.Add("duplicate");
        }

        if (_stickyPushNextReply)
        {
            armed.Add("sticky");
        }

        lock (_faultGate)
        {
            if (_splitFrameDelay is not null)
            {
                armed.Add("split");
            }
        }

        if (Volatile.Read(ref _noReplyCount) > 0)
        {
            armed.Add("noreply");
        }

        return armed;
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
                    // 请求回显语义：payload 携带 barcode（CAM-02 路由触发）时
                    // 直接回读该条码（重触发幂等，NG 跳箱不串号）；无 barcode
                    // 的 QR 触发按 qrReqSeq 去重——同序号重试不递增计数器，
                    // 保证重派发不会让读码序号脱离 PLC 箱号。
                    // 注意：派发器把整个 dispatch 对象序列化为请求体，业务载荷
                    // 嵌在 payloadJson 字符串里，需要解包后判别。
                    string? echoedBarcode = null;
                    long? qrSeq = null;
                    // 触发请求为标量条码字符串（typed Operation<string, Unit>）。
                    if (payload is { } scalar && scalar.ValueKind == JsonValueKind.String)
                    {
                        echoedBarcode = scalar.GetString();
                    }
                    var businessPayload = TryUnwrapBusinessPayload(payload);
                    if (businessPayload is { } element && element.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var property in element.EnumerateObject())
                        {
                            if (property.Name.Equals("barcode", StringComparison.OrdinalIgnoreCase) &&
                                property.Value.ValueKind == JsonValueKind.String)
                            {
                                echoedBarcode = property.Value.GetString();
                            }
                            else if (property.Name.Equals("qrReqSeq", StringComparison.OrdinalIgnoreCase) &&
                                property.Value.ValueKind == JsonValueKind.Number &&
                                property.Value.TryGetInt64(out var parsedSeq))
                            {
                                qrSeq = parsedSeq;
                            }
                        }
                    }
                    if (!string.IsNullOrEmpty(echoedBarcode))
                    {
                        _values["Data.LastCode"] = echoedBarcode;
                        _values["Data.LastReadTime"] = DateTimeOffset.UtcNow;
                        return echoedBarcode;
                    }
                    if (qrSeq is not null && qrSeq <= _lastQrTriggerSeq)
                    {
                        // 同序号重试：回读当前码，不递增。
                        return _values.TryGetValue("Data.LastCode", out var current) ? current : null;
                    }
                    if (qrSeq is not null)
                    {
                        _lastQrTriggerSeq = qrSeq.Value;
                    }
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
                    // NG 注入（R13）：barcode 序号命中 simNgEvery 周期时返回
                    // 严重偏离标称的重量，由 DPS 重量判定 fail-closed 阻断该箱。
                    _values["Status.Stable"] = true;
                    var weight = Math.Round(_scaleTargetWeight + ((_random.NextDouble() * 2) - 1) * 0.01, 3);
                    if (NgEveryBox > 0 && TryExtractBarcodeSeq(payload) is { } boxSeq && boxSeq % NgEveryBox == 0)
                    {
                        weight = Math.Round(_scaleTargetWeight * 4, 3);
                        SimulationLog.CustomTcpNgInjected(_logger, DeviceId, boxSeq);
                    }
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
        var lastPushedStable = false;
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

            if (!_running)
            {
                continue;
            }

            // 镜像推送：无条件推送当前值（读码器不在此递增序号，序号只由
            // trigger 产生）。订阅方可能晚于值变化建立（会话重连/启动次序），
            // edge-trigger 会永久丢帧；重复推送由服务端 seq 游标幂等去重。
            string source;
            string valueJson;
            lock (_scriptGate)
            {
                if (_options.Preset == CustomTcpPreset.CodeReader)
                {
                    if (!_values.TryGetValue("Data.LastCode", out var codeValue) || codeValue is not string current || current.Length == 0)
                    {
                        continue;
                    }
                    source = "Data.LastCode";
                    valueJson = JsonSerializer.Serialize(current);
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
            var frames = new List<byte[]>();
            if (_options.Preset == CustomTcpPreset.Scale)
            {
                // 稳定标志仅在变化时补推一帧（readStable 后 true，zero 后 false）。
                bool stable;
                bool stableChanged;
                lock (_scriptGate)
                {
                    stable = _values.TryGetValue("Status.Stable", out var stableValue) && stableValue is true;
                    stableChanged = stable != lastPushedStable;
                    lastPushedStable = stable;
                }
                if (stableChanged)
                {
                    var stableFrame = Encoding.UTF8.GetBytes(
                        $"{{\"cmd\":\"Status.Stable\",\"payload\":{{\"value\":{(stable ? "true" : "false")}}}}}\n");
                    frames.Add(stableFrame);
                }
            }
            frames.Add(frame);
            foreach (var (_, session) in _sessions)
            {
                foreach (var f in frames)
                {
                    await session.SendRawAsync(f, CancellationToken.None).ConfigureAwait(false);
                }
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

            if (!_running)
            {
                try
                {
                    client.Close();
                }
                catch
                {
                }
                continue;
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

        var requestEpoch = Volatile.Read(ref _lifecycleEpoch);
        if (!_running)
        {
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
            CancellationToken stopToken;
            lock (_runGate)
            {
                stopToken = _stopCts.Token;
            }

            try
            {
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, stopToken);
                await Task.Delay(delay, linkedCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        if (!_running || Volatile.Read(ref _lifecycleEpoch) != requestEpoch)
        {
            return;
        }

        var response = BuildResponse(command!, correlationId.Value, payload, requestEpoch);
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
            CancellationToken stopToken;
            lock (_runGate)
            {
                stopToken = _stopCts.Token;
            }

            try
            {
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, stopToken);
                await Task.Delay(midDelay, linkedCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!_running)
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
    private string BuildResponse(string command, long correlationId, JsonElement? payload, long requestEpoch)
    {
        if (!_running || Volatile.Read(ref _lifecycleEpoch) != requestEpoch)
        {
            return ErrorFrame(command, correlationId, "DeviceStopped");
        }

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

                    lock (_scriptGate)
                    {
                        if (!_running || Volatile.Read(ref _lifecycleEpoch) != requestEpoch)
                        {
                            return ErrorFrame(command, correlationId, "DeviceStopped");
                        }

                        _values[source] = value;
                    }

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

    /// <summary>解包派发请求：派发器把整个 dispatch 对象序列化为请求体，
    /// 业务载荷嵌在 payloadJson 字符串属性里；无该属性时返回原 payload。</summary>
    private static JsonElement? TryUnwrapBusinessPayload(JsonElement? payload)
    {
        if (payload is not { } element || element.ValueKind != JsonValueKind.Object)
        {
            return payload;
        }
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals("payloadJson", StringComparison.OrdinalIgnoreCase) &&
                property.Value.ValueKind == JsonValueKind.String)
            {
                try
                {
                    return JsonDocument.Parse(property.Value.GetString()!).RootElement.Clone();
                }
                catch (JsonException)
                {
                    return payload;
                }
            }
        }
        return payload;
    }

    /// <summary>从 readStable 请求载荷中解析条码序号（DPS000004 → 4）；载荷可能是
    /// 业务对象或嵌套 payloadJson 的派发对象（与 trigger 相同的包装规则）。</summary>
    private static long? TryExtractBarcodeSeq(JsonElement? payload)
    {
        // typed ReadStable：请求即条码字符串。
        if (payload is { } scalar && scalar.ValueKind == JsonValueKind.String)
        {
            return ParseBarcodeSeq(scalar.GetString());
        }
        var element = TryUnwrapBusinessPayload(payload);
        if (element is not { } e || e.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        foreach (var property in e.EnumerateObject())
        {
            if (property.Name.Equals("barcode", StringComparison.OrdinalIgnoreCase) &&
                property.Value.ValueKind == JsonValueKind.String)
            {
                return ParseBarcodeSeq(property.Value.GetString());
            }
        }
        return null;
    }

    private static long? ParseBarcodeSeq(string? text)
    {
        if (!string.IsNullOrEmpty(text) && text.Length >= 9 && text.StartsWith("DPS", StringComparison.Ordinal) &&
            long.TryParse(text.AsSpan(3), out var seq))
        {
            return seq;
        }
        return null;
    }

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
        lock (_runGate)
        {
            _stopCts.Cancel();
        }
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
        lock (_runGate)
        {
            _stopCts.Dispose();
        }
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
