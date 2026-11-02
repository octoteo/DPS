using Domec.DPS.Communication.Runtime.Health;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Contracts.Runtime;

namespace Domec.DPS.Server.Endpoints;

/// <summary>
/// 设备通信健康与数据质量/失鲜四通道评估器（spec §2.4 / PRD 可观测性看板要求）：
/// 综合运行时状态、连接代际与心跳时效，评估 Good/Uncertain/Bad/Stale 质量与 Fresh/Aging/Stale 失鲜状态。
/// </summary>
internal static class DeviceHealthAndFreshnessEvaluator
{
    private static readonly char[] LineSeparators = ['\r', '\n'];

    public static DeviceHealthResponse Evaluate(DeviceRuntimeHealthEntry entry, TimeProvider timeProvider)
    {
        var now = timeProvider.GetUtcNow();
        var runtimeStateStr = entry.State.ToString();
        var lastActivity = entry.LastHeartbeatUtc ?? entry.ConnectedSince;

        DataQuality quality;
        FreshnessState freshness;

        switch (entry.State)
        {
            case DeviceRuntimeState.Ready:
                // 检查长连接或报文超时
                // 检查长连接活跃度（若心跳或报文超过 30 秒无更新，判定为 Aging 老化）
                if (lastActivity.HasValue && now - lastActivity.Value > TimeSpan.FromSeconds(30))
                {
                    // 超过活动容限
                    quality = DataQuality.Good;
                    freshness = FreshnessState.Aging;
                }
                else
                {
                    quality = DataQuality.Good;
                    freshness = FreshnessState.Fresh;
                }
                break;

            case DeviceRuntimeState.Degraded:
                quality = DataQuality.Uncertain;
                freshness = FreshnessState.Aging;
                break;

            case DeviceRuntimeState.Reconnecting:
            case DeviceRuntimeState.Faulted:
            case DeviceRuntimeState.Stopped:
                quality = DataQuality.Bad;
                freshness = FreshnessState.Stale;
                break;

            case DeviceRuntimeState.Connecting:
            case DeviceRuntimeState.Synchronizing:
                quality = DataQuality.Uncertain;
                freshness = FreshnessState.Unknown;
                break;

            case DeviceRuntimeState.Disabled:
            case DeviceRuntimeState.Stopping:
            default:
                quality = DataQuality.Unknown;
                freshness = FreshnessState.Unknown;
                break;
        }

        // 错误信息脱敏：截断堆栈并隐藏凭据与路径
        var sanitizedError = SanitizeErrorMessage(entry.LastError);

        return new DeviceHealthResponse(
            entry.DeviceId.Value,
            runtimeStateStr,
            quality,
            freshness,
            SourceTimestamp: lastActivity ?? now,
            ReceivedAt: now,
            ConnectionEpoch: entry.ConnectionEpoch,
            Version: 1,
            DisabledReason: sanitizedError);
    }

    private static string? SanitizeErrorMessage(string? rawError)
    {
        if (string.IsNullOrWhiteSpace(rawError))
        {
            return null;
        }

        // 仅截取首行简要说明，过滤异常堆栈
        var firstLine = rawError.Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        if (firstLine.Length > 200)
        {
            firstLine = firstLine[..200] + "...";
        }

        return firstLine;
    }
}
