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
        });
        if (intent.RetryAttempt is > 0 && intent.ObservedAt is { } observedAt)
        {
            // 重启后重试序号会从头开始，以本次观察时间区分先前已结束的重试命令。
            identity = [..identity, ..BitConverter.GetBytes(observedAt.UtcTicks)];
        }
        return new Guid(SHA256.HashData(identity).AsSpan(0, 16));
    }
}
