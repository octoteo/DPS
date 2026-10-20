using System.Text.Json.Serialization;

namespace Domec.DPS.Tests.E2E.Infrastructure;

/// <summary>
/// 标定数据传输模型
/// </summary>
public sealed record StationCalibrationDto(
    string StationId,
    decimal OriginX,
    decimal OriginY,
    decimal OriginZ,
    decimal OrientationDeg,
    long Version,
    string? AuditSignature = null,
    DateTimeOffset? UpdatedAt = null);

public sealed record PickBaselineDto(
    string Area,
    decimal PickX,
    decimal PickY,
    decimal PickZ,
    decimal PickR,
    long Version);

public sealed record CalibrationSaveCommandPayload(
    string StationId,
    decimal OriginX,
    decimal OriginY,
    decimal OriginZ,
    decimal OrientationDeg,
    string? Area = null,
    decimal? PickX = null,
    decimal? PickY = null,
    decimal? PickZ = null,
    decimal? PickR = null,
    string? Reason = "E2E Calibration Save");

/// <summary>
/// 手动点动（Hold-to-Jog）与寸动控制请求
/// </summary>
public sealed record JogCommandPayload(
    string RobotId,
    string Axis,
    string Direction, // "Positive" | "Negative"
    bool IsStepJog = false,
    decimal StepDistanceMm = 0m,
    decimal SpeedPercent = 10m);

/// <summary>
/// 吸盘控制请求（独立与组合）
/// </summary>
public sealed record SetSuctionPayload(
    string RobotId,
    int SuctionCups, // 1, 2, 3 or bitmask 1~7
    string Action); // "Vacuum" | "Blow" | "Release"

/// <summary>
/// MDI 多轴定位请求
/// </summary>
public sealed record ManualPositionPayload(
    string RobotId,
    decimal TargetX,
    decimal TargetY,
    decimal TargetZ,
    decimal TargetR,
    decimal SpeedPercent = 20m);

/// <summary>
/// 回待料位与回原点请求
/// </summary>
public sealed record SafeHomeParkPayload(
    string RobotId,
    decimal SafeHeightZ = 850m);

/// <summary>
/// Echo 镜像回读参数结构（19项发送与回读严格比对）
/// </summary>
public sealed record EchoParametersDto(
    int CommandId,
    string BoxCode,
    string PalletCode,
    decimal PickX, decimal PickY, decimal PickZ, decimal PickR,
    decimal PrePlaceX, decimal PrePlaceY, decimal PrePlaceZ, decimal PrePlaceR,
    decimal TargetX, decimal TargetY, decimal TargetZ, decimal TargetR,
    int TargetLayer, int TargetBox, int TotalLayers, int TotalBoxes,
    int SuctionCups);

/// <summary>
/// PLC 模态弹窗双向确认响应请求
/// </summary>
public sealed record PlcDialogResponsePayload(
    string Area,
    bool Confirmed, // true: 是(确认复位脉冲), false: 否(暂缓排查脉冲)
    string? Reason = null);

/// <summary>
/// 20 工位基线状态矩阵数据
/// </summary>
public sealed record StationMatrixStatusDto(
    string StationCode,
    bool IsActive,
    int TotalLayers,
    int TotalBoxes,
    int CurrentLayer,
    int CurrentBox);
