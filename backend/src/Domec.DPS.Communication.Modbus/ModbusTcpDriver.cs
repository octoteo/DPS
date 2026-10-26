using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Sockets;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Modbus.Planning;
using Domec.DPS.Communication.Modbus.Values;
using Domec.DPS.Communication.Runtime.Protocols;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.Modbus;

/// <summary>
/// Modbus TCP Driver（文档 #13/#25）：协议扩展入口，只负责协议语义——
/// Binding 编译（含 #17 类型/区域/字序校验）与连接建立；生命周期/重连/队列由 DeviceRuntime 负责。
/// 安全边界：Emergency Stop / 安全门 / 安全停止不属于本 Driver 能力范围（文档 #36）。
/// 只实现 Modbus TCP（MBAP over TCP），不实现 RTU/ASCII。
/// </summary>
public sealed class ModbusTcpDriver(ILogger<ModbusTcpDriver> logger) : IProtocolDriver
{
    /// <summary>协议标识（与设备台账 Protocol 字段对应）。</summary>
    public const string DriverProtocolId = "ModbusTcp";

    /// <summary>请求超时默认值（TimingProfile.RequestTimeoutMs 未配置时，文档 #40）。</summary>
    public const int DefaultRequestTimeoutMs = 3000;

    /// <summary>轮询周期默认值（TimingProfile.PollIntervalMs 未配置时）。</summary>
    public const int DefaultPollIntervalMs = 1000;

    private const string UnitIdOptionKey = "unitId";
    private const string MergeGapOptionKey = "mergeGapRegisters";

    private readonly ConcurrentDictionary<string, long> _epochCounters = new(StringComparer.Ordinal);

    private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public string ProtocolId => DriverProtocolId;

    /// <summary>能力显式声明（文档 #15）：Read/Write/Observe（受控周期读）/Invoke（Write Sequence 策略）。</summary>
    public ProtocolCapabilities Capabilities =>
        ProtocolCapabilities.Read | ProtocolCapabilities.Write |
        ProtocolCapabilities.Observe | ProtocolCapabilities.Invoke;

    /// <summary>
    /// 编译 Binding Profile：逐点校验 Area/Address/DataType/WordOrder 与寄存器布局兼容性（文档 #17），
    /// 产出 <see cref="ModbusPointTag"/> / <see cref="ModbusOperationTag"/> 预解析数据槽（含 ReadPlanner 输入元数据）。
    /// 校验失败抛 <see cref="DeviceIoException"/>（ConfigurationError），不产生部分结果。
    /// </summary>
    public CompiledDeviceBindings Compile(BindingProfile profile, DeviceProfileDescriptor deviceProfile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(deviceProfile);

        var pointDefinitions = deviceProfile.Points.ToDictionary(p => p.Key, StringComparer.Ordinal);
        var operationDefinitions = deviceProfile.Operations.ToDictionary(o => o.Key, StringComparer.Ordinal);

        var errors = new List<string>();
        var pointTags = new Dictionary<string, ModbusPointTag>(StringComparer.Ordinal);
        foreach (var (key, entry) in profile.Points)
        {
            if (!pointDefinitions.TryGetValue(key, out var definition))
            {
                continue; // 点位与 Profile 一致性由 BindingValidator（文档 #17 a 类）负责
            }

            if (TryCompilePointTag(key, entry, definition, errors, out var tag))
            {
                pointTags.Add(key, tag);
            }
        }

        foreach (var (key, entry) in profile.Operations)
        {
            if (!operationDefinitions.ContainsKey(key))
            {
                continue;
            }

            if (entry.WriteSequence is not { Count: > 0 })
            {
                errors.Add($"[类型不兼容] 操作 {key} 缺少写序列（WriteSequence），无法实现 Invoke（文档 #12）");
            }
            else if (entry.WriteValues is { } values && values.Count != entry.WriteSequence.Count)
            {
                errors.Add(
                    $"[类型不兼容] 操作 {key} 常量字值序列（{values.Count} 字）与写序列（{entry.WriteSequence.Count} 寄存器）长度不一致");
            }
            else if (operationDefinitions[key].RequestType == typeof(Unit) && entry.WriteValues is not { Count: > 0 })
            {
                errors.Add(
                    $"[类型不兼容] 操作 {key} 输入类型为 Unit 时必须提供常量写值序列（WriteValues）");
            }
        }

        if (errors.Count > 0)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"Modbus Binding 编译失败（{profile.ProfileId}）：{string.Join("；", errors)}");
        }

        return new CompiledDeviceBindings(
            new DeviceId("<compiler-backfill>"),
            DriverProtocolId,
            deviceProfile.ProfileId,
            pointTags.ToDictionary(
                kv => kv.Key,
                kv => new CompiledPointBinding(kv.Key, pointDefinitions[kv.Key], profile.Points[kv.Key], kv.Value),
                StringComparer.Ordinal),
            profile.Operations.ToDictionary(
                kv => kv.Key,
                kv => new CompiledOperationBinding(
                    kv.Key,
                    operationDefinitions[kv.Key],
                    kv.Value,
                    new ModbusOperationTag(kv.Value.WriteSequence ?? [], kv.Value.WriteValues)),
                StringComparer.Ordinal));
    }

    /// <summary>建立 Modbus TCP 长连接；Host/Port 来自 ConnectionProfile，UnitId/合并间隙来自 ExtraOptions。</summary>
    public async ValueTask<IProtocolConnection> ConnectAsync(
        ProtocolConnectionOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        var connectionProfile = options.ConnectionProfile;
        if (string.IsNullOrWhiteSpace(connectionProfile.Host))
        {
            throw new DeviceIoException(DeviceIoFaultKind.ConfigurationError, "Modbus 连接缺少 Host");
        }

        if (connectionProfile.Port is < 1 or > 65535)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError, $"Modbus 连接端口非法：{connectionProfile.Port}");
        }

        var unitId = ResolveUnitId(connectionProfile);
        var mergeGap = ResolveMergeGap(connectionProfile);
        var requestTimeoutMs = options.Timing.RequestTimeoutMs is > 0
            ? options.Timing.RequestTimeoutMs.Value
            : DefaultRequestTimeoutMs;
        var pollIntervalMs = options.Timing.PollIntervalMs is > 0
            ? options.Timing.PollIntervalMs.Value
            : DefaultPollIntervalMs;

        var client = new TcpClient { NoDelay = true };
        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectCts.CancelAfter(TimeSpan.FromMilliseconds(requestTimeoutMs));
            await client.ConnectAsync(connectionProfile.Host, connectionProfile.Port, connectCts.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw; // 调用方取消：原样传播
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or IOException)
        {
            var timeout = exception is OperationCanceledException;
            throw new DeviceIoException(
                DeviceIoFaultKind.ConnectionFailed,
                timeout
                    ? $"Modbus 建连超时（{requestTimeoutMs}ms）：{connectionProfile.Host}:{connectionProfile.Port}"
                    : $"Modbus 建连失败 {connectionProfile.Host}:{connectionProfile.Port}：{exception.Message}",
                rawProtocolError: exception.GetType().Name);
        }

        // 连接会话纪元：每设备每成功建连递增（文档 #23，Runtime 据此丢弃旧会话迟到通知）。
        var epoch = _epochCounters.AddOrUpdate(options.DeviceId.Value, 1L, static (_, current) => current + 1L);
        ModbusLog.ConnectionEstablished(
            _logger, options.DeviceId.Value, connectionProfile.Host, connectionProfile.Port, unitId, epoch);
        return new ModbusTcpConnection(
            client,
            epoch,
            unitId,
            options.DeviceId.Value,
            requestTimeoutMs,
            pollIntervalMs,
            mergeGap,
            _logger);
    }

    /// <summary>单点编译校验 + Tag 产出（文档 #17 类型不兼容/区域规则/字序/地址边界）。</summary>
    private static bool TryCompilePointTag(
        string key,
        PointBindingEntry entry,
        DevicePointDefinition definition,
        List<string> errors,
        out ModbusPointTag tag)
    {
        tag = null!;
        if (entry.Area is not { } area)
        {
            errors.Add($"[类型不兼容] 点位 {key} 缺少区域（Area）");
            return false;
        }

        if (entry.Address is not { } address)
        {
            errors.Add($"[类型不兼容] 点位 {key} 缺少地址（Address）");
            return false;
        }

        var isBitArea = area is ModbusArea.Coil or ModbusArea.DiscreteInput;
        if (isBitArea)
        {
            if (!string.IsNullOrEmpty(entry.DataType) && entry.DataType != "Bool")
            {
                errors.Add($"[类型不兼容] 位区 {area} 点位 {key} 只支持 Bool，实际 DataType '{entry.DataType}'");
                return false;
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(entry.DataType))
            {
                errors.Add($"[类型不兼容] 寄存器区 {area} 点位 {key} 缺少 DataType");
                return false;
            }

            if (entry.DataType == "Bool")
            {
                errors.Add($"[类型不兼容] 点位 {key}：Bool 只能绑定 Coil/DiscreteInput 位区（Bool 不占寄存器，文档 #17）");
                return false;
            }
        }

        if (!ModbusValueCodec.TryParseType(isBitArea ? "Bool" : entry.DataType, out var valueType))
        {
            errors.Add($"[类型不兼容] 点位 {key} 的 DataType '{entry.DataType}' 无法识别（支持 Bool/UInt16/Int16/UInt32/Int32/Float32/Float64/String）");
            return false;
        }

        if (!ModbusValueCodec.TryParseWordOrder(entry.WordOrder, out var wordOrder))
        {
            errors.Add($"[类型不兼容] 点位 {key} 的字序 '{entry.WordOrder}' 无法识别（支持 HighLow/LowHigh）");
            return false;
        }

        var registerCount = ModbusValueCodec.RegisterCount(valueType);
        if (!isBitArea && address + registerCount > 0x10000)
        {
            errors.Add($"[类型不兼容] 点位 {key} 地址越界：{address}+{registerCount} 寄存器超出 65536");
            return false;
        }

        if (definition.Access is DeviceAccess.ReadWrite or DeviceAccess.WriteOnly &&
            area is ModbusArea.DiscreteInput or ModbusArea.InputRegister)
        {
            errors.Add($"[类型不兼容] 点位 {key}：{area} 为只读区域，不能承载写访问（{definition.Access}）");
            return false;
        }

        tag = new ModbusPointTag(area, address, valueType, wordOrder);
        return true;
    }

    /// <summary>UnitId 解析：ExtraOptions["unitId"]；现场值未配置时 fail-closed。</summary>
    private static byte ResolveUnitId(ConnectionProfileDescriptor connectionProfile)
    {
        if (!connectionProfile.ExtraOptions.TryGetValue(UnitIdOptionKey, out var text) ||
            string.IsNullOrWhiteSpace(text))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                "Modbus 连接缺少必填现场参数 unitId；禁止猜测 PLC slave 地址（TODO_SITE_CONFIRMATION）");
        }

        if (!byte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unitId))
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"Modbus unitId 非法：'{text}'（期望 0~255）");
        }

        return unitId;
    }

    /// <summary>扫描合并间隙解析：ExtraOptions["mergeGapRegisters"]，缺省 <see cref="ModbusReadPlanner.DefaultMergeGap"/>。</summary>
    private static int ResolveMergeGap(ConnectionProfileDescriptor connectionProfile)
    {
        if (!connectionProfile.ExtraOptions.TryGetValue(MergeGapOptionKey, out var text) ||
            string.IsNullOrWhiteSpace(text))
        {
            return ModbusReadPlanner.DefaultMergeGap;
        }

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mergeGap) || mergeGap < 0)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"Modbus mergeGapRegisters 非法：'{text}'（期望 ≥ 0）");
        }

        return mergeGap;
    }
}
