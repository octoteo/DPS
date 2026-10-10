using System.Buffers.Binary;
using System.Net.Sockets;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Simulation.Configuration;
using Domec.DPS.Simulation.Mbap;
using Domec.DPS.Simulation.Modbus;

namespace Domec.DPS.Simulation.Tests;

/// <summary>Modbus TCP Slave 模拟器冒烟：起停+基础读写、异常注入（per FC/per 地址）、剧本与 UnitId 过滤。</summary>
public sealed class ModbusSlaveSimulatorTests
{
    private static ModbusSlaveSimulatorOptions Options(
        ushort initialHolding = 1234,
        byte unitId = 1,
        IReadOnlyList<ModbusCounterScript>? counters = null) => new()
    {
        DeviceId = "CONVEYOR-T01",
        UnitId = unitId,
        InitialHoldingRegisters = new Dictionary<ushort, ushort> { [100] = initialHolding },
        Counters = counters ?? [],
    };

    private static byte[] BuildReadHoldingRegisters(ushort address, ushort quantity, byte unitId = 1) =>
    [
        0x00, 0x01, // TransactionId
        0x00, 0x00, // ProtocolId
        0x00, 0x06, // Length
        unitId,
        SimulationModbusFunctionCode.ReadHoldingRegisters,
        (byte)(address >> 8), (byte)address,
        (byte)(quantity >> 8), (byte)quantity,
    ];

    private static byte[] BuildWriteSingleRegister(ushort address, ushort value, byte unitId = 1) =>
    [
        0x00, 0x02, // TransactionId
        0x00, 0x00,
        0x00, 0x06,
        unitId,
        SimulationModbusFunctionCode.WriteSingleRegister,
        (byte)(address >> 8), (byte)address,
        (byte)(value >> 8), (byte)value,
    ];

    [Fact]
    public async Task 起停_读写保持寄存器_初始值与写入值回读一致()
    {
        await using var simulator = await ModbusSlaveSimulator.StartAsync(Options(initialHolding: 1234));
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", simulator.Port);

        // 读初始值（FC03 读 1 个寄存器：响应 = 头 7 字节 + FC + ByteCount + 2 字节数据）。
        var readResponse = await SimulationTestKit.SendAndReceiveAsync(client, BuildReadHoldingRegisters(100, 1));
        Assert.Equal(SimulationModbusFunctionCode.ReadHoldingRegisters, readResponse[7]);
        Assert.Equal(2, readResponse[8]);
        Assert.Equal(1234, BinaryPrimitives.ReadUInt16BigEndian(readResponse.AsSpan(9)));

        // 写单寄存器（FC06）后回读（回显布局：头 7 + FC + 地址 2 + 值 2，值在偏移 10）。
        var writeResponse = await SimulationTestKit.SendAndReceiveAsync(client, BuildWriteSingleRegister(100, 4242));
        Assert.Equal(SimulationModbusFunctionCode.WriteSingleRegister, writeResponse[7]);
        Assert.Equal(4242, BinaryPrimitives.ReadUInt16BigEndian(writeResponse.AsSpan(10)));

        var readBack = await SimulationTestKit.SendAndReceiveAsync(client, BuildReadHoldingRegisters(100, 1));
        Assert.Equal(4242, BinaryPrimitives.ReadUInt16BigEndian(readBack.AsSpan(9)));
        Assert.Equal((ushort)4242, simulator.HoldingRegisters[100]);
    }

    [Fact]
    public async Task 异常注入_per功能码per地址_命中地址返回异常码_其它地址正常_全局注入覆盖全部()
    {
        await using var simulator = await ModbusSlaveSimulator.StartAsync(Options());
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", simulator.Port);

        // 仅命中 FC03 + 地址 100 → IllegalDataAddress(0x02)。
        simulator.AddExceptionRule(
            SimulationModbusFunctionCode.ReadHoldingRegisters, 100, SimulationModbusExceptionCode.IllegalDataAddress);
        var exceptionResponse = await SimulationTestKit.SendAndReceiveAsync(client, BuildReadHoldingRegisters(100, 1));
        Assert.Equal(SimulationModbusFunctionCode.ReadHoldingRegisters | SimulationModbusFunctionCode.ExceptionMask, exceptionResponse[7]);
        Assert.Equal(SimulationModbusExceptionCode.IllegalDataAddress, exceptionResponse[8]);

        // 未命中地址（101）不受规则影响。
        var normalResponse = await SimulationTestKit.SendAndReceiveAsync(client, BuildReadHoldingRegisters(101, 1));
        Assert.Equal(SimulationModbusFunctionCode.ReadHoldingRegisters, normalResponse[7]);

        // 全局异常（ServerDeviceBusy）覆盖全部请求；Resume 恢复正常。
        simulator.InjectGlobalException(SimulationModbusExceptionCode.ServerDeviceBusy);
        var globalResponse = await SimulationTestKit.SendAndReceiveAsync(client, BuildReadHoldingRegisters(101, 1));
        Assert.Equal(SimulationModbusExceptionCode.ServerDeviceBusy, globalResponse[8]);
        simulator.Resume();
        var resumed = await SimulationTestKit.SendAndReceiveAsync(client, BuildReadHoldingRegisters(101, 1));
        Assert.Equal(SimulationModbusFunctionCode.ReadHoldingRegisters, resumed[7]);
    }

    [Fact]
    public async Task 剧本计数器周期递增_UnitId不匹配的请求静默丢弃()
    {
        var counters = new List<ModbusCounterScript>
        {
            new(ModbusArea.InputRegister, 202, PeriodMs: 50, Step: 1),
        };
        await using var simulator = await ModbusSlaveSimulator.StartAsync(Options(unitId: 1, counters: counters));
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", simulator.Port);

        // 计数器剧本：InputRegister 202 周期递增。
        var first = await SimulationTestKit.SendAndReceiveAsync(
            client,
            new byte[]
            {
                0x00, 0x03, 0x00, 0x00, 0x00, 0x06, 1, SimulationModbusFunctionCode.ReadInputRegisters,
                0x00, 202, 0x00, 0x01,
            });
        var firstValue = BinaryPrimitives.ReadUInt16BigEndian(first.AsSpan(9));
        await SimulationTestKit.WaitForAsync(
            () => simulator.InputRegisters[202] > firstValue,
            context: "计数器剧本递增");

        // UnitId=2（不匹配配置的 1）：静默丢弃 → 读取超时。
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await client.GetStream().WriteAsync(BuildReadHoldingRegisters(100, 1, unitId: 2), timeoutCts.Token);
        var buffer = new byte[256];
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => client.GetStream().ReadAsync(buffer, timeoutCts.Token).AsTask());
    }

    [Fact]
    public async Task 持续停止_拒绝新客户端连接且断开已有连接_恢复后重新允许连接()
    {
        await using var simulator = await ModbusSlaveSimulator.StartAsync(Options(initialHolding: 1234));
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", simulator.Port);

        // 读正常值
        var readResponse = await SimulationTestKit.SendAndReceiveAsync(client, BuildReadHoldingRegisters(100, 1));
        Assert.Equal(1234, BinaryPrimitives.ReadUInt16BigEndian(readResponse.AsSpan(9)));

        // 持续停止：断开现有连接且新连接被拒绝
        simulator.Stop();
        Assert.False(simulator.IsRunning);

        // 原连接被断开
        var buffer = new byte[128];
        var readBytes = await client.GetStream().ReadAsync(buffer);
        Assert.Equal(0, readBytes);

        // 新连接应被立即关闭断开
        using var newClient = new TcpClient();
        await newClient.ConnectAsync("127.0.0.1", simulator.Port);
        var newStream = newClient.GetStream();
        var newReadBytes = await newStream.ReadAsync(buffer);
        Assert.Equal(0, newReadBytes);

        // 恢复运行
        simulator.Resume();
        Assert.True(simulator.IsRunning);

        // 恢复后新连接可正常连接与读写
        using var clientAfterResume = new TcpClient();
        await clientAfterResume.ConnectAsync("127.0.0.1", simulator.Port);
        var resumedResp = await SimulationTestKit.SendAndReceiveAsync(clientAfterResume, BuildReadHoldingRegisters(100, 1));
        Assert.Equal(1234, BinaryPrimitives.ReadUInt16BigEndian(resumedResp.AsSpan(9)));
    }

    [Fact]
    public async Task 停机_延迟中的写请求立即取消或丢弃_不污染停机状态()
    {
        await using var simulator = await ModbusSlaveSimulator.StartAsync(Options(initialHolding: 0));
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", simulator.Port);

        // 注入 400ms 延迟
        simulator.SetConstantResponseDelay(TimeSpan.FromMilliseconds(400));

        // 异步发送写入 99
        _ = SimulationTestKit.SendAndReceiveAsync(client, BuildWriteSingleRegister(100, 99));

        // 50ms 后设备停机
        await Task.Delay(50);
        simulator.Stop();
        Assert.False(simulator.IsRunning);

        // 等待超过 400ms 延迟周期
        await Task.Delay(500);

        // 验证：寄存器值依然是 0，绝未在停机后被修改为 99！
        Assert.Equal((ushort)0, simulator.HoldingRegisters[100]);
    }

    [Fact]
    public async Task 旧写跨越停机生命周期_交错恢复与停止后_旧写作废且新寄存器值保留()
    {
        await using var simulator = await ModbusSlaveSimulator.StartAsync(Options(initialHolding: 0));
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", simulator.Port);

        // 注入 300ms 延迟
        simulator.SetConstantResponseDelay(TimeSpan.FromMilliseconds(300));

        // 异步发送写入 99
        _ = SimulationTestKit.SendAndReceiveAsync(client, BuildWriteSingleRegister(100, 99));

        // 复现交错序列：延迟中先 Resume -> 随后 Stop -> 随后再次 Resume -> 设置新值 7
        await Task.Delay(40);
        simulator.Resume();
        await Task.Delay(40);
        simulator.Stop();
        Assert.False(simulator.IsRunning);

        await Task.Delay(40);
        simulator.Resume();
        Assert.True(simulator.IsRunning);

        // 恢复后设置新值 7
        simulator.SetRegister(ModbusArea.HoldingRegister, 100, 7);
        Assert.Equal((ushort)7, simulator.HoldingRegisters[100]);

        // 等待旧请求可能唤醒的时间（400ms）
        await Task.Delay(400);

        // 断言：寄存器值依然保持为 7，绝未被旧请求覆盖为 99！
        Assert.Equal((ushort)7, simulator.HoldingRegisters[100]);
    }

    [Fact]
    public async Task 停止与恢复高频并发_运行状态与取消令牌原子一致_不存在运行中但令牌已取消的矛盾()
    {
        await using var simulator = await ModbusSlaveSimulator.StartAsync(Options(initialHolding: 0));

        // 模拟两个线程高频并发调用 Stop 与 Resume
        for (var i = 0; i < 50; i++)
        {
            var stopTask = Task.Run(() => simulator.Stop());
            var resumeTask = Task.Run(() => simulator.Resume());
            await Task.WhenAll(stopTask, resumeTask);

            // 检查当前状态：若运行中，则其取消令牌绝不能处于已取消状态
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var cts = (CancellationTokenSource)typeof(ModbusSlaveSimulator).GetField("_stopCts", flags)!.GetValue(simulator)!;

            if (simulator.IsRunning)
            {
                Assert.False(cts.IsCancellationRequested, $"第 {i} 轮迭代：IsRunning 为 true 时，_stopCts 绝不应处于已取消状态");
            }
        }
    }
}

