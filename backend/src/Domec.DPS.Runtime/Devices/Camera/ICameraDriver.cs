using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;

namespace Domec.DPS.Runtime.Devices.Camera;

/// <summary>
/// 读码相机硬件驱动抽象（开闭原则 OCP，支持海康、基恩士、康耐视等即插即用）。
/// </summary>
public interface ICameraDriver
{
    /// <summary>驱动所适用的设备类型或协议族标识（如 "ModbusTcp"、"KeyenceTcp" 等）。</summary>
    string DriverProtocol { get; }

    /// <summary>
    /// 执行软触发并读取解码条码。
    /// </summary>
    ValueTask<CameraExecutionResult> TriggerAndReadAsync(
        DeviceId deviceId,
        string host,
        int unitId,
        CancellationToken cancellationToken);
}
