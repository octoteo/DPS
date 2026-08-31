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
    public const string Camera2PortKey = "DeviceSimulation:Camera2Port";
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
        var camPort = configuration.GetValue(CameraPortKey, 50101);
        var cam2Port = configuration.GetValue(Camera2PortKey, 50103);
        var scalePort = configuration.GetValue(ScalePortKey, 50102);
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

        profileSource.RegisterBindingProfile(CodeReaderTcpBinding(CamBindingId));
        profileSource.RegisterBindingProfile(CodeReaderTcpBinding("CodeReader.V1.Cam2Tcp"));
        profileSource.RegisterBindingProfile(ScaleTcpBinding(ScaleBindingId));

        profileSource.RegisterConnectionProfile(PlcConnectionId, OpcUaConnection((ushort)plcPort));
        profileSource.RegisterConnectionProfile(CamConnectionId, CustomTcpConnection((ushort)configuration.GetValue(CameraPortKey, 50101)));
        profileSource.RegisterConnectionProfile(Cam2ConnectionId, CustomTcpConnection((ushort)configuration.GetValue(Camera2PortKey, 50103)));
        profileSource.RegisterConnectionProfile(ScaleConnectionId, CustomTcpConnection((ushort)configuration.GetValue(ScalePortKey, 50102)));

        foreach (var timingId in new[] { PlcTimingId, CamTimingId, ScaleTimingId, RobotTimingId })
        {
            profileSource.RegisterTimingProfile(timingId, new TimingProfile(
                SamplingIntervalMs: 100, PublishingIntervalMs: 200, PollIntervalMs: 100,
                RequestTimeoutMs: 5_000, ReconnectMinMs: 500, ReconnectMaxMs: 2_000));
        }

        // 本期台账装配 PLC-01（OPC UA 握手）+ CAM-01/CAM-02/SCALE-01（CustomTcp
        // 直连，Trigger/ReadStable 剧本与模拟器 preset 对齐）。读码/称重/分流握手
        // 变量全部聚合在 PLC 握手点位上；ROBOT-01 直连驱动属后续 Work Item。
        var entries = new List<DeviceLedgerEntry>
        {
            new(new DeviceId("PLC-01"), "PLC-01 握手模拟", "PlcHandshake", PlcHandshakeProfile.ProfileId,
                "OpcUa", PlcConnectionId, PlcBindingId, Enabled: true, DeviceCriticality.Critical, PlcTimingId, 1),
            new(new DeviceId("CAM-01"), "读码器 CAM-01", "CodeReader", CodeReaderProfile.ProfileId,
                "CustomTcp", CamConnectionId, CamBindingId, Enabled: true, DeviceCriticality.Normal, CamTimingId, 1),
            new(new DeviceId("CAM-02"), "分流读码 CAM-02", "CodeReader", CodeReaderProfile.ProfileId,
                "CustomTcp", Cam2ConnectionId, "CodeReader.V1.Cam2Tcp", Enabled: true, DeviceCriticality.Normal, CamTimingId, 1),
            new(new DeviceId("SCALE-01"), "电子秤 SCALE-01", "Scale", ScaleProfile.ProfileId,
                "CustomTcp", ScaleConnectionId, ScaleBindingId, Enabled: true, DeviceCriticality.Normal, ScaleTimingId, 1),
        };
        ledgerSource.SetEntries(entries);

        Console.WriteLine(
            $"模拟产线台账已装配：{entries.Count} 台设备（PLC:{plcPort} CAM:{camPort}/{cam2Port} SCALE:{scalePort}）");

        // 说明：本装配器以 HostedService 注册在 AddDpsCommunicationRuntime 之前，
        // SetEntries 完成先于 DeviceRuntimeHost 首次 PrepareCandidate，台账在
        // 首次激活即生效，无需触发 IDeviceCatalogReloader（重复触发会引发
        // ColdSwitch 连接抖动，令模拟器剧本序号变化丢失）。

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

    private static BindingProfile CodeReaderTcpBinding(string bindingId) => new(
        bindingId, "CustomTcp",
        new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Ready"] = PointBindingEntry.CustomTcp("Status.Ready"),
            ["Status.Fault"] = PointBindingEntry.CustomTcp("Status.Fault"),
            ["Data.LastCode"] = PointBindingEntry.CustomTcp("Data.LastCode"),
            ["Data.LastReadTime"] = PointBindingEntry.CustomTcp("Data.LastReadTime"),
        },
        new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Operation.Trigger"] = OperationBindingEntry.CustomTcpCommand("trigger"),
            ["Operation.Reset"] = OperationBindingEntry.CustomTcpCommand("reset"),
            ["Operation.ChangeJob"] = OperationBindingEntry.CustomTcpCommand("changeJob"),
        });

    private static BindingProfile ScaleTcpBinding(string bindingId) => new(
        bindingId, "CustomTcp",
        new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Ready"] = PointBindingEntry.CustomTcp("Status.Ready"),
            ["Status.Stable"] = PointBindingEntry.CustomTcp("Status.Stable"),
            ["Status.Fault"] = PointBindingEntry.CustomTcp("Status.Fault"),
            ["Data.Weight"] = PointBindingEntry.CustomTcp("Data.Weight"),
            ["Data.Unit"] = PointBindingEntry.CustomTcp("Data.Unit"),
        },
        new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Operation.Read"] = OperationBindingEntry.CustomTcpCommand("read"),
            ["Operation.ReadStable"] = OperationBindingEntry.CustomTcpCommand("readStable"),
            ["Operation.Zero"] = OperationBindingEntry.CustomTcpCommand("zero"),
            ["Operation.Tare"] = OperationBindingEntry.CustomTcpCommand("tare"),
            ["Operation.ClearTare"] = OperationBindingEntry.CustomTcpCommand("clearTare"),
        });

    private static ConnectionProfileDescriptor CustomTcpConnection(int port) => new(
        "CustomTcp", "127.0.0.1", port,
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["codecId"] = "LineDelimitedJson",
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
