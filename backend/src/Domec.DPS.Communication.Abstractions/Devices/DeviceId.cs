using System.Text.Json.Serialization;

namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 设备标识（L1 强类型模型，文档 #6.1）。
/// 设备台账中 DeviceId 的强类型形式。
/// </summary>
public readonly record struct DeviceId
{
    /// <summary>初始化设备标识，值不能为 null 或空白。</summary>
    [JsonConstructor]
    public DeviceId(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        Value = value;
    }

    /// <summary>设备标识值（如 "ROBOT-01"）。</summary>
    public string Value { get; }

    public override string ToString() => Value;
}
