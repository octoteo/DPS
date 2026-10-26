using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;

namespace Domec.DPS.Communication.Runtime.Bindings;

/// <summary>
/// Binding 编译校验（文档 #17）：启动时拒绝四类错误配置——
/// a) Profile 点位/操作缺 Binding；b) 类型不兼容；c) 协议能力不足；d) Codec 不存在（本期占位校验）。
/// 每条错误带类别前缀；任一错误即抛 <see cref="DeviceIoException"/>（ConfigurationError）。
/// </summary>
internal static class BindingValidator
{
    /// <summary>已知协议标识（与各 Driver 项目一致）。</summary>
    public const string OpcUaProtocolId = "OpcUa";
    public const string ModbusTcpProtocolId = "ModbusTcp";
    public const string CustomTcpProtocolId = "CustomTcp";

    /// <summary>执行全部校验，返回错误列表（空列表 = 通过）。</summary>
    public static IReadOnlyList<string> Validate(
        DeviceId deviceId,
        DeviceProfileDescriptor deviceProfile,
        BindingProfile binding,
        ProtocolCapabilities capabilities,
        string protocolId)
    {
        ArgumentNullException.ThrowIfNull(deviceProfile);
        ArgumentNullException.ThrowIfNull(binding);

        var errors = new List<string>();

        ValidateProfileConsistency(deviceId, deviceProfile, binding, protocolId, errors);
        ValidateCapabilityRequirements(deviceProfile, capabilities, errors);
        ValidateTypeCompatibility(deviceId, deviceProfile, binding, protocolId, errors);
        ValidateCodecReferences(deviceId, deviceProfile, binding, protocolId, errors);

        return errors;
    }

    /// <summary>a 类 + 引用一致性：Profile 点位/操作与 Binding 双向对齐、协议声明一致。</summary>
    private static void ValidateProfileConsistency(
        DeviceId deviceId,
        DeviceProfileDescriptor deviceProfile,
        BindingProfile binding,
        string protocolId,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(binding.Protocol))
        {
            errors.Add("[配置不完整] Binding Profile 未声明协议");
        }
        else if (!string.Equals(binding.Protocol, protocolId, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"[配置不一致] 台账协议 {protocolId} 与 Binding Profile 协议 {binding.Protocol} 不一致");
        }

        foreach (var point in deviceProfile.Points)
        {
            if (!binding.Points.ContainsKey(point.Key))
            {
                errors.Add($"[缺少绑定] 设备 {deviceId}：Profile {deviceProfile.ProfileId} 要求点位 {point.Key}，但 Binding Profile {binding.ProfileId} 缺少该 Binding");
            }
        }

        foreach (var operation in deviceProfile.Operations)
        {
            if (!binding.Operations.ContainsKey(operation.Key))
            {
                errors.Add($"[缺少绑定] 设备 {deviceId}：Profile {deviceProfile.ProfileId} 要求操作 {operation.Key}，但 Binding Profile {binding.ProfileId} 缺少该 Binding");
            }
        }

        var pointKeys = deviceProfile.Points.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var boundKey in binding.Points.Keys)
        {
            if (!pointKeys.Contains(boundKey))
            {
                errors.Add($"[缺少绑定] 设备 {deviceId}：Binding Profile {binding.ProfileId} 引用了 Profile 未定义的点位 {boundKey}");
            }
        }

        var operationKeys = deviceProfile.Operations.Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var boundKey in binding.Operations.Keys)
        {
            if (!operationKeys.Contains(boundKey))
            {
                errors.Add($"[缺少绑定] 设备 {deviceId}：Binding Profile {binding.ProfileId} 引用了 Profile 未定义的操作 {boundKey}");
            }
        }
    }

    /// <summary>c 类：Profile 访问需求与 <see cref="ProtocolCapabilities"/>（文档 #15/#17）。</summary>
    private static void ValidateCapabilityRequirements(
        DeviceProfileDescriptor deviceProfile,
        ProtocolCapabilities capabilities,
        List<string> errors)
    {
        foreach (var point in deviceProfile.Points)
        {
            var needsRead = point.Access is DeviceAccess.Read or DeviceAccess.ReadWrite;
            var needsWrite = point.Access is DeviceAccess.ReadWrite or DeviceAccess.WriteOnly;
            var needsObserve = point.Access == DeviceAccess.ReadObserve;

            if (needsRead && !capabilities.HasFlag(ProtocolCapabilities.Read))
            {
                errors.Add($"[协议能力不足] 点位 {point.Key} 要求 Read，但协议未声明该能力");
            }

            if (needsWrite && !capabilities.HasFlag(ProtocolCapabilities.Write))
            {
                errors.Add($"[协议能力不足] 点位 {point.Key} 要求 Write，但协议未声明该能力");
            }

            if (needsObserve && !capabilities.HasFlag(ProtocolCapabilities.Observe))
            {
                errors.Add($"[协议能力不足] 点位 {point.Key} 要求 Observe（订阅/受控周期读），但协议未声明该能力");
            }
        }

        if (deviceProfile.Operations.Count > 0 && !capabilities.HasFlag(ProtocolCapabilities.Invoke))
        {
            errors.Add($"[协议能力不足] Profile {deviceProfile.ProfileId} 声明了 {deviceProfile.Operations.Count} 个操作，但协议未声明 Invoke 能力");
        }
    }

    /// <summary>b 类：类型/结构兼容性基础校验（离线可判定的部分）。</summary>
    private static void ValidateTypeCompatibility(
        DeviceId deviceId,
        DeviceProfileDescriptor deviceProfile,
        BindingProfile binding,
        string protocolId,
        List<string> errors)
    {
        if (string.Equals(protocolId, ModbusTcpProtocolId, StringComparison.OrdinalIgnoreCase))
        {
            ValidateModbusBindings(deviceId, deviceProfile, binding, errors);
        }
        else if (string.Equals(protocolId, OpcUaProtocolId, StringComparison.OrdinalIgnoreCase))
        {
            ValidateOpcUaBindings(deviceId, deviceProfile, binding, errors);
        }
        else if (string.Equals(protocolId, CustomTcpProtocolId, StringComparison.OrdinalIgnoreCase))
        {
            ValidateCustomTcpPointSources(deviceId, binding, errors);
        }
    }

    /// <summary>
    /// Modbus 类型校验：
    /// 位区域（Coil/DiscreteInput）只接受 bool；字区域（Holding/InputRegister）要求 DataType 可映射到 CLR 类型
    /// 且与 DevicePointDefinition.Type 一致——由此覆盖"UInt32 点位但 RegisterCount=1"类错误
    /// （例如 DataType=UInt16 占 1 寄存器，无法承载 UInt32 点位，文档 #17）。
    /// </summary>
    private static void ValidateModbusBindings(
        DeviceId deviceId,
        DeviceProfileDescriptor deviceProfile,
        BindingProfile binding,
        List<string> errors)
    {
        var pointTypes = deviceProfile.Points.ToDictionary(p => p.Key, p => p.Type, StringComparer.Ordinal);

        foreach (var (key, entry) in binding.Points)
        {
            if (!pointTypes.TryGetValue(key, out var pointType))
            {
                continue; // a 类已报告
            }

            if (entry.Area is not { } area)
            {
                errors.Add($"[类型不兼容] 设备 {deviceId}：Modbus 点位 {key} 缺少区域（Area）");
                continue;
            }

            if (area is ModbusArea.Coil or ModbusArea.DiscreteInput)
            {
                if (pointType != typeof(bool))
                {
                    errors.Add($"[类型不兼容] 设备 {deviceId}：Modbus 位区域 {area} 只支持 bool 点位，{key} 声明为 {pointType.Name}");
                }

                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.DataType))
            {
                errors.Add($"[类型不兼容] 设备 {deviceId}：Modbus 点位 {key} 缺少 DataType");
                continue;
            }

            if (!TryMapModbusClrType(entry.DataType, out var clrType))
            {
                errors.Add($"[类型不兼容] 设备 {deviceId}：Modbus 点位 {key} 的 DataType '{entry.DataType}' 无法识别");
                continue;
            }

            if (clrType != pointType)
            {
                errors.Add($"[类型不兼容] 设备 {deviceId}：Modbus 点位 {key} 的 DataType '{entry.DataType}'（占 {entry.RegisterCount} 寄存器）与逻辑类型 {pointType.Name} 不匹配");
            }
        }
    }

    /// <summary>
    /// OPC UA 基础校验：离线只能验证 NodeId/策略存在性；
    /// 服务端真实类型需在 Candidate Connection 探针阶段验证（文档 #19），编译期不做臆断。
    /// </summary>
    private static void ValidateOpcUaBindings(
        DeviceId deviceId,
        DeviceProfileDescriptor deviceProfile,
        BindingProfile binding,
        List<string> errors)
    {
        foreach (var (key, entry) in binding.Points)
        {
            if (string.IsNullOrWhiteSpace(entry.NodeId))
            {
                errors.Add($"[类型不兼容] 设备 {deviceId}：OpcUa 点位 {key} 缺少 NodeId");
            }
        }

        foreach (var (key, entry) in binding.Operations)
        {
            var hasMethod = !string.IsNullOrWhiteSpace(entry.NodeId);
            var hasWriteStrategy = !string.IsNullOrWhiteSpace(entry.WriteStrategy);
            if (!hasMethod && !hasWriteStrategy)
            {
                errors.Add($"[类型不兼容] 设备 {deviceId}：OpcUa 操作 {key} 既缺少 Method NodeId 也缺少写策略（WriteStrategy），无法实现 Invoke（文档 #12）");
            }
        }
    }

    /// <summary>Custom TCP 点位必须有 Codec 数据源名（Source）。</summary>
    private static void ValidateCustomTcpPointSources(
        DeviceId deviceId,
        BindingProfile binding,
        List<string> errors)
    {
        foreach (var (key, entry) in binding.Points)
        {
            if (string.IsNullOrWhiteSpace(entry.Source))
            {
                errors.Add($"[类型不兼容] 设备 {deviceId}：CustomTcp 点位 {key} 缺少数据源（Source）");
            }
        }
    }

    /// <summary>
    /// d 类：Codec 引用校验。
    /// TODO_SITE_CONFIRMATION：本期 Codec Registry 尚未落地（Task 11 后续），
    /// 仅校验 CustomTcp 操作的 codec 命令（Command）非空——非空即视为现场预留引用。
    /// </summary>
    private static void ValidateCodecReferences(
        DeviceId deviceId,
        DeviceProfileDescriptor deviceProfile,
        BindingProfile binding,
        string protocolId,
        List<string> errors)
    {
        if (!string.Equals(protocolId, CustomTcpProtocolId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var operationKeys = deviceProfile.Operations.Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, entry) in binding.Operations)
        {
            if (!operationKeys.Contains(key))
            {
                continue; // a 类已报告
            }

            if (string.IsNullOrWhiteSpace(entry.Command))
            {
                errors.Add($"[Codec 缺失] 设备 {deviceId}：CustomTcp 操作 {key} 未引用 Codec 命令（Command 为空）");
            }
        }
    }

    private static bool TryMapModbusClrType(string dataType, out Type clrType)
    {
        clrType = dataType switch
        {
            "Bool" => typeof(bool),
            "UInt16" => typeof(ushort),
            "Int16" => typeof(short),
            "UInt32" => typeof(uint),
            "Int32" => typeof(int),
            "UInt64" => typeof(ulong),
            "Int64" => typeof(long),
            "Float32" => typeof(float),
            "Float64" or "Double" => typeof(double),
            "String" => typeof(string),
            _ => null!,
        };
        return clrType is not null;
    }
}
