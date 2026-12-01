using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Domain.Tests;

public sealed class RecoveryCaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 29, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Open_case_requires_target_and_reason_and_cannot_be_reopened()
    {
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PickTask, "task-1", "BOX-1",
            RecoveryReason.RobotTaskUnknown, "pick task unknown", Now);
        Assert.Equal(RecoveryCaseStatus.Open, recoveryCase.Status);

        recoveryCase.Resolve(RecoveryVerdict.ConfirmedHeldByRobot, "operator", "physically held", Now.AddMinutes(1));
        Assert.Equal(RecoveryCaseStatus.Resolved, recoveryCase.Status);

        // 结案后不可改写（WI-RCV-007）。
        Assert.Throws<DomainRuleException>(() =>
            recoveryCase.Resolve(RecoveryVerdict.ConfirmedPlaced, "operator", "again", Now.AddMinutes(2)));
    }

    [Fact]
    public void Resolve_requires_operator_and_reason()
    {
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.BarcodeLabel, "BOX-2", "BOX-2",
            RecoveryReason.BarcodeLabelBlocked, "weight policy unconfigured", Now);

        Assert.Throws<DomainRuleException>(() =>
            recoveryCase.Resolve(RecoveryVerdict.ConfirmedHeldByRobot, " ", "reason", Now.AddMinutes(1)));
        Assert.Throws<DomainRuleException>(() =>
            recoveryCase.Resolve(RecoveryVerdict.ConfirmedHeldByRobot, "operator", " ", Now.AddMinutes(1)));
    }

    [Fact]
    public void Cancel_closes_without_verdict_and_cannot_be_cancelled_twice()
    {
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PlaceTask, "task-3", "BOX-3",
            RecoveryReason.RobotTaskUnknown, "place task unknown", Now);

        recoveryCase.Cancel(Now.AddMinutes(1));
        Assert.Equal(RecoveryCaseStatus.Cancelled, recoveryCase.Status);
        Assert.Null(recoveryCase.Verdict);

        Assert.Throws<DomainRuleException>(() => recoveryCase.Cancel(Now.AddMinutes(2)));
    }
}
