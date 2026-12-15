using System.Security.Cryptography;
using System.Text.Json;
using Domec.DPS.Application.Production;

namespace Domec.DPS.Runtime.Inspection;

/// <summary>将生产信号映射到可重放的命令身份，由命令日志原子受理。</summary>
internal static class InspectionSignalIdentity
{
    public static Guid CommandId(string source, InspectionSignalIntent intent)
    {
        var identity = JsonSerializer.SerializeToUtf8Bytes(new
        {
            source,
            intent.Kind,
            intent.ConveyorPoint,
            intent.Area,
            intent.CycleId,
            intent.RobotTaskId,
            // 取料续派必须按纸箱区分：只按区域会让同区第二箱命中第一箱的幂等记录。
            barcode = intent.Kind is InspectionSignalKinds.MesEnriched or InspectionSignalKinds.PickWritebackCompleted
                ? intent.Barcode
                : null,
            // 同一周期的重试需要与首次不同的身份，否则机械手忙碌后的重试会被去重丢弃。
            intent.RetryAttempt,
            // 同一周期内多次取料握手轮次必须区分，否则请求撤销后重新升高会被去重丢弃。
            intent.RequestRound,
        });
        if (intent.RetryAttempt is > 0 && intent.ObservedAt is { } observedAt)
        {
            // 重启后重试序号会从头开始，以本次观察时间区分先前已结束的重试命令。
            identity = [..identity, ..BitConverter.GetBytes(observedAt.UtcTicks)];
        }
        // 恢复续派必须带本次恢复命令身份：正常续派与恢复续派在任务/箱号/周期上完全相同，
        // 若不追加恢复身份，恢复后的续派会命中历史命令幂等记录而不被执行。
        if (intent.RecoveryCommandId is { } recoveryCommandId)
        {
            identity = [..identity, ..recoveryCommandId.ToByteArray()];
        }
        // 同一恢复重复通知必须幂等，但不得命中同箱的新放料任务回调。
        if (intent.PlaceTaskId is { } placeTaskId)
        {
            identity = [..identity, ..placeTaskId.ToByteArray()];
        }
        // 人工确认重采的新周期与被替换旧周期区分，避免重复通知命中历史信号。
        if (intent.SupersedesCycleId is { } supersedesCycleId)
        {
            identity = [..identity, ..supersedesCycleId.ToByteArray()];
        }
        return new Guid(SHA256.HashData(identity).AsSpan(0, 16));
    }
}
