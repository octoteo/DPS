using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Abstractions.Tests;

public sealed class ConveyorProfileTests
{
    [Fact]
    public void ConveyorProfileExposesAllRiFengDocumentedPoints()
    {
        Assert.Equal("Conveyor.V1", ConveyorProfile.ProfileId);

        // 1. 全线基础与心跳
        Assert.Equal("Watchdog.LocalHeartbeat", ConveyorProfile.Watchdog.LocalHeartbeat.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Watchdog.LocalHeartbeat.Access);
        Assert.Equal("Watchdog.RemoteHeartbeat", ConveyorProfile.Watchdog.RemoteHeartbeat.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Watchdog.RemoteHeartbeat.Access);
        Assert.Equal("Recipe.BoxLength", ConveyorProfile.Recipe.BoxLength.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Recipe.BoxLength.Access);

        // 2. 1# 扫码工位 (3011)
        Assert.Equal("Station3011.ScanRequest", ConveyorProfile.Station3011.ScanRequest.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3011.ScanRequest.Access);
        Assert.Equal("Station3011.ScanDone", ConveyorProfile.Station3011.ScanDone.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3011.ScanDone.Access);
        Assert.Equal("Station3011.ScanFailed", ConveyorProfile.Station3011.ScanFailed.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3011.ScanFailed.Access);
        Assert.Equal("Station3011.Barcode", ConveyorProfile.Station3011.Barcode.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3011.Barcode.Access);

        // 3. 称重工位 (3012)
        Assert.Equal("Station3012.ScaleRequest", ConveyorProfile.Station3012.ScaleRequest.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3012.ScaleRequest.Access);
        Assert.Equal("Station3012.ScaleDone", ConveyorProfile.Station3012.ScaleDone.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3012.ScaleDone.Access);
        Assert.Equal("Station3012.GrossWeight", ConveyorProfile.Station3012.GrossWeight.Key.Key);
        Assert.Equal("Station3012.NetWeight", ConveyorProfile.Station3012.NetWeight.Key.Key);
        Assert.Equal("Station3012.QualityFlag", ConveyorProfile.Station3012.QualityFlag.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3012.QualityFlag.Access);
        Assert.Equal("Station3012.Barcode", ConveyorProfile.Station3012.Barcode.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3012.Barcode.Access);

        // 4. 2# 扫码工位 (3022)
        Assert.Equal("Station3022.ScanRequest", ConveyorProfile.Station3022.ScanRequest.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3022.ScanRequest.Access);
        Assert.Equal("Station3022.ScanDone", ConveyorProfile.Station3022.ScanDone.Key.Key);
        Assert.Equal("Station3022.Barcode", ConveyorProfile.Station3022.Barcode.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3022.Barcode.Access);

        // 5. 分流工位 (3026)
        Assert.Equal("Station3026.Destination", ConveyorProfile.Station3026.Destination.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3026.Destination.Access);

        // 6. 1# 码垛抓取位 (P3028)
        Assert.Equal("Station3028.DataReady", ConveyorProfile.Station3028.DataReady.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3028.DataReady.Access);
        Assert.Equal("Station3028.PickRequest", ConveyorProfile.Station3028.PickRequest.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3028.PickRequest.Access);
        Assert.Equal("Station3028.Barcode", ConveyorProfile.Station3028.Barcode.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3028.Barcode.Access);
        Assert.Equal("Station3028.GrossWeight", ConveyorProfile.Station3028.GrossWeight.Key.Key);
        Assert.Equal("Station3028.BoxLength", ConveyorProfile.Station3028.BoxLength.Key.Key);
        Assert.Equal("Station3028.DataAck", ConveyorProfile.Station3028.DataAck.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3028.DataAck.Access);
        Assert.Equal("Station3028.PickDone", ConveyorProfile.Station3028.PickDone.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3028.PickDone.Access);
        Assert.Equal("Station3028.QualityFlag", ConveyorProfile.Station3028.QualityFlag.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3028.QualityFlag.Access);

        // 7. 2# 码垛抓取位 (P3032)
        Assert.Equal("Station3032.DataReady", ConveyorProfile.Station3032.DataReady.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3032.DataReady.Access);
        Assert.Equal("Station3032.PickRequest", ConveyorProfile.Station3032.PickRequest.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3032.PickRequest.Access);
        Assert.Equal("Station3032.Barcode", ConveyorProfile.Station3032.Barcode.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3032.Barcode.Access);
        Assert.Equal("Station3032.QualityFlag", ConveyorProfile.Station3032.QualityFlag.Key.Key);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Station3032.QualityFlag.Access);
        Assert.Equal("Station3032.WriteQualityFlag", ConveyorProfile.Station3032.WriteQualityFlag.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3032.WriteQualityFlag.Access);
        Assert.Equal("Station3032.DataAck", ConveyorProfile.Station3032.DataAck.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3032.DataAck.Access);
        Assert.Equal("Station3032.PickDone", ConveyorProfile.Station3032.PickDone.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Station3032.PickDone.Access);
    }

    [Fact]
    public void ConveyorDescriptorExposesFullPointsAndOperations()
    {
        var descriptor = ConveyorProfile.Descriptor;
        Assert.Equal("Conveyor.V1", descriptor.ProfileId);
        Assert.Equal("V1", descriptor.Version);

        // 51个真实西门子现场点位（含 3012 回传点位与 3032 写入点位，严格对齐 PLC 地址空间）
        Assert.Equal(51, descriptor.Points.Count);
        Assert.Empty(descriptor.Operations);

        // 确保所有点位键名无重复
        var uniqueKeys = descriptor.Points.Select(p => p.Key).Distinct(StringComparer.Ordinal).Count();
        Assert.Equal(51, uniqueKeys);

        // 确保能从 DeviceProfileRegistry 正常解析
        var resolved = DeviceProfileRegistry.Resolve("Conveyor.V1");
        Assert.NotNull(resolved);
        Assert.Equal(51, resolved.Points.Count);
        Assert.Empty(resolved.Operations);

        // 验证西门子现场 OPC UA NodeId 映射格式对齐 (ns=3, 带引号语法)
        Assert.All(ConveyorProfile.DefaultOpcUaNodeIds.Values, nodeId =>
        {
            Assert.StartsWith("ns=3;s=\"", nodeId, StringComparison.Ordinal);
            Assert.True(nodeId.Contains("PLC_TO", StringComparison.Ordinal) || nodeId.Contains("TO_PLC", StringComparison.Ordinal));
        });
        Assert.Equal("ns=3;s=\"PLC_TO\".\"本站通讯心跳\"", ConveyorProfile.DefaultOpcUaNodeIds["Watchdog.LocalHeartbeat"]);
        Assert.Equal("ns=3;s=\"TO_PLC\".\"远程通讯心跳\"", ConveyorProfile.DefaultOpcUaNodeIds["Watchdog.RemoteHeartbeat"]);
        Assert.Equal("ns=3;s=\"TO_PLC\".\"3011扫码失败\"", ConveyorProfile.DefaultOpcUaNodeIds["Station3011.ScanFailed"]);
    }
}
