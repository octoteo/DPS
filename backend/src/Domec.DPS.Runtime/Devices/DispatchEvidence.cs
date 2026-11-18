using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 设备副作用派发物理证据记录器。
/// </summary>
internal sealed class DispatchEvidence
{
    public bool HasPhysicalDispatchEvidence { get; private set; }

    public void Observe(DeviceTransportStatus transportStatus)
    {
        if (transportStatus != DeviceTransportStatus.Queued)
        {
            HasPhysicalDispatchEvidence = true;
        }
    }
}
