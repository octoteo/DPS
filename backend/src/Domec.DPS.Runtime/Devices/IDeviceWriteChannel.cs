using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 设备写通道统一接口：向底层硬件或仿真点位下发控制指令并维护坐标与 I/O 状态。
/// </summary>
public interface IDeviceWriteChannel
{
    ValueTask<DeviceWriteResult> WritePointAsync<T>(
        string deviceId,
        DevicePoint<T> point,
        T value,
        Guid commandId,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceValue<T>> ReadPointAsync<T>(
        string deviceId,
        DevicePoint<T> point,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceWriteResult> ResetAllJogBitsAsync(
        string robotId,
        Guid commandId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 执行上位机受控平稳停止：拉低全部点动位并向西门子 PLC 注入 StopHmi 停止上升沿脉冲，保持伺服动力通电使能。
    /// </summary>
    ValueTask<DeviceWriteResult> StopMotionAsync(
        string robotId,
        Guid commandId,
        CancellationToken cancellationToken = default) =>
        ResetAllJogBitsAsync(robotId, commandId, cancellationToken);

    ValueTask<bool> IsEmergencyStopActiveAsync(
        string robotId,
        CancellationToken cancellationToken = default);

    ValueTask<(decimal X, decimal Y, decimal Z, decimal R)> GetCurrentPositionAsync(
        string robotId,
        CancellationToken cancellationToken = default);

    ValueTask SetCurrentPositionAsync(
        string robotId,
        decimal x,
        decimal y,
        decimal z,
        decimal r,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceWriteResult> SetSuctionAsync(
        string robotId,
        int suctionCups,
        string action,
        Guid commandId,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceWriteResult> MoveToPositionAsync(
        string robotId,
        decimal x,
        decimal y,
        decimal z,
        decimal r,
        decimal speed,
        Guid commandId,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceWriteResult> HomeAsync(
        string robotId,
        decimal safeHeightZ,
        Guid commandId,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceWriteResult> ParkAsync(
        string robotId,
        decimal safeHeightZ,
        Guid commandId,
        CancellationToken cancellationToken = default);
}
