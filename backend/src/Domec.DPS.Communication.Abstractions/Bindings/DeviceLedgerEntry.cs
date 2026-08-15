using System.Text.Json.Serialization;
using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Abstractions.Bindings;

/// <summary>
/// 设备台账条目（文档 #7）：
/// 描述当前现场安装了什么设备、该设备当前通过什么协议连接。
/// ConnectionProfile/BindingProfile/TimingProfile 均为引用名（引用解析由配置装载器负责）。
/// </summary>
public sealed record DeviceLedgerEntry(
    [property: JsonPropertyName("deviceId")] DeviceId DeviceId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("deviceType")] string DeviceType,
    [property: JsonPropertyName("deviceProfile")] string DeviceProfile,
    [property: JsonPropertyName("protocol")] string Protocol,
    [property: JsonPropertyName("connectionProfile")] string ConnectionProfile,
    [property: JsonPropertyName("bindingProfile")] string BindingProfile,
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("criticality")] DeviceCriticality DeviceCriticality,
    [property: JsonPropertyName("timingProfile")] string TimingProfile,
    [property: JsonPropertyName("revision")] int Revision);

/// <summary>
/// 协议连接配置描述符（按引用名被设备台账引用）。
/// TODO_SITE_CONFIRMATION：OPC UA endpointUrl/证书路径、Modbus unitId 等
/// 协议特定参数统一放入 ExtraOptions，具体键名与取值待现场签署确认。
/// </summary>
public sealed record ConnectionProfileDescriptor(
    [property: JsonPropertyName("protocol")] string Protocol,
    [property: JsonPropertyName("host")] string Host,
    [property: JsonPropertyName("port")] int Port,
    [property: JsonPropertyName("extraOptions")] IReadOnlyDictionary<string, string?> ExtraOptions);
