using Domec.DPS.Application.Production;
using Domec.DPS.Runtime.Inspection;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// 生产信号命令身份：重放幂等依赖身份稳定，而同一动作的不同上下文必须得到不同身份。
/// </summary>
public sealed class InspectionSignalIdentityTests
{
    private const string Source = "system:inspection";

    [Fact]
    public void Pick_writeback_completed_differs_per_box_in_the_same_area()
    {
        // 同区连续两箱：只带区域会让第二箱命中第一箱的幂等记录，命令 15 永远发不出去。
        var first = new InspectionSignalIntent(
            InspectionSignalKinds.PickWritebackCompleted,
            Barcode: "BOX-A-1",
            Area: "Upper",
            RobotTaskId: Guid.NewGuid(),
            CycleId: Guid.NewGuid());
        var second = new InspectionSignalIntent(
            InspectionSignalKinds.PickWritebackCompleted,
            Barcode: "BOX-A-2",
            Area: "Upper",
            RobotTaskId: Guid.NewGuid(),
            CycleId: Guid.NewGuid());

        Assert.NotEqual(
            InspectionSignalIdentity.CommandId(Source, first),
            InspectionSignalIdentity.CommandId(Source, second));
    }

    [Fact]
    public void Pick_writeback_completed_is_stable_for_the_same_box()
    {
        var taskId = Guid.NewGuid();
        var cycleId = Guid.NewGuid();
        var signal = new InspectionSignalIntent(
            InspectionSignalKinds.PickWritebackCompleted,
            Barcode: "BOX-A-1",
            Area: "Upper",
            RobotTaskId: taskId,
            CycleId: cycleId);
        var replay = signal with { };

        Assert.Equal(
            InspectionSignalIdentity.CommandId(Source, signal),
            InspectionSignalIdentity.CommandId(Source, replay));
    }

    [Fact]
    public void Pick_request_retry_carries_a_distinct_identity()
    {
        // PLC 保持高电平期间不会再产生边沿，忙碌后的重试若与首次同身份会被幂等去重。
        var cycleId = Guid.NewGuid();
        var first = new InspectionSignalIntent(
            InspectionSignalKinds.PickRequest,
            Barcode: "BOX-A-1",
            Area: "Upper",
            ConveyorPoint: "Station3028.PickRequest",
            CycleId: cycleId);
        var retry = first with { RetryAttempt = 1 };

        Assert.NotEqual(
            InspectionSignalIdentity.CommandId(Source, first),
            InspectionSignalIdentity.CommandId(Source, retry));
    }
}
