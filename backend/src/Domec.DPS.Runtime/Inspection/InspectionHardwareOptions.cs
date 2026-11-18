namespace Domec.DPS.Runtime.Inspection;

/// <summary>
/// 现场工业外设硬件通信与时序高级配置节（高可用与现场可调）。
/// </summary>
public sealed class InspectionHardwareOptions
{
    public const string SectionName = "InspectionHardware";

    public CameraHardwareOptions Camera { get; set; } = new();

    public HandshakeWatchdogOptions Handshake { get; set; } = new();
}

/// <summary>
/// 读码相机通信与硬件参数。
/// </summary>
public sealed class CameraHardwareOptions
{
    /// <summary>Modbus TCP 保持寄存器端口（默认 502）。</summary>
    public int ModbusPort { get; set; } = 502;

    /// <summary>专用 ASCII 软触发端口（默认 2001）。</summary>
    public int CommandPort { get; set; } = 2001;

    /// <summary>清零水印保持寄存器地址（默认 2，写入 0）。</summary>
    public ushort WatermarkRegister { get; set; } = 2;

    /// <summary>有效长度保持寄存器地址（默认 2）。</summary>
    public ushort LengthRegister { get; set; } = 2;

    /// <summary>数据起始保持寄存器地址（默认 0）。</summary>
    public ushort DataStartRegister { get; set; }

    /// <summary>拉取保持寄存器数量（默认 64 个寄存器，即 128 字节）。</summary>
    public ushort DataRegisterCount { get; set; } = 64;

    /// <summary>Modbus 轮询检测有效长度的步进间隔（毫秒，默认 30ms）。</summary>
    public int PollIntervalMs { get; set; } = 30;

    /// <summary>动态轮询最大超时等待时间（毫秒，默认 2000ms）。</summary>
    public int PollTimeoutMs { get; set; } = 2000;

    /// <summary>TCP 连接与套接字超时时间（毫秒，默认 3000ms）。</summary>
    public int ConnectTimeoutMs { get; set; } = 3000;
}

/// <summary>
/// 输送线四步握手看门狗自愈卫兵配置。
/// </summary>
public sealed class HandshakeWatchdogOptions
{
    /// <summary>是否启用看门狗兜底自愈巡检（默认启用）。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>看门狗巡检周期（毫秒，默认 1000ms）。</summary>
    public int CheckIntervalMs { get; set; } = 1000;

    /// <summary>完成标志残留超过此时限且请求为低电平时，触发自愈清零（毫秒，默认 3000ms）。</summary>
    public int AutoClearTimeoutMs { get; set; } = 3000;
}
