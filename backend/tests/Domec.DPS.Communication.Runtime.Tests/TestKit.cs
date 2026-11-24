using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Tests.Fakes;

namespace Domec.DPS.Communication.Runtime.Tests;

/// <summary>测试素材：以 Conveyor.V1 为基准 Profile 构建台账/绑定/连接配置。</summary>
internal static class TestKit
{
    public static readonly DeviceId ConveyorId = new("CONV-01");
    public static readonly DeviceId SecondConveyorId = new("CONV-02");
    public static readonly DeviceId RobotId = new("ROBOT-01");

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
        string? timingProfileId = null,
        DeviceCriticality criticality = DeviceCriticality.Critical) =>
        new(
            deviceId,
            $"设备 {deviceId}",
            "Conveyor",
            deviceProfile,
            protocol,
            connectionProfileId ?? $"{bindingProfileId}.Connection",
            bindingProfileId,
            enabled,
            criticality,
            timingProfileId ?? $"{bindingProfileId}.Timing",
            revision);

    /// <summary>Conveyor.V1 的 Fake 协议完整绑定。</summary>
    public static BindingProfile ConveyorFakeBinding(
        string profileId = "Conveyor.V1.Fake",
        Action<Dictionary<string, PointBindingEntry>, Dictionary<string, OperationBindingEntry>>? mutate = null)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal);
        foreach (var p in ConveyorProfile.Descriptor.Points)
        {
            points[p.Key] = PointBindingEntry.CustomTcp(p.Key.ToLowerInvariant());
        }
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal);
        foreach (var o in ConveyorProfile.Descriptor.Operations)
        {
            operations[o.Key] = OperationBindingEntry.CustomTcpCommand(o.Key.ToLowerInvariant());
        }

        mutate?.Invoke(points, operations);
        return new BindingProfile(profileId, FakeProtocolDriver.DriverProtocolId, points, operations);
    }

    /// <summary>GantryRobot.V1 的 CustomTcp 协议完整绑定（包含 Command.Reset 等操作）。</summary>
    public static BindingProfile RobotCustomTcpBinding(
        string profileId = "GantryRobot.V1.CustomTcp",
        Action<Dictionary<string, PointBindingEntry>, Dictionary<string, OperationBindingEntry>>? mutate = null)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal);
        foreach (var p in GantryRobotProfile.Descriptor.Points)
        {
            points[p.Key] = PointBindingEntry.CustomTcp(p.Key.ToLowerInvariant());
        }
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal);
        foreach (var o in GantryRobotProfile.Descriptor.Operations)
        {
            operations[o.Key] = OperationBindingEntry.CustomTcpCommand(o.Key.ToLowerInvariant());
        }

        mutate?.Invoke(points, operations);
        return new BindingProfile(profileId, "CustomTcp", points, operations);
    }

    /// <summary>GantryRobot.V1 的 Fake 协议完整绑定（包含 Command.Reset 等操作）。</summary>
    public static BindingProfile RobotFakeBinding(
        string profileId = "GantryRobot.V1.Fake",
        Action<Dictionary<string, PointBindingEntry>, Dictionary<string, OperationBindingEntry>>? mutate = null)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal);
        foreach (var p in GantryRobotProfile.Descriptor.Points)
        {
            points[p.Key] = PointBindingEntry.CustomTcp(p.Key.ToLowerInvariant());
        }
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal);
        foreach (var o in GantryRobotProfile.Descriptor.Operations)
        {
            operations[o.Key] = OperationBindingEntry.CustomTcpCommand(o.Key.ToLowerInvariant());
        }

        mutate?.Invoke(points, operations);
        return new BindingProfile(profileId, FakeProtocolDriver.DriverProtocolId, points, operations);
    }

    /// <summary>Conveyor.V1 的 Modbus 合法绑定基准（供类型校验用例改写）。</summary>
    public static BindingProfile ConveyorModbusBinding(
        string profileId = "Conveyor.V1.ModbusTcp",
        Action<Dictionary<string, PointBindingEntry>, Dictionary<string, OperationBindingEntry>>? mutate = null)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal);
        ushort coil = 0;
        ushort reg = 100;
        foreach (var p in ConveyorProfile.Descriptor.Points)
        {
            if (p.Type == typeof(bool))
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.Coil, coil++, "Bool");
            }
            else if (p.Type == typeof(double))
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, reg, "Float64");
                reg += 4;
            }
            else if (p.Type == typeof(float))
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, reg, "Float32");
                reg += 2;
            }
            else if (p.Type == typeof(short))
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, reg++, "Int16");
            }
            else if (p.Type == typeof(string))
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, reg, "String");
                reg += 20;
            }
            else
            {
                points[p.Key] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, reg, "Int32");
                reg += 2;
            }
        }
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal);
        ushort op = 10;
        foreach (var o in ConveyorProfile.Descriptor.Operations)
        {
            operations[o.Key] = OperationBindingEntry.ModbusWriteSequence([op++]);
        }

        mutate?.Invoke(points, operations);
        return new BindingProfile(profileId, "ModbusTcp", points, operations);
    }

    /// <summary>Conveyor.V1 的 OpcUa 合法绑定基准。</summary>
    public static BindingProfile ConveyorOpcUaBinding(
        string profileId = "Conveyor.V1.OpcUa",
        Action<Dictionary<string, PointBindingEntry>, Dictionary<string, OperationBindingEntry>>? mutate = null)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal);
        foreach (var p in ConveyorProfile.Descriptor.Points)
        {
            points[p.Key] = PointBindingEntry.OpcUa($"ns=2;s={p.Key}");
        }
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal);
        foreach (var o in ConveyorProfile.Descriptor.Operations)
        {
            operations[o.Key] = OperationBindingEntry.OpcUaMethod($"ns=2;s={o.Key}");
        }

        mutate?.Invoke(points, operations);
        return new BindingProfile(profileId, "OpcUa", points, operations);
    }

    /// <summary>Conveyor.V1 的 CustomTcp 合法绑定基准。</summary>
    public static BindingProfile ConveyorCustomTcpBinding(
        string profileId = "Conveyor.V1.CustomTcp",
        Action<Dictionary<string, PointBindingEntry>, Dictionary<string, OperationBindingEntry>>? mutate = null)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal);
        foreach (var p in ConveyorProfile.Descriptor.Points)
        {
            points[p.Key] = PointBindingEntry.CustomTcp(p.Key.ToLowerInvariant());
        }
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal);
        foreach (var o in ConveyorProfile.Descriptor.Operations)
        {
            operations[o.Key] = OperationBindingEntry.CustomTcpCommand(o.Key.ToLowerInvariant());
        }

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
