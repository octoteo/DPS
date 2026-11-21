using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Devices;
using Domec.DPS.Server.Security;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 对 Milestone 2 受控设备命令网关安全门禁与 Evidence Provider 进行对抗性实证挑战。
/// </summary>
public sealed class DeviceControlGateSecurityChallengeTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);

    private static readonly CommandGatePolicyCatalog Catalog = new();

    private static readonly CommandGateContext ValidManualContext = new(
        PermissionGranted: true,
        RecentReauthenticationSatisfied: true,
        Reason: "Manual Station Operation Testing",
        ExpectedVersion: 1,
        OperatingMode: "Manual",
        RuntimeState: "Ready",
        ServiceReady: true,
        ServiceDisabledReason: null,
        OperationalReady: true,
        OperationalDisabledReasons: [],
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: true);

    // =========================================================================
    // 1. 权限拦截挑战 (Unauthorized Access without Device.Control)
    // =========================================================================

    [Theory]
    [InlineData(CommandTypes.DeviceStartJog)]
    [InlineData(CommandTypes.DeviceStopJog)]
    [InlineData(CommandTypes.DeviceHome)]
    [InlineData(CommandTypes.DevicePark)]
    [InlineData(CommandTypes.DeviceSetSuction)]
    [InlineData(CommandTypes.DeviceManualPosition)]
    [InlineData(CommandTypes.DeviceSetAxisEnable)]
    [InlineData(CommandTypes.DeviceResetFlow)]
    [InlineData(CommandTypes.DeviceWritePoint)]
    public void GateEvaluator_RejectsWhenDeviceControlPermissionMissing(string commandType)
    {
        Assert.True(Catalog.TryGet(commandType, out var policy));

        var unauthorizedContext = ValidManualContext with { PermissionGranted = false };
        var decision = CommandGateEvaluator.Evaluate(policy, unauthorizedContext);

        Assert.False(decision.Allowed);
        Assert.Equal("PermissionDenied", decision.Code);
    }

    [Fact]
    public void GateEvaluator_RejectsCalibrateWhenCalibrationEditPermissionMissing()
    {
        Assert.True(Catalog.TryGet(CommandTypes.DeviceCalibrate, out var policy));

        var unauthorizedContext = ValidManualContext with { PermissionGranted = false };
        var decision = CommandGateEvaluator.Evaluate(policy, unauthorizedContext);

        Assert.False(decision.Allowed);
        Assert.Equal("PermissionDenied", decision.Code);
    }

    // =========================================================================
    // 2. 运行模式拦截挑战 (OperatingMode: Automatic / Unknown vs Manual)
    // =========================================================================

    [Theory]
    [InlineData(CommandTypes.DeviceStartJog, "Automatic")]
    [InlineData(CommandTypes.DeviceStartJog, "Unknown")]
    [InlineData(CommandTypes.DeviceHome, "Automatic")]
    [InlineData(CommandTypes.DeviceHome, "Unknown")]
    [InlineData(CommandTypes.DevicePark, "Automatic")]
    [InlineData(CommandTypes.DevicePark, "Unknown")]
    [InlineData(CommandTypes.DeviceSetSuction, "Automatic")]
    [InlineData(CommandTypes.DeviceSetSuction, "Unknown")]
    [InlineData(CommandTypes.DeviceManualPosition, "Automatic")]
    [InlineData(CommandTypes.DeviceManualPosition, "Unknown")]
    [InlineData(CommandTypes.DeviceCalibrate, "Automatic")]
    [InlineData(CommandTypes.DeviceCalibrate, "Unknown")]
    [InlineData(CommandTypes.DeviceSetAxisEnable, "Automatic")]
    [InlineData(CommandTypes.DeviceSetAxisEnable, "Unknown")]
    [InlineData(CommandTypes.DeviceResetFlow, "Automatic")]
    [InlineData(CommandTypes.DeviceResetFlow, "Unknown")]
    [InlineData(CommandTypes.DeviceWritePoint, "Automatic")]
    [InlineData(CommandTypes.DeviceWritePoint, "Unknown")]
    public void GateEvaluator_RejectsNonManualOperatingModes_ForHighRiskDeviceCommands(
        string commandType, string operatingMode)
    {
        Assert.True(Catalog.TryGet(commandType, out var policy));

        var context = ValidManualContext with { OperatingMode = operatingMode };
        var decision = CommandGateEvaluator.Evaluate(policy, context);

        Assert.False(decision.Allowed);
        Assert.Equal("OperatingModeNotAllowed", decision.Code);
    }

    [Theory]
    [InlineData("Manual")]
    [InlineData("Automatic")]
    [InlineData("Unknown")]
    public void GateEvaluator_AllowsStopJog_InAnyOperatingMode_ForSafety(string operatingMode)
    {
        Assert.True(Catalog.TryGet(CommandTypes.DeviceStopJog, out var policy));

        var context = ValidManualContext with { OperatingMode = operatingMode };
        var decision = CommandGateEvaluator.Evaluate(policy, context);

        Assert.True(decision.Allowed);
    }

    // =========================================================================
    // 3. 运行状态拦截挑战 (RuntimeState: Faulted / Stopping vs Ready/Paused/Maintenance)
    // =========================================================================

    [Theory]
    [InlineData(CommandTypes.DeviceStartJog, "Faulted")]
    [InlineData(CommandTypes.DeviceStartJog, "Stopping")]
    [InlineData(CommandTypes.DeviceStartJog, "Initializing")]
    [InlineData(CommandTypes.DeviceStartJog, "Unknown")]
    [InlineData(CommandTypes.DeviceHome, "Faulted")]
    [InlineData(CommandTypes.DeviceHome, "Stopping")]
    [InlineData(CommandTypes.DevicePark, "Faulted")]
    [InlineData(CommandTypes.DevicePark, "Stopping")]
    [InlineData(CommandTypes.DeviceSetSuction, "Faulted")]
    [InlineData(CommandTypes.DeviceSetSuction, "Stopping")]
    [InlineData(CommandTypes.DeviceManualPosition, "Faulted")]
    [InlineData(CommandTypes.DeviceManualPosition, "Stopping")]
    [InlineData(CommandTypes.DeviceSetAxisEnable, "Faulted")]
    [InlineData(CommandTypes.DeviceSetAxisEnable, "Stopping")]
    [InlineData(CommandTypes.DeviceResetFlow, "Stopping")]
    [InlineData(CommandTypes.DeviceResetFlow, "Initializing")]
    [InlineData(CommandTypes.DeviceResetFlow, "Unknown")]
    public void GateEvaluator_RejectsDisallowedRuntimeStates_ForHighRiskDeviceCommands(
        string commandType, string runtimeState)
    {
        Assert.True(Catalog.TryGet(commandType, out var policy));

        var context = ValidManualContext with { RuntimeState = runtimeState };
        var decision = CommandGateEvaluator.Evaluate(policy, context);

        Assert.False(decision.Allowed);
        Assert.Equal("RuntimeStateNotAllowed", decision.Code);
    }

    [Theory]
    [InlineData("Ready")]
    [InlineData("Paused")]
    [InlineData("Maintenance")]
    public void GateEvaluator_AllowsAllowedRuntimeStates_ForHighRiskDeviceCommands(string runtimeState)
    {
        Assert.True(Catalog.TryGet(CommandTypes.DeviceStartJog, out var policy));

        var context = ValidManualContext with { RuntimeState = runtimeState };
        var decision = CommandGateEvaluator.Evaluate(policy, context);

        Assert.True(decision.Allowed);
    }

    [Theory]
    [InlineData("Faulted")]
    [InlineData("Stopping")]
    [InlineData("Initializing")]
    [InlineData("Unknown")]
    public void GateEvaluator_AllowsStopJog_InFaultedOrStopping_ForSafetyStop(string runtimeState)
    {
        Assert.True(Catalog.TryGet(CommandTypes.DeviceStopJog, out var policy));

        var context = ValidManualContext with { RuntimeState = runtimeState };
        var decision = CommandGateEvaluator.Evaluate(policy, context);

        Assert.True(decision.Allowed);
    }

    [Fact]
    public void GateEvaluator_AllowsResetFlow_InFaultedState_ForFaultRecovery()
    {
        Assert.True(Catalog.TryGet(CommandTypes.DeviceResetFlow, out var policy));

        var context = ValidManualContext with { RuntimeState = "Faulted" };
        var decision = CommandGateEvaluator.Evaluate(policy, context);

        Assert.True(decision.Allowed);
    }

    // =========================================================================
    // 4. Device.ManualPosition 坐标边界与软限位实证挑战
    // =========================================================================

    [Theory]
    [InlineData(10000.001, 0, 0, 0)]    // X 超过 +10000mm
    [InlineData(-10000.001, 0, 0, 0)]   // X 低于 -10000mm
    [InlineData(0, 10000.001, 0, 0)]    // Y 超过 +10000mm
    [InlineData(0, -10000.001, 0, 0)]   // Y 低于 -10000mm
    [InlineData(0, 0, -0.001, 0)]       // Z 负值
    [InlineData(0, 0, 10000.001, 0)]    // Z 超过 10000mm
    public async Task ManualPositionGate_RejectsCoordinatesBeyondExtremeLimits(
        double x, double y, double z, double r)
    {
        var provider = new DeviceManualPositionGateEvidenceProvider();
        var payload = new DeviceManualPositionPayload("Robot1", (decimal)x, (decimal)y, (decimal)z, (decimal)r, 20m);
        var request = CreateGateRequest(CommandTypes.DeviceManualPosition, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("CoordinateOutOfRange", evidence.Code);
    }

    [Theory]
    [InlineData(360.001)]
    [InlineData(-360.001)]
    [InlineData(720.0)]
    public async Task ManualPositionGate_RejectsRotationAnglesBeyond360(double r)
    {
        var provider = new DeviceManualPositionGateEvidenceProvider();
        var payload = new DeviceManualPositionPayload("Robot1", 100m, 100m, 100m, (decimal)r, 20m);
        var request = CreateGateRequest(CommandTypes.DeviceManualPosition, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("RotationOutOfRange", evidence.Code);
    }

    [Fact]
    public async Task ManualPositionGate_DemonstratesWorkerClaimDiscrepancy_SoftLimitsNotEnforcedAtGate()
    {
        // Worker 交付报告宣称：“四轴坐标软限位校验（X: 0~3000, Y: 0~2000, Z: 0~1500, R: -180~180）”
        // 对抗性实证：传入超出宣称限位的坐标 (X=5000, Y=3000, Z=2000, R=270, 或负X=-500)
        // 验证 Gate 是否阻断：实证表明 Gate 允许，因为 Gate 阈值为 -10000..10000 / 0..10000 / -360..360
        var provider = new DeviceManualPositionGateEvidenceProvider();
        var payload = new DeviceManualPositionPayload(
            RobotId: "Robot1",
            TargetX: 5000m,   // 超过 Worker 宣称的 3000
            TargetY: 3000m,   // 超过 Worker 宣称的 2000
            TargetZ: 2000m,   // 超过 Worker 宣称的 1500
            TargetR: 270m,    // 超过 Worker 宣称的 180
            SpeedPercent: 20m);

        var request = CreateGateRequest(CommandTypes.DeviceManualPosition, payload);
        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        // 实证：门禁并未施加 Worker 声称的 0~3000/0~2000/0~1500/-180~180 限制
        Assert.True(evidence.TargetStateEvidence, "Gate allowed values exceeding worker's claimed soft limits");
    }

    [Fact]
    public async Task ManualPositionGate_PermitsNegativeXAndYCoordinates()
    {
        // 对抗性实证：在物理工作台上负坐标可能越界，但在 Gate 层允许负 X 和负 Y
        var provider = new DeviceManualPositionGateEvidenceProvider();
        var payload = new DeviceManualPositionPayload(
            RobotId: "Robot1",
            TargetX: -500m,
            TargetY: -300m,
            TargetZ: 100m,
            TargetR: 0m,
            SpeedPercent: 10m);

        var request = CreateGateRequest(CommandTypes.DeviceManualPosition, payload);
        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.True(evidence.TargetStateEvidence);
    }

    // =========================================================================
    // 5. JOG 轴名称与方向挑战 (Axis Names & Direction)
    // =========================================================================

    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("Z3")]
    [InlineData("FOO")]
    [InlineData("RANDOM_AXIS")]
    public async Task StartJogGate_RejectsInvalidAxisNames(string invalidAxis)
    {
        var provider = new DeviceStartJogGateEvidenceProvider();
        var payload = new DeviceStartJogPayload(RobotId: "Robot1", Axis: invalidAxis, Direction: "Positive");
        var request = CreateGateRequest(CommandTypes.DeviceStartJog, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("InvalidAxis", evidence.Code);
    }

    [Theory]
    [InlineData("X1")]
    [InlineData("Y1")]
    [InlineData("Z1")]
    [InlineData("R1")]
    [InlineData("X2")]
    [InlineData("Y2")]
    [InlineData("Z2")]
    [InlineData("R2")]
    [InlineData("X")]
    [InlineData("Y")]
    [InlineData("Z")]
    [InlineData("R")]
    [InlineData("X+")]
    [InlineData("X-")]
    public async Task StartJogGate_AcceptsValidAxisNames(string validAxis)
    {
        var provider = new DeviceStartJogGateEvidenceProvider();
        var payload = new DeviceStartJogPayload(RobotId: "Robot1", Axis: validAxis, Direction: "Positive");
        var request = CreateGateRequest(CommandTypes.DeviceStartJog, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.True(evidence.TargetStateEvidence);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("2")]
    [InlineData("InvalidDirection")]
    public async Task StartJogGate_SurfacesGap_DirectionIsNotValidatedAtGate(string direction)
    {
        // 对抗性实证漏洞：DeviceStartJogGateEvidenceProvider 从未校验 Direction 参数！
        // 传入非法方向字符串如 "-1"、"2"、"InvalidDirection" 均能通过 Gate！
        var provider = new DeviceStartJogGateEvidenceProvider();
        var payload = new DeviceStartJogPayload(RobotId: "Robot1", Axis: "X1", Direction: direction);
        var request = CreateGateRequest(CommandTypes.DeviceStartJog, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.True(evidence.TargetStateEvidence, "Direction was not validated by StartJog gate provider");
    }

    // =========================================================================
    // 6. 吸盘参数与控制挑战 (Suction Cup Parameters & Actions)
    // =========================================================================

    [Theory]
    [InlineData(0)]   // 低于 1
    [InlineData(-1)]  // 负值
    [InlineData(8)]   // 高于 7
    [InlineData(99)]  // 越界
    public async Task SetSuctionGate_RejectsInvalidSuctionCups(int invalidCups)
    {
        var provider = new DeviceSetSuctionGateEvidenceProvider();
        var payload = new DeviceSetSuctionPayload(RobotId: "Robot1", SuctionCups: invalidCups, Action: "Vacuum");
        var request = CreateGateRequest(CommandTypes.DeviceSetSuction, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("InvalidSuctionCups", evidence.Code);
    }

    [Theory]
    [InlineData("InvalidAction")]
    [InlineData("Drop")]
    [InlineData("Suck")]
    [InlineData("BlowHard")]
    public async Task SetSuctionGate_RejectsInvalidActions(string invalidAction)
    {
        var provider = new DeviceSetSuctionGateEvidenceProvider();
        var payload = new DeviceSetSuctionPayload(RobotId: "Robot1", SuctionCups: 1, Action: invalidAction);
        var request = CreateGateRequest(CommandTypes.DeviceSetSuction, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("InvalidSuctionAction", evidence.Code);
    }

    [Theory]
    [InlineData("Vacuum")]
    [InlineData("Blow")]
    [InlineData("Release")]
    [InlineData("Off")]
    public async Task SetSuctionGate_AcceptsValidActions(string validAction)
    {
        var provider = new DeviceSetSuctionGateEvidenceProvider();
        var payload = new DeviceSetSuctionPayload(RobotId: "Robot1", SuctionCups: 3, Action: validAction);
        var request = CreateGateRequest(CommandTypes.DeviceSetSuction, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.True(evidence.TargetStateEvidence);
    }

    [Theory]
    [InlineData("InvalidRobotId")]
    [InlineData("AreaC")]
    [InlineData("Robot99")]
    public async Task SetSuctionGate_SurfacesGap_RobotIdIsNotValidatedAtGate(string invalidRobotId)
    {
        // 对抗性实证漏洞：DeviceSetSuctionGateEvidenceProvider 未对 RobotId 进行工区范围限制
        var provider = new DeviceSetSuctionGateEvidenceProvider();
        var payload = new DeviceSetSuctionPayload(RobotId: invalidRobotId, SuctionCups: 1, Action: "Vacuum");
        var request = CreateGateRequest(CommandTypes.DeviceSetSuction, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.True(evidence.TargetStateEvidence, "RobotId was not validated by SetSuction gate provider");
    }

    // =========================================================================
    // 7. 单点写入门禁校验 (WritePoint Evidence Provider)
    // =========================================================================

    [Fact]
    public async Task WritePointGate_AcceptsValidPayload()
    {
        var provider = new DeviceWritePointGateEvidenceProvider();
        var payload = new DeviceWritePointPayload("ROBOT-01", "DigitalOutputs.GreenLight", "true");
        var request = CreateGateRequest(CommandTypes.DeviceWritePoint, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.True(evidence.TargetStateEvidence);
        Assert.Null(evidence.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task WritePointGate_RejectsEmptyDeviceId(string? invalidDeviceId)
    {
        var provider = new DeviceWritePointGateEvidenceProvider();
        var payload = new DeviceWritePointPayload(invalidDeviceId!, "DigitalOutputs.GreenLight", "true");
        var request = CreateGateRequest(CommandTypes.DeviceWritePoint, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("InvalidDeviceId", evidence.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task WritePointGate_RejectsEmptyPointKey(string? invalidPointKey)
    {
        var provider = new DeviceWritePointGateEvidenceProvider();
        var payload = new DeviceWritePointPayload("ROBOT-01", invalidPointKey!, "true");
        var request = CreateGateRequest(CommandTypes.DeviceWritePoint, payload);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("InvalidPointKey", evidence.Code);
    }

    [Fact]
    public async Task WritePointGate_RejectsInvalidPayloadJson()
    {
        var provider = new DeviceWritePointGateEvidenceProvider();
        var request = new CommandTargetGateRequest(
            CommandType: CommandTypes.DeviceWritePoint,
            PayloadJson: "not-a-valid-json",
            ActorUserId: "test-operator",
            ExpectedVersion: 1);

        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("InvalidDevicePayload", evidence.Code);
    }

    private static CommandTargetGateRequest CreateGateRequest<T>(string commandType, T payload) =>
        new(
            CommandType: commandType,
            PayloadJson: JsonSerializer.Serialize(payload),
            ActorUserId: "test-operator",
            ExpectedVersion: 1);
}
