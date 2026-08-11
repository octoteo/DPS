namespace Domec.DPS.Runtime;

public sealed class RuntimeOptions
{
    public const string SectionName = "Runtime";

    public int ProductionQueueCapacity { get; init; } = 256;

    public int ExecutionQueueCapacity { get; init; } = 64;

    public int OutboxBatchSize { get; init; } = 128;

    public int OutboxPollIntervalMilliseconds { get; init; } = 50;

    public int OutboxHealthStaleAfterMilliseconds { get; init; } = 15_000;
}
