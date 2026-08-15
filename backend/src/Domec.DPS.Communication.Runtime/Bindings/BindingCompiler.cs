using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;

namespace Domec.DPS.Communication.Runtime.Bindings;

/// <summary>
    /// Binding Compiler（文档 #16）：启动时将 Device Ledger + Device Profile + Binding Profile
    /// 经对应 Driver.Compile 编译为 <see cref="CompiledDeviceBindings"/>，热路径直接访问编译结果。
    /// 编译结果按 (DeviceId, DeviceProfileId, Protocol, BindingProfileId, Revision) 缓存——
    /// CompiledDeviceBindings 携带 DeviceId，同配置多设备必须各自持有实例；版本治理保证同键内容不可变（文档 #44）。
    /// </summary>
internal sealed class BindingCompiler
{
    private readonly ProtocolDriverRegistry _drivers;
    private readonly ConcurrentDictionary<string, CompiledDeviceBindings> _cache = new(StringComparer.Ordinal);

    public BindingCompiler(ProtocolDriverRegistry drivers)
    {
        _drivers = drivers;
    }

    /// <summary>编译单台设备的绑定；校验失败抛 <see cref="DeviceIoException"/>（ConfigurationError），不产生部分结果。</summary>
    public CompiledDeviceBindings Compile(DeviceLedgerEntry entry, BindingProfile bindingProfile)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(bindingProfile);

        var cacheKey = $"{entry.DeviceId}|{entry.DeviceProfile}|{entry.Protocol}|{bindingProfile.ProfileId}|{entry.Revision}";
        if (_cache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        DeviceProfileDescriptor deviceProfile;
        try
        {
            deviceProfile = DeviceProfileRegistry.Resolve(entry.DeviceProfile);
        }
        catch (KeyNotFoundException exception)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {entry.DeviceId} 引用了未注册的 Device Profile：{entry.DeviceProfile}",
                innerException: exception);
        }

        var driver = _drivers.Resolve(entry.Protocol);

        var errors = BindingValidator.Validate(
            entry.DeviceId, deviceProfile, bindingProfile, driver.Capabilities, driver.ProtocolId);
        if (errors.Count > 0)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {entry.DeviceId} 绑定编译校验失败（{bindingProfile.ProfileId}）：{string.Join("；", errors)}");
        }

        var compiled = driver.Compile(bindingProfile, deviceProfile);
        if (compiled is null)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {entry.DeviceId} 的协议驱动 {driver.ProtocolId} 编译返回空结果");
        }

        // Driver.Compile 无台账上下文：DeviceId 由编译器按台账条目回填。
        compiled = compiled with { DeviceId = entry.DeviceId };
        return _cache.GetOrAdd(cacheKey, compiled);
    }

    /// <summary>批量编译：单设备失败收集错误、不阻止其他设备（文档 #42 启动时序）。</summary>
    public IReadOnlyList<CompilationResult> CompileBatch(
        IEnumerable<(DeviceLedgerEntry Entry, BindingProfile Profile)> items)
    {
        var results = new List<CompilationResult>();
        foreach (var (entry, profile) in items)
        {
            try
            {
                Compile(entry, profile);
                results.Add(CompilationResult.Ok(entry.DeviceId));
            }
            catch (DeviceIoException exception)
            {
                results.Add(CompilationResult.Failed(entry.DeviceId, [exception.Message]));
            }
            catch (Exception exception)
            {
                results.Add(CompilationResult.Failed(
                    entry.DeviceId,
                    [$"[编译异常] {exception.GetType().Name}: {exception.Message}"]));
            }
        }

        return results;
    }
}
