namespace Domec.DPS.Communication.Modbus.Mbap;

/// <summary>
/// Modbus 功能码（仅本驱动支持的子集，文档 #9/#12）。
/// 只实现 Modbus TCP（MBAP over TCP），不实现 RTU/ASCII。
/// </summary>
internal static class ModbusFunctionCode
{
    public const byte ReadCoils = 0x01;
    public const byte ReadDiscreteInputs = 0x02;
    public const byte ReadHoldingRegisters = 0x03;
    public const byte ReadInputRegisters = 0x04;
    public const byte WriteSingleCoil = 0x05;
    public const byte WriteSingleRegister = 0x06;
    public const byte WriteMultipleCoils = 0x0F;
    public const byte WriteMultipleRegisters = 0x10;

    /// <summary>异常响应功能码掩码（请求功能码 | 0x80）。</summary>
    public const byte ExceptionMask = 0x80;

    /// <summary>读寄存器单请求最大数量（125 × 2 字节 = 250 字节数据）。</summary>
    public const ushort MaxReadRegisterCount = 125;

    /// <summary>读线圈/离散输入单请求最大数量（2000 位 = 250 字节数据）。</summary>
    public const ushort MaxReadBitCount = 2000;

    /// <summary>写多寄存器单请求最大数量。</summary>
    public const ushort MaxWriteRegisterCount = 123;

    /// <summary>写多线圈单请求最大数量。</summary>
    public const ushort MaxWriteCoilCount = 1968;
}

/// <summary>
/// Modbus 异常码（规范定义子集）与名称映射，
/// 透传为 ProtocolStatus（如 "ModbusException:0x02 IllegalDataAddress"，文档 #52 RawProtocolError）。
/// </summary>
internal static class ModbusExceptionCode
{
    public const byte IllegalFunction = 0x01;
    public const byte IllegalDataAddress = 0x02;
    public const byte IllegalDataValue = 0x03;
    public const byte ServerDeviceFailure = 0x04;
    public const byte Acknowledge = 0x05;
    public const byte ServerDeviceBusy = 0x06;
    public const byte MemoryParityError = 0x08;
    public const byte GatewayPathUnavailable = 0x0A;
    public const byte GatewayTargetFailedToRespond = 0x0B;

    /// <summary>异常码标准名称（未知码返回 "Unknown"）。</summary>
    public static string Describe(byte code) => code switch
    {
        IllegalFunction => "IllegalFunction",
        IllegalDataAddress => "IllegalDataAddress",
        IllegalDataValue => "IllegalDataValue",
        ServerDeviceFailure => "ServerDeviceFailure",
        Acknowledge => "Acknowledge",
        ServerDeviceBusy => "ServerDeviceBusy",
        MemoryParityError => "MemoryParityError",
        GatewayPathUnavailable => "GatewayPathUnavailable",
        GatewayTargetFailedToRespond => "GatewayTargetDeviceFailedToRespond",
        _ => "Unknown",
    };

    /// <summary>格式化为统一 ProtocolStatus 文本（保留原始码值，不丢失诊断信息）。</summary>
    public static string ToProtocolStatus(byte code) => $"ModbusException:0x{code:X2} {Describe(code)}";
}

/// <summary>
/// Modbus 异常响应：从站以 功能码|0x80 + 异常码 拒绝请求（文档 #52 RemoteRejected/ProtocolError）。
/// </summary>
internal sealed class ModbusExceptionResponseException(byte exceptionCode) : Exception(
    ModbusExceptionCode.ToProtocolStatus(exceptionCode))
{
    /// <summary>从站返回的异常码。</summary>
    public byte ExceptionCode { get; } = exceptionCode;
}

/// <summary>
/// 响应帧结构与请求不匹配（功能码不回显、字节数与声明不符、数据长度不足等）。
/// 视为协议层拒绝而非连接故障，保留连接。
/// </summary>
internal sealed class ModbusResponseFormatException(string message) : Exception(message);

/// <summary>
/// 事务在 RequestTimeout 内未收到配对响应：调用方以 TimedOut 收敛，
/// 事务已放弃（从在途表移除），迟到响应由接收循环按孤儿丢弃（文档 #37/#53）。
/// </summary>
internal sealed class ModbusTransactionTimeoutException(int timeoutMs) : Exception(
    $"Modbus 事务超时（{timeoutMs}ms），事务已放弃")
{
    /// <summary>配置的请求超时毫秒数。</summary>
    public int TimeoutMs { get; } = timeoutMs;
}
