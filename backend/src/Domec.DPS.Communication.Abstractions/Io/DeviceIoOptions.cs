using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Communication.Abstractions.Io;

/// <summary>读取来源语义。缓存值不得被包装成 RequireFresh 结果。</summary>
public enum ReadMode
{
    CacheOnly = 0,
    PreferCache = 1,
    RequireFresh = 2,
}

/// <summary>连接级公平调度使用的稳定请求类别。</summary>
public enum DeviceIoRequestClass
{
    Recovery = 0,
    ProductionCommand = 1,
    FreshRead = 2,
    Observation = 3,
}

/// <summary>
/// Sync/Async 共用的 I/O 选项。Timeout 是有界的单次调用预算；MaxDataAge 仅用于缓存判定。
/// </summary>
public sealed record DeviceIoOptions
{
    public static DeviceIoOptions Default { get; } = new();

    public ReadMode ReadMode { get; init; } = ReadMode.CacheOnly;

    public TimeSpan? Timeout { get; init; }

    public TimeSpan? MaxDataAge { get; init; }

    public DeviceQuality MinimumQuality { get; init; } = DeviceQuality.Uncertain;

    public DeviceIoRequestClass? RequestClass { get; init; }

    public string? InteractionTraceId { get; init; }
}

