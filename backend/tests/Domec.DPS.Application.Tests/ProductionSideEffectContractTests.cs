using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Application.Tests;

public sealed class ProductionSideEffectContractTests
{
    [Fact]
    public void PublicCommandStatusRemainsStableWhileSideEffectOutcomesAreIndependent()
    {
        Assert.Equal(
            [
                "Requested", "Validating", "Accepted", "Executing", "Completed",
                "Rejected", "Failed", "TimedOut", "Cancelled", "Unknown",
            ],
            Enum.GetNames<ProductionCommandStatus>());

        Assert.Equal(
            [
                "NotDispatched", "DispatchedButUnknown", "ProtocolRejected",
                "RemoteRejected", "RemoteFailed", "Succeeded",
            ],
            Enum.GetNames<SideEffectOutcome>());
    }

    [Theory]
    [InlineData(SideEffectOutcome.DispatchedButUnknown, ProductionCommandStatus.Unknown)]
    [InlineData(SideEffectOutcome.ProtocolRejected, ProductionCommandStatus.Failed)]
    [InlineData(SideEffectOutcome.RemoteRejected, ProductionCommandStatus.Rejected)]
    [InlineData(SideEffectOutcome.RemoteFailed, ProductionCommandStatus.Failed)]
    [InlineData(SideEffectOutcome.Succeeded, ProductionCommandStatus.Completed)]
    public void TerminalSideEffectOutcomeHasAnExplicitCommandProjection(
        SideEffectOutcome outcome,
        ProductionCommandStatus expected)
    {
        Assert.Equal(expected, outcome.ToCommandStatus());
    }

    [Fact]
    public void NotDispatchedCannotBeProjectedAsATerminalCommandState()
    {
        Assert.Throws<InvalidOperationException>(() => SideEffectOutcome.NotDispatched.ToCommandStatus());
    }
}
