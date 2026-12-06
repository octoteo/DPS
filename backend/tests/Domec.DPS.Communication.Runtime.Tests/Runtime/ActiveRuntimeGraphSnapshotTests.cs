using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Graph;
using Domec.DPS.Communication.Runtime.Integration;

namespace Domec.DPS.Communication.Runtime.Tests.Runtime;

public sealed class ActiveRuntimeGraphSnapshotTests
{
    [Fact]
    public void SnapshotFreezesDeviceConnectionAndMappingRevisionsTogether()
    {
        var snapshot = ActiveRuntimeGraphSnapshot.Create(
            revision: 7,
            contractVersion: "3.0.0-candidate",
            devices:
            [
                new RuntimeGraphDevice(new DeviceId("PLC-LINE"), "PLC-01.OPCUA", "OpcUa", 7),
                new RuntimeGraphDevice(new DeviceId("PLC-ROBOT"), "PLC-01.OPCUA", "OpcUa", 7),
            ],
            mappingCatalog: PlcErrorMappingCatalog.Unconfigured,
            activatedAt: new DateTimeOffset(2026, 8, 24, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal(7, snapshot.Revision);
        Assert.Equal(2, snapshot.Devices.Count);
        Assert.Single(snapshot.Connections);
        Assert.Equal(2, snapshot.Connections["PLC-01.OPCUA"].LogicalDevices.Count);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.ContentHash));
        Assert.Equal(PlcErrorMappingCatalog.Unconfigured.Version, snapshot.ErrorMappingVersion);
    }
}
