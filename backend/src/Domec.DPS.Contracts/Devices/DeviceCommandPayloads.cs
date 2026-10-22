namespace Domec.DPS.Contracts.Devices;

/// <summary>
/// 手动点动控制命令负载 (Device.StartJog)。
/// </summary>
public sealed record DeviceStartJogPayload(
    string RobotId = "Robot1",
    string Axis = "X1",
    string Direction = "Positive",
    bool IsStepJog = false,
    decimal StepDistanceMm = 0m,
    decimal SpeedPercent = 10m);

/// <summary>
/// 停止点动控制命令负载 (Device.StopJog)。
/// </summary>
public sealed record DeviceStopJogPayload(
    string? RobotId = null,
    string? Axis = null);

/// <summary>
/// 吸盘气动分控命令负载 (Device.SetSuction)。
/// </summary>
public sealed record DeviceSetSuctionPayload(
    string RobotId = "Robot1",
    int SuctionCups = 1,
    string Action = "Vacuum");

/// <summary>
/// MDI 绝对定位命令负载 (Device.ManualPosition)。
/// </summary>
public sealed record DeviceManualPositionPayload(
    string RobotId = "Robot1",
    decimal TargetX = 0m,
    decimal TargetY = 0m,
    decimal TargetZ = 0m,
    decimal TargetR = 0m,
    decimal SpeedPercent = 20m);

/// <summary>
/// 回原点控制命令负载 (Device.Home)。
/// </summary>
public sealed record DeviceHomePayload(
    string RobotId = "Robot1",
    decimal SafeHeightZ = 850m);

/// <summary>
/// 停靠待料位控制命令负载 (Device.Park)。
/// </summary>
public sealed record DeviceParkPayload(
    string RobotId = "Robot1",
    decimal SafeHeightZ = 850m);

/// <summary>
/// 维护示教标定命令负载 (Device.Calibrate)。
/// </summary>
public sealed record DeviceCalibratePayload(
    string? RobotId = "Robot1",
    string? TargetStationId = null,
    decimal? TaughtX = null,
    decimal? TaughtY = null,
    decimal? TaughtZ = null,
    decimal? TaughtR = null,
    string? Reason = null);

/// <summary>
/// PLC 模态报警弹窗双向确认命令负载 (Device.AcknowledgePlcDialog)。
/// </summary>
public sealed record DeviceAcknowledgePlcDialogPayload(
    string Area = "Upper",
    bool Confirmed = true,
    string? Reason = null);

/// <summary>
/// 伺服动力使能控制命令负载 (Device.SetAxisEnable)。
/// </summary>
public sealed record DeviceSetAxisEnablePayload(
    string RobotId = "Robot1",
    bool Enabled = true);

/// <summary>
/// 流程步进复位控制命令负载 (Device.ResetFlow)。
/// </summary>
public sealed record DeviceResetFlowPayload(
    string RobotId = "Robot1");

