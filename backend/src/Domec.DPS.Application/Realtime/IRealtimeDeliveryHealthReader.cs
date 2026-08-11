namespace Domec.DPS.Application.Realtime;

public interface IRealtimeDeliveryHealthReader
{
    RealtimeDeliveryHealth GetStatus();
}

public sealed record RealtimeDeliveryHealth(
    bool Ready,
    DateTimeOffset? LastSuccessfulCycleAt,
    DateTimeOffset? LastAttemptAt,
    int ConsecutiveFailures,
    int LastBatchSize,
    bool LastBatchSaturated,
    string? DisabledReason);
