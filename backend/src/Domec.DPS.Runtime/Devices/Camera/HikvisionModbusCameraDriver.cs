using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Runtime.Inspection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Devices.Camera;

/// <summary>海康双通道读码驱动，每个逻辑设备独立保持会话。</summary>
public sealed class HikvisionModbusCameraDriver(
    ILogger<HikvisionCameraSession> logger,
    IOptions<InspectionHardwareOptions> options) : ICameraDriver, IDisposable
{
    private readonly Dictionary<DeviceId, HikvisionCameraSession> _sessions = [];
    private readonly object _sessionsLock = new();
    private bool _disposed;

    public string DriverProtocol => "ModbusTcp";

    public ValueTask<CameraExecutionResult> TriggerAndReadAsync(
        DeviceId deviceId,
        string host,
        int unitId,
        CancellationToken cancellationToken)
    {
        HikvisionCameraSession session;
        lock (_sessionsLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_sessions.TryGetValue(deviceId, out session!))
            {
                session = new HikvisionCameraSession(logger);
                _sessions.Add(deviceId, session);
            }
        }

        return session.ExecuteTriggerAndReadAsync(host, options.Value.Camera, unitId, cancellationToken);
    }

    public void Dispose()
    {
        lock (_sessionsLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var session in _sessions.Values)
            {
                session.Dispose();
            }
        }
    }
}
