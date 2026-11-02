using System.Globalization;
using Domec.DPS.Domain.Devices;
using Opc.Ua;

namespace Domec.DPS.Communication.OpcUa;

/// <summary>
/// Variant ↔ CLR 类型转换 + StatusCode → DeviceQuality/ProtocolStatus 映射（文档 #28/#29 统一模型）。
/// 纯静态、无 Session 依赖，可独立单测；Driver 在 Compile 期预绑定 BuiltInType，热路径只做数值转换。
/// </summary>
public static class OpcUaValueConverter
{
    /// <summary>
    /// 常用 StatusCode → 符号名映射表（透传 ProtocolStatus，文档 #52：不得丢失原始诊断信息）。
    /// 未收录的码以 0xXXXXXXXX 十六进制透传。
    /// </summary>
    private static readonly Dictionary<uint, string> WellKnownStatusNames = new()
    {
        [StatusCodes.Good] = nameof(StatusCodes.Good),
        [StatusCodes.Bad] = nameof(StatusCodes.Bad),
        [StatusCodes.Uncertain] = nameof(StatusCodes.Uncertain),
        [StatusCodes.BadUnexpectedError] = nameof(StatusCodes.BadUnexpectedError),
        [StatusCodes.BadInternalError] = nameof(StatusCodes.BadInternalError),
        [StatusCodes.BadNodeIdInvalid] = nameof(StatusCodes.BadNodeIdInvalid),
        [StatusCodes.BadNodeIdUnknown] = nameof(StatusCodes.BadNodeIdUnknown),
        [StatusCodes.BadNodeIdRejected] = nameof(StatusCodes.BadNodeIdRejected),
        [StatusCodes.BadTypeMismatch] = nameof(StatusCodes.BadTypeMismatch),
        [StatusCodes.BadNotWritable] = nameof(StatusCodes.BadNotWritable),
        [StatusCodes.BadNotReadable] = nameof(StatusCodes.BadNotReadable),
        [StatusCodes.BadUserAccessDenied] = nameof(StatusCodes.BadUserAccessDenied),
        [StatusCodes.BadTimeout] = nameof(StatusCodes.BadTimeout),
        [StatusCodes.BadSessionIdInvalid] = nameof(StatusCodes.BadSessionIdInvalid),
        [StatusCodes.BadSubscriptionIdInvalid] = nameof(StatusCodes.BadSubscriptionIdInvalid),
        [StatusCodes.BadSecurityChecksFailed] = nameof(StatusCodes.BadSecurityChecksFailed),
        [StatusCodes.BadCertificateUntrusted] = nameof(StatusCodes.BadCertificateUntrusted),
        [StatusCodes.BadCertificateInvalid] = nameof(StatusCodes.BadCertificateInvalid),
        [StatusCodes.BadCertificateHostNameInvalid] = nameof(StatusCodes.BadCertificateHostNameInvalid),
        [StatusCodes.BadCertificateUriInvalid] = nameof(StatusCodes.BadCertificateUriInvalid),
        [StatusCodes.BadCertificatePolicyCheckFailed] = nameof(StatusCodes.BadCertificatePolicyCheckFailed),
        [StatusCodes.BadCertificateChainIncomplete] = nameof(StatusCodes.BadCertificateChainIncomplete),
        [StatusCodes.BadCommunicationError] = nameof(StatusCodes.BadCommunicationError),
        [StatusCodes.BadConnectionClosed] = nameof(StatusCodes.BadConnectionClosed),
        [StatusCodes.BadNotConnected] = nameof(StatusCodes.BadNotConnected),
        [StatusCodes.BadSecureChannelIdInvalid] = nameof(StatusCodes.BadSecureChannelIdInvalid),
        [StatusCodes.BadSecureChannelClosed] = nameof(StatusCodes.BadSecureChannelClosed),
        [StatusCodes.BadServerNotConnected] = nameof(StatusCodes.BadServerNotConnected),
        [StatusCodes.BadTooManyMonitoredItems] = nameof(StatusCodes.BadTooManyMonitoredItems),
        [StatusCodes.BadMonitoredItemIdInvalid] = nameof(StatusCodes.BadMonitoredItemIdInvalid),
    };

    /// <summary>CLR 点位类型 → SDK BuiltInType 预绑定映射（Compile 期调用，未收录类型拒绝编译）。</summary>
    public static bool TryGetBuiltInType(Type clrType, out BuiltInType builtInType)
    {
        ArgumentNullException.ThrowIfNull(clrType);

        var effectiveType = clrType.IsArray ? clrType.GetElementType()! : clrType;

        // DateTimeOffset 无 SDK 内建类型，按 DateTime（UTC）传输。
        builtInType = Type.GetTypeCode(effectiveType) switch
        {
            TypeCode.Boolean => BuiltInType.Boolean,
            TypeCode.SByte => BuiltInType.SByte,
            TypeCode.Byte => BuiltInType.Byte,
            TypeCode.Int16 => BuiltInType.Int16,
            TypeCode.UInt16 => BuiltInType.UInt16,
            TypeCode.Int32 => BuiltInType.Int32,
            TypeCode.UInt32 => BuiltInType.UInt32,
            TypeCode.Int64 => BuiltInType.Int64,
            TypeCode.UInt64 => BuiltInType.UInt64,
            TypeCode.Single => BuiltInType.Float,
            TypeCode.Double => BuiltInType.Double,
            TypeCode.String => BuiltInType.String,
            TypeCode.DateTime => BuiltInType.DateTime,
            _ => effectiveType == typeof(DateTimeOffset) ? BuiltInType.DateTime : BuiltInType.Variant,
        };

        if (builtInType != BuiltInType.Variant)
        {
            return true;
        }

        if (effectiveType == typeof(Guid))
        {
            builtInType = BuiltInType.Guid;
            return true;
        }

        return false;
    }

    /// <summary>DataValue（Read/订阅通知产物）→ CLR 点位值；null 保持 null，质量由调用方另行判断。</summary>
    public static object? ToClrValue(DataValue dataValue, Type clrType)
    {
        ArgumentNullException.ThrowIfNull(dataValue);
        ArgumentNullException.ThrowIfNull(clrType);

        var raw = dataValue.Value;
        if (raw is null)
        {
            return null;
        }

        if (clrType.IsArray)
        {
            if (raw is Array array && clrType.IsAssignableFrom(raw.GetType()))
            {
                return array;
            }

            if (raw is Array srcArray)
            {
                var elemType = clrType.GetElementType()!;
                var dstArray = Array.CreateInstance(elemType, srcArray.Length);
                for (var i = 0; i < srcArray.Length; i++)
                {
                    dstArray.SetValue(Convert.ChangeType(srcArray.GetValue(i), elemType, CultureInfo.InvariantCulture), i);
                }

                return dstArray;
            }

            throw new InvalidCastException(
                $"OPC UA 值 {raw.GetType().Name} 无法转换为数组类型 {clrType.Name}");
        }

        if (clrType == typeof(DateTimeOffset))
        {
            return ToSourceTimestamp(AsUtcDateTime(raw));
        }

        if (clrType == typeof(Guid) && raw is Guid guid)
        {
            return guid;
        }

        var convertible = raw as IConvertible;
        if (convertible is null)
        {
            throw new InvalidCastException(
                $"OPC UA 值 {raw.GetType().Name} 无法转换为 {clrType.Name}（非 IConvertible）");
        }

        var culture = CultureInfo.InvariantCulture;
        return Type.GetTypeCode(clrType) switch
        {
            TypeCode.Boolean => convertible.ToBoolean(culture),
            TypeCode.SByte => convertible.ToSByte(culture),
            TypeCode.Byte => convertible.ToByte(culture),
            TypeCode.Int16 => convertible.ToInt16(culture),
            TypeCode.UInt16 => convertible.ToUInt16(culture),
            TypeCode.Int32 => convertible.ToInt32(culture),
            TypeCode.UInt32 => convertible.ToUInt32(culture),
            TypeCode.Int64 => convertible.ToInt64(culture),
            TypeCode.UInt64 => convertible.ToUInt64(culture),
            TypeCode.Single => convertible.ToSingle(culture),
            TypeCode.Double => convertible.ToDouble(culture),
            TypeCode.String => convertible.ToString(culture),
            TypeCode.DateTime => AsUtcDateTime(raw),
            _ => throw new NotSupportedException($"点位 CLR 类型 {clrType.Name} 不在 OPC UA 转换矩阵内"),
        };
    }

    /// <summary>
    /// CLR 写入值 → SDK Variant（按目标 BuiltInType 进行数值/数组安全类型转换，解决西门子 S7-1500 等 PLC 强类型 BadTypeMismatch 拒绝）。
    /// </summary>
    public static Variant ToVariant(object? value, BuiltInType targetType)
    {
        if (value is null)
        {
            return Variant.Null;
        }

        if (targetType == BuiltInType.Null)
        {
            return new Variant(value);
        }

        // DateTimeOffset 统一处理为 UTC DateTime
        if (value is DateTimeOffset offset)
        {
            return new Variant(offset.UtcDateTime);
        }

        // 标量/数组类型安全转换
        var targetClr = GetClrScalarType(targetType);
        if (targetClr != null)
        {
            if (value is Array srcArray && value is not string)
            {
                var dstArray = Array.CreateInstance(targetClr, srcArray.Length);
                for (var i = 0; i < srcArray.Length; i++)
                {
                    var item = srcArray.GetValue(i);
                    dstArray.SetValue(item == null ? null : Convert.ChangeType(item, targetClr, CultureInfo.InvariantCulture), i);
                }
                return new Variant(dstArray);
            }

            if (value.GetType() != targetClr && value is IConvertible)
            {
                try
                {
                    var converted = Convert.ChangeType(value, targetClr, CultureInfo.InvariantCulture);
                    return new Variant(converted);
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
                {
                    // 无法安全转换时回退至原始包装
                }
            }
        }

        return new Variant(value);
    }

    /// <summary>CLR 写入值 → SDK Variant（DateTimeOffset 先折算为 UTC DateTime；null 写入 Variant.Null；兼容基本数值类型跨精度转换）。</summary>
    public static Variant ToVariant(object? value, Type clrType)
    {
        ArgumentNullException.ThrowIfNull(clrType);

        if (value is null)
        {
            return Variant.Null;
        }

        if (clrType == typeof(DateTimeOffset))
        {
            if (value is not DateTimeOffset offset)
            {
                throw new InvalidCastException($"写入值类型 {value.GetType().Name} 与点位类型 DateTimeOffset 不一致");
            }

            return new Variant(offset.UtcDateTime);
        }

        if (TryGetBuiltInType(clrType, out var builtInType))
        {
            return ToVariant(value, builtInType);
        }

        return new Variant(value);
    }

    private static Type? GetClrScalarType(BuiltInType builtInType) => builtInType switch
    {
        BuiltInType.Boolean => typeof(bool),
        BuiltInType.SByte => typeof(sbyte),
        BuiltInType.Byte => typeof(byte),
        BuiltInType.Int16 => typeof(short),
        BuiltInType.UInt16 => typeof(ushort),
        BuiltInType.Int32 => typeof(int),
        BuiltInType.UInt32 => typeof(uint),
        BuiltInType.Int64 => typeof(long),
        BuiltInType.UInt64 => typeof(ulong),
        BuiltInType.Float => typeof(float),
        BuiltInType.Double => typeof(double),
        BuiltInType.String => typeof(string),
        BuiltInType.DateTime => typeof(DateTime),
        BuiltInType.Guid => typeof(Guid),
        _ => null,
    };

    /// <summary>SDK DateTime（SourceTimestamp/ServerTimestamp）→ 可空 DateTimeOffset；DateTime.MinValue 归一化为 null。</summary>
    public static DateTimeOffset? ToSourceTimestamp(DateTime sourceTimestamp) => sourceTimestamp == DateTime.MinValue
        ? null
        : new DateTimeOffset(sourceTimestamp.Kind switch
        {
            DateTimeKind.Local => sourceTimestamp.ToUniversalTime(),
            _ => DateTime.SpecifyKind(sourceTimestamp, DateTimeKind.Utc),
        }, TimeSpan.Zero);

    /// <summary>
    /// StatusCode → DeviceQuality 映射（文档 #28/#46）：
    /// severity 位（bit31..30）：00 → Good，01 → Uncertain，1x → Bad（Good*/Uncertain*/Bad* 全系覆盖）。
    /// </summary>
    public static DeviceQuality ToQuality(StatusCode statusCode) => (statusCode.Code >> 30) switch
    {
        0x00 => DeviceQuality.Good,
        0x01 => DeviceQuality.Uncertain,
        _ => DeviceQuality.Bad,
    };

    /// <summary>StatusCode → ProtocolStatus 符号名（BadNodeIdUnknown 等原名透传；未收录码透传十六进制）。</summary>
    public static string ToProtocolStatus(StatusCode statusCode) =>
        WellKnownStatusNames.TryGetValue(statusCode.Code, out var name)
            ? name
            : FormattableString.Invariant($"0x{statusCode.Code:X8}");

    /// <summary>Quality 为 Good 时 ProtocolStatus 约定为 null（避免噪声），否则透传符号名。</summary>
    public static string? ToProtocolStatusIfNotGood(StatusCode statusCode) =>
        ToQuality(statusCode) == DeviceQuality.Good ? null : ToProtocolStatus(statusCode);

    private static DateTime AsUtcDateTime(object raw)
    {
        var timestamp = raw is DateTime dateTime
            ? dateTime
            : Convert.ToDateTime(raw, CultureInfo.InvariantCulture);
        return timestamp.Kind switch
        {
            DateTimeKind.Local => timestamp.ToUniversalTime(),
            _ => DateTime.SpecifyKind(timestamp, DateTimeKind.Utc),
        };
    }
}
