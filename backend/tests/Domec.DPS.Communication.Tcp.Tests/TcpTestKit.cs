using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Tcp.Codecs;

namespace Domec.DPS.Communication.Tcp.Tests;

/// <summary>测试素材：以 Conveyor.V1 为基准构建 CustomTcp 的 Profile / Binding / 连接配置。</summary>
internal static class TcpTestKit
{
    public static readonly DeviceId ConveyorId = new("CONV-TCP-01");

    public static readonly string SpeedSource = "speed";
    public static readonly string RunningSource = "status.running";
    public static readonly string StartCommand = "do.start";

    public static DeviceProfileDescriptor ConveyorProfile() => new(
        "Conveyor.V1",
        "1.0",
        [
            new DevicePointDefinition("Status.Running", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Speed", DeviceAccess.ReadWrite, typeof(double)),
        ],
        [new DeviceOperationDefinition("Command.Start", typeof(object), typeof(object))]);

    public static BindingProfile CustomTcpBinding(
        string profileId = "Conveyor.V1.CustomTcp",
        Action<Dictionary<string, PointBindingEntry>, Dictionary<string, OperationBindingEntry>>? mutate = null)
    {
        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Running"] = PointBindingEntry.CustomTcp(RunningSource),
            ["Speed"] = PointBindingEntry.CustomTcp(SpeedSource),
        };
        var operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Command.Start"] = OperationBindingEntry.CustomTcpCommand(StartCommand),
        };

        mutate?.Invoke(points, operations);
        return new BindingProfile(profileId, CustomTcpDriver.DriverProtocolId, points, operations);
    }

    public static CompiledDeviceBindings CompileBindings() =>
        new CustomTcpDriver(CodecRegistry.CreateDefault()).Compile(CustomTcpBinding(), ConveyorProfile());

    public static ProtocolConnectionOptions ConnectionOptions(
        int port,
        string codecId = LineDelimitedJsonCodec.CodecIdValue,
        int? requestTimeoutMs = null,
        string? host = null,
        IReadOnlyDictionary<string, string?>? extraOptions = null) =>
        new(
            ConveyorId,
            new ConnectionProfileDescriptor(
                CustomTcpDriver.DriverProtocolId,
                host ?? "127.0.0.1",
                port,
                extraOptions ?? new Dictionary<string, string?>
                {
                    ["codecId"] = codecId,
                }),
            new TimingProfile(null, null, null, requestTimeoutMs, null, null));

    public static CustomTcpDriver CreateDriver() => new(CodecRegistry.CreateDefault());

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
