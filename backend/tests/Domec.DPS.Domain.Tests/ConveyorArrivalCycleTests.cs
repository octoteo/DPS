using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Domain.Tests;

/// <summary>
/// 抓取位到位周期：DataReady 与 PickRequest 按同工位、同到位周期汇合，
/// 同轮重复高电平与重订阅只产生一个取料任务。
/// </summary>
public sealed class ConveyorArrivalCycleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    private static ConveyorArrivalCycle NewCycle(Guid? cycleId = null) =>
        ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(),
            "CONVEYOR-01",
            "Station3028.PickRequest",
            "3028",
            PalletRoute.Upper,
            cycleId ?? Guid.NewGuid(),
            "BOX-001",
            grossWeightKg: 12.5m,
            netWeightKg: 12.0m,
            boxLengthMm: 600m,
            boxWidthMm: 400m,
            boxHeightMm: 300m,
            qualityFlag: null,
            Now);

    [Fact]
    public void RecordDataReady_StartsAwaitingPickWithCompleteBoxDimensions()
    {
        var cycle = NewCycle();

        Assert.Equal(ArrivalCycleStatus.AwaitingPick, cycle.Status);
        Assert.Equal(1, cycle.Version);
        Assert.NotNull(cycle.Box);
        Assert.Equal(600m, cycle.Box!.LengthMm);
        Assert.Equal(300m, cycle.Box.HeightMm);
    }

    [Fact]
    public void TryJoinPickRequest_MergesDataAndRequest_ThenSecondAttemptIsIgnored()
    {
        var cycle = NewCycle();

        Assert.True(cycle.TryJoinPickRequest("BOX-001", Now.AddSeconds(2)));
        Assert.Equal(ArrivalCycleStatus.Planning, cycle.Status);

        // 同轮重复高电平 / 重订阅：不得再产生一个取料任务
        Assert.False(cycle.TryJoinPickRequest("BOX-001", Now.AddSeconds(3)));
    }

    [Fact]
    public void TryJoinPickRequest_AfterDispatch_IsRejectedToPreventDuplicateTask()
    {
        var cycle = NewCycle();
        cycle.TryJoinPickRequest("BOX-001", Now);
        cycle.MarkPickDispatched(Now);

        Assert.False(cycle.TryJoinPickRequest("BOX-001", Now.AddSeconds(1)));
    }

    [Fact]
    public void TryJoinPickRequest_WithMismatchedBarcode_BlocksInsteadOfGuessing()
    {
        var cycle = NewCycle();

        Assert.False(cycle.TryJoinPickRequest("BOX-999", Now.AddSeconds(1)));
        Assert.Equal(ArrivalCycleStatus.Blocked, cycle.Status);
        Assert.Equal("PickBarcodeMismatch", cycle.BlockedReason);
    }

    [Fact]
    public void MarkPickCompleted_RequiresHeldFactAndIsIdempotent()
    {
        var cycle = NewCycle();
        cycle.TryJoinPickRequest("BOX-001", Now);
        cycle.MarkPickDispatched(Now);

        cycle.MarkPickCompleted(Now.AddSeconds(5));
        Assert.Equal(ArrivalCycleStatus.PickDone, cycle.Status);
        var versionAfterFirst = cycle.Version;

        cycle.MarkPickCompleted(Now.AddSeconds(6));
        Assert.Equal(versionAfterFirst, cycle.Version);
    }

    [Fact]
    public void Close_MakesCycleTerminal()
    {
        var cycle = NewCycle();
        cycle.TryJoinPickRequest("BOX-001", Now);
        cycle.Close(Now);

        Assert.Equal(ArrivalCycleStatus.Closed, cycle.Status);
        Assert.False(cycle.TryJoinPickRequest("BOX-001", Now.AddSeconds(1)));
    }

    [Fact]
    public void RecordDataReady_WithoutStationIdentity_IsRejected()
    {
        var ex = Assert.Throws<DomainRuleException>(() =>
            ConveyorArrivalCycle.RecordDataReady(
                Guid.NewGuid(), "CONVEYOR-01", string.Empty, "3028", PalletRoute.Upper,
                Guid.NewGuid(), null, null, null, null, null, null, null, Now));

        Assert.Equal("ArrivalStationRequired", ex.Code);
    }

    [Fact]
    public void ConfirmDataAcknowledged_IsIdempotent()
    {
        var cycle = NewCycle();

        cycle.ConfirmDataAcknowledged(Now.AddSeconds(1));
        var first = cycle.DataAckedAt;
        cycle.ConfirmDataAcknowledged(Now.AddSeconds(9));

        Assert.Equal(first, cycle.DataAckedAt);
    }
}
