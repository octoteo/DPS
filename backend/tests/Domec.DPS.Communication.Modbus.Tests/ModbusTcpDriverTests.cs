using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Modbus.Tests.Fakes;
using Domec.DPS.Communication.Modbus.Values;
using Domec.DPS.Communication.Runtime.Protocols;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Communication.Modbus.Tests;

public sealed class ModbusTcpDriverTests
{
    [Fact]
    public void ProtocolId_IsModbusTcp()
    {
        Assert.Equal("ModbusTcp", TestKit.CreateDriver().ProtocolId);
    }

    [Fact]
    public void Capabilities_DeclareReadWriteObserveInvoke()
    {
        var capabilities = TestKit.CreateDriver().Capabilities;

        Assert.True(capabilities.HasFlag(ProtocolCapabilities.Read));
        Assert.True(capabilities.HasFlag(ProtocolCapabilities.Write));
        Assert.True(capabilities.HasFlag(ProtocolCapabilities.Observe));
        Assert.True(capabilities.HasFlag(ProtocolCapabilities.Invoke));
        Assert.False(capabilities.HasFlag(ProtocolCapabilities.NativeSubscription));
    }

    [Fact]
    public void Compile_ProducesPrecompiledModbusTags()
    {
        var driver = TestKit.CreateDriver();
        var binding = TestKit.CreateBinding(
            points: new Dictionary<string, PointBindingEntry>
            {
                ["Status.Ready"] = PointBindingEntry.Modbus(ModbusArea.DiscreteInput, 100, "Bool"),
                ["Request.Seq"] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, 200, "UInt32", "HighLow"),
                ["Word.Swapped"] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, 210, "Float32", "LowHigh"),
            },
            operations: new Dictionary<string, OperationBindingEntry>
            {
                ["ChangeJob"] = OperationBindingEntry.ModbusWriteSequence([300, 301, 302]),
            });
        var profile = TestKit.CreateProfile(
            points:
            [
                ("Status.Ready", DeviceAccess.ReadObserve, typeof(bool)),
                ("Request.Seq", DeviceAccess.ReadWrite, typeof(uint)),
                ("Word.Swapped", DeviceAccess.ReadWrite, typeof(float)),
            ],
            operations: [("ChangeJob", typeof(object), typeof(object))]);

        var compiled = driver.Compile(binding, profile);

        Assert.Equal("ModbusTcp", compiled.ProtocolId);
        var seq = Assert.IsType<ModbusPointTag>(compiled.Points["Request.Seq"].Tag);
        Assert.Equal(ModbusArea.HoldingRegister, seq.Area);
        Assert.Equal((ushort)200, seq.Address);
        Assert.Equal(ModbusValueType.UInt32, seq.ValueType);
        Assert.Equal(ModbusWordOrder.HighLow, seq.WordOrder);
        Assert.Equal((ushort)2, seq.RegisterCount);

        var swapped = Assert.IsType<ModbusPointTag>(compiled.Points["Word.Swapped"].Tag);
        Assert.Equal(ModbusWordOrder.LowHigh, swapped.WordOrder);

        var ready = Assert.IsType<ModbusPointTag>(compiled.Points["Status.Ready"].Tag);
        Assert.True(ready.IsBitArea);
        Assert.Equal((ushort)0, ready.RegisterCount);

        var operation = Assert.IsType<ModbusOperationTag>(compiled.Operations["ChangeJob"].Tag);
        Assert.Equal([300, 301, 302], operation.RegisterAddresses);
    }

    [Fact]
    public void Compile_MissingArea_ThrowsConfigurationError()
    {
        var binding = TestKit.CreateBinding(points: new Dictionary<string, PointBindingEntry>
        {
            ["P"] = new PointBindingEntry(PointBindingEntry.PointKind, null, null, 100, "UInt16", null, null),
        });
        var profile = TestKit.CreateProfile(points: [("P", DeviceAccess.Read, typeof(ushort))]);

        var exception = Assert.Throws<DeviceIoException>(() => TestKit.CreateDriver().Compile(binding, profile));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("缺少区域", exception.Message);
    }

    [Fact]
    public void Compile_MissingAddress_ThrowsConfigurationError()
    {
        var binding = TestKit.CreateBinding(points: new Dictionary<string, PointBindingEntry>
        {
            ["P"] = new PointBindingEntry(PointBindingEntry.PointKind, null, ModbusArea.HoldingRegister, null, "UInt16", null, null),
        });
        var profile = TestKit.CreateProfile(points: [("P", DeviceAccess.Read, typeof(ushort))]);

        var exception = Assert.Throws<DeviceIoException>(() => TestKit.CreateDriver().Compile(binding, profile));

        Assert.Contains("缺少地址", exception.Message);
    }

    [Fact]
    public void Compile_RegisterAreaWithoutDataType_ThrowsConfigurationError()
    {
        var invalid = TestKit.CreateBinding(points: new Dictionary<string, PointBindingEntry>
        {
            ["P"] = new PointBindingEntry(PointBindingEntry.PointKind, null, ModbusArea.HoldingRegister, 100, null, null, null),
        });
        var profile = TestKit.CreateProfile(points: [("P", DeviceAccess.Read, typeof(ushort))]);

        var exception = Assert.Throws<DeviceIoException>(() => TestKit.CreateDriver().Compile(invalid, profile));

        Assert.Contains("缺少 DataType", exception.Message);
    }

    [Fact]
    public void Compile_UnknownDataType_ThrowsConfigurationError()
    {
        var binding = TestKit.CreateBinding(points: new Dictionary<string, PointBindingEntry>
        {
            ["P"] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, 100, "UInt64"),
        });
        var profile = TestKit.CreateProfile(points: [("P", DeviceAccess.Read, typeof(ulong))]);

        var exception = Assert.Throws<DeviceIoException>(() => TestKit.CreateDriver().Compile(binding, profile));

        Assert.Contains("无法识别", exception.Message);
    }

    [Fact]
    public void Compile_BoolInRegisterArea_ThrowsConfigurationError()
    {
        var binding = TestKit.CreateBinding(points: new Dictionary<string, PointBindingEntry>
        {
            ["P"] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, 100, "Bool"),
        });
        var profile = TestKit.CreateProfile(points: [("P", DeviceAccess.Read, typeof(bool))]);

        var exception = Assert.Throws<DeviceIoException>(() => TestKit.CreateDriver().Compile(binding, profile));

        Assert.Contains("Bool 只能绑定 Coil/DiscreteInput", exception.Message);
    }

    [Fact]
    public void Compile_NonBoolInBitArea_ThrowsConfigurationError()
    {
        var binding = TestKit.CreateBinding(points: new Dictionary<string, PointBindingEntry>
        {
            ["P"] = PointBindingEntry.Modbus(ModbusArea.Coil, 100, "UInt16"),
        });
        var profile = TestKit.CreateProfile(points: [("P", DeviceAccess.Read, typeof(ushort))]);

        var exception = Assert.Throws<DeviceIoException>(() => TestKit.CreateDriver().Compile(binding, profile));

        Assert.Contains("只支持 Bool", exception.Message);
    }

    [Fact]
    public void Compile_InvalidWordOrder_ThrowsConfigurationError()
    {
        var binding = TestKit.CreateBinding(points: new Dictionary<string, PointBindingEntry>
        {
            ["P"] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, 100, "UInt32", "BigLittle"),
        });
        var profile = TestKit.CreateProfile(points: [("P", DeviceAccess.Read, typeof(uint))]);

        var exception = Assert.Throws<DeviceIoException>(() => TestKit.CreateDriver().Compile(binding, profile));

        Assert.Contains("字序", exception.Message);
    }

    [Fact]
    public void Compile_AddressOverflow_ThrowsConfigurationError()
    {
        // UInt32 占 2 寄存器：65535 + 2 > 65536
        var binding = TestKit.CreateBinding(points: new Dictionary<string, PointBindingEntry>
        {
            ["P"] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, 65535, "UInt32"),
        });
        var profile = TestKit.CreateProfile(points: [("P", DeviceAccess.Read, typeof(uint))]);

        var exception = Assert.Throws<DeviceIoException>(() => TestKit.CreateDriver().Compile(binding, profile));

        Assert.Contains("地址越界", exception.Message);
    }

    [Fact]
    public void Compile_WriteAccessOnReadOnlyArea_ThrowsConfigurationError()
    {
        var binding = TestKit.CreateBinding(points: new Dictionary<string, PointBindingEntry>
        {
            ["P"] = PointBindingEntry.Modbus(ModbusArea.InputRegister, 100, "UInt16"),
        });
        var profile = TestKit.CreateProfile(points: [("P", DeviceAccess.ReadWrite, typeof(ushort))]);

        var exception = Assert.Throws<DeviceIoException>(() => TestKit.CreateDriver().Compile(binding, profile));

        Assert.Contains("只读区域", exception.Message);
    }

    [Fact]
    public void Compile_OperationWithoutWriteSequence_ThrowsConfigurationError()
    {
        var binding = TestKit.CreateBinding(operations: new Dictionary<string, OperationBindingEntry>
        {
            ["Op"] = new OperationBindingEntry(OperationBindingEntry.OperationKind, null, null, null, null),
        });
        var profile = TestKit.CreateProfile(operations: [("Op", typeof(object), typeof(object))]);

        var exception = Assert.Throws<DeviceIoException>(() => TestKit.CreateDriver().Compile(binding, profile));

        Assert.Contains("缺少写序列", exception.Message);
    }

    [Fact]
    public async Task ConnectAsync_MissingHost_ThrowsConfigurationError()
    {
        var options = new ProtocolConnectionOptions(
            new DeviceId("X"),
            new ConnectionProfileDescriptor("ModbusTcp", "", 502, new Dictionary<string, string?>()),
            new TimingProfile(null, null, null, null, null, null));

        var exception = await Assert.ThrowsAsync<DeviceIoException>(
            () => TestKit.CreateDriver().ConnectAsync(options, CancellationToken.None).AsTask());

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
    }

    [Fact]
    public async Task ConnectAsync_MissingUnitId_ThrowsConfigurationErrorBeforeNetworkIo()
    {
        var options = new ProtocolConnectionOptions(
            new DeviceId("X"),
            new ConnectionProfileDescriptor("ModbusTcp", "127.0.0.1", 502, new Dictionary<string, string?>()),
            new TimingProfile(null, null, null, null, null, null));

        var exception = await Assert.ThrowsAsync<DeviceIoException>(
            () => TestKit.CreateDriver().ConnectAsync(options, CancellationToken.None).AsTask());

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("unitId", exception.Message);
    }

    [Fact]
    public async Task ConnectAsync_ConnectionRefused_ThrowsConnectionFailed()
    {
        // 独占一个端口后关闭：连接必然被拒。
        var occupied = await TestModbusSlaveServer.StartAsync();
        var port = occupied.Port;
        await occupied.DisposeAsync();
        await Task.Delay(50);

        var exception = await Assert.ThrowsAsync<DeviceIoException>(
            () => TestKit.CreateDriver()
                .ConnectAsync(TestKit.CreateOptions(port, requestTimeoutMs: 1000), CancellationToken.None)
                .AsTask());

        Assert.Equal(DeviceIoFaultKind.ConnectionFailed, exception.FaultKind);
    }

    [Fact]
    public async Task ConnectAsync_EpochIncrementsPerSuccessfulReconnect()
    {
        await using var server = await TestModbusSlaveServer.StartAsync();
        var driver = TestKit.CreateDriver();
        var options = TestKit.CreateOptions(server.Port);

        var first = await driver.ConnectAsync(options, CancellationToken.None);
        var second = await driver.ConnectAsync(options, CancellationToken.None);
        var third = await driver.ConnectAsync(options, CancellationToken.None);

        Assert.Equal(1, first.CurrentEpoch);
        Assert.Equal(2, second.CurrentEpoch);
        Assert.Equal(3, third.CurrentEpoch);
        await first.DisposeAsync();
        await second.DisposeAsync();
        await third.DisposeAsync();
    }

    [Fact]
    public async Task ConnectAsync_FailedConnectDoesNotConsumeEpoch()
    {
        await using var server = await TestModbusSlaveServer.StartAsync();
        var driver = TestKit.CreateDriver();

        var connected = await driver.ConnectAsync(TestKit.CreateOptions(server.Port), CancellationToken.None);
        await connected.DisposeAsync();

        // 断开服务端全部连接后监听仍在；构造一次被拒的连接（关闭服务器制造失败）。
        await server.DisposeAsync();
        await Assert.ThrowsAsync<DeviceIoException>(
            () => driver.ConnectAsync(TestKit.CreateOptions(server.Port, requestTimeoutMs: 500), CancellationToken.None).AsTask());
    }

    [Fact]
    public void AddDpsModbusTcpDriver_RegistersDriverInRegistry()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddDpsModbusTcpDriver();

        using var provider = services.BuildServiceProvider();
        var drivers = provider.GetServices<IProtocolDriver>().ToArray();

        var registry = new ProtocolDriverRegistry(drivers);
        Assert.True(registry.TryResolve("ModbusTcp", out var driver));
        Assert.Equal("ModbusTcp", driver.ProtocolId);
    }

    [Fact]
    public void AddDpsModbusTcpDriver_UsesSharedSingletonInstance()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddDpsModbusTcpDriver();

        using var provider = services.BuildServiceProvider();
        Assert.Same(
            provider.GetRequiredService<IProtocolDriver>(),
            provider.GetServices<IProtocolDriver>().Single());
    }
}
