using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Simulation.Configuration;
using Domec.DPS.Simulation.Mbap;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Simulation.Modbus;

/// <summary>异常注入规则：FunctionCode/Address 均为 null 表示全局；先匹配先生效。</summary>
public sealed record ModbusExceptionInjectionRule(byte? FunctionCode, ushort? Address, byte ExceptionCode);

/// <summary>Modbus TCP 从站模拟器选项。</summary>
public sealed class ModbusSlaveSimulatorOptions
{
    /// <summary>设备 Id（日志与控制台命令寻址用）。</summary>
    public string DeviceId { get; init; } = "MODBUS-SIM";

    public string Host { get; init; } = "127.0.0.1";

    /// <summary>监听端口；0 = 随机端口。</summary>
    public int Port { get; init; }

    /// <summary>从站 UnitId；0 = 接受任意 UnitId（其余值不匹配的请求静默丢弃，模拟网关无目标）。</summary>
    public byte UnitId { get; init; } = 1;

    public IReadOnlyDictionary<ushort, bool> InitialCoils { get; init; } =
        new Dictionary<ushort, bool>();

    public IReadOnlyDictionary<ushort, bool> InitialDiscreteInputs { get; init; } =
        new Dictionary<ushort, bool>();

    public IReadOnlyDictionary<ushort, ushort> InitialHoldingRegisters { get; init; } =
        new Dictionary<ushort, ushort>();

    public IReadOnlyDictionary<ushort, ushort> InitialInputRegisters { get; init; } =
        new Dictionary<ushort, ushort>();

    /// <summary>周期翻转剧本（Coil/DiscreteInput 位跳动）。</summary>
    public IReadOnlyList<ModbusToggleScript> Toggles { get; init; } = [];

    /// <summary>寄存器递增剧本（HoldingRegister/InputRegister 的 seq/心跳）。</summary>
    public IReadOnlyList<ModbusCounterScript> Counters { get; init; } = [];
}

/// <summary>
/// Modbus TCP Slave 模拟器（Task 12.2，自 TestModbusSlaveServer 提升为生产级模拟类）：
/// TcpListener + MBAP 解码 + 内存 Coil/Register 映射；
/// 运行时控制——set 寄存器值、异常码注入（全局 / per FC / per 地址）、响应延迟、静默丢请求、主动断连；
/// 点位剧本——周期翻转 bool / 递增 uint。
/// 仅用于 Development/CI，不进 Production build（AGENTS.md 规则 10）。
/// </summary>
public sealed class ModbusSlaveSimulator : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _runGate = new();
    private CancellationTokenSource _stopCts = new();
    private readonly ConcurrentDictionary<int, TcpClient> _clients = new();
    private readonly object _idGate = new();
    private readonly object _injectionGate = new();
    private readonly List<ModbusExceptionInjectionRule> _exceptionRules = [];
    private readonly ILogger _logger;
    private readonly ModbusSlaveSimulatorOptions _options;
    private readonly List<Task> _scriptTasks = [];
    private Task _acceptLoop = Task.CompletedTask;
    private byte? _globalExceptionCode;
    private TimeSpan? _constantResponseDelay;
    private volatile bool _silentDrop;
    private volatile bool _running = true;
    private long _lifecycleEpoch;
    private int _clientIdSeed;
    private int _disposed;

    /// <summary>设备是否处于运行监听状态。</summary>
    public bool IsRunning => _running;

    /// <summary>持续停止设备（模拟断电/停机）：断开所有现有连接并持续拒绝新连接，直到 <see cref="Resume"/>。</summary>
    public void Stop()
    {
        lock (_runGate)
        {
            _running = false;
            _lifecycleEpoch++;
            _stopCts.Cancel();
        }
        DisconnectAllClients();
    }

    private ModbusSlaveSimulator(ModbusSlaveSimulatorOptions options, ILogger logger)
    {
        _options = options;
        _logger = logger;
        _listener = new TcpListener(ParseHost(options.Host), options.Port);
        foreach (var (address, value) in options.InitialCoils)
        {
            Coils[address] = value;
        }

        foreach (var (address, value) in options.InitialDiscreteInputs)
        {
            DiscreteInputs[address] = value;
        }

        foreach (var (address, value) in options.InitialHoldingRegisters)
        {
            HoldingRegisters[address] = value;
        }

        foreach (var (address, value) in options.InitialInputRegisters)
        {
            InputRegisters[address] = value;
        }
    }

    public ushort[] HoldingRegisters { get; } = new ushort[65536];

    public ushort[] InputRegisters { get; } = new ushort[65536];

    public bool[] Coils { get; } = new bool[65536];

    public bool[] DiscreteInputs { get; } = new bool[65536];

    /// <summary>实际监听端口。</summary>
    public int Port { get; private set; }

    /// <summary>设备 Id。</summary>
    public string DeviceId => _options.DeviceId;

    /// <summary>监听主机。</summary>
    public string Host => _options.Host;

    /// <summary>从站 UnitId（0 = 接受任意）。</summary>
    public byte UnitId => _options.UnitId;

    /// <summary>启动监听并应用剧本（随机/固定端口由 options.Port 决定）。</summary>
    public static async Task<ModbusSlaveSimulator> StartAsync(
        ModbusSlaveSimulatorOptions options,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        logger ??= NullLogger.Instance;
        var simulator = new ModbusSlaveSimulator(options, logger);
        simulator._listener.Start();
        simulator.Port = ((IPEndPoint)simulator._listener.LocalEndpoint).Port;
        simulator._acceptLoop = Task.Run(() => simulator.AcceptLoopAsync(), cancellationToken);
        // 剧本循环必须绑定模拟器自身生命周期令牌：Dispose 时随 _cts 取消，否则宿主无法优雅退出。
        simulator.StartScripts(simulator._cts.Token);
        SimulationLog.ModbusStarted(logger, options.DeviceId, options.Host, simulator.Port, options.UnitId);
        await Task.Yield();
        return simulator;
    }

    /// <summary>设置位（Coil/DiscreteInput 区域）。</summary>
    public void SetCoil(ModbusArea area, ushort address, bool value)
    {
        switch (area)
        {
            case ModbusArea.Coil:
                Coils[address] = value;
                break;
            case ModbusArea.DiscreteInput:
                DiscreteInputs[address] = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(area), area, "位写入仅支持 Coil/DiscreteInput 区域");
        }
    }

    /// <summary>设置寄存器（HoldingRegister/InputRegister 区域）。</summary>
    public void SetRegister(ModbusArea area, ushort address, ushort value)
    {
        switch (area)
        {
            case ModbusArea.HoldingRegister:
                HoldingRegisters[address] = value;
                break;
            case ModbusArea.InputRegister:
                InputRegisters[address] = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(area), area, "寄存器写入仅支持 HoldingRegister/InputRegister 区域");
        }
    }

    /// <summary>全局异常码注入：所有后续请求以 功能码|0x80 + 异常码 响应；null 恢复正常。</summary>
    public void InjectGlobalException(byte? exceptionCode)
    {
        lock (_injectionGate)
        {
            _globalExceptionCode = exceptionCode;
        }

        SimulationLog.ModbusGlobalExceptionInjected(
            _logger, DeviceId, exceptionCode is { } code ? $"0x{code:X2}" : "cleared");
    }

    /// <summary>追加异常规则（per FC / per 地址）：FunctionCode 与 Address 为 null 表示通配。</summary>
    public void AddExceptionRule(byte? functionCode, ushort? address, byte exceptionCode)
    {
        lock (_injectionGate)
        {
            _exceptionRules.Add(new ModbusExceptionInjectionRule(functionCode, address, exceptionCode));
        }

        SimulationLog.ModbusExceptionRuleInjected(
            _logger,
            DeviceId,
            functionCode is { } fc ? $"0x{fc:X2}" : "*",
            address is { } a ? a.ToString(CultureInfo.InvariantCulture) : "*",
            $"0x{exceptionCode:X2}");
    }

    /// <summary>清除全部异常注入（全局 + 规则表）。</summary>
    public void ClearExceptionInjections()
    {
        lock (_injectionGate)
        {
            _globalExceptionCode = null;
            _exceptionRules.Clear();
        }

        SimulationLog.ModbusExceptionCleared(_logger, DeviceId);
    }

    /// <summary>常量响应延迟：每个请求应答前等待指定时长；null 清除。</summary>
    public void SetConstantResponseDelay(TimeSpan? delay)
    {
        lock (_injectionGate)
        {
            _constantResponseDelay = delay;
        }

        SimulationLog.ModbusLatencyInjected(_logger, DeviceId, delay is { } value ? value.TotalMilliseconds : 0);
    }

    /// <summary>静默丢请求：收到但不响应（触发客户端超时）。</summary>
    public void SetSilentDrop(bool enabled)
    {
        _silentDrop = enabled;
        SimulationLog.ModbusSilentDropInjected(_logger, DeviceId, enabled);
    }

    /// <summary>主动断开全部客户端连接（触发 ConnectionLost→重连）。</summary>
    public void DisconnectAllClients()
    {
        foreach (var (_, client) in _clients)
        {
            TryClose(client);
        }

        SimulationLog.ModbusDisconnectInjected(_logger, DeviceId, _clients.Count);
    }

    /// <summary>清除全部故障注入（异常/延迟/静默丢弃）并恢复设备运行状态。</summary>
    public void Resume()
    {
        lock (_runGate)
        {
            if (_stopCts.IsCancellationRequested)
            {
                _stopCts.Dispose();
                _stopCts = new CancellationTokenSource();
            }
            _running = true;
        }
        ClearExceptionInjections();
        SetConstantResponseDelay(null);
        _silentDrop = false;
        SimulationLog.ModbusResumed(_logger, DeviceId);
    }

    private void StartScripts(CancellationToken cancellationToken)
    {
        foreach (var toggle in _options.Toggles)
        {
            var area = toggle.Area;
            var address = toggle.Address;
            _scriptTasks.Add(Task.Run(() => ToggleLoopAsync(area, address, TimeSpan.FromMilliseconds(toggle.PeriodMs), cancellationToken), cancellationToken));
        }

        foreach (var counter in _options.Counters)
        {
            var area = counter.Area;
            var address = counter.Address;
            var step = counter.Step;
            _scriptTasks.Add(Task.Run(() => CounterLoopAsync(area, address, step, TimeSpan.FromMilliseconds(counter.PeriodMs), cancellationToken), cancellationToken));
        }
    }

    private async Task ToggleLoopAsync(ModbusArea area, ushort address, TimeSpan period, CancellationToken cancellationToken)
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

            switch (area)
            {
                case ModbusArea.Coil:
                    Coils[address] = !Coils[address];
                    break;
                case ModbusArea.DiscreteInput:
                    DiscreteInputs[address] = !DiscreteInputs[address];
                    break;
                default:
                    return; // 配置区域非法：剧本退出（启动配置校验已避免）。
            }
        }
    }

    private async Task CounterLoopAsync(ModbusArea area, ushort address, ushort step, TimeSpan period, CancellationToken cancellationToken)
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

            switch (area)
            {
                case ModbusArea.HoldingRegister:
                    HoldingRegisters[address] = (ushort)(HoldingRegisters[address] + step);
                    break;
                case ModbusArea.InputRegister:
                    InputRegisters[address] = (ushort)(InputRegisters[address] + step);
                    break;
                default:
                    return; // 配置区域非法：剧本退出（启动配置校验已避免）。
            }
        }
    }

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

            _clients[clientId] = client;
            _ = HandleClientAsync(client, clientId);
        }
    }

    private async Task HandleClientAsync(TcpClient client, int clientId)
    {
        try
        {
            var stream = client.GetStream();
            var receiveBuffer = new byte[4096];
            var frameBuffer = new byte[1024];
            var bufferedLength = 0;
            while (!_cts.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(receiveBuffer.AsMemory(0, receiveBuffer.Length), _cts.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    return;
                }

                if (bufferedLength + read > frameBuffer.Length)
                {
                    var grown = new byte[Math.Max(frameBuffer.Length * 2, bufferedLength + read)];
                    frameBuffer.AsSpan(0, bufferedLength).CopyTo(grown);
                    frameBuffer = grown;
                }

                receiveBuffer.AsSpan(0, read).CopyTo(frameBuffer.AsSpan(bufferedLength));
                bufferedLength += read;

                ReadOnlyMemory<byte> window = frameBuffer.AsMemory(0, bufferedLength);
                while (SimulationMbapCodec.TryDecode(ref window, out var frame))
                {
                    await HandleFrameAsync(stream, frame).ConfigureAwait(false);
                }

                var remaining = window.Length;
                var consumed = bufferedLength - remaining;
                if (consumed > 0)
                {
                    frameBuffer.AsSpan(consumed, remaining).CopyTo(frameBuffer.AsSpan(0, remaining));
                }

                bufferedLength = remaining;
            }
        }
        catch (Exception exception) when (
            exception is IOException or SocketException or ObjectDisposedException or OperationCanceledException or InvalidDataException)
        {
            // 客户端断开或服务器关闭：结束该连接处理。
        }
        finally
        {
            _clients.TryRemove(clientId, out _);
            client.Dispose();
        }
    }

    private async Task HandleFrameAsync(NetworkStream stream, MbapFrame frame)
    {
        // 拷贝 PDU：后续 await（延迟注入）不允许持有 Span。
        var payload = frame.Data.ToArray();
        if (_options.UnitId != 0 && frame.UnitId != _options.UnitId)
        {
            // UnitId 不匹配：静默丢弃，模拟网关无目标从站。
            SimulationLog.ModbusUnitIdMismatched(_logger, DeviceId, _options.UnitId, frame.UnitId);
            return;
        }

        var requestEpoch = Volatile.Read(ref _lifecycleEpoch);
        if (_silentDrop || !_running)
        {
            return;
        }

        TimeSpan? delay;
        lock (_injectionGate)
        {
            delay = _constantResponseDelay;
        }

        if (delay is { } responseDelay)
        {
            CancellationToken stopToken;
            lock (_runGate)
            {
                stopToken = _stopCts.Token;
            }

            try
            {
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, stopToken);
                await Task.Delay(responseDelay, linkedCts.Token).ConfigureAwait(false);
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

        var injectedExceptionCode = ResolveInjectedExceptionCode(frame.FunctionCode, payload);
        if (injectedExceptionCode is { } exceptionCode)
        {
            await WriteFrameAsync(
                stream,
                new MbapFrame(frame.TransactionId, frame.UnitId, (byte)(frame.FunctionCode | SimulationModbusFunctionCode.ExceptionMask), new byte[] { exceptionCode })).ConfigureAwait(false);
            return;
        }

        var start = payload.Length >= 2 ? ReadUInt16(payload, 0) : (ushort)0;
        var quantity = payload.Length >= 4 ? ReadUInt16(payload, 2) : (ushort)0;
        SlaveResponse? response = frame.FunctionCode switch
        {
            SimulationModbusFunctionCode.ReadCoils => ReadBits(Coils, start, quantity),
            SimulationModbusFunctionCode.ReadDiscreteInputs => ReadBits(DiscreteInputs, start, quantity),
            SimulationModbusFunctionCode.ReadHoldingRegisters => ReadRegisters(HoldingRegisters, start, quantity),
            SimulationModbusFunctionCode.ReadInputRegisters => ReadRegisters(InputRegisters, start, quantity),
            SimulationModbusFunctionCode.WriteSingleCoil => WriteSingleCoil(payload, start, requestEpoch),
            SimulationModbusFunctionCode.WriteSingleRegister => WriteSingleRegister(payload, start, requestEpoch),
            SimulationModbusFunctionCode.WriteMultipleCoils => WriteMultipleCoils(payload, start, quantity, requestEpoch),
            SimulationModbusFunctionCode.WriteMultipleRegisters => WriteMultipleRegisters(payload, start, quantity, requestEpoch),
            _ => null,
        };

        if (response is null)
        {
            response = new SlaveResponse(new byte[] { SimulationModbusExceptionCode.IllegalFunction }, IsException: true);
        }

        var actual = response.Value;
        var functionCode = actual.IsException
            ? (byte)(frame.FunctionCode | SimulationModbusFunctionCode.ExceptionMask)
            : frame.FunctionCode;
        await WriteFrameAsync(
            stream, new MbapFrame(frame.TransactionId, frame.UnitId, functionCode, actual.Data)).ConfigureAwait(false);
    }

    /// <summary>解析命中的注入异常码：全局 &gt; 规则表（先注册先匹配）。</summary>
    private byte? ResolveInjectedExceptionCode(byte functionCode, byte[] payload)
    {
        lock (_injectionGate)
        {
            if (_globalExceptionCode is { } globalCode)
            {
                return globalCode;
            }

            var address = payload.Length >= 2 ? ReadUInt16(payload, 0) : (ushort?)null;
            foreach (var rule in _exceptionRules)
            {
                if (rule.FunctionCode is { } expectedFunctionCode && expectedFunctionCode != functionCode)
                {
                    continue;
                }

                if (rule.Address is { } expectedAddress && expectedAddress != address)
                {
                    continue;
                }

                return rule.ExceptionCode;
            }

            return null;
        }
    }

    private static SlaveResponse ReadBits(bool[] area, ushort start, ushort quantity)
    {
        if (quantity is < 1 or > SimulationModbusFunctionCode.MaxReadBitCount || (uint)start + quantity > 0x10000)
        {
            return new SlaveResponse([SimulationModbusExceptionCode.IllegalDataAddress], IsException: true);
        }

        var bits = new bool[quantity];
        Array.Copy(area, start, bits, 0, quantity);
        var bytes = SimulationMbapCodec.PackBits(bits);
        var data = new byte[1 + bytes.Length];
        data[0] = (byte)bytes.Length;
        bytes.CopyTo(data, 1);
        return new SlaveResponse(data, IsException: false);
    }

    private static SlaveResponse ReadRegisters(ushort[] area, ushort start, ushort quantity)
    {
        if (quantity is < 1 or > SimulationModbusFunctionCode.MaxReadRegisterCount || (uint)start + quantity > 0x10000)
        {
            return new SlaveResponse([SimulationModbusExceptionCode.IllegalDataAddress], IsException: true);
        }

        var data = new byte[1 + quantity * 2];
        data[0] = (byte)(quantity * 2);
        for (var index = 0; index < quantity; index++)
        {
            WriteUInt16(data, 1 + index * 2, area[start + index]);
        }

        return new SlaveResponse(data, IsException: false);
    }

    private SlaveResponse WriteSingleCoil(ReadOnlySpan<byte> payload, ushort address, long requestEpoch)
    {
        lock (_runGate)
        {
            if (!_running || _lifecycleEpoch != requestEpoch)
            {
                return new SlaveResponse([SimulationModbusExceptionCode.ServerDeviceFailure], IsException: true);
            }

            Coils[address] = ReadUInt16(payload, 2) == 0xFF00;
            return EchoAddressValue(payload);
        }
    }

    private SlaveResponse WriteSingleRegister(ReadOnlySpan<byte> payload, ushort address, long requestEpoch)
    {
        lock (_runGate)
        {
            if (!_running || _lifecycleEpoch != requestEpoch)
            {
                return new SlaveResponse([SimulationModbusExceptionCode.ServerDeviceFailure], IsException: true);
            }

            HoldingRegisters[address] = ReadUInt16(payload, 2);
            return EchoAddressValue(payload);
        }
    }

    private SlaveResponse WriteMultipleCoils(ReadOnlySpan<byte> payload, ushort start, ushort quantity, long requestEpoch)
    {
        lock (_runGate)
        {
            if (!_running || _lifecycleEpoch != requestEpoch)
            {
                return new SlaveResponse([SimulationModbusExceptionCode.ServerDeviceFailure], IsException: true);
            }

            for (var index = 0; index < quantity; index++)
            {
                Coils[start + index] = (payload[5 + (index >> 3)] >> (index & 7) & 1) != 0;
            }

            return EchoAddressValue(payload);
        }
    }

    private SlaveResponse WriteMultipleRegisters(ReadOnlySpan<byte> payload, ushort start, ushort quantity, long requestEpoch)
    {
        lock (_runGate)
        {
            if (!_running || _lifecycleEpoch != requestEpoch)
            {
                return new SlaveResponse([SimulationModbusExceptionCode.ServerDeviceFailure], IsException: true);
            }

            for (var index = 0; index < quantity; index++)
            {
                HoldingRegisters[start + index] = ReadUInt16(payload, 5 + index * 2);
            }

            return EchoAddressValue(payload);
        }
    }

    private readonly record struct SlaveResponse(byte[] Data, bool IsException);

    private static SlaveResponse EchoAddressValue(ReadOnlySpan<byte> payload) =>
        new([payload[0], payload[1], payload[2], payload[3]], IsException: false);

    private static async Task WriteFrameAsync(NetworkStream stream, MbapFrame frame) =>
        await stream.WriteAsync(SimulationMbapCodec.Encode(frame)).ConfigureAwait(false);

    private static ushort ReadUInt16(ReadOnlySpan<byte> buffer, int offset) =>
        (ushort)((buffer[offset] << 8) | buffer[offset + 1]);

    private static void WriteUInt16(byte[] buffer, int offset, ushort value)
    {
        buffer[offset] = (byte)(value >> 8);
        buffer[offset + 1] = (byte)value;
    }

    private static IPAddress ParseHost(string host) =>
        IPAddress.TryParse(host, out var address)
            ? address
            : throw new InvalidOperationException($"模拟器不支持的主机地址（仅 IP）：{host}");

    private static void TryClose(TcpClient client)
    {
        try
        {
            client.Close();
        }
        catch (SocketException)
        {
            // 已断开的客户端：忽略。
        }
    }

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
        await _acceptLoop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        foreach (var (_, client) in _clients)
        {
            client.Dispose();
        }

        foreach (var scriptTask in _scriptTasks)
        {
            await scriptTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _cts.Dispose();
        lock (_runGate)
        {
            _stopCts.Dispose();
        }
        _listener.Stop();
        SimulationLog.ModbusStopped(_logger, DeviceId);
    }
}
