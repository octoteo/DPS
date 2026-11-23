using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Bindings;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Communication.Runtime.Protocols;

namespace Domec.DPS.Communication.Runtime.Catalog;

/// <summary>单个设备的不可变运行定义（文档 #43）。</summary>
public sealed record DeviceCatalogEntry(
    DeviceId DeviceId,
    string ConnectionId,
    CompiledDeviceBindings Bindings,
    ProtocolConnectionOptions ConnectionOptions,
    DeviceCriticality Criticality,
    int Revision);

/// <summary>目录重建结果：新 catalog + 失败设备清单（失败设备不激活）。</summary>
public sealed record CatalogRebuildResult(
    DeviceCatalog Catalog,
    IReadOnlyList<CompilationResult> FailedDevices,
    int ActivatedDeviceCount);

/// <summary>
/// Device Catalog（文档 #43）：台账加载后形成的不可变运行定义（DeviceId→编译绑定+连接参数+关键性+Revision）。
/// 运行期禁止修改；配置变更必须经 <see cref="RebuildAsync"/> 走编译验证形成 Revision N+1 的新实例再激活。
/// </summary>
public sealed class DeviceCatalog
{
    private readonly BindingCompiler _compiler;
    private readonly ICommunicationProfileSource _profiles;

    private DeviceCatalog(
        int revision,
        IReadOnlyDictionary<DeviceId, DeviceCatalogEntry> devices,
        BindingCompiler compiler,
        ICommunicationProfileSource profiles)
    {
        Revision = revision;
        Devices = devices;
        _compiler = compiler;
        _profiles = profiles;
    }

    /// <summary>创建空目录（Revision 0），由 DI 注册。</summary>
    internal static DeviceCatalog Empty(BindingCompiler compiler, ICommunicationProfileSource profiles) =>
        new(0, new Dictionary<DeviceId, DeviceCatalogEntry>(), compiler, profiles);

    /// <summary>测试辅助：快速构建仅包含指定设备定义的 Catalog 实例。</summary>
    public static DeviceCatalog CreateForTesting(params DeviceCatalogEntry[] entries) =>
        new(1, entries.ToDictionary(e => e.DeviceId), null!, null!);

    /// <summary>当前 Revision。</summary>
    public int Revision { get; }

    /// <summary>不可变设备运行定义。</summary>
    public IReadOnlyDictionary<DeviceId, DeviceCatalogEntry> Devices { get; }

    /// <summary>
    /// 走编译验证重建目录（文档 #19/#43）：单设备编译失败收集错误且不激活；成功形成 Revision N+1 的新实例。
    /// </summary>
    public ValueTask<CatalogRebuildResult> RebuildAsync(
        IEnumerable<DeviceLedgerEntry> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        cancellationToken.ThrowIfCancellationRequested();

        var devices = new Dictionary<DeviceId, DeviceCatalogEntry>();
        var failures = new List<CompilationResult>();
        var revision = Revision + 1;

        foreach (var entry in entries)
        {
            var (built, errors) = TryBuildEntry(entry, revision);
            if (built is null)
            {
                failures.Add(CompilationResult.Failed(entry.DeviceId, errors));
            }
            else
            {
                devices[built.DeviceId] = built;
            }
        }

        var catalog = new DeviceCatalog(revision, devices, _compiler, _profiles);
        return ValueTask.FromResult(new CatalogRebuildResult(catalog, failures, devices.Count));
    }

    /// <summary>
    /// 干跑编译验证（文档 #44 激活前校验）：用已解析的 Binding Profile 编译单台设备配置，
    /// 不修改本目录实例状态。供台账激活 Command 在持久化激活前验证配置合法性；
    /// 返回错误列表（空 = 编译通过）。
    /// </summary>
    public IReadOnlyList<string> ValidateEntry(DeviceLedgerEntry entry, BindingProfile bindingProfile)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(bindingProfile);
        try
        {
            _compiler.Compile(entry, bindingProfile);
            return [];
        }
        catch (DeviceIoException exception)
        {
            return [exception.Message];
        }
        catch (Exception exception)
        {
            return [$"[编译异常] {exception.GetType().Name}: {exception.Message}"];
        }
    }

    private (DeviceCatalogEntry? Entry, IReadOnlyList<string> Errors) TryBuildEntry(DeviceLedgerEntry entry, int revision)
    {
        var bindingProfile = _profiles.TryResolveBindingProfile(entry.BindingProfile);
        if (bindingProfile is null)
        {
            return (null, [$"[配置缺失] 设备 {entry.DeviceId} 引用的 Binding Profile '{entry.BindingProfile}' 未解析"]);
        }

        var connectionProfile = _profiles.TryResolveConnectionProfile(entry.ConnectionProfile);
        if (connectionProfile is null)
        {
            return (null, [$"[配置缺失] 设备 {entry.DeviceId} 引用的连接配置 '{entry.ConnectionProfile}' 未解析"]);
        }

        var timingProfile = string.IsNullOrWhiteSpace(entry.TimingProfile)
            ? new TimingProfile(null, null, null, null, null, null)
            : _profiles.TryResolveTimingProfile(entry.TimingProfile) ?? new TimingProfile(null, null, null, null, null, null);

        try
        {
            var bindings = _compiler.Compile(entry, bindingProfile);
            var options = new ProtocolConnectionOptions(entry.DeviceId, connectionProfile, timingProfile);
            return (new DeviceCatalogEntry(
                entry.DeviceId,
                entry.ConnectionProfile,
                bindings,
                options,
                entry.DeviceCriticality,
                revision), []);
        }
        catch (DeviceIoException exception)
        {
            return (null, [exception.Message]);
        }
    }
}
