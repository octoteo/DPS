namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 通信层命令传输状态（文档 #34）：
/// Queued/Sending/ProtocolSucceeded/ProtocolRejected/TimedOut/ConnectionLost/Unknown。
/// Application 层另行管理 Requested/Accepted/Executing/Completed/Rejected/TimedOut/Unknown，
/// 两者不能混为一个状态机。
/// </summary>
public enum DeviceTransportStatus
{
    Queued = 0,
    Sending = 1,
    ProtocolSucceeded = 2,
    ProtocolRejected = 3,
    TimedOut = 4,
    ConnectionLost = 5,
    Unknown = 6,
}
