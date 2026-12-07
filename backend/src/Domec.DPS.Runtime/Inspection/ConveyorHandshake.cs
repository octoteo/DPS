using System.Runtime.CompilerServices;
using Domec.DPS.Application.Production;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Runtime.Inspection;

internal static class ConveyorHandshake
{
    // 这三个工位以写回答复结束本轮。取料位另由机器人任务及其完成回执推进。
    private static readonly Dictionary<string, (string Request, string Result, string IntentType)> Replies = new()
    {
        ["Station3011.ScanRequest"] = (InspectionSignalKinds.QrRequest, InspectionSignalKinds.QrResult, "Inspection.QrWriteback"),
        ["Station3012.ScaleRequest"] = (InspectionSignalKinds.ScaleRequest, InspectionSignalKinds.ScaleResult, "Inspection.WeightWriteback"),
        ["Station3022.ScanRequest"] = (InspectionSignalKinds.RoutingRequest, InspectionSignalKinds.RoutingResult, "Inspection.RouteWriteback"),
    };

    // PLC 可以先于派发日志落盘复位。只延迟该工位的低电平，其他工位继续消费。
    public static async IAsyncEnumerable<DeviceChange> ConfirmResetsAsync(
        IAsyncEnumerable<DeviceChange> source, IReadOnlyDictionary<string, Guid> active,
        IConveyorCheckpointReader checkpoints, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var changes = source.GetAsyncEnumerator(stop.Token);
        var deferred = new Dictionary<string, DeviceChange>();
        Task<bool>? next = null;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                next ??= changes.MoveNextAsync().AsTask();
                if (deferred.Count > 0 && !next.IsCompleted)
                {
                    var timer = Task.Delay(100, stop.Token);
                    if (await Task.WhenAny(next, timer).ConfigureAwait(false) == timer)
                    {
                        foreach (var (point, low) in deferred.ToArray())
                        {
                            if (await CanResetAsync(point).ConfigureAwait(false))
                            {
                                deferred.Remove(point);
                                yield return low;
                            }
                        }
                        continue;
                    }
                }
                if (!await next.ConfigureAwait(false))
                {
                    yield break;
                }
                next = null;
                var change = changes.Current;
                if (change.Value is not bool high || change.Quality != DeviceQuality.Good ||
                    change.Freshness != DeviceFreshness.Fresh)
                {
                    continue;
                }
                var key = change.Point.Key;
                if (high && deferred.TryGetValue(key, out var previousLow) && await CanResetAsync(key).ConfigureAwait(false))
                {
                    deferred.Remove(key);
                    yield return previousLow;
                }
                if (!high && !await CanResetAsync(key).ConfigureAwait(false))
                {
                    deferred[key] = change;
                    continue;
                }
                yield return change;
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            if (next is not null && !next.IsCompleted)
            {
                try { await next.ConfigureAwait(false); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
        }

        async ValueTask<bool> CanResetAsync(string point)
        {
            if (!active.TryGetValue(point, out var cycleId) || !Replies.TryGetValue(point, out var reply))
            {
                return true;
            }
            var request = new InspectionSignalIntent(reply.Request, ConveyorPoint: point, CycleId: cycleId);
            var result = new InspectionSignalIntent(reply.Result, CycleId: cycleId);
            return await checkpoints.HasWritebackAsync(
                InspectionSignalIdentity.CommandId("system:inspection", request),
                InspectionSignalIdentity.CommandId("system:inspection", result),
                reply.IntentType, stop.Token).ConfigureAwait(false);
        }
    }
}
