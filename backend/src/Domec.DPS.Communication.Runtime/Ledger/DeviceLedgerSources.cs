using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Runtime.Ledger;

/// <summary>
/// 设备台账来源（文档 #7/#42）：Runtime Host 启动时加载当前激活的设备清单。
/// 生产实现由 Persistence 任务提供（SQLite 台账）；本期提供 <see cref="InMemoryDeviceLedgerSource"/>。
/// </summary>
public interface IDeviceLedgerSource
{
    /// <summary>加载当前激活（Enabled）的设备台账条目。</summary>
    ValueTask<IReadOnlyList<DeviceLedgerEntry>> LoadActiveAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 加载候选重载运行图所需的条目清单（四阶段激活协议）：
    /// 目标设备读取本次 activationId 对应的候选资产快照；其余设备读取已提交的活动资产快照。
    /// 必须校验 revision、指纹与候选身份。
    /// </summary>
    ValueTask<IReadOnlyList<DeviceLedgerEntry>> LoadCandidateAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken);
}

/// <summary>内存台账实现（测试/引导用；生产由 Persistence 提供持久化实现）。</summary>
public sealed class InMemoryDeviceLedgerSource : IDeviceLedgerSource
{
    private volatile IReadOnlyList<DeviceLedgerEntry> _entries = [];

    /// <summary>替换台账内容（仅配置装载阶段使用）。</summary>
    public void SetEntries(IEnumerable<DeviceLedgerEntry> entries) =>
        _entries = entries.ToArray();

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<DeviceLedgerEntry>> LoadActiveAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<DeviceLedgerEntry>>(
            _entries.Where(entry => entry.Enabled).ToArray());

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<DeviceLedgerEntry>> LoadCandidateAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<DeviceLedgerEntry>>(
            _entries.Where(entry => entry.Enabled).ToArray());
}

/// <summary>
/// 通信配置 Profile 来源：设备台账中的 BindingProfile/ConnectionProfile/TimingProfile 引用名由此解析。
/// 生产实现由 Persistence 任务提供；本期提供 <see cref="InMemoryCommunicationProfileSource"/>。
/// </summary>
public interface ICommunicationProfileSource
{
    /// <summary>按引用名解析 Binding Profile。</summary>
    BindingProfile? TryResolveBindingProfile(string profileId);

    /// <summary>按引用名解析连接配置描述符。</summary>
    ConnectionProfileDescriptor? TryResolveConnectionProfile(string profileId);

    /// <summary>按引用名解析时序配置。</summary>
    TimingProfile? TryResolveTimingProfile(string profileId);
}

/// <summary>内存 Profile 来源（测试/引导用；引用名区分大小写不敏感）。</summary>
public sealed class InMemoryCommunicationProfileSource : ICommunicationProfileSource
{
    private readonly Dictionary<string, BindingProfile> _bindingProfiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ConnectionProfileDescriptor> _connectionProfiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TimingProfile> _timingProfiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>注册 Binding Profile（ProfileId 即引用名）。</summary>
    public void RegisterBindingProfile(BindingProfile profile) =>
        _bindingProfiles[profile.ProfileId] = profile;

    /// <summary>按引用名注册连接配置。</summary>
    public void RegisterConnectionProfile(string profileId, ConnectionProfileDescriptor profile) =>
        _connectionProfiles[profileId] = profile;

    /// <summary>按引用名注册时序配置。</summary>
    public void RegisterTimingProfile(string profileId, TimingProfile profile) =>
        _timingProfiles[profileId] = profile;

    /// <inheritdoc />
    public BindingProfile? TryResolveBindingProfile(string profileId) =>
        _bindingProfiles.TryGetValue(profileId, out var profile) ? profile : null;

    /// <inheritdoc />
    public ConnectionProfileDescriptor? TryResolveConnectionProfile(string profileId) =>
        _connectionProfiles.TryGetValue(profileId, out var profile) ? profile : null;

    /// <inheritdoc />
    public TimingProfile? TryResolveTimingProfile(string profileId) =>
        _timingProfiles.TryGetValue(profileId, out var profile) ? profile : null;
}
