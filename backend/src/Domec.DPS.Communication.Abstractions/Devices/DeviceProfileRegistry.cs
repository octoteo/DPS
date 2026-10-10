using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 内置 Device Profile 注册表（仅内存字典，无持久化）。
/// </summary>
public static class DeviceProfileRegistry
{
    private static readonly ConcurrentDictionary<string, DeviceProfileDescriptor> Profiles =
        new(StringComparer.Ordinal)
        {
            [GantryRobotProfile.ProfileId] = GantryRobotProfile.Descriptor,
            [ConveyorProfile.ProfileId] = ConveyorProfile.Descriptor,
            [CodeReaderProfile.ProfileId] = CodeReaderProfile.Descriptor,
            [ScaleProfile.ProfileId] = ScaleProfile.Descriptor,
            [PlcHandshakeProfile.ProfileId] = PlcHandshakeProfile.Descriptor,
            [PalletizerRobotProfile.ProfileId] = PalletizerRobotProfile.Descriptor,
        };

    /// <summary>注册（或覆盖）一个 Profile 描述符。</summary>
    public static void Register(DeviceProfileDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        Profiles[descriptor.ProfileId] = descriptor;
    }

    /// <summary>解析 Profile；不存在时抛出 <see cref="KeyNotFoundException"/>。</summary>
    public static DeviceProfileDescriptor Resolve(string profileId) =>
        TryResolve(profileId, out var descriptor)
            ? descriptor
            : throw new KeyNotFoundException($"未注册的 Device Profile：{profileId}");

    /// <summary>尝试解析 Profile。</summary>
    public static bool TryResolve(string profileId, [MaybeNullWhen(false)] out DeviceProfileDescriptor descriptor) =>
        Profiles.TryGetValue(profileId, out descriptor);

    /// <summary>获取全部已注册的 Profile 描述符。</summary>
    public static IReadOnlyCollection<DeviceProfileDescriptor> GetAll() => Profiles.Values.ToArray();
}
