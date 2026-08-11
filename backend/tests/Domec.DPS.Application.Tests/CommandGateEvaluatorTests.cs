using Domec.DPS.Application.Commands;

namespace Domec.DPS.Application.Tests;

public sealed class CommandGateEvaluatorTests
{
    private static readonly CommandGatePolicy HighRiskPolicy = new(
        "Recipe.Publish",
        "Recipe.Publish",
        CommandRiskLevel.High,
        RequiresRecentReauthentication: true,
        RequiresReason: true,
        RequiresExpectedVersion: true,
        RequiresServiceReady: true,
        RequiresOperationalReady: true,
        RequiresGoodFreshDeviceEvidence: true,
        RequiresTargetStateEvidence: true,
        new HashSet<string>(["Manual"], StringComparer.Ordinal),
        new HashSet<string>(["Ready", "Maintenance"], StringComparer.Ordinal));

    private static readonly CommandGateContext AllowedContext = new(
        PermissionGranted: true,
        RecentReauthenticationSatisfied: true,
        Reason: "Approved engineering change",
        ExpectedVersion: 7,
        OperatingMode: "Manual",
        RuntimeState: "Ready",
        ServiceReady: true,
        ServiceDisabledReason: null,
        OperationalReady: true,
        OperationalDisabledReasons: [],
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: true);

    [Fact]
    public void Complete_high_risk_evidence_is_allowed()
    {
        var result = CommandGateEvaluator.Evaluate(HighRiskPolicy, AllowedContext);

        Assert.True(result.Allowed);
        Assert.Null(result.Code);
        Assert.Null(result.DisabledReason);
    }

    [Theory]
    [MemberData(nameof(RejectedContexts))]
    public void Missing_gate_evidence_is_rejected_with_a_stable_reason(
        CommandGateContext context,
        string expectedCode)
    {
        var result = CommandGateEvaluator.Evaluate(HighRiskPolicy, context);

        Assert.False(result.Allowed);
        Assert.Equal(expectedCode, result.Code);
        Assert.False(string.IsNullOrWhiteSpace(result.DisabledReason));
        Assert.False(string.IsNullOrWhiteSpace(result.RecoveryHint));
    }

    [Fact]
    public void Gate_order_does_not_leak_runtime_state_before_permission()
    {
        var result = CommandGateEvaluator.Evaluate(
            HighRiskPolicy,
            AllowedContext with
            {
                PermissionGranted = false,
                RecentReauthenticationSatisfied = false,
                Reason = null,
                OperatingMode = "Automatic",
                RuntimeState = "Faulted",
                ServiceReady = false,
                OperationalReady = false,
                GoodFreshDeviceEvidence = false,
                TargetStateEvidence = false,
                ExpectedVersion = null,
            });

        Assert.Equal("PermissionDenied", result.Code);
    }

    public static TheoryData<CommandGateContext, string> RejectedContexts() => new()
    {
        { AllowedContext with { PermissionGranted = false }, "PermissionDenied" },
        { AllowedContext with { RecentReauthenticationSatisfied = false }, "RecentReauthenticationRequired" },
        { AllowedContext with { Reason = "  " }, "CommandReasonRequired" },
        { AllowedContext with { OperatingMode = "Automatic" }, "OperatingModeNotAllowed" },
        { AllowedContext with { RuntimeState = "Faulted" }, "RuntimeStateNotAllowed" },
        {
            AllowedContext with
            {
                ServiceReady = false,
                ServiceDisabledReason = "RealtimeDeliveryUnavailable",
            },
            "RealtimeDeliveryUnavailable"
        },
        {
            AllowedContext with
            {
                OperationalReady = false,
                OperationalDisabledReasons = ["PLC evidence requires reconciliation"],
            },
            "OperationalNotReady"
        },
        { AllowedContext with { GoodFreshDeviceEvidence = false }, "DeviceEvidenceNotReady" },
        { AllowedContext with { TargetStateEvidence = false }, "TargetStateGateNotSatisfied" },
        { AllowedContext with { ExpectedVersion = null }, "ExpectedVersionRequired" },
    };
}
