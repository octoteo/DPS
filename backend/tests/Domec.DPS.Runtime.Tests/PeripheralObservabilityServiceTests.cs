using Domec.DPS.Runtime.Inspection;

namespace Domec.DPS.Runtime.Tests;

public sealed class PeripheralObservabilityServiceTests
{
    [Fact]
    public void RecordObservation_ShouldUpdateLatest_AndMaintainReverseOrder()
    {
        var service = new PeripheralObservabilityService();
        var now = DateTimeOffset.UtcNow;

        service.RecordObservation(new PeripheralRecord(
            0, "CAM-01", now, "CODE-A", null, null, null, "Good", "Fresh", "Test A"));
        service.RecordObservation(new PeripheralRecord(
            0, "CAM-01", now.AddSeconds(1), "CODE-B", null, null, null, "Good", "Fresh", "Test B"));

        var latest = service.GetLatest("CAM-01");
        Assert.NotNull(latest);
        Assert.Equal("CODE-B", latest.Barcode);
        Assert.Equal(2, latest.Sequence);

        var history = service.GetHistory("CAM-01");
        Assert.Equal(2, history.Count);
        Assert.Equal("CODE-B", history[0].Barcode);
        Assert.Equal("CODE-A", history[1].Barcode);
    }

    [Fact]
    public void RecordObservation_ShouldCapAt100Items_WhenExceedingCapacity()
    {
        var service = new PeripheralObservabilityService();
        var now = DateTimeOffset.UtcNow;

        // 写入 120 条流水
        for (int i = 1; i <= 120; i++)
        {
            service.RecordObservation(new PeripheralRecord(
                0, "CAM-01", now.AddMilliseconds(i), $"CODE-{i}", null, null, null, "Good", "Fresh", $"Detail {i}"));
        }

        var history = service.GetHistory("CAM-01");
        Assert.Equal(100, history.Count);

        // 最新的一条是 CODE-120
        Assert.Equal("CODE-120", history[0].Barcode);
        Assert.Equal(120, history[0].Sequence);

        // 最旧保留的一条是 CODE-21 (第 1~20 条被淘汰出环形缓冲)
        Assert.Equal("CODE-21", history[^1].Barcode);
        Assert.Equal(21, history[^1].Sequence);
    }

    [Fact]
    public void GetHistoryPaged_ShouldReturnCorrectPages_AndTotalCount()
    {
        var service = new PeripheralObservabilityService();
        var now = DateTimeOffset.UtcNow;

        // 写入 100 条
        for (int i = 1; i <= 100; i++)
        {
            service.RecordObservation(new PeripheralRecord(
                0, "CAM-01", now.AddMilliseconds(i), $"CODE-{i}", null, null, null, "Good", "Fresh", null));
        }

        // 第 1 页，每页 10 条
        var (page1Items, totalCount) = service.GetHistoryPaged("CAM-01", page: 1, pageSize: 10);
        Assert.Equal(100, totalCount);
        Assert.Equal(10, page1Items.Count);
        Assert.Equal("CODE-100", page1Items[0].Barcode);
        Assert.Equal("CODE-91", page1Items[^1].Barcode);

        // 第 2 页，每页 10 条
        var (page2Items, _) = service.GetHistoryPaged("CAM-01", page: 2, pageSize: 10);
        Assert.Equal(10, page2Items.Count);
        Assert.Equal("CODE-90", page2Items[0].Barcode);
        Assert.Equal("CODE-81", page2Items[^1].Barcode);

        // 第 10 页 (最后一页)
        var (page10Items, _) = service.GetHistoryPaged("CAM-01", page: 10, pageSize: 10);
        Assert.Equal(10, page10Items.Count);
        Assert.Equal("CODE-10", page10Items[0].Barcode);
        Assert.Equal("CODE-1", page10Items[^1].Barcode);

        // 第 11 页 (超出范围，返回空集合)
        var (page11Items, count11) = service.GetHistoryPaged("CAM-01", page: 11, pageSize: 10);
        Assert.Equal(100, count11);
        Assert.Empty(page11Items);
    }

    [Fact]
    public void GetHistoryPaged_ShouldHandleEdgeCases()
    {
        var service = new PeripheralObservabilityService();

        // 空设备
        var (emptyItems, emptyCount) = service.GetHistoryPaged("", page: 1, pageSize: 10);
        Assert.Empty(emptyItems);
        Assert.Equal(0, emptyCount);

        // 未知设备
        var (unknownItems, unknownCount) = service.GetHistoryPaged("UNKNOWN", page: 1, pageSize: 10);
        Assert.Empty(unknownItems);
        Assert.Equal(0, unknownCount);

        // 负数与非法分页入参防御
        service.RecordObservation(new PeripheralRecord(
            0, "SCALE-01", DateTimeOffset.UtcNow, null, 25.5, "kg", true, "Good", "Fresh", null));

        var (safeItems, safeCount) = service.GetHistoryPaged("SCALE-01", page: -5, pageSize: -10);
        Assert.Single(safeItems);
        Assert.Equal(1, safeCount);
    }
}
