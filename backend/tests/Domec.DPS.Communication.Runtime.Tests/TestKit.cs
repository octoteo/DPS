using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Tests.Fakes;

namespace Domec.DPS.Communication.Runtime.Tests;

/// <summary>测试素材：以 Conveyor.V1 为基准 Profile 构建台账/绑定/连接配置。</summary>
internal static class TestKit
{
    public static readonly DeviceId ConveyorId = new("CONV-01");
    public static readonly DeviceId SecondConveyorId = new("CONV-02");

    public static ConnectionProfileDescriptor ConnectionProfile(string protocol = FakeProtocolDriver.DriverProtocolId) =>
        new(protocol, "127.0.0.1", 502, new Dictionary<string, string?>());

    public static DeviceLedgerEntry LedgerEntry(
        DeviceId deviceId,
        string protocol = FakeProtocolDriver.DriverProtocolId,
        string bindingProfileId = "Conveyor.V1.Fake",
        int revision = 1,
        bool enabled = true,
        string deviceProfile = ConveyorProfile.ProfileId,
        string? connectionProfileId = null,
        string? timingProfileId = null) =>
        new(
            deviceId,
            $"设备 {deviceId}",
            "Conveyor",
            deviceProfile,
            protocol,
            connectionProfileId ?? $"{bindingProfileId}.Connection",
            bindingProfileId,
            enabled,
            DeviceCriticality.Normal,
            timingProfileId ?? $"{bindingProfileId}.Timing",
            revision);

    /// <summary>Conveyor.V1 的 Fake 协议完整绑定（3 点 + 3 操作）。</summary>
    public static BindingProfile ConveyorFakeBinding(
        string profileId = "Conveyor.V1.Fake",
        Action<Dictionary<string, PointBindingEntry>, Dictionary<string, OperationBindingEntry>>? mutate = null)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Running"] = PointBindingEntry.CustomTcp("status.running"),
            ["Status.Fault"] = PointBindingEntry.CustomTcp("status.fault"),
            ["Speed"] = PointBindingEntry.CustomTcp("speed"),
        };
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Command.Start"] = OperationBindingEntry.CustomTcpCommand("do.start"),
            ["Command.Stop"] = OperationBindingEntry.CustomTcpCommand("do.stop"),
            ["Command.Reset"] = OperationBindingEntry.CustomTcpCommand("do.reset"),
        };

        mutate?.Invoke(points, operations);
        return new BindingProfile(profileId, FakeProtocolDriver.DriverProtocolId, points, operations);
    }

    /// <summary>Conveyor.V1 的 Modbus 合法绑定基准（供类型校验用例改写）。</summary>
    public static BindingProfile ConveyorModbusBinding(
        string profileId = "Conveyor.V1.ModbusTcp",
        Action<Dictionary<string, PointBindingEntry>, Dictionary<string, OperationBindingEntry>>? mutate = null)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Running"] = PointBindingEntry.Modbus(ModbusArea.Coil, 0, "Bool"),
            ["Status.Fault"] = PointBindingEntry.Modbus(ModbusArea.Coil, 1, "Bool"),
            ["Speed"] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, 100, "Float32"),
        };
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Command.Start"] = OperationBindingEntry.ModbusWriteSequence([10]),
            ["Command.Stop"] = OperationBindingEntry.ModbusWriteSequence([11]),
            ["Command.Reset"] = OperationBindingEntry.ModbusWriteSequence([12]),
        };

        mutate?.Invoke(points, operations);
        return new BindingProfile(profileId, "ModbusTcp", points, operations);
    }

    /// <summary>Conveyor.V1 的 OpcUa 合法绑定基准。</summary>
    public static BindingProfile ConveyorOpcUaBinding(
        string profileId = "Conveyor.V1.OpcUa",
        Action<Dictionary<string, PointBindingEntry>, Dictionary<string, OperationBindingEntry>>? mutate = null)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Running"] = PointBindingEntry.OpcUa("ns=2;s=Running"),
            ["Status.Fault"] = PointBindingEntry.OpcUa("ns=2;s=Fault"),
            ["Speed"] = PointBindingEntry.OpcUa("ns=2;s=Speed"),
        };
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Command.Start"] = OperationBindingEntry.OpcUaMethod("ns=2;s=Start"),
            ["Command.Stop"] = OperationBindingEntry.OpcUaMethod("ns=2;s=Stop"),
            ["Command.Reset"] = OperationBindingEntry.OpcUaMethod("ns=2;s=Reset"),
        };

        mutate?.Invoke(points, operations);
        return new BindingProfile(profileId, "OpcUa", points, operations);
    }

    /// <summary>Conveyor.V1 的 CustomTcp 合法绑定基准。</summary>
    public static BindingProfile ConveyorCustomTcpBinding(
        string profileId = "Conveyor.V1.CustomTcp",
        Action<Dictionary<string, PointBindingEntry>, Dictionary<string, OperationBindingEntry>>? mutate = null)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Running"] = PointBindingEntry.CustomTcp("status.running"),
            ["Status.Fault"] = PointBindingEntry.CustomTcp("status.fault"),
            ["Speed"] = PointBindingEntry.CustomTcp("speed"),
        };
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Command.Start"] = OperationBindingEntry.CustomTcpCommand("do.start"),
            ["Command.Stop"] = OperationBindingEntry.CustomTcpCommand("do.stop"),
            ["Command.Reset"] = OperationBindingEntry.CustomTcpCommand("do.reset"),
        };

        mutate?.Invoke(points, operations);
        return new BindingProfile(profileId, "CustomTcp", points, operations);
    }

    public static async Task WaitForAsync(Func<bool> condition, TimeSpan? timeout = null, string? context = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(10));
        while (!condition())
        {
            try
            {
                await Task.Delay(10, cts.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"等待超时：{context ?? condition.Method.Name}");
            }
        }
    }
}
