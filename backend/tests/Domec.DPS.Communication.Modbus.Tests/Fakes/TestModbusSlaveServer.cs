using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Domec.DPS.Communication.Modbus.Mbap;

namespace Domec.DPS.Communication.Modbus.Tests.Fakes;

/// <summary>
/// 测试从站收到的请求记录（断言到达顺序/合并读取用）。
/// 读请求：Argument = 数量；写单请求（FC 05/06）：Argument = 写入值；写多请求（FC 0F/10）：Argument = 数量。
/// </summary>
internal sealed record SlaveRequestRecord(byte FunctionCode, ushort Address, ushort Argument)
{
    public override string ToString() => $"FC=0x{FunctionCode:X2} Address={Address} Arg={Argument}";
}

/// <summary>
/// 进程内 Modbus TCP 测试从站（Task 12 模拟器雏形，文档 #58.2 集成覆盖）：
/// TcpListener + MBAP 解码 + 内存 Coil/Register 映射；
/// 可配置异常码注入、延迟响应脚本、静默丢请求与主动断连。
/// </summary>
internal sealed class TestModbusSlaveServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<int, TcpClient> _clients = new();
    private readonly ConcurrentQueue<TimeSpan> _responseDelays = new();
    private readonly object _idGate = new();
    private Task _acceptLoop = Task.CompletedTask;
    private int _injectedExceptionCode = -1; // -1 = 未注入；0~255 = 注入的异常码
    private volatile bool _silentDrop;
    private int _clientIdSeed;

    public ushort[] HoldingRegisters { get; } = new ushort[65536];

    public ushort[] InputRegisters { get; } = new ushort[65536];

    public bool[] Coils { get; } = new bool[65536];

    public bool[] DiscreteInputs { get; } = new bool[65536];

    /// <summary>按到达顺序记录的请求（写顺序/合并读断言）。</summary>
    public ConcurrentQueue<SlaveRequestRecord> ReceivedRequests { get; } = new();

    /// <summary>监听 127.0.0.1 随机端口并启动。</summary>
    public static async Task<TestModbusSlaveServer> StartAsync()
    {
        var server = new TestModbusSlaveServer();
        server._listener.Start();
        server._acceptLoop = Task.Run(server.AcceptLoopAsync);
        await Task.Yield();
        return server;
    }

    /// <summary>实际监听端口。</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>注入异常码：所有后续请求以 功能码|0x80 + 异常码 响应；null 恢复正常。</summary>
    public void InjectException(byte? code) =>
        Volatile.Write(ref _injectedExceptionCode, code is { } value ? value : -1);

    /// <summary>静默丢请求：收到但不响应（触发客户端超时）。</summary>
    public void SetSilentDrop(bool enabled) => _silentDrop = enabled;

    /// <summary>脚本化延迟：队列为空则立即响应（用于“超时→迟到响应孤儿”场景）。</summary>
    public void DelayNextResponses(int count, TimeSpan delay)
    {
        for (var index = 0; index < count; index++)
        {
            _responseDelays.Enqueue(delay);
        }
    }

    /// <summary>主动断开全部客户端连接（触发 ConnectionLost→重连→Epoch+1）。</summary>
    public void DisconnectAllClients()
    {
        foreach (var (_, client) in _clients)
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
    }

    private TestModbusSlaveServer() => _listener = new TcpListener(IPAddress.Loopback, 0);

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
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
                var read = await stream.ReadAsync(receiveBuffer.AsMemory(0, receiveBuffer.Length), _cts.Token);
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
                while (MbapCodec.TryDecode(ref window, out var frame))
                {
                    await HandleFrameAsync(stream, frame);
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
        // 拷贝 PDU：后续 await（延迟/异常注入）不允许持有 Span。
        var payload = frame.Data.ToArray();
        var start = payload.Length >= 2 ? ReadUInt16(payload, 0) : (ushort)0;
        var quantity = payload.Length >= 4 ? ReadUInt16(payload, 2) : (ushort)0;
        ReceivedRequests.Enqueue(new SlaveRequestRecord(frame.FunctionCode, start, quantity));
        if (_silentDrop)
        {
            return;
        }

        if (_responseDelays.TryDequeue(out var delay))
        {
            await Task.Delay(delay);
        }

        var injectedExceptionCode = Volatile.Read(ref _injectedExceptionCode);
        if (injectedExceptionCode >= 0)
        {
            await WriteFrameAsync(
                stream,
                new MbapFrame(frame.TransactionId, frame.UnitId, (byte)(frame.FunctionCode | 0x80), new byte[] { (byte)injectedExceptionCode }));
            return;
        }

        SlaveResponse? response = frame.FunctionCode switch
        {
            ModbusFunctionCode.ReadCoils => ReadBits(Coils, start, quantity),
            ModbusFunctionCode.ReadDiscreteInputs => ReadBits(DiscreteInputs, start, quantity),
            ModbusFunctionCode.ReadHoldingRegisters => ReadRegisters(HoldingRegisters, start, quantity),
            ModbusFunctionCode.ReadInputRegisters => ReadRegisters(InputRegisters, start, quantity),
            ModbusFunctionCode.WriteSingleCoil => WriteSingleCoil(payload, start),
            ModbusFunctionCode.WriteSingleRegister => WriteSingleRegister(payload, start),
            ModbusFunctionCode.WriteMultipleCoils => WriteMultipleCoils(payload, start, quantity),
            ModbusFunctionCode.WriteMultipleRegisters => WriteMultipleRegisters(payload, start, quantity),
            _ => null,
        };

        if (response is null)
        {
            response = new SlaveResponse([ModbusExceptionCode.IllegalFunction], IsException: true);
        }

        var actual = response.Value;
        var functionCode = actual.IsException
            ? (byte)(frame.FunctionCode | 0x80)
            : frame.FunctionCode;
        await WriteFrameAsync(
            stream, new MbapFrame(frame.TransactionId, frame.UnitId, functionCode, actual.Data));
    }

    private static SlaveResponse ReadBits(bool[] area, ushort start, ushort quantity)
    {
        if (quantity is < 1 or > ModbusFunctionCode.MaxReadBitCount || (uint)start + quantity > 0x10000)
        {
            return new SlaveResponse([ModbusExceptionCode.IllegalDataAddress], IsException: true);
        }

        var bits = new bool[quantity];
        Array.Copy(area, start, bits, 0, quantity);
        var bytes = MbapRequests.PackBits(bits);
        var data = new byte[1 + bytes.Length];
        data[0] = (byte)bytes.Length;
        bytes.CopyTo(data, 1);
        return new SlaveResponse(data, IsException: false);
    }

    private static SlaveResponse ReadRegisters(ushort[] area, ushort start, ushort quantity)
    {
        if (quantity is < 1 or > ModbusFunctionCode.MaxReadRegisterCount || (uint)start + quantity > 0x10000)
        {
            return new SlaveResponse([ModbusExceptionCode.IllegalDataAddress], IsException: true);
        }

        var data = new byte[1 + quantity * 2];
        data[0] = (byte)(quantity * 2);
        for (var index = 0; index < quantity; index++)
        {
            WriteUInt16(data, 1 + index * 2, area[start + index]);
        }

        return new SlaveResponse(data, IsException: false);
    }

    private SlaveResponse WriteSingleCoil(ReadOnlySpan<byte> payload, ushort address)
    {
        Coils[address] = ReadUInt16(payload, 2) == 0xFF00;
        return EchoAddressValue(payload);
    }

    private SlaveResponse WriteSingleRegister(ReadOnlySpan<byte> payload, ushort address)
    {
        HoldingRegisters[address] = ReadUInt16(payload, 2);
        return EchoAddressValue(payload);
    }

    private SlaveResponse WriteMultipleCoils(ReadOnlySpan<byte> payload, ushort start, ushort quantity)
    {
        for (var index = 0; index < quantity; index++)
        {
            Coils[start + index] = (payload[5 + (index >> 3)] >> (index & 7) & 1) != 0;
        }

        return EchoAddressValue(payload);
    }

    private SlaveResponse WriteMultipleRegisters(ReadOnlySpan<byte> payload, ushort start, ushort quantity)
    {
        for (var index = 0; index < quantity; index++)
        {
            HoldingRegisters[start + index] = ReadUInt16(payload, 5 + index * 2);
        }

        return EchoAddressValue(payload);
    }

    private readonly record struct SlaveResponse(byte[] Data, bool IsException);

    private static SlaveResponse EchoAddressValue(ReadOnlySpan<byte> payload) =>
        new([payload[0], payload[1], payload[2], payload[3]], IsException: false);

    private static async Task WriteFrameAsync(NetworkStream stream, MbapFrame frame) =>
        await stream.WriteAsync(MbapCodec.Encode(frame));

    private static ushort ReadUInt16(ReadOnlySpan<byte> buffer, int offset) =>
        (ushort)((buffer[offset] << 8) | buffer[offset + 1]);

    private static void WriteUInt16(byte[] buffer, int offset, ushort value)
    {
        buffer[offset] = (byte)(value >> 8);
        buffer[offset + 1] = (byte)value;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        await _acceptLoop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        foreach (var (_, client) in _clients)
        {
            client.Dispose();
        }

        _cts.Dispose();
        _listener.Stop();
    }

    private int _disposed;
}
