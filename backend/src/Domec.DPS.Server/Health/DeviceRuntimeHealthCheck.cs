using Domec.DPS.Communication.Runtime.Ledger;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Domec.DPS.Server.Health;

/// <summary>
/// 设备通信运行时健康检查（文档 #48）：读 DeviceRuntimeHost 健康快照，
/// 输出全局就绪统计与每设备状态摘要（排除连接参数/错误原文等敏感细节）。
/// 0 设备视为 Healthy（空台账不阻塞就绪）；存在 Degraded/Reconnecting/Faulted 设备时返回 Degraded。
/// </summary>
internal sealed class DeviceRuntimeHealthCheck(IDeviceRuntimeHealthReader healthReader) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = healthReader.CaptureSnapshot();
        var data = new Dictionary<string, object>
        {
            ["totalDevices"] = snapshot.TotalDeviceCount,
            ["readyDevices"] = snapshot.ReadyDeviceCount,
            ["unhealthyDevices"] = snapshot.UnhealthyDeviceCount,
        };
        foreach (var entry in snapshot.Devices)
        {
            // 每设备仅暴露状态摘要；LastError 可能含端点/地址细节，不进入健康输出。
            data[$"device:{entry.DeviceId.Value}"] = entry.State.ToString();
        }

        return Task.FromResult(snapshot.UnhealthyDeviceCount > 0
            ? HealthCheckResult.Degraded(
                $"{snapshot.UnhealthyDeviceCount}/{snapshot.TotalDeviceCount} device(s) degraded or faulted.",
                data: data)
            : HealthCheckResult.Healthy(
                $"Devices ready {snapshot.ReadyDeviceCount}/{snapshot.TotalDeviceCount}.",
                data: data));
    }
}
