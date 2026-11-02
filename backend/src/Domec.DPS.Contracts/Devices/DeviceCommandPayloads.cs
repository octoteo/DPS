using System.Text.Json;
using System.Text.Json.Serialization;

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

/// <summary>
/// 手动控制台单点受控写入命令负载 (Device.WritePoint)。
/// 支持前端 pointKey/logicalKey 与 value/valueText 多形态反序列化同态。
/// </summary>
public sealed record DeviceWritePointPayload
{
    [JsonPropertyName("deviceId")]
    public string DeviceId { get; init; } = string.Empty;

    [JsonPropertyName("pointKey")]
    public string? PointKey { get; init; }

    [JsonPropertyName("logicalKey")]
    public string? LogicalKey { get; init; }

    [JsonPropertyName("value")]
    public JsonElement? Value { get; init; }

    [JsonPropertyName("valueText")]
    public string? ValueText { get; init; }

    [JsonPropertyName("reason")]
    public string? Reason { get; init; }

    /// <summary>
    /// 获取规范逻辑键名 (优先采用 pointKey，回退 logicalKey)
    /// </summary>
    [JsonIgnore]
    public string EffectiveKey => !string.IsNullOrWhiteSpace(PointKey) ? PointKey : (LogicalKey ?? string.Empty);

    /// <summary>
    /// 获取解析后的文本格式数值
    /// </summary>
    [JsonIgnore]
    public string EffectiveValueText
    {
        get
        {
            if (Value.HasValue)
            {
                var el = Value.Value;
                return el.ValueKind switch
                {
                    JsonValueKind.String => el.GetString() ?? string.Empty,
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Number => el.GetRawText(),
                    JsonValueKind.Null => string.Empty,
                    JsonValueKind.Undefined => string.Empty,
                    _ => el.GetRawText()
                };
            }
            return ValueText ?? string.Empty;
        }
    }

    public DeviceWritePointPayload() { }

    public DeviceWritePointPayload(string deviceId, string logicalKey, string valueText, string? reason = null)
    {
        DeviceId = deviceId;
        LogicalKey = logicalKey;
        PointKey = logicalKey;
        ValueText = valueText;
        Reason = reason;
    }
}
