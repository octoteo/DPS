using System;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Runtime.Inspection;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Devices.Camera;

/// <summary>
/// 海康工业读码相机 Modbus TCP + 指令通道驱动实现。
/// </summary>
public sealed class HikvisionModbusCameraDriver : ICameraDriver
{
    private readonly IHikvisionCameraSession _session;
    private readonly IOptions<InspectionHardwareOptions> _options;

    public HikvisionModbusCameraDriver(
        IHikvisionCameraSession session,
        IOptions<InspectionHardwareOptions> options)
    {
        _session = session;
        _options = options;
    }

    public string DriverProtocol => "ModbusTcp";

    public ValueTask<CameraExecutionResult> TriggerAndReadAsync(
        DeviceId deviceId,
        string host,
        int unitId,
        CancellationToken cancellationToken)
    {
        var cameraOpts = _options.Value.Camera;
        return _session.ExecuteTriggerAndReadAsync(host, cameraOpts, unitId, cancellationToken);
    }
}
