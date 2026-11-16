using System.Text.Json;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Abstractions.Tests;

public sealed class BindingProfileTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    [Fact]
    public void OpcUaBindingProfileRoundTripsThroughJson()
    {
        var profile = new BindingProfile(
            "GantryRobot.V1.OpcUa",
            "OpcUa",
            new Dictionary<string, PointBindingEntry>
            {
                ["Status.Ready"] = PointBindingEntry.OpcUa("ns=3;s=Robot.Status.Ready"),
                ["Request.Seq"] = PointBindingEntry.OpcUa("ns=3;s=Robot.Request.Seq"),
            },
            new Dictionary<string, OperationBindingEntry>
            {
                ["Command.Reset"] = OperationBindingEntry.OpcUaMethod("ns=3;s=Robot.Command.Reset"),
            });

        var json = JsonSerializer.Serialize(profile, Options);
        var roundTripped = JsonSerializer.Deserialize<BindingProfile>(json, Options);

        Assert.NotNull(roundTripped);
        Assert.Equal("GantryRobot.V1.OpcUa", roundTripped.ProfileId);
        Assert.Equal("OpcUa", roundTripped.Protocol);

        var ready = roundTripped.Points["Status.Ready"];
        Assert.Equal("Point", ready.Kind);
        Assert.Equal("ns=3;s=Robot.Status.Ready", ready.NodeId);
        Assert.Null(ready.Area);

        var reset = roundTripped.Operations["Command.Reset"];
        Assert.Equal("Operation", reset.Kind);
        Assert.Equal("ns=3;s=Robot.Command.Reset", reset.NodeId);
        Assert.Null(reset.WriteStrategy);
    }

    [Fact]
    public void ModbusTcpBindingProfileRoundTripsThroughJson()
    {
        var profile = new BindingProfile(
            "Conveyor.V1.ModbusTcp",
            "ModbusTcp",
            new Dictionary<string, PointBindingEntry>
            {
                ["Status.Running"] = PointBindingEntry.Modbus(ModbusArea.DiscreteInput, 100, "Bool"),
                ["Request.Seq"] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, 200, "UInt32", "HighLow"),
                ["Data.StringPayload"] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, 300, "String", registerCount: 16),
            },
            new Dictionary<string, OperationBindingEntry>
            {
                ["Command.Start"] = OperationBindingEntry.ModbusWriteSequence([300, 301]),
            });

        var json = JsonSerializer.Serialize(profile, Options);
        var roundTripped = JsonSerializer.Deserialize<BindingProfile>(json, Options);

        Assert.NotNull(roundTripped);
        Assert.Equal("ModbusTcp", roundTripped.Protocol);
        Assert.Contains("\"area\":\"HoldingRegister\"", json);

        var seq = roundTripped.Points["Request.Seq"];
        Assert.Equal(ModbusArea.HoldingRegister, seq.Area);
        Assert.Equal((ushort?)200, seq.Address);
        Assert.Equal("UInt32", seq.DataType);
        Assert.Equal("HighLow", seq.WordOrder);
        Assert.Equal((ushort)2, seq.RegisterCount);
        Assert.Null(seq.NodeId);

        var payload = roundTripped.Points["Data.StringPayload"];
        Assert.Equal(ModbusArea.HoldingRegister, payload.Area);
        Assert.Equal((ushort)16, payload.RegisterCount);
        Assert.Equal((ushort)16, payload.RegisterCountOverride);

        var start = roundTripped.Operations["Command.Start"];
        Assert.NotNull(start.WriteSequence);
        Assert.Equal(new ushort[] { 300, 301 }, start.WriteSequence);
    }

    [Fact]
    public void CustomTcpBindingProfileRoundTripsThroughJson()
    {
        var profile = new BindingProfile(
            "CodeReader.V1.CognexDmcc",
            "CustomTcp",
            new Dictionary<string, PointBindingEntry>
            {
                ["Data.LastCode"] = PointBindingEntry.CustomTcp("ReadResult"),
            },
            new Dictionary<string, OperationBindingEntry>
            {
                ["Operation.Trigger"] = OperationBindingEntry.CustomTcpCommand("Trigger"),
                ["Operation.Reset"] = OperationBindingEntry.CustomTcpCommand("Reset"),
            });

        var json = JsonSerializer.Serialize(profile, Options);
        var roundTripped = JsonSerializer.Deserialize<BindingProfile>(json, Options);

        Assert.NotNull(roundTripped);
        Assert.Equal("CustomTcp", roundTripped.Protocol);

        var lastCode = roundTripped.Points["Data.LastCode"];
        Assert.Equal("Point", lastCode.Kind);
        Assert.Equal("ReadResult", lastCode.Source);
        Assert.Null(lastCode.NodeId);

        var trigger = roundTripped.Operations["Operation.Trigger"];
        Assert.Equal("Trigger", trigger.Command);
    }

    [Fact]
    public void OpcUaWriteStrategyEntryRoundTripsThroughJson()
    {
        var entry = OperationBindingEntry.OpcUaWriteStrategy("WriteRequestSeqThenConfirm");

        var json = JsonSerializer.Serialize(entry, Options);
        var roundTripped = JsonSerializer.Deserialize<OperationBindingEntry>(json, Options);

        Assert.NotNull(roundTripped);
        Assert.Equal("Operation", roundTripped.Kind);
        Assert.Equal("WriteRequestSeqThenConfirm", roundTripped.WriteStrategy);
        Assert.Null(roundTripped.NodeId);
    }

    [Theory]
    [InlineData("Bool", (ushort)1)]
    [InlineData("UInt16", (ushort)1)]
    [InlineData("UInt32", (ushort)2)]
    [InlineData("Float32", (ushort)2)]
    [InlineData("UInt64", (ushort)4)]
    [InlineData("Double", (ushort)4)]
    [InlineData("VendorCustom", (ushort)1)]
    public void ModbusRegisterCountFollowsDataType(string dataType, ushort expected)
    {
        var entry = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, 200, dataType);
        Assert.Equal(expected, entry.RegisterCount);
    }

    [Fact]
    public void TimingProfileDefaultsToUnspecifiedWhenNotConfigured()
    {
        var profile = new TimingProfile(null, null, null, null, null, null);

        Assert.Null(profile.SamplingIntervalMs);
        Assert.Null(profile.PublishingIntervalMs);
        Assert.Null(profile.PollIntervalMs);
        Assert.Null(profile.RequestTimeoutMs);
        Assert.Null(profile.ReconnectMinMs);
        Assert.Null(profile.ReconnectMaxMs);

        var json = JsonSerializer.Serialize(profile, Options);
        var roundTripped = JsonSerializer.Deserialize<TimingProfile>(json, Options);
        Assert.NotNull(roundTripped);
        Assert.Null(roundTripped.ReconnectMaxMs);

        var configured = new TimingProfile(20, 250, 100, 2000, 1000, 30000);
        var configuredJson = JsonSerializer.Serialize(configured, Options);
        Assert.Contains("\"samplingIntervalMs\":20", configuredJson);
        Assert.Contains("\"reconnectMaxMs\":30000", configuredJson);
    }

    [Fact]
    public void DeviceIdRoundTripsThroughJson()
    {
        var json = JsonSerializer.Serialize(new DeviceId("ROBOT-01"), Options);
        Assert.Contains("\"ROBOT-01\"", json);

        var roundTripped = JsonSerializer.Deserialize<DeviceId>(json, Options);
        Assert.Equal("ROBOT-01", roundTripped.Value);
    }

    [Fact]
    public void DeviceLedgerEntryCarriesAllFieldsAndRoundTripsThroughJson()
    {
        var entry = new DeviceLedgerEntry(
            new DeviceId("ROBOT-01"),
            "1号龙门码垛机械手",
            "GantryRobot",
            "GantryRobot.V1",
            "OpcUa",
            "Robot01.OpcUa",
            "GantryRobot.V1.OpcUa",
            Enabled: true,
            DeviceCriticality: DeviceCriticality.Critical,
            "Production.Fast",
            Revision: 3);

        Assert.Equal(new DeviceId("ROBOT-01"), entry.DeviceId);
        Assert.Equal("1号龙门码垛机械手", entry.Name);
        Assert.Equal("GantryRobot", entry.DeviceType);
        Assert.Equal("GantryRobot.V1", entry.DeviceProfile);
        Assert.Equal("OpcUa", entry.Protocol);
        Assert.Equal("Robot01.OpcUa", entry.ConnectionProfile);
        Assert.Equal("GantryRobot.V1.OpcUa", entry.BindingProfile);
        Assert.True(entry.Enabled);
        Assert.Equal(DeviceCriticality.Critical, entry.DeviceCriticality);
        Assert.Equal("Production.Fast", entry.TimingProfile);
        Assert.Equal(3, entry.Revision);

        var json = JsonSerializer.Serialize(entry, Options);
        var roundTripped = JsonSerializer.Deserialize<DeviceLedgerEntry>(json, Options);

        Assert.NotNull(roundTripped);
        Assert.Equal(new DeviceId("ROBOT-01"), roundTripped.DeviceId);
        Assert.Equal(DeviceCriticality.Critical, roundTripped.DeviceCriticality);
        Assert.Equal(3, roundTripped.Revision);
        Assert.Contains("\"criticality\":\"Critical\"", json);
    }

    [Fact]
    public void ConnectionProfileDescriptorRoundTripsWithExtraOptions()
    {
        var descriptor = new ConnectionProfileDescriptor(
            "OpcUa",
            "192.168.10.10",
            4840,
            new Dictionary<string, string?>
            {
                ["endpointUrl"] = "opc.tcp://192.168.10.10:4840",
                // TODO_SITE_CONFIRMATION：证书路径等待现场签署确认。
                ["certificatePath"] = null,
            });

        var json = JsonSerializer.Serialize(descriptor, Options);
        var roundTripped = JsonSerializer.Deserialize<ConnectionProfileDescriptor>(json, Options);

        Assert.NotNull(roundTripped);
        Assert.Equal("OpcUa", roundTripped.Protocol);
        Assert.Equal("192.168.10.10", roundTripped.Host);
        Assert.Equal(4840, roundTripped.Port);
        Assert.Equal("opc.tcp://192.168.10.10:4840", roundTripped.ExtraOptions["endpointUrl"]);
        Assert.Null(roundTripped.ExtraOptions["certificatePath"]);
    }
}
