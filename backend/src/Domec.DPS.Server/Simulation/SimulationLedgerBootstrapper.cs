using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Ledger;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Server.Simulation;

/// <summary>
/// R13 本地模拟产线装配器（仅 Development/FAAT，Production 不生效）：
/// 从进程内 InMemory 台账/Profile 源装配 6 台模拟设备（PLC-01 握手 + 相机/秤/机器人），
/// 触发 IDeviceCatalogReloader 在线激活，并把模拟器服务端证书拷入 OPC UA 客户端信任目录。
/// 全部为工程模拟值，不进 Production build（AGENTS.md 规则）。
/// </summary>
internal sealed class SimulationLedgerBootstrapper(
    IServiceProvider serviceProvider,
    IConfiguration configuration) : IHostedService
{
    public const string EnabledKey = "DeviceSimulation:Enabled";
    public const string SimulatorPkiRootKey = "DeviceSimulation:SimulatorPkiRoot";
    public const string PlcPortKey = "DeviceSimulation:PlcPort";
    public const string CameraPortKey = "DeviceSimulation:CameraPort";
    public const string ScalePortKey = "DeviceSimulation:ScalePort";
    public const string RobotPortKey = "DeviceSimulation:RobotPort";

    private const string PlcBindingId = "PlcHandshake.V1.OpcUa";
    private const string PlcConnectionId = "PLC-01.OpcUa";
    private const string PlcTimingId = "PLC-01.Timing";
    private const string CamBindingId = "CodeReader.V1.OpcUa";
    private const string CamConnectionId = "CAM-01.OpcUa";
    private const string Cam2ConnectionId = "CAM-02.OpcUa";
    private const string CamTimingId = "CAM-01.Timing";
    private const string ScaleBindingId = "Scale.V1.OpcUa";
    private const string ScaleConnectionId = "SCALE-01.OpcUa";
    private const string ScaleTimingId = "SCALE-01.Timing";
    private const string RobotBindingId = "GantryRobot.V1.OpcUa";
    private const string RobotConnectionId = "ROBOT-01.OpcUa";
    private const string RobotTimingId = "ROBOT-01.Timing";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!configuration.GetValue(EnabledKey, false))
        {
            return;
        }

        var ledgerSource = serviceProvider.GetRequiredService(typeof(InMemoryDeviceLedgerSource)) as InMemoryDeviceLedgerSource
            ?? throw new InvalidOperationException("InMemoryDeviceLedgerSource not registered.");
        var profileSource = serviceProvider.GetRequiredService(typeof(InMemoryCommunicationProfileSource)) as InMemoryCommunicationProfileSource
            ?? throw new InvalidOperationException("InMemoryCommunicationProfileSource not registered.");

        var plcPort = configuration.GetValue(PlcPortKey, 48420);
        var camPort = configuration.GetValue(CameraPortKey, 48421);
        var scalePort = configuration.GetValue(ScalePortKey, 48422);
        var robotPort = configuration.GetValue(RobotPortKey, 48423);
        var ns = (ushort)configuration.GetValue("DeviceSimulation:NamespaceIndex", 2);

        var plcPoints = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal);
        var plcKeys = new[]
        {
            "Inspection.QrReqSeq", "Inspection.ScaleReqSeq", "Inspection.ScaleBarcode",
            "Inspection.DoneSeq", "Inspection.DoneDecision", "Inspection.RoutingReqSeq",
            "Inspection.RoutingBarcode", "Inspection.RoutingDoneSeq", "Inspection.RoutingDoneRoute",
            "Inspection.PickReqSeq", "Inspection.PickBarcode", "Inspection.PickArea",
            "Inspection.PickAcceptedSeq", "Inspection.PickDoneSeq", "Inspection.PickDoneResult",
            "Inspection.PlaceAcceptedSeq", "Inspection.PlaceDoneSeq", "Inspection.PlaceDoneResult",
            "Response.QrBarcode", "Response.QrRejectReason", "Response.QrResultSeq",
            "Response.WeightDecision", "Response.WeightReason", "Response.WeightResultSeq",
            "Response.RoutingBarcode", "Response.RoutingRejectReason", "Response.RoutingResultSeq",
            "Response.RoutingRoute", "Response.PickTaskSeq", "Response.PickTaskBarcode",
            "Response.PickTaskArea", "Response.PlaceTaskSeq", "Response.PlaceTaskStationId",
            "Response.PlaceTaskRoute", "Response.PlaceTaskPlacement",
        };
        foreach (var key in plcKeys)
        {
            plcPoints[key] = PointBindingEntry.OpcUa($"ns={ns};s={key}");
        }

        var plcOperations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Operation.WriteQrResult"] = OperationBindingEntry.OpcUaMethod($"ns={ns};s=Command.WriteQrResult"),
            ["Operation.WriteWeightResult"] = OperationBindingEntry.OpcUaMethod($"ns={ns};s=Command.WriteWeightResult"),
            ["Operation.WriteRoutingResult"] = OperationBindingEntry.OpcUaMethod($"ns={ns};s=Command.WriteRoutingResult"),
            ["Operation.WritePickTask"] = OperationBindingEntry.OpcUaMethod($"ns={ns};s=Command.WritePickTask"),
            ["Operation.WritePlaceTask"] = OperationBindingEntry.OpcUaMethod($"ns={ns};s=Command.WritePlaceTask"),
        };
        profileSource.RegisterBindingProfile(new BindingProfile(
            PlcBindingId, "OpcUa", plcPoints, plcOperations));

        profileSource.RegisterBindingProfile(CodeReaderBinding(CamBindingId, ns));
        profileSource.RegisterBindingProfile(CodeReaderBinding("CodeReader.V1.Cam2OpcUa", ns));
        profileSource.RegisterBindingProfile(ScaleBinding(ns));
        profileSource.RegisterBindingProfile(GantryBinding(ns));

        profileSource.RegisterConnectionProfile(PlcConnectionId, OpcUaConnection((ushort)plcPort));
        profileSource.RegisterConnectionProfile(CamConnectionId, OpcUaConnection((ushort)camPort));
        profileSource.RegisterConnectionProfile(Cam2ConnectionId, OpcUaConnection((ushort)camPort));
        profileSource.RegisterConnectionProfile(ScaleConnectionId, OpcUaConnection((ushort)scalePort));
        profileSource.RegisterConnectionProfile(RobotConnectionId, OpcUaConnection((ushort)robotPort));

        foreach (var timingId in new[] { PlcTimingId, CamTimingId, ScaleTimingId, RobotTimingId })
        {
            profileSource.RegisterTimingProfile(timingId, new TimingProfile(
                SamplingIntervalMs: 100, PublishingIntervalMs: 200, PollIntervalMs: 100,
                RequestTimeoutMs: 5_000, ReconnectMinMs: 500, ReconnectMaxMs: 2_000));
        }

        var entries = new List<DeviceLedgerEntry>
        {
            new(new DeviceId("PLC-01"), "PLC-01 握手模拟", "PlcHandshake", PlcHandshakeProfile.ProfileId,
                "OpcUa", PlcConnectionId, PlcBindingId, Enabled: true, DeviceCriticality.Critical, PlcTimingId, 1),
            new(new DeviceId("CAM-01"), "读码器 CAM-01", "CodeReader", CodeReaderProfile.ProfileId,
                "OpcUa", CamConnectionId, CamBindingId, Enabled: true, DeviceCriticality.Normal, CamTimingId, 1),
            new(new DeviceId("CAM-02"), "分流读码 CAM-02", "CodeReader", CodeReaderProfile.ProfileId,
                "OpcUa", Cam2ConnectionId, "CodeReader.V1.Cam2OpcUa", Enabled: true, DeviceCriticality.Normal, CamTimingId, 1),
            new(new DeviceId("SCALE-01"), "电子秤 SCALE-01", "Scale", ScaleProfile.ProfileId,
                "OpcUa", ScaleConnectionId, ScaleBindingId, Enabled: true, DeviceCriticality.Normal, ScaleTimingId, 1),
            new(new DeviceId("ROBOT-01"), "桁架机器人 ROBOT-01", "GantryRobot", GantryRobotProfile.ProfileId,
                "OpcUa", RobotConnectionId, RobotBindingId, Enabled: true, DeviceCriticality.Normal, RobotTimingId, 1),
        };
        ledgerSource.SetEntries(entries);

        Console.WriteLine(
            $"模拟产线台账已装配：{entries.Count} 台设备（PLC:{plcPort} CAM:{camPort} SCALE:{scalePort} ROBOT:{robotPort}）");

        // 证书信任：把模拟器 own/certs/*.der 拷入 OPC UA 客户端信任目录。
        var simPkiRoot = configuration.GetValue<string>(SimulatorPkiRootKey, string.Empty);
        var clientPkiRoot = configuration.GetValue<string>("Communication:OpcUaCertificateStorePath", string.Empty);
        if (!string.IsNullOrWhiteSpace(simPkiRoot) && !string.IsNullOrWhiteSpace(clientPkiRoot))
        {
            var simCerts = Path.Combine(simPkiRoot, "own", "certs");
            var clientTrusted = Path.Combine(clientPkiRoot, "trusted", "certs");
            if (Directory.Exists(simCerts))
            {
                Directory.CreateDirectory(clientTrusted);
                foreach (var certFile in Directory.EnumerateFiles(simCerts, "*.der"))
                {
                    File.Copy(certFile, Path.Combine(clientTrusted, Path.GetFileName(certFile)), overwrite: true);
                }
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static BindingProfile CodeReaderBinding(string bindingId, ushort ns) => new(
        bindingId, "OpcUa",
        new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Ready"] = PointBindingEntry.OpcUa($"ns={ns};s=Status.Ready"),
            ["Status.Fault"] = PointBindingEntry.OpcUa($"ns={ns};s=Status.Fault"),
            ["Data.LastCode"] = PointBindingEntry.OpcUa($"ns={ns};s=Data.LastCode"),
            ["Data.LastReadTime"] = PointBindingEntry.OpcUa($"ns={ns};s=Data.LastReadTime"),
        },
        new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Operation.Trigger"] = OperationBindingEntry.OpcUaMethod($"ns={ns};s=Command.Trigger"),
            ["Operation.Reset"] = OperationBindingEntry.OpcUaMethod($"ns={ns};s=Command.Reset"),
        });

    private static BindingProfile ScaleBinding(ushort ns) => new(
        ScaleBindingId, "OpcUa",
        new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Ready"] = PointBindingEntry.OpcUa($"ns={ns};s=Status.Ready"),
            ["Status.Stable"] = PointBindingEntry.OpcUa($"ns={ns};s=Status.Stable"),
            ["Status.Fault"] = PointBindingEntry.OpcUa($"ns={ns};s=Status.Fault"),
            ["Data.Weight"] = PointBindingEntry.OpcUa($"ns={ns};s=Data.Weight"),
            ["Data.Unit"] = PointBindingEntry.OpcUa($"ns={ns};s=Data.Unit"),
        },
        new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Operation.ReadStable"] = OperationBindingEntry.OpcUaMethod($"ns={ns};s=Command.ReadStable"),
            ["Operation.Reset"] = OperationBindingEntry.OpcUaMethod($"ns={ns};s=Command.Reset"),
        });

    private static BindingProfile GantryBinding(ushort ns) => new(
        RobotBindingId, "OpcUa",
        new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Ready"] = PointBindingEntry.OpcUa($"ns={ns};s=Status.Ready"),
            ["Status.Running"] = PointBindingEntry.OpcUa($"ns={ns};s=Status.Running"),
            ["Status.Fault"] = PointBindingEntry.OpcUa($"ns={ns};s=Status.Fault"),
            ["Status.AutoMode"] = PointBindingEntry.OpcUa($"ns={ns};s=Status.AutoMode"),
            ["Request.Seq"] = PointBindingEntry.OpcUa($"ns={ns};s=Request.Seq"),
            ["Response.AcceptedSeq"] = PointBindingEntry.OpcUa($"ns={ns};s=Response.AcceptedSeq"),
            ["Response.RejectedSeq"] = PointBindingEntry.OpcUa($"ns={ns};s=Response.RejectedSeq"),
            ["Execution.DoneSeq"] = PointBindingEntry.OpcUa($"ns={ns};s=Execution.DoneSeq"),
            ["Position.X"] = PointBindingEntry.OpcUa($"ns={ns};s=Position.X"),
            ["Position.Y"] = PointBindingEntry.OpcUa($"ns={ns};s=Position.Y"),
            ["Position.Z"] = PointBindingEntry.OpcUa($"ns={ns};s=Position.Z"),
            ["Position.R"] = PointBindingEntry.OpcUa($"ns={ns};s=Position.R"),
        },
        new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Command.Reset"] = OperationBindingEntry.OpcUaMethod($"ns={ns};s=Command.Reset"),
        });

    private static ConnectionProfileDescriptor OpcUaConnection(int port) => new(
        "OpcUa", "127.0.0.1", port,
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["endpointUrl"] = $"opc.tcp://127.0.0.1:{port}/",
            ["keepAliveIntervalMs"] = "500",
            ["reconnectPeriodMs"] = "500",
        });
}
