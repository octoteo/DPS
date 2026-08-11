namespace Domec.DPS.Domain.Devices;

public enum DeviceQuality
{
    Unknown,
    Good,
    Uncertain,
    Bad,
    Stale,
}

public enum DeviceFreshness
{
    Unknown,
    Fresh,
    Aging,
    Stale,
}

public enum DeviceRuntimeState
{
    Disabled,
    Stopped,
    Connecting,
    Synchronizing,
    Ready,
    Degraded,
    Reconnecting,
    Faulted,
    Stopping,
}
