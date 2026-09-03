using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Communication.Modbus.Tests;

/// <summary>测试装配工具：Driver/Profile/Binding/Options 构造。</summary>
internal static class TestKit
{
    public static ModbusTcpDriver CreateDriver() => new(NullLogger<ModbusTcpDriver>.Instance);

    public static ProtocolConnectionOptions CreateOptions(
        int port,
        int? requestTimeoutMs = null,
        int? pollIntervalMs = null,
        IReadOnlyDictionary<string, string?>? extraOptions = null)
    {
        var configured = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["unitId"] = "1",
        };
        if (extraOptions is not null)
        {
            foreach (var (key, value) in extraOptions)
            {
                configured[key] = value;
            }
        }
        return new ProtocolConnectionOptions(
            new DeviceId("PLC-TEST-01"),
            new ConnectionProfileDescriptor("ModbusTcp", "127.0.0.1", port, configured),
            new TimingProfile(null, null, pollIntervalMs, requestTimeoutMs, null, null));
    }

    public static DeviceProfileDescriptor CreateProfile(
        IReadOnlyList<(string Key, DeviceAccess Access, Type Type)>? points = null,
        IReadOnlyList<(string Key, Type Request, Type Response)>? operations = null) => new(
        "Test.Device.V1",
        "1.0",
        (points ?? []).Select(static point => new DevicePointDefinition(point.Key, point.Access, point.Type)).ToArray(),
        (operations ?? []).Select(static operation => new DeviceOperationDefinition(operation.Key, operation.Request, operation.Response)).ToArray());

    public static BindingProfile CreateBinding(
        IReadOnlyDictionary<string, PointBindingEntry>? points = null,
        IReadOnlyDictionary<string, OperationBindingEntry>? operations = null) => new(
        "Test.Device.V1.ModbusTcp",
        "ModbusTcp",
        points ?? new Dictionary<string, PointBindingEntry>(),
        operations ?? new Dictionary<string, OperationBindingEntry>());

    /// <summary>经驱动真实编译路径产出 CompiledPointBinding（含 ModbusPointTag）。</summary>
    public static CompiledPointBinding CompilePoint(
        string key,
        ModbusArea area,
        ushort address,
        string dataType = "Bool",
        DeviceAccess access = DeviceAccess.ReadObserve,
        string? wordOrder = null)
    {
        var compiled = CreateDriver().Compile(
            CreateBinding(points: new Dictionary<string, PointBindingEntry>
            {
                [key] = PointBindingEntry.Modbus(area, address, dataType, wordOrder),
            }),
            CreateProfile(points: [(key, access, MapClrType(dataType))]));
        return compiled.Points[key];
    }

    /// <summary>经驱动真实编译路径产出 CompiledOperationBinding（含 ModbusOperationTag）。</summary>
    public static CompiledOperationBinding CompileOperation(string key, ushort[] writeSequence)
    {
        var compiled = CreateDriver().Compile(
            CreateBinding(operations: new Dictionary<string, OperationBindingEntry>
            {
                [key] = OperationBindingEntry.ModbusWriteSequence(writeSequence),
            }),
            CreateProfile(operations: [(key, typeof(object), typeof(object))]));
        return compiled.Operations[key];
    }

    public static Type MapClrType(string dataType) => dataType switch
    {
        "Bool" => typeof(bool),
        "UInt16" => typeof(ushort),
        "Int16" => typeof(short),
        "UInt32" => typeof(uint),
        "Int32" => typeof(int),
        "Float32" => typeof(float),
        _ => throw new ArgumentOutOfRangeException(nameof(dataType), $"测试不支持类型：{dataType}"),
    };
}
