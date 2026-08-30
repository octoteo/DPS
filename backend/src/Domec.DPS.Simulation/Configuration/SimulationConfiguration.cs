using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Communication.Abstractions.Bindings;

namespace Domec.DPS.Simulation.Configuration;

/// <summary>
/// 设备模拟器类型（文档 #55 当前设备基线的三协议：OPC UA / Modbus TCP / Custom TCP）。
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SimulatedDeviceType
{
    OpcUa,
    ModbusTcp,
    CustomTcp,
}

/// <summary>Modbus 周期翻转剧本（模拟状态位跳动）。</summary>
public sealed record ModbusToggleScript(
    [property: JsonPropertyName("area")] ModbusArea Area,
    [property: JsonPropertyName("address")] ushort Address,
    [property: JsonPropertyName("periodMs")] int PeriodMs);

/// <summary>Modbus 寄存器递增剧本（模拟 seq/心跳计数）。</summary>
public sealed record ModbusCounterScript(
    [property: JsonPropertyName("area")] ModbusArea Area,
    [property: JsonPropertyName("address")] ushort Address,
    [property: JsonPropertyName("periodMs")] int PeriodMs,
    [property: JsonPropertyName("step")] ushort Step);

/// <summary>
/// 单台虚拟设备声明（单一 record 含 type + 可空协议字段，风格对齐 BindingProfile 契约）：
/// OpcUa 用 Preset/Values/ExecutionDelayMs；ModbusTcp 用 UnitId/各区域初始映射/Toggles/Counters；
/// CustomTcp 用 Preset/Values/PushIntervalMs。Port 为 null 或 0 表示随机端口。
/// </summary>
public sealed record SimulatedDeviceConfiguration(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] SimulatedDeviceType Type,
    [property: JsonPropertyName("host")] string? Host,
    [property: JsonPropertyName("port")] int? Port,
    [property: JsonPropertyName("unitId")] byte? UnitId,
    [property: JsonPropertyName("preset")] string? Preset,
    [property: JsonPropertyName("executionDelayMs")] int? ExecutionDelayMs,
    [property: JsonPropertyName("pkiRoot")] string? PkiRoot,
    [property: JsonPropertyName("pushIntervalMs")] int? PushIntervalMs,
    [property: JsonPropertyName("values")] IReadOnlyDictionary<string, JsonElement>? Values,
    [property: JsonPropertyName("coils")] IReadOnlyDictionary<string, bool>? Coils,
    [property: JsonPropertyName("discreteInputs")] IReadOnlyDictionary<string, bool>? DiscreteInputs,
    [property: JsonPropertyName("holdingRegisters")] IReadOnlyDictionary<string, ushort>? HoldingRegisters,
    [property: JsonPropertyName("inputRegisters")] IReadOnlyDictionary<string, ushort>? InputRegisters,
    [property: JsonPropertyName("toggles")] IReadOnlyList<ModbusToggleScript>? Toggles,
    [property: JsonPropertyName("counters")] IReadOnlyList<ModbusCounterScript>? Counters);

/// <summary>
/// simulation.json 根模型：声明启用的虚拟设备列表与故障注入开关；
/// bindingProfiles/connectionProfiles 段是供 Task 13（Protocol Switching）与开发者参考的
/// BindingProfile/ConnectionProfile 示例（结构对齐 <see cref="BindingProfile"/>），
/// 模拟器加载时仅做契约形状校验，不参与运行。
/// </summary>
public sealed record SimulationConfiguration(
    [property: JsonPropertyName("devices")] IReadOnlyList<SimulatedDeviceConfiguration> Devices,
    [property: JsonPropertyName("bindingProfiles")] IReadOnlyDictionary<string, JsonElement>? BindingProfiles,
    [property: JsonPropertyName("connectionProfiles")] IReadOnlyDictionary<string, JsonElement>? ConnectionProfiles)
{
    /// <summary>模拟器宿主默认在同目录寻找的配置文件名。</summary>
    public const string DefaultFileName = "simulation.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>从文件加载配置（文件缺失或非法 JSON 抛 <see cref="InvalidOperationException"/>）。</summary>
    public static SimulationConfiguration Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"模拟器配置文件不存在：{path}");
        }

        var json = File.ReadAllText(path);
        try
        {
            return Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException($"模拟器配置文件不是合法 JSON：{path}（{exception.Message}）", exception);
        }
    }

    /// <summary>解析配置 JSON 并做基础形状校验。</summary>
    public static SimulationConfiguration Parse(string json)
    {
        var configuration = JsonSerializer.Deserialize<SimulationConfiguration>(json, SerializerOptions)
            ?? throw new InvalidOperationException("模拟器配置内容为空。");

        if (configuration.Devices.Count == 0)
        {
            throw new InvalidOperationException("模拟器配置至少需要声明一台虚拟设备（devices 数组为空）。");
        }

        var duplicate = configuration.Devices
            .GroupBy(device => device.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"模拟器配置存在重复设备 Id：{duplicate.Key}");
        }

        foreach (var device in configuration.Devices)
        {
            if (string.IsNullOrWhiteSpace(device.Id))
            {
                throw new InvalidOperationException("虚拟设备缺少 id。");
            }
        }

        ValidateBindingProfiles(configuration.BindingProfiles);
        return configuration;
    }

    /// <summary>bindingProfiles 段按 <see cref="BindingProfile"/> 契约形状校验（共享契约对齐，文档 #8）。</summary>
    private static void ValidateBindingProfiles(IReadOnlyDictionary<string, JsonElement>? bindingProfiles)
    {
        if (bindingProfiles is null)
        {
            return;
        }

        foreach (var (name, element) in bindingProfiles)
        {
            try
            {
                var profile = element.Deserialize<BindingProfile>(SerializerOptions);
                if (profile is null || string.IsNullOrWhiteSpace(profile.ProfileId))
                {
                    throw new JsonException("profileId 为空。");
                }
            }
            catch (JsonException exception)
            {
                throw new InvalidOperationException(
                    $"bindingProfiles['{name}'] 不符合 BindingProfile 契约形状：{exception.Message}", exception);
            }
        }
    }
}
