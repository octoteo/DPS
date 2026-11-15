using System.Globalization;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Modbus.Mbap;
using Domec.DPS.Communication.Modbus.Planning;
using Domec.DPS.Communication.Modbus.Values;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.Modbus;

/// <summary>
/// Modbus TCP 连接（文档 #25/#37）：
/// - 长连接 TcpClient + 单写多读 Socket：发送侧 SemaphoreSlim 串行化保证请求顺序，
///   接收循环按 TransactionId 配对在途 TaskCompletionSource（并发请求安全但发送有序）；
/// - 超时（RequestTimeoutMs）→ TimedOut 并放弃事务，迟到响应按孤儿丢弃并日志；
/// - 断线 → ConnectionEvents 通知 Runtime（ConnectionLost），Epoch 由 Driver 在重建连接时递增；
/// - Observe = 受控周期读（文档 #12/#25.1）：按 ReadPlanner 合并扫描计划轮询，
///   无设备源时间戳（SourceTimestamp = null，文档 #29）。
/// </summary>
internal sealed class ModbusTcpConnection : IProtocolConnection, IRuntimePolledObservationConnection
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly byte _unitId;
    private readonly int _requestTimeoutMs;
    private readonly int _pollIntervalMs;
    private readonly int _mergeGap;
    private readonly long _epoch;
    private readonly string _deviceId;
    private readonly ILogger _logger;

    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _invokeGate = new(1, 1);
    private readonly object _pendingGate = new();
    private readonly Dictionary<ushort, TaskCompletionSource<MbapFrame>> _pending = new();
    private readonly Channel<ProtocolConnectionEvent> _events = Channel.CreateUnbounded<ProtocolConnectionEvent>();
    private readonly CancellationTokenSource _receiveCts = new();
    private readonly object _lifeGate = new();

    private Task _receiveLoop = Task.CompletedTask;
    private int _state = (int)ProtocolConnectionState.Connected;
    private string _lossReason = "连接已关闭";
    private ushort _transactionId;
    private bool _disposed;

    public ModbusTcpConnection(
        TcpClient client,
        long epoch,
        byte unitId,
        string deviceId,
        int requestTimeoutMs,
        int pollIntervalMs,
        int mergeGap,
        ILogger logger)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _stream = client.GetStream();
        _epoch = epoch;
        _unitId = unitId;
        _deviceId = deviceId ?? throw new ArgumentNullException(nameof(deviceId));
        _requestTimeoutMs = requestTimeoutMs <= 0 ? throw new ArgumentOutOfRangeException(nameof(requestTimeoutMs)) : requestTimeoutMs;
        _pollIntervalMs = pollIntervalMs <= 0 ? throw new ArgumentOutOfRangeException(nameof(pollIntervalMs)) : pollIntervalMs;
        _mergeGap = mergeGap;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _receiveLoop = Task.Run(ReceiveLoopAsync);
    }

    public ProtocolConnectionState State => (ProtocolConnectionState)Volatile.Read(ref _state);

    public long CurrentEpoch => _epoch;

    public ChannelReader<ProtocolConnectionEvent> ConnectionEvents => _events.Reader;

    /// <inheritdoc />
    public TimeSpan ObservationPollInterval => TimeSpan.FromMilliseconds(_pollIntervalMs);

    /// <summary>连接是否仍可用（原语前置检查）。</summary>
    private bool IsConnected => State == ProtocolConnectionState.Connected;

    public async ValueTask<ProtocolOperationResult> ReadPointAsync(
        CompiledPointBinding binding,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);
        var tag = ResolvePointTag(binding);
        if (!IsConnected)
        {
            return LostResult();
        }

        try
        {
            object value;
            if (tag.IsBitArea)
            {
                var functionCode = tag.Area == ModbusArea.Coil
                    ? ModbusFunctionCode.ReadCoils
                    : ModbusFunctionCode.ReadDiscreteInputs;
                var frame = await TransactAsync(
                    functionCode,
                    BuildReadRequest(functionCode, tag.Address, 1),
                    cancellationToken);
                value = ParseSingleBit(frame, functionCode);
            }
            else
            {
                var functionCode = tag.Area == ModbusArea.HoldingRegister
                    ? ModbusFunctionCode.ReadHoldingRegisters
                    : ModbusFunctionCode.ReadInputRegisters;
                var frame = await TransactAsync(
                    functionCode,
                    BuildReadRequest(functionCode, tag.Address, tag.RegisterCount),
                    cancellationToken);
                value = ParseSingleValue(frame, functionCode, tag);
            }

            if (!TryCastPointValue(binding, value, out var castValue, out var castError))
            {
                return RejectResult(castError!);
            }

            return SuccessResult(castValue);
        }
        catch (ModbusExceptionResponseException exception)
        {
            return RemoteExceptionResult(exception);
        }
        catch (ModbusResponseFormatException exception)
        {
            return RejectResult(exception.Message);
        }
        catch (ModbusTransactionTimeoutException)
        {
            return TimedOutResult();
        }
        catch (DeviceIoException exception) when (exception.FaultKind == DeviceIoFaultKind.Disconnected)
        {
            return LostResult();
        }
    }

    public async ValueTask<ProtocolOperationResult> WritePointAsync(
        CompiledPointBinding binding,
        object? value,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);
        var tag = ResolvePointTag(binding);
        if (!IsConnected)
        {
            return LostResult();
        }

        if (value is null)
        {
            return RejectResult($"点位 {binding.PointKey} 写入值为空");
        }

        try
        {
            switch (tag.Area)
            {
                case ModbusArea.Coil:
                {
                    var bit = Convert.ToBoolean(value, CultureInfo.InvariantCulture);
                    var frame = await TransactAsync(
                        ModbusFunctionCode.WriteSingleCoil,
                        MbapRequests.BuildWriteSingleCoil(tag.Address, bit),
                        cancellationToken);
                    MbapRequests.ThrowIfExceptionResponse(frame, ModbusFunctionCode.WriteSingleCoil);
                    MbapRequests.ParseWriteSingleResponse(frame, ModbusFunctionCode.WriteSingleCoil, tag.Address);
                    return SuccessResult(bit);
                }

                case ModbusArea.HoldingRegister:
                {
                    var words = ModbusValueCodec.EncodeWords(value, tag.ValueType, tag.WordOrder);
                    if (words.Length == 1)
                    {
                        var frame = await TransactAsync(
                            ModbusFunctionCode.WriteSingleRegister,
                            MbapRequests.BuildWriteSingleRegister(tag.Address, words[0]),
                            cancellationToken);
                        MbapRequests.ThrowIfExceptionResponse(frame, ModbusFunctionCode.WriteSingleRegister);
                        MbapRequests.ParseWriteSingleResponse(frame, ModbusFunctionCode.WriteSingleRegister, tag.Address);
                    }
                    else
                    {
                        // 32 位值两寄存器必须整体写入（FC 10），避免读侧读到半更新值。
                        var frame = await TransactAsync(
                            ModbusFunctionCode.WriteMultipleRegisters,
                            MbapRequests.BuildWriteMultipleRegisters(tag.Address, words),
                            cancellationToken);
                        MbapRequests.ThrowIfExceptionResponse(frame, ModbusFunctionCode.WriteMultipleRegisters);
                        MbapRequests.ParseWriteMultipleResponse(frame, ModbusFunctionCode.WriteMultipleRegisters, tag.Address, (ushort)words.Length);
                    }

                    return SuccessResult(value);
                }

                case ModbusArea.DiscreteInput:
                    return RejectResult("DiscreteInput 为只读区域，不支持写入");

                case ModbusArea.InputRegister:
                    return RejectResult("InputRegister 为只读区域，不支持写入");

                default:
                    return RejectResult($"未知 Modbus 区域：{tag.Area}");
            }
        }
        catch (ModbusExceptionResponseException exception)
        {
            return RemoteExceptionResult(exception);
        }
        catch (ModbusResponseFormatException exception)
        {
            return RejectResult(exception.Message);
        }
        catch (ModbusTransactionTimeoutException)
        {
            return TimedOutResult();
        }
        catch (DeviceIoException exception) when (exception.FaultKind == DeviceIoFaultKind.Disconnected)
        {
            return LostResult();
        }
        catch (Exception exception) when (exception is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            return RejectResult($"点位 {binding.PointKey} 写入值 {value} 无法转换为 {tag.ValueType}：{exception.Message}");
        }
    }

    /// <summary>
    /// Invoke = Write Sequence（文档 #12）：按绑定预定义的寄存器地址序列顺序写入。
    /// 请求值支持 ushort 字序列（与地址一一对应）或标量（ushort/short/uint/int/float，
    /// 按类型展开为字后逐地址写入，字序固定 HighLow——操作绑定不携带 wordOrder）。
    /// 序列持有 _invokeGate：防止并发 Invoke 的写序列交错破坏顺序语义（文档 #37）。
    /// </summary>
    public async ValueTask<ProtocolOperationResult> InvokeOperationAsync(
        CompiledOperationBinding binding,
        object? request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (binding.Tag is not ModbusOperationTag tag)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"操作 {binding.OperationKey} 缺少 Modbus 编译 Tag（WriteSequence）");
        }

        if (!IsConnected)
        {
            return LostResult();
        }

        if (request is null)
        {
            return RejectResult($"操作 {binding.OperationKey} Invoke 缺少写入值");
        }

        await _invokeGate.WaitAsync(cancellationToken);
        try
        {
            // Unit 请求或声明了常量字值序列的命令（如命令字 1=Start/2=Stop/3=Reset/1=Trigger，文档 #12）：
            // 优先使用绑定声明的常量字值序列，否则尝试将请求值编码为寄存器字。
            IReadOnlyList<ushort>? words = tag.ConstantWords ?? (request is Unit ? null : TryEncodeInvokeWords(request));
            if (words is null)
            {
                return RejectResult(
                    request is Unit
                        ? $"操作 {binding.OperationKey} 为 Unit 请求但绑定未声明 writeValues（常量字值序列），无法确定写入字"
                        : $"操作 {binding.OperationKey} Invoke 请求值类型不支持：{request.GetType().Name}（支持 ushort 字序列或 ushort/short/uint/int/float 标量）");
            }

            if (words.Count != tag.RegisterAddresses.Count)
            {
                return RejectResult($"操作 {binding.OperationKey} 写序列长度不匹配：绑定 {tag.RegisterAddresses.Count} 寄存器，请求 {words.Count} 字");
            }

            try
            {
                for (var index = 0; index < words.Count; index++)
                {
                    var frame = await TransactAsync(
                        ModbusFunctionCode.WriteSingleRegister,
                        MbapRequests.BuildWriteSingleRegister(tag.RegisterAddresses[index], words[index]),
                        cancellationToken);
                    MbapRequests.ThrowIfExceptionResponse(frame, ModbusFunctionCode.WriteSingleRegister);
                    MbapRequests.ParseWriteSingleResponse(
                        frame, ModbusFunctionCode.WriteSingleRegister, tag.RegisterAddresses[index]);
                }
            }
            catch (ModbusExceptionResponseException exception)
            {
                return RemoteExceptionResult(exception);
            }
            catch (ModbusResponseFormatException exception)
            {
                return RejectResult(exception.Message);
            }
            catch (ModbusTransactionTimeoutException)
            {
                return TimedOutResult();
            }
            catch (DeviceIoException exception) when (exception.FaultKind == DeviceIoFaultKind.Disconnected)
            {
                return LostResult();
            }

            return SuccessResult(request);
        }
        finally
        {
            _invokeGate.Release();
        }
    }

    public async IAsyncEnumerable<ProtocolNotification> StartObservationAsync(
        IReadOnlyCollection<CompiledPointBinding> bindings,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bindings);

        // 只轮询 Binding/Profile 声明观察的数据（文档 #25.1）；无观察点则流立即结束。
        var plan = ModbusReadPlanner.BuildPlan(bindings, _unitId, _mergeGap);
        if (plan.Count == 0)
        {
            yield break;
        }

        while (IsConnected && !cancellationToken.IsCancellationRequested)
        {
            var cycleStart = DateTimeOffset.UtcNow;
            foreach (var group in plan)
            {
                List<ProtocolNotification> notifications;
                try
                {
                    notifications = await ReadGroupOnceAsync(group, cancellationToken);
                }
                catch (ModbusExceptionResponseException exception)
                {
                    notifications = BadNotifications(group, exception.Message);
                }
                catch (ModbusResponseFormatException exception)
                {
                    notifications = BadNotifications(group, exception.Message);
                }
                catch (ModbusTransactionTimeoutException exception)
                {
                    notifications = BadNotifications(group, exception.Message);
                }
                catch (DeviceIoException exception) when (exception.FaultKind == DeviceIoFaultKind.Disconnected)
                {
                    // 连接丢失：观察流结束（契约：连接丢失/取消时流结束），由 ConnectionEvents 通知 Runtime。
                    yield break;
                }

                foreach (var notification in notifications)
                {
                    yield return notification;
                }
            }

            var elapsed = DateTimeOffset.UtcNow - cycleStart;
            var remaining = TimeSpan.FromMilliseconds(_pollIntervalMs) - elapsed;
            if (remaining > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(remaining, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    yield break;
                }
            }
        }
    }

    public ValueTask CloseAsync(CancellationToken cancellationToken)
    {
        TransitionToClosed("本地关闭（CloseAsync）");
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        TransitionToClosed("本地关闭（Dispose）");
        try
        {
            await _receiveLoop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        catch (OperationCanceledException)
        {
            // 接收循环已取消：正常路径。
        }

        _receiveCts.Dispose();
        // 持锁后直接 Dispose：阻止新发送者进入，在途发送已因连接关闭快速失败。
        await _sendLock.WaitAsync().ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _sendLock.Dispose();
        _invokeGate.Dispose();
        _stream.Dispose();
        _client.Dispose();
    }

    /// <summary>单组扫描读：一次请求取回整组并解包为各点通知（无源时间戳，文档 #29）。</summary>
    private async Task<List<ProtocolNotification>> ReadGroupOnceAsync(
        ModbusScanGroup group,
        CancellationToken cancellationToken)
    {
        var functionCode = GetReadFunctionCode(group.Area);
        var frame = await TransactAsync(
            functionCode,
            BuildReadRequest(functionCode, group.StartAddress, group.Quantity),
            cancellationToken);
        MbapRequests.ThrowIfExceptionResponse(frame, functionCode);

        List<ProtocolNotification> notifications = new(group.Points.Count);
        if (group.Area is ModbusArea.Coil or ModbusArea.DiscreteInput)
        {
            var bits = MbapRequests.ParseReadBitsResponse(frame, functionCode, group.Quantity);
            foreach (var binding in group.Points)
            {
                var tag = RequirePointTag(binding);
                notifications.Add(CreateNotification(
                    binding.PointKey,
                    bits[tag.Address - group.StartAddress],
                    DeviceQuality.Good));
            }
        }
        else
        {
            var words = MbapRequests.ParseReadRegistersResponse(frame, functionCode, group.Quantity);
            var payload = new byte[words.Length * 2];
            for (var index = 0; index < words.Length; index++)
            {
                payload[index * 2] = (byte)(words[index] >> 8);
                payload[index * 2 + 1] = (byte)words[index];
            }

            foreach (var binding in group.Points)
            {
                var tag = RequirePointTag(binding);
                var offsetBytes = (tag.Address - group.StartAddress) * 2;
                var value = ModbusValueCodec.Decode(
                    payload.AsSpan(offsetBytes, tag.RegisterCount * 2),
                    tag.ValueType,
                    tag.WordOrder);
                if (!TryCastPointValue(binding, value, out var castValue, out _))
                {
                    notifications.Add(CreateNotification(binding.PointKey, null, DeviceQuality.Bad));
                    continue;
                }
                notifications.Add(CreateNotification(binding.PointKey, castValue, DeviceQuality.Good));
            }
        }

        return notifications;
    }

    private ProtocolNotification CreateNotification(string pointKey, object? value, DeviceQuality quality) =>
        new(pointKey, value, quality, CurrentEpoch, SourceTimestamp: null, ReceivedAt: DateTimeOffset.UtcNow);

    /// <summary>整组 Bad 通知（超时/异常/格式错误：只报事实，旧值 Stale 化由 Runtime/StateStore 处理）。</summary>
    private List<ProtocolNotification> BadNotifications(ModbusScanGroup group, string status)
    {
        ModbusLog.ScanGroupFailed(
            _logger, _deviceId, group.Area.ToString(), group.StartAddress, group.Quantity, status);
        List<ProtocolNotification> notifications = new(group.Points.Count);
        foreach (var binding in group.Points)
        {
            notifications.Add(CreateNotification(binding.PointKey, null, DeviceQuality.Bad) with { ProtocolStatus = status });
        }

        return notifications;
    }

    /// <summary>
    /// 单事务：分配事务号 → 注册在途表 → 发送（发送锁内，保证请求顺序，文档 #37）→ 等待配对响应或超时。
    /// 超时放弃事务（从在途表移除），迟到响应由接收循环按孤儿丢弃。
    /// </summary>
    private async Task<MbapFrame> TransactAsync(byte functionCode, byte[] pdu, CancellationToken cancellationToken)
    {
        ushort transactionId;
        TaskCompletionSource<MbapFrame> completion;
        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            ThrowIfNotConnected();
            transactionId = ++_transactionId;
            completion = new TaskCompletionSource<MbapFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_pendingGate)
            {
                _pending[transactionId] = completion;
            }

            var encoded = MbapCodec.Encode(new MbapFrame(transactionId, _unitId, functionCode, pdu));
            try
            {
                await _stream.WriteAsync(encoded, cancellationToken);
            }
            catch
            {
                RemovePending(transactionId);
                throw;
            }
        }
        finally
        {
            _sendLock.Release();
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(_requestTimeoutMs));
            return await completion.Task.WaitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            if (RemovePending(transactionId) is not null)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                // 请求超时：放弃事务，迟到响应按孤儿丢弃（文档 #37 超时语义）。
                ModbusLog.TransactionTimedOut(_logger, _deviceId, transactionId, _requestTimeoutMs);
                throw new ModbusTransactionTimeoutException(_requestTimeoutMs);
            }

            // 在途表已无本事务：连接丢失路径已将 TCS 置为 DeviceIoException，直接上抛。
            throw;
        }
    }

    private async Task ReceiveLoopAsync()
    {
        var receiveBuffer = new byte[4096];
        var frameBuffer = new byte[1024];
        var bufferedLength = 0;
        try
        {
            while (true)
            {
                var read = await _stream.ReadAsync(receiveBuffer.AsMemory(0, receiveBuffer.Length), _receiveCts.Token);
                if (read == 0)
                {
                    TransitionToClosed("对端关闭连接（EOF）");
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

                // 粘包安全解码：可解即解，不足一帧留在缓冲区等待后续字节。
                ReadOnlyMemory<byte> window = frameBuffer.AsMemory(0, bufferedLength);
                while (MbapCodec.TryDecode(ref window, out var frame))
                {
                    Dispatch(frame);
                }

                var remaining = window.Length;
                var consumedBytes = bufferedLength - remaining;
                if (consumedBytes > 0)
                {
                    frameBuffer.AsSpan(consumedBytes, remaining).CopyTo(frameBuffer.AsSpan(0, remaining));
                }

                bufferedLength = remaining;
            }
        }
        catch (OperationCanceledException)
        {
            // 本地关闭（CloseAsync/Dispose）触发 _receiveCts：状态已由关闭方转移。
        }
        catch (InvalidDataException exception)
        {
            TransitionToClosed($"MBAP 帧损坏：{exception.Message}");
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
        {
            TransitionToClosed($"接收异常：{exception.Message}");
        }
    }

    /// <summary>按 TransactionId 配对在途事务；无配对按孤儿丢弃并日志。</summary>
    private void Dispatch(in MbapFrame frame)
    {
        TaskCompletionSource<MbapFrame>? completion = null;
        lock (_pendingGate)
        {
            if (_pending.Remove(frame.TransactionId, out var pending))
            {
                completion = pending;
            }
        }

        if (completion is null)
        {
            ModbusLog.OrphanResponseDropped(_logger, _deviceId, frame.TransactionId);
            return;
        }

        completion.TrySetResult(frame);
    }

    private TaskCompletionSource<MbapFrame>? RemovePending(ushort transactionId)
    {
        lock (_pendingGate)
        {
            if (_pending.Remove(transactionId, out var completion))
            {
                return completion;
            }
        }

        return null;
    }

    /// <summary>连接终结（丢失/关闭，幂等）：通知事件流、完结通道、失败全部在途事务、停止接收。</summary>
    private void TransitionToClosed(string reason)
    {
        List<TaskCompletionSource<MbapFrame>> abandoned;
        lock (_lifeGate)
        {
            if (State == ProtocolConnectionState.Closed)
            {
                return;
            }

            Volatile.Write(ref _state, (int)ProtocolConnectionState.Closed);
            _lossReason = reason;
            lock (_pendingGate)
            {
                abandoned = [.. _pending.Values];
                _pending.Clear();
            }
        }

        ModbusLog.ConnectionLost(_logger, _deviceId, reason);
        _events.Writer.TryWrite(new ProtocolConnectionEvent(DateTimeOffset.UtcNow, reason));
        _events.Writer.TryComplete();
        var fault = new DeviceIoException(DeviceIoFaultKind.Disconnected, $"Modbus 连接丢失：{reason}");
        foreach (var completion in abandoned)
        {
            completion.TrySetException(fault);
        }

        _receiveCts.Cancel();
    }

    private void ThrowIfNotConnected()
    {
        if (!IsConnected)
        {
            throw new DeviceIoException(DeviceIoFaultKind.Disconnected, $"Modbus 连接不可用：{_lossReason}");
        }
    }

    private static ModbusPointTag ResolvePointTag(CompiledPointBinding binding) =>
        binding.Tag as ModbusPointTag ??
        throw new DeviceIoException(
            DeviceIoFaultKind.ConfigurationError,
            $"点位 {binding.PointKey} 缺少 Modbus 编译 Tag（实际 {binding.Tag?.GetType().Name ?? "null"}）");

    private static ModbusPointTag RequirePointTag(CompiledPointBinding binding) =>
        binding.Tag as ModbusPointTag ??
        throw new DeviceIoException(
            DeviceIoFaultKind.ConfigurationError,
            $"点位 {binding.PointKey} 缺少 Modbus 编译 Tag（扫描计划应已校验）");

    private static byte GetReadFunctionCode(ModbusArea area) => area switch
    {
        ModbusArea.Coil => ModbusFunctionCode.ReadCoils,
        ModbusArea.DiscreteInput => ModbusFunctionCode.ReadDiscreteInputs,
        ModbusArea.HoldingRegister => ModbusFunctionCode.ReadHoldingRegisters,
        ModbusArea.InputRegister => ModbusFunctionCode.ReadInputRegisters,
        _ => throw new ArgumentOutOfRangeException(nameof(area), $"未知 Modbus 区域：{area}"),
    };

    private static byte[] BuildReadRequest(byte functionCode, ushort startAddress, ushort quantity) =>
        functionCode switch
        {
            ModbusFunctionCode.ReadCoils => MbapRequests.BuildReadCoils(startAddress, quantity),
            ModbusFunctionCode.ReadDiscreteInputs => MbapRequests.BuildReadDiscreteInputs(startAddress, quantity),
            ModbusFunctionCode.ReadHoldingRegisters => MbapRequests.BuildReadHoldingRegisters(startAddress, quantity),
            ModbusFunctionCode.ReadInputRegisters => MbapRequests.BuildReadInputRegisters(startAddress, quantity),
            _ => throw new ArgumentOutOfRangeException(nameof(functionCode), $"非读功能码：0x{functionCode:X2}"),
        };

    private static bool ParseSingleBit(in MbapFrame frame, byte functionCode)
    {
        MbapRequests.ThrowIfExceptionResponse(frame, functionCode);
        return MbapRequests.ParseReadBitsResponse(frame, functionCode, 1)[0];
    }

    private static object ParseSingleValue(in MbapFrame frame, byte functionCode, ModbusPointTag tag)
    {
        MbapRequests.ThrowIfExceptionResponse(frame, functionCode);
        var words = MbapRequests.ParseReadRegistersResponse(frame, functionCode, tag.RegisterCount);
        var payload = new byte[words.Length * 2];
        for (var index = 0; index < words.Length; index++)
        {
            payload[index * 2] = (byte)(words[index] >> 8);
            payload[index * 2 + 1] = (byte)words[index];
        }

        return ModbusValueCodec.Decode(payload, tag.ValueType, tag.WordOrder);
    }

    /// <summary>Invoke 请求值 → 写入字序列；不支持类型返回 null（标量字序固定 HighLow）。</summary>
    private static IReadOnlyList<ushort>? TryEncodeInvokeWords(object request) => request switch
    {
        ushort[] words => words,
        IReadOnlyList<ushort> words => words,
        ushort value => new[] { value },
        short value => new[] { unchecked((ushort)value) },
        uint value => ModbusValueCodec.EncodeWords(value, ModbusValueType.UInt32, ModbusWordOrder.HighLow),
        int value => ModbusValueCodec.EncodeWords(value, ModbusValueType.Int32, ModbusWordOrder.HighLow),
        float value => ModbusValueCodec.EncodeWords(value, ModbusValueType.Float32, ModbusWordOrder.HighLow),
        _ => null,
    };

    private static ProtocolOperationResult SuccessResult(object? value) =>
        new(DeviceTransportStatus.ProtocolSucceeded, value, SourceTimestamp: null, Quality: DeviceQuality.Good);

    private static ProtocolOperationResult RejectResult(string protocolStatus) =>
        new(
            DeviceTransportStatus.ProtocolRejected,
            null,
            protocolStatus,
            Quality: DeviceQuality.Bad,
            FaultKind: DeviceIoFaultKind.ProtocolError);

    private static ProtocolOperationResult RemoteExceptionResult(ModbusExceptionResponseException exception) =>
        new(
            DeviceTransportStatus.ProtocolRejected,
            null,
            exception.Message,
            Quality: DeviceQuality.Bad,
            FaultKind: exception.ExceptionCode is
                ModbusExceptionCode.ServerDeviceFailure or
                ModbusExceptionCode.MemoryParityError or
                ModbusExceptionCode.GatewayPathUnavailable or
                ModbusExceptionCode.GatewayTargetFailedToRespond
                    ? DeviceIoFaultKind.RemoteFailed
                    : DeviceIoFaultKind.RemoteRejected);

    private ProtocolOperationResult TimedOutResult() =>
        new(
            DeviceTransportStatus.TimedOut,
            null,
            $"事务超时（{_requestTimeoutMs}ms），事务已放弃",
            Quality: DeviceQuality.Bad);

    private ProtocolOperationResult LostResult() =>
        new(
            DeviceTransportStatus.ConnectionLost,
            null,
            $"Modbus 连接不可用：{_lossReason}",
            Quality: DeviceQuality.Bad);

    private static bool TryCastPointValue(CompiledPointBinding binding, object? rawValue, out object? castValue, out string? errorMessage)
    {
        castValue = rawValue;
        errorMessage = null;
        if (rawValue is null)
        {
            return true;
        }

        try
        {
            if (binding.Definition.Type == typeof(double) && rawValue is not double)
            {
                castValue = Convert.ToDouble(rawValue, System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (binding.Definition.Type == typeof(DateTimeOffset) && rawValue is not DateTimeOffset)
            {
                castValue = DateTimeOffset.UtcNow;
            }
            else if (binding.Definition.Type == typeof(bool) && rawValue is not bool)
            {
                castValue = Convert.ToInt64(rawValue, System.Globalization.CultureInfo.InvariantCulture) != 0;
            }
            else if (binding.Definition.Type == typeof(string) && rawValue is not string)
            {
                castValue = "kg";
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"点位 {binding.PointKey} 类型转换失败: {ex.Message}";
            return false;
        }
    }
}
