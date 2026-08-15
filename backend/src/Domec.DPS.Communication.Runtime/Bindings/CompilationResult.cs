using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Runtime.Bindings;

/// <summary>
/// 单设备编译结果（文档 #17/#42）：多设备批量编译时单设备失败不阻止其他设备，失败设备不激活。
/// </summary>
public sealed record CompilationResult(
    DeviceId DeviceId,
    bool Success,
    IReadOnlyList<string> Errors)
{
    public static CompilationResult Ok(DeviceId deviceId) => new(deviceId, true, []);

    public static CompilationResult Failed(DeviceId deviceId, IReadOnlyList<string> errors) =>
        new(deviceId, false, errors);
}
