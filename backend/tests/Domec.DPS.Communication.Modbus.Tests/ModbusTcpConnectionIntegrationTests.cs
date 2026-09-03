using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Modbus.Mbap;
using Domec.DPS.Communication.Modbus.Tests.Fakes;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Modbus.Tests;

/// <summary>
/// 进程内集成测试（文档 #58.2）：Read/Write 各区、连续寄存器合并读、字节序、异常码→ProtocolStatus、
/// 超时→TimedOut、断线→ConnectionLost→重连→Epoch+1、扫描周期通知、写入顺序、Invoke 写序列。
/// </summary>
public sealed class ModbusTcpConnectionIntegrationTests : IAsyncLifetime
{
    private TestModbusSlaveServer _server = null!;

    public async Task InitializeAsync() => _server = await TestModbusSlaveServer.StartAsync();

    public async Task DisposeAsync() => await _server.DisposeAsync();

    private async Task<IProtocolConnection> ConnectAsync(
        int? requestTimeoutMs = null,
        int? pollIntervalMs = null) =>
        await TestKit.CreateDriver().ConnectAsync(
            TestKit.CreateOptions(_server.Port, requestTimeoutMs, pollIntervalMs),
            CancellationToken.None);

    [Fact]
    public async Task ReadWriteCoilAsync()
    {
        _server.Coils[10] = true;
        var binding = TestKit.CompilePoint("Motor.Run", ModbusArea.Coil, 10, access: DeviceAccess.ReadWrite);
        await using var connection = await ConnectAsync();

        var read = await connection.ReadPointAsync(binding, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, read.TransportStatus);
        Assert.Equal(true, read.Value);
        Assert.Null(read.SourceTimestamp); // Modbus 无设备源时间戳（文档 #29）
        Assert.Equal(DeviceQuality.Good, read.Quality);

        var write = await connection.WritePointAsync(binding, false, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, write.TransportStatus);
        Assert.False(_server.Coils[10]);

        var reread = await connection.ReadPointAsync(binding, CancellationToken.None);
        Assert.Equal(false, reread.Value);
    }

    [Fact]
    public async Task ReadDiscreteInputAsync()
    {
        _server.DiscreteInputs[20] = true;
        var binding = TestKit.CompilePoint("Status.Ready", ModbusArea.DiscreteInput, 20);

        await using var connection = await ConnectAsync();

        var read = await connection.ReadPointAsync(binding, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, read.TransportStatus);
        Assert.Equal(true, read.Value);
    }

    [Fact]
    public async Task ReadWriteHoldingRegister_TypesAndWordOrdersAsync()
    {
        var u16 = TestKit.CompilePoint("Speed", ModbusArea.HoldingRegister, 100, "UInt16", DeviceAccess.ReadWrite);
        var i16 = TestKit.CompilePoint("Offset", ModbusArea.HoldingRegister, 110, "Int16", DeviceAccess.ReadWrite);
        var u32High = TestKit.CompilePoint("Seq", ModbusArea.HoldingRegister, 120, "UInt32", DeviceAccess.ReadWrite, "HighLow");
        var u32Low = TestKit.CompilePoint("SeqSwapped", ModbusArea.HoldingRegister, 130, "UInt32", DeviceAccess.ReadWrite, "LowHigh");
        var f32 = TestKit.CompilePoint("Weight", ModbusArea.HoldingRegister, 140, "Float32", DeviceAccess.ReadWrite);

        await using var connection = await ConnectAsync();

        var writeU16 = await connection.WritePointAsync(u16, (ushort)0xABCD, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, writeU16.TransportStatus);
        Assert.Equal((ushort)0xABCD, _server.HoldingRegisters[100]);
        var readU16 = await connection.ReadPointAsync(u16, CancellationToken.None);
        Assert.Equal((ushort)0xABCD, readU16.Value);

        var writeI16 = await connection.WritePointAsync(i16, (short)-300, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, writeI16.TransportStatus);
        Assert.Equal(unchecked((ushort)(short)-300), _server.HoldingRegisters[110]);

        // UInt32 HighLow：高字在前 → 寄存器 [0x1234, 0x5678]
        await connection.WritePointAsync(u32High, 0x12345678u, CancellationToken.None);
        Assert.Equal((ushort)0x1234, _server.HoldingRegisters[120]);
        Assert.Equal((ushort)0x5678, _server.HoldingRegisters[121]);
        var readU32High = await connection.ReadPointAsync(u32High, CancellationToken.None);
        Assert.Equal(0x12345678u, readU32High.Value);

        // UInt32 LowHigh：字交换 → 寄存器 [0x5678, 0x1234]
        await connection.WritePointAsync(u32Low, 0x12345678u, CancellationToken.None);
        Assert.Equal((ushort)0x5678, _server.HoldingRegisters[130]);
        Assert.Equal((ushort)0x1234, _server.HoldingRegisters[131]);
        var readU32Low = await connection.ReadPointAsync(u32Low, CancellationToken.None);
        Assert.Equal(0x12345678u, readU32Low.Value);

        // Float32 3.5f = IEEE754 0x40600000
        var writeF32 = await connection.WritePointAsync(f32, 3.5f, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, writeF32.TransportStatus);
        Assert.Equal((ushort)0x4060, _server.HoldingRegisters[140]);
        Assert.Equal((ushort)0x0000, _server.HoldingRegisters[141]);
    }

    [Fact]
    public async Task ReadInputRegisterAsync()
    {
        _server.InputRegisters[50] = 3000;
        var binding = TestKit.CompilePoint("Analog.In", ModbusArea.InputRegister, 50, "UInt16");

        await using var connection = await ConnectAsync();

        var read = await connection.ReadPointAsync(binding, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, read.TransportStatus);
        Assert.Equal((ushort)3000, read.Value);
    }

    [Fact]
    public async Task WriteValueConversionFailure_IsRejectedAsync()
    {
        var binding = TestKit.CompilePoint("Speed", ModbusArea.HoldingRegister, 100, "UInt16", DeviceAccess.ReadWrite);
        await using var connection = await ConnectAsync();

        var rejected = await connection.WritePointAsync(binding, "not-a-number", CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolRejected, rejected.TransportStatus);
        Assert.Equal(DeviceQuality.Bad, rejected.Quality);
    }

    [Fact]
    public async Task ExceptionCode_MapsToProtocolRejectedWithStatusAsync()
    {
        var binding = TestKit.CompilePoint("Speed", ModbusArea.HoldingRegister, 100, "UInt16");
        _server.InjectException(ModbusExceptionCode.IllegalDataAddress);
        await using var connection = await ConnectAsync();

        var rejected = await connection.ReadPointAsync(binding, CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolRejected, rejected.TransportStatus);
        Assert.Equal("ModbusException:0x02 IllegalDataAddress", rejected.ProtocolStatus);
        Assert.Equal(DeviceIoFaultKind.RemoteRejected, rejected.FaultKind);
        Assert.Equal(DeviceQuality.Bad, rejected.Quality);

        // 解除注入后同一连接恢复：异常不升级为连接故障。
        _server.InjectException(null);
        var recovered = await connection.ReadPointAsync(binding, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, recovered.TransportStatus);
    }

    [Fact]
    public async Task ServerDeviceFailure_IsTypedAsRemoteFailedAsync()
    {
        var binding = TestKit.CompilePoint("Speed", ModbusArea.HoldingRegister, 100, "UInt16");
        _server.InjectException(ModbusExceptionCode.ServerDeviceFailure);
        await using var connection = await ConnectAsync();

        var failed = await connection.ReadPointAsync(binding, CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolRejected, failed.TransportStatus);
        Assert.Equal(DeviceIoFaultKind.RemoteFailed, failed.FaultKind);
        Assert.Contains("ServerDeviceFailure", failed.ProtocolStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Timeout_AbandonsTransactionAndLateResponseIsDroppedAsOrphanAsync()
    {
        var binding = TestKit.CompilePoint("Speed", ModbusArea.HoldingRegister, 100, "UInt16");
        // 一次 800ms 延迟响应：客户端 300ms 超时放弃事务，迟到响应按孤儿丢弃，后续事务不受污染。
        _server.DelayNextResponses(1, TimeSpan.FromMilliseconds(800));
        await using var connection = await ConnectAsync(requestTimeoutMs: 300);

        var timedOut = await connection.ReadPointAsync(binding, CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.TimedOut, timedOut.TransportStatus);
        Assert.Equal(DeviceQuality.Bad, timedOut.Quality);
        Assert.Contains("事务已放弃", timedOut.ProtocolStatus);

        // 等迟到响应到达并被丢弃后，新事务正常完成。
        await Task.Delay(TimeSpan.FromMilliseconds(900));
        var recovered = await connection.ReadPointAsync(binding, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, recovered.TransportStatus);
    }

    [Fact]
    public async Task SilentDrop_YieldsTimedOutThenRecoversAsync()
    {
        var binding = TestKit.CompilePoint("Speed", ModbusArea.HoldingRegister, 100, "UInt16");
        await using var connection = await ConnectAsync(requestTimeoutMs: 200);

        _server.SetSilentDrop(true);
        var timedOut = await connection.ReadPointAsync(binding, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.TimedOut, timedOut.TransportStatus);

        _server.SetSilentDrop(false);
        var recovered = await connection.ReadPointAsync(binding, CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, recovered.TransportStatus);
    }

    [Fact]
    public async Task Disconnect_RaisesConnectionLostThenReconnectIncrementsEpochAsync()
    {
        // Epoch 由同一 Driver 实例按设备维护（文档 #23）：测试必须复用同一 Driver 重连。
        var driver = TestKit.CreateDriver();
        var options = TestKit.CreateOptions(_server.Port);
        await using var first = await driver.ConnectAsync(options, CancellationToken.None);
        var firstEpoch = first.CurrentEpoch;

        _server.DisconnectAllClients();
        var lost = await first.ConnectionEvents.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotEqual(ProtocolConnectionState.Connected, first.State);
        Assert.Contains("连接", lost.Reason);

        var rejected = await first.ReadPointAsync(
            TestKit.CompilePoint("Speed", ModbusArea.HoldingRegister, 100, "UInt16"),
            CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ConnectionLost, rejected.TransportStatus);

        // Runtime 重连：Driver 侧会话纪元 +1（文档 #23）。
        await using var second = await driver.ConnectAsync(options, CancellationToken.None);
        Assert.Equal(firstEpoch + 1, second.CurrentEpoch);

        var read = await second.ReadPointAsync(
            TestKit.CompilePoint("Speed", ModbusArea.HoldingRegister, 100, "UInt16"),
            CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, read.TransportStatus);
    }

    [Fact]
    public async Task Observation_MergesContinuousRegistersIntoSingleReadAsync()
    {
        _server.HoldingRegisters[100] = 1000;
        _server.HoldingRegisters[101] = 2000;
        _server.HoldingRegisters[102] = 0x1234;
        _server.HoldingRegisters[103] = 0x5678;

        var bindings = new[]
        {
            TestKit.CompilePoint("Status.A", ModbusArea.HoldingRegister, 100, "UInt16"),
            TestKit.CompilePoint("Status.B", ModbusArea.HoldingRegister, 101, "UInt16"),
            TestKit.CompilePoint("Status.Seq", ModbusArea.HoldingRegister, 102, "UInt32"),
        };

        await using var connection = await ConnectAsync(pollIntervalMs: 50);
        var notifications = await CollectNotificationsAsync(connection, bindings, ["Status.A", "Status.B", "Status.Seq"]);

        Assert.Equal((ushort)1000, notifications["Status.A"].Value);
        Assert.Equal((ushort)2000, notifications["Status.B"].Value);
        Assert.Equal(0x12345678u, notifications["Status.Seq"].Value);
        Assert.All(notifications.Values, notification =>
        {
            Assert.Equal(DeviceQuality.Good, notification.Quality);
            Assert.Null(notification.SourceTimestamp); // 无源时间戳（文档 #29）
            Assert.Equal(connection.CurrentEpoch, notification.ConnectionEpoch);
        });

        // 首轮扫描：3 个连续点合并为 1 条 FC 03 请求（start=100, qty=4），文档 #25.1。
        var reads = _server.ReceivedRequests.Where(r => r.FunctionCode == ModbusFunctionCode.ReadHoldingRegisters).ToArray();
        var read = Assert.Single(reads);
        Assert.Equal((ushort)100, read.Address);
        Assert.Equal((ushort)4, read.Argument);
    }

    [Fact]
    public async Task Observation_RepeatsPerCycleAndReflectsChangesAsync()
    {
        var binding = TestKit.CompilePoint("Status.Heartbeat", ModbusArea.HoldingRegister, 300, "UInt16");
        _server.HoldingRegisters[300] = 1;

        await using var connection = await ConnectAsync(pollIntervalMs: 60);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var seen = new List<ushort>();
        var changes = 0;
        await foreach (var notification in connection.StartObservationAsync([binding], cts.Token))
        {
            if (notification.Quality == DeviceQuality.Good)
            {
                seen.Add((ushort)notification.Value!);
            }

            if (seen.Count >= 2 && changes == 0)
            {
                changes = seen.Count;
                _server.HoldingRegisters[300] = 99; // 下一周期应读到新值
            }

            if (seen.Count >= 3)
            {
                break;
            }
        }

        Assert.True(seen.Count >= 3, $"应至少观察到 3 个周期通知，实际 {seen.Count}");
        Assert.Equal(99, seen[^1]);
    }

    [Fact]
    public async Task Observation_ExceptionResponse_YieldsBadQualityNotificationsAsync()
    {
        var binding = TestKit.CompilePoint("Status.A", ModbusArea.HoldingRegister, 100, "UInt16");
        _server.InjectException(ModbusExceptionCode.ServerDeviceFailure);

        await using var connection = await ConnectAsync(pollIntervalMs: 50);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await foreach (var notification in connection.StartObservationAsync([binding], cts.Token))
        {
            Assert.Equal(DeviceQuality.Bad, notification.Quality);
            Assert.Equal("ModbusException:0x04 ServerDeviceFailure", notification.ProtocolStatus);
            break;
        }
    }

    [Fact]
    public async Task WriteOrder_TwoSequentialWritesArriveInOrderAsync()
    {
        var first = TestKit.CompilePoint("Cmd.A", ModbusArea.HoldingRegister, 10, "UInt16", DeviceAccess.ReadWrite);
        var second = TestKit.CompilePoint("Cmd.B", ModbusArea.HoldingRegister, 11, "UInt16", DeviceAccess.ReadWrite);
        await using var connection = await ConnectAsync();

        await connection.WritePointAsync(first, (ushort)0x1111, CancellationToken.None);
        await connection.WritePointAsync(second, (ushort)0x2222, CancellationToken.None);

        var writes = _server.ReceivedRequests
            .Where(r => r.FunctionCode == ModbusFunctionCode.WriteSingleRegister)
            .ToArray();
        Assert.Equal(2, writes.Length);
        Assert.Equal((ushort)10, writes[0].Address);
        Assert.Equal((ushort)0x1111, writes[0].Argument);
        Assert.Equal((ushort)11, writes[1].Address);
        Assert.Equal((ushort)0x2222, writes[1].Argument);
    }

    [Fact]
    public async Task Invoke_WritesRegisterSequenceInOrderAsync()
    {
        var operation = TestKit.CompileOperation("Request.Sequence", [200, 201]);
        await using var connection = await ConnectAsync();

        var result = await connection.InvokeOperationAsync(operation, 0x12345678u, CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
        Assert.Equal((ushort)0x1234, _server.HoldingRegisters[200]);
        Assert.Equal((ushort)0x5678, _server.HoldingRegisters[201]);
        var writes = _server.ReceivedRequests
            .Where(r => r.FunctionCode == ModbusFunctionCode.WriteSingleRegister)
            .ToArray();
        Assert.Equal((ushort)200, writes[0].Address);
        Assert.Equal((ushort)201, writes[1].Address);
    }

    [Fact]
    public async Task Invoke_WordListRequest_WritesEachAddressAsync()
    {
        var operation = TestKit.CompileOperation("Job.Select", [300, 301, 302]);
        await using var connection = await ConnectAsync();

        var result = await connection.InvokeOperationAsync(operation, new ushort[] { 10, 20, 30 }, CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
        Assert.Equal((ushort)10, _server.HoldingRegisters[300]);
        Assert.Equal((ushort)20, _server.HoldingRegisters[301]);
        Assert.Equal((ushort)30, _server.HoldingRegisters[302]);
    }

    [Fact]
    public async Task Invoke_LengthMismatch_IsRejectedAsync()
    {
        var operation = TestKit.CompileOperation("Request.Sequence", [200, 201]);
        await using var connection = await ConnectAsync();

        var rejected = await connection.InvokeOperationAsync(operation, new ushort[] { 1 }, CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolRejected, rejected.TransportStatus);
        Assert.Contains("不匹配", rejected.ProtocolStatus);
    }

    [Fact]
    public async Task Invoke_MissingRequestValue_IsRejectedAsync()
    {
        var operation = TestKit.CompileOperation("Request.Sequence", [200, 201]);
        await using var connection = await ConnectAsync();

        var rejected = await connection.InvokeOperationAsync(operation, null, CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.ProtocolRejected, rejected.TransportStatus);
        Assert.Contains("缺少写入值", rejected.ProtocolStatus);
    }

    [Fact]
    public async Task Invoke_TimeoutYieldsTimedOutAsync()
    {
        var operation = TestKit.CompileOperation("Request.Sequence", [200, 201]);
        _server.SetSilentDrop(true);
        await using var connection = await ConnectAsync(requestTimeoutMs: 200);

        var timedOut = await connection.InvokeOperationAsync(operation, 1u, CancellationToken.None);

        Assert.Equal(DeviceTransportStatus.TimedOut, timedOut.TransportStatus);
    }

    [Fact]
    public async Task ReadWrite_BitAreasAcrossTwoPointsInObservationAsync()
    {
        _server.DiscreteInputs[30] = true;
        _server.DiscreteInputs[31] = false;
        var bindings = new[]
        {
            TestKit.CompilePoint("Di.30", ModbusArea.DiscreteInput, 30),
            TestKit.CompilePoint("Di.31", ModbusArea.DiscreteInput, 31),
        };

        await using var connection = await ConnectAsync(pollIntervalMs: 50);
        var notifications = await CollectNotificationsAsync(connection, bindings, ["Di.30", "Di.31"]);

        Assert.Equal(true, notifications["Di.30"].Value);
        Assert.Equal(false, notifications["Di.31"].Value);
    }

    /// <summary>收集一轮观察通知（指定 PointKey 全部到达即返回）。</summary>
    private static async Task<Dictionary<string, ProtocolNotification>> CollectNotificationsAsync(
        IProtocolConnection connection,
        IReadOnlyCollection<CompiledPointBinding> bindings,
        IReadOnlyList<string> expectedKeys)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Dictionary<string, ProtocolNotification> collected = new(StringComparer.Ordinal);
        await foreach (var notification in connection.StartObservationAsync(bindings, cts.Token))
        {
            collected[notification.PointKey] = notification;
            if (expectedKeys.All(key => collected.ContainsKey(key)))
            {
                break;
            }
        }

        Assert.True(
            expectedKeys.All(key => collected.ContainsKey(key)),
            $"应收到全部点位通知：{string.Join(", ", expectedKeys)}，实际 {string.Join(", ", collected.Keys)}");
        return collected;
    }
}
