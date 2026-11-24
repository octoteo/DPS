using System.Collections.Concurrent;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Bindings;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Communication.Runtime.Graph;
using Domec.DPS.Communication.Runtime.Integration;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Runtime.State;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Communication.Runtime.Runtime;

/// <summary>
/// Device Runtime Host（文档 #42）：与 DPS.Server 生命周期绑定的后台服务。
/// 启动时序：Load Ledger → 整图 Validate/Compile → Candidate Runtime Probe → 原子 Activate →
/// 聚合 DeviceChange 流进 DeviceStateStore；停机时逆序有序 Stop 全部 Runtime。
/// 台账激活（Revision N+1）通过 <see cref="IDeviceCatalogReloader"/> 触发四阶段确定性重载；
/// 候选图失败时保留旧 Active Snapshot，成功时使用 ColdSwitch 完成整图替换（文档 #43）。
/// 单设备故障隔离（文档 #54）：任何设备层故障不影响其他设备与宿主进程。
/// </summary>
internal sealed class DeviceRuntimeHost : BackgroundService, IDeviceCatalogReloader, IDeviceRuntimeHealthReader, IDeviceConnectionOperator
{
    public const string RuntimeLogCategory = "Domec.DPS.Communication.Runtime.DeviceRuntime";

    /// <summary>启动等待 Ready 的默认时限（超时仅告警，不阻塞启动，文档 #42）。</summary>
    private static readonly TimeSpan DefaultStartupReadyTimeout = TimeSpan.FromSeconds(30);

    private readonly IDeviceLedgerSource _ledgerSource;
    private readonly DeviceCatalog _catalog;
    private readonly ProtocolDriverRegistry _drivers;
    private readonly DeviceRuntimeRegistry _registry;
    private readonly DeviceStateStore _store;
    private readonly DeviceRuntimeOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<DeviceRuntimeHost> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly TimeSpan _startupReadyTimeout;
    private readonly Domec.DPS.Communication.Runtime.Auditing.IDeviceWriteAuditSink? _auditSink;
    private readonly PlcErrorMappingCatalog _errorMappingCatalog;
    private readonly ConcurrentDictionary<string, byte> _suspendedDevices = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    private readonly object _reloadSignalGate = new();
    private TaskCompletionSource _reloadSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _reloadCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _stagedCandidateGate = new();
    private RuntimeCandidate? _stagedCandidate;
    private CandidateActivationIdentity? _stagedIdentity;
    private volatile DeviceRuntime[] _activationOrder = [];
    private volatile ConnectionRuntime[] _activeConnections = [];
    private volatile Task[] _activeConsumers = [];
    private int _candidateAttemptCount;

    public DeviceRuntimeHost(
        IDeviceLedgerSource ledgerSource,
        DeviceCatalog catalog,
        ProtocolDriverRegistry drivers,
        DeviceRuntimeRegistry registry,
        DeviceStateStore store,
        IOptions<DeviceRuntimeOptions> options,
        TimeProvider timeProvider,
        ILogger<DeviceRuntimeHost> logger,
        ILoggerFactory loggerFactory,
        TimeSpan? startupReadyTimeout = null,
        Domec.DPS.Communication.Runtime.Auditing.IDeviceWriteAuditSink? auditSink = null,
        PlcErrorMappingCatalog? errorMappingCatalog = null)
    {
        _ledgerSource = ledgerSource;
        _catalog = catalog;
        _drivers = drivers;
        _registry = registry;
        _store = store;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
        _loggerFactory = loggerFactory;
        _startupReadyTimeout = startupReadyTimeout ?? DefaultStartupReadyTimeout;
        _auditSink = auditSink;
        _errorMappingCatalog = errorMappingCatalog ?? PlcErrorMappingCatalog.Unconfigured;
    }

    /// <inheritdoc cref="IDeviceRuntimeHealthReader.CaptureSnapshot" />
    public Domec.DPS.Communication.Runtime.Health.DeviceRuntimeHealthSnapshot CaptureSnapshot() =>
        _registry.CaptureHealthSnapshot(_timeProvider);

    /// <inheritdoc cref="IDeviceConnectionOperator.RequestReconnect" />
    public bool RequestReconnect(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        if (_registry.TryGet(new DeviceId(deviceId), out var runtime))
        {
            runtime.RequestAuthorizedRetry();
            return true;
        }

        return false;
    }

    internal int CandidateAttemptCount => Volatile.Read(ref _candidateAttemptCount);

    /// <summary>对受影响设备建立切换门禁，暂停接收新操作。</summary>
    public Task SuspendOperationsAsync(string deviceId, CancellationToken cancellationToken)
    {
        _suspendedDevices.TryAdd(deviceId, 0);
        return Task.CompletedTask;
    }

    /// <summary>解除设备操作门禁。</summary>
    public Task ResumeOperationsAsync(string deviceId, CancellationToken cancellationToken)
    {
        _suspendedDevices.TryRemove(deviceId, out _);
        return Task.CompletedTask;
    }

    /// <summary>查询指定设备是否已被切换门禁挂起。</summary>
    public bool IsOperationSuspended(string deviceId) => _suspendedDevices.ContainsKey(deviceId);

    /// <summary>准备候选：读取候选资产快照，执行编译校验与沙箱探测，绝不发布到全局运行图。</summary>
    public async Task<CatalogReloadResult> PrepareCandidateAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken)
    {
        await _reloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await PrepareCandidateCoreAsync(identity, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _reloadGate.Release();
        }
    }

    private async Task<CatalogReloadResult> PrepareCandidateCoreAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken)
    {
        await CleanupStagedCandidateAsync(cancellationToken).ConfigureAwait(false);

        var entries = await _ledgerSource.LoadCandidateAsync(identity, cancellationToken).ConfigureAwait(false);
        var baseCatalog = _registry.CurrentCatalog ?? _catalog;
        var rebuild = await baseCatalog.RebuildAsync(entries, cancellationToken).ConfigureAwait(false);

        if (rebuild.FailedDevices.Count > 0)
        {
            foreach (var failure in rebuild.FailedDevices)
            {
                CommunicationRuntimeLog.CompileFailed(
                    _logger, failure.DeviceId.Value, string.Join("；", failure.Errors));
            }
            return CatalogReloadResult.Failed(
                identity,
                "CandidateCompileFailed",
                rebuild.FailedDevices.Select(f => f.DeviceId.Value).ToArray());
        }

        RuntimeActivation activation;
        try
        {
            activation = CreateRuntimes(rebuild.Catalog, cancellationToken);
        }
        catch (Exception ex)
        {
            CommunicationRuntimeLog.HostFatal(_logger, ex);
            return CatalogReloadResult.Failed(identity, $"CreateRuntimesFailed: {ex.Message}");
        }

        var probeResult = await WaitForRuntimesReadyAsync(activation.Runtimes, cancellationToken).ConfigureAwait(false);

        // 核心解耦准则：每台设备拥有独立 IP 与通信连接，互不影响。
        // 单设备台账激活时的沙箱探测门禁，仅阻断本次候选目标设备自身及其共享物理连接（Shared ConnectionId）上的设备；
        // 绝不得因无关外设暂时未接入或离线而连坐阻断当前正常设备的配置生效与上线。
        var targetEntry = rebuild.Catalog.Devices.Values.FirstOrDefault(e => e.DeviceId.Value == identity.DeviceId);
        var targetConnectionId = targetEntry?.ConnectionId;

        var blockingUnready = probeResult.UnreadyDevices
            .Where(devId => devId == identity.DeviceId ||
                (targetConnectionId != null &&
                 rebuild.Catalog.Devices.TryGetValue(new DeviceId(devId), out var devEntry) &&
                 string.Equals(devEntry.ConnectionId, targetConnectionId, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (blockingUnready.Count > 0)
        {
            await StopRuntimesAsync(activation.Runtimes, cancellationToken).ConfigureAwait(false);
            await StopConnectionsAsync(activation.Connections.Values.ToArray()).ConfigureAwait(false);
            return CatalogReloadResult.Failed(identity, "CandidateRuntimeProbeTimeout", blockingUnready);
        }

        var graph = ActiveRuntimeGraphSnapshot.Create(
            rebuild.Catalog.Revision,
            _options.RuntimeGraphContractVersion,
            rebuild.Catalog.Devices.Values.Select(entry => new RuntimeGraphDevice(
                entry.DeviceId,
                entry.ConnectionId,
                entry.Bindings.ProtocolId,
                entry.Revision)),
            _errorMappingCatalog,
            _timeProvider.GetUtcNow());

        lock (_stagedCandidateGate)
        {
            _stagedCandidate = new RuntimeCandidate(rebuild.Catalog, graph, activation.Runtimes, activation.Connections);
            _stagedIdentity = identity;
        }

        return CatalogReloadResult.Success(identity);
    }

    /// <summary>持久化决策后发布运行图，确认实际运行图与持久化配置指纹一致并发布。</summary>
    public async Task<CatalogReloadResult> ApplyAndPublishAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken)
    {
        await _reloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RuntimeCandidate? candidate;
            lock (_stagedCandidateGate)
            {
                if (_stagedCandidate == null || _stagedIdentity != identity)
                {
                    candidate = null;
                }
                else
                {
                    candidate = _stagedCandidate;
                    _stagedCandidate = null;
                    _stagedIdentity = null;
                }
            }

            if (candidate is null)
            {
                // 恢复场景或重试：现场重新准备并探测（无重入锁）
                var prepResult = await PrepareCandidateCoreAsync(identity, cancellationToken).ConfigureAwait(false);
                if (!prepResult.Succeeded)
                {
                    return prepResult;
                }

                lock (_stagedCandidateGate)
                {
                    candidate = _stagedCandidate;
                    _stagedCandidate = null;
                    _stagedIdentity = null;
                }
            }

            if (candidate is null)
            {
                return CatalogReloadResult.Failed(identity, "CandidateUnavailable");
            }

            await ExecuteColdSwitchAsync(candidate, cancellationToken).ConfigureAwait(false);
            return CatalogReloadResult.Success(identity);
        }
        finally
        {
            _reloadGate.Release();
        }
    }

    /// <summary>放弃候选沙箱资源并解除门禁。</summary>
    public async Task AbortCandidateAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken)
    {
        await _reloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await CleanupStagedCandidateAsync(cancellationToken).ConfigureAwait(false);
            await ResumeOperationsAsync(identity.DeviceId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _reloadGate.Release();
        }
    }

    /// <summary>
    /// 台账激活后的在线重载（文档 #43）：通知主循环停旧起新，并等待本轮重载完成。
    /// 并发调用按信号量串行化。
    /// </summary>
    public async Task ReloadAsync(CancellationToken cancellationToken)
    {
        await _reloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            TaskCompletionSource completion;
            lock (_reloadSignalGate)
            {
                completion = _reloadCompletion;
                _reloadSignal.TrySetResult();
            }

            await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _reloadGate.Release();
        }
    }

    /// <summary>停机：逆序有序 Stop 全部 Runtime（Stopping→Stopped），再取消宿主循环（文档 #42）。</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await CleanupStagedCandidateAsync(cancellationToken).ConfigureAwait(false);

        var runtimes = Interlocked.Exchange(ref _activationOrder, []);

        // 逆序停止：后启动的先停，关键设备（启动序靠前）最后释放。
        foreach (var runtime in runtimes.Reverse())
        {
            try
            {
                await runtime.StopAsync(cancellationToken);
                runtime.Disable();
            }
            catch (Exception exception)
            {
                CommunicationRuntimeLog.StopFailed(_logger, runtime.DeviceId.Value, exception);
            }
        }

        await StopConnectionsAsync(Interlocked.Exchange(ref _activeConnections, []));

        lock (_reloadSignalGate)
        {
            // 通知潜在等待者：宿主已停机，不再产生重载。
            _reloadCompletion.TrySetCanceled(cancellationToken);
        }

        await base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TaskCompletionSource? requestedReload = null;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                RuntimeCandidate? candidate = null;
                try
                {
                    candidate = await PrepareActiveCandidateAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    CommunicationRuntimeLog.HostFatal(_logger, exception);
                    requestedReload?.TrySetException(exception);
                }

                if (candidate is not null)
                {
                    await ExecuteColdSwitchAsync(candidate, stoppingToken).ConfigureAwait(false);
                }

                CompleteReloadAttempt(requestedReload);
                requestedReload = null;

                Task reloadSignal;
                lock (_reloadSignalGate)
                {
                    reloadSignal = _reloadSignal.Task;
                }

                await Task.WhenAny(
                    reloadSignal,
                    Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken)).ConfigureAwait(false);
                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                if (reloadSignal.IsCompleted)
                {
                    lock (_reloadSignalGate)
                    {
                        requestedReload = _reloadCompletion;
                        _reloadSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 正常停机。
        }
        catch (Exception exception)
        {
            // 不让单点异常终止宿主进程（文档 #54 故障隔离）；记录后结束本服务。
            CommunicationRuntimeLog.HostFatal(_logger, exception);
            lock (_reloadSignalGate)
            {
                _reloadCompletion.TrySetException(exception);
            }
        }
    }

    private async Task CleanupStagedCandidateAsync(CancellationToken cancellationToken)
    {
        RuntimeCandidate? candidate;
        lock (_stagedCandidateGate)
        {
            candidate = _stagedCandidate;
            _stagedCandidate = null;
            _stagedIdentity = null;
        }

        if (candidate is not null)
        {
            await StopRuntimesAsync(candidate.Runtimes, cancellationToken).ConfigureAwait(false);
            await StopConnectionsAsync(candidate.Connections.Values.ToArray()).ConfigureAwait(false);
        }
    }

    private async Task ExecuteColdSwitchAsync(RuntimeCandidate candidate, CancellationToken cancellationToken)
    {
        var oldRuntimes = _activationOrder;
        var oldConnections = _activeConnections;
        var oldConsumers = _activeConsumers;

        // ColdSwitch：候选已完成 Probe 后才收敛旧图；停止旧 consumer 后再发布新图，
        // 避免旧 Epoch 数据在新 Snapshot 激活后污染可重建 Projection。
        await StopRuntimesAsync(oldRuntimes, cancellationToken).ConfigureAwait(false);
        await StopConnectionsAsync(oldConnections).ConfigureAwait(false);
        if (oldConsumers.Length > 0)
        {
            try
            {
                await Task.WhenAll(oldConsumers).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                CommunicationRuntimeLog.HostFatal(_logger, exception);
            }
        }

        foreach (var runtime in oldRuntimes)
        {
            _store.ResetDevice(runtime.DeviceId);
        }

        _registry.Activate(
            candidate.Graph,
            candidate.Catalog,
            candidate.Runtimes,
            candidate.Connections);
        _activationOrder = candidate.Runtimes;
        _activeConnections = candidate.Connections.Values.ToArray();
        _activeConsumers = candidate.Runtimes.Select(ConsumeRuntimeAsync).ToArray();
    }

    private async Task<RuntimeCandidate?> PrepareActiveCandidateAsync(CancellationToken stoppingToken)
    {
        try
        {
            var entries = await _ledgerSource.LoadActiveAsync(stoppingToken).ConfigureAwait(false);
            var baseCatalog = _registry.CurrentCatalog ?? _catalog;
            var rebuild = await baseCatalog.RebuildAsync(entries, stoppingToken).ConfigureAwait(false);

            foreach (var failure in rebuild.FailedDevices)
            {
                CommunicationRuntimeLog.CompileFailed(
                    _logger, failure.DeviceId.Value, string.Join("；", failure.Errors));
            }

            // 整图语义：任一设备 Validate/Compile 失败都拒绝候选，不能激活部分 Revision。
            if (rebuild.FailedDevices.Count > 0)
            {
                CommunicationRuntimeLog.HostStartupSummary(
                    _logger, 0, rebuild.ActivatedDeviceCount + rebuild.FailedDevices.Count, rebuild.FailedDevices.Count);
                return null;
            }

            var activation = CreateRuntimes(rebuild.Catalog, stoppingToken);
            var probeResult = await WaitForRuntimesReadyAsync(activation.Runtimes, stoppingToken).ConfigureAwait(false);
            var readyCount = probeResult.ReadyCount;
            CommunicationRuntimeLog.HostStartupSummary(
                _logger, readyCount, activation.Runtimes.Length, rebuild.FailedDevices.Count);

            if (readyCount != activation.Runtimes.Length)
            {
                var criticalUnready = probeResult.UnreadyDevices
                    .Where(devId =>
                    {
                        if (rebuild.Catalog.Devices.TryGetValue(new DeviceId(devId), out var entry))
                        {
                            return entry.Criticality == DeviceCriticality.Critical;
                        }
                        return true;
                    })
                    .ToList();

                if (criticalUnready.Count > 0)
                {
                    CommunicationRuntimeLog.HostStartupCriticalUnready(
                        _logger, string.Join("；", criticalUnready));
                    await StopRuntimesAsync(activation.Runtimes, stoppingToken).ConfigureAwait(false);
                    await StopConnectionsAsync(activation.Connections.Values.ToArray()).ConfigureAwait(false);
                    return null;
                }

                CommunicationRuntimeLog.HostStartupNonCriticalDegraded(
                    _logger, string.Join("；", probeResult.UnreadyDevices));
            }

            try
            {
                var graph = ActiveRuntimeGraphSnapshot.Create(
                    rebuild.Catalog.Revision,
                    _options.RuntimeGraphContractVersion,
                    rebuild.Catalog.Devices.Values.Select(entry => new RuntimeGraphDevice(
                        entry.DeviceId,
                        entry.ConnectionId,
                        entry.Bindings.ProtocolId,
                        entry.Revision)),
                    _errorMappingCatalog,
                    _timeProvider.GetUtcNow());
                return new RuntimeCandidate(rebuild.Catalog, graph, activation.Runtimes, activation.Connections);
            }
            catch
            {
                await StopRuntimesAsync(activation.Runtimes, stoppingToken).ConfigureAwait(false);
                await StopConnectionsAsync(activation.Connections.Values.ToArray()).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            Interlocked.Increment(ref _candidateAttemptCount);
        }
    }

    private void CompleteReloadAttempt(TaskCompletionSource? requestedReload)
    {
        if (requestedReload is null)
        {
            return;
        }

        requestedReload.TrySetResult();
        lock (_reloadSignalGate)
        {
            if (ReferenceEquals(_reloadCompletion, requestedReload))
            {
                _reloadCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
    }

    private async Task StopRuntimesAsync(DeviceRuntime[] runtimes, CancellationToken cancellationToken)
    {
        foreach (var runtime in runtimes.Reverse())
        {
            try
            {
                await runtime.StopAsync(cancellationToken);
                runtime.Disable();
                runtime.Dispose();
            }
            catch (Exception exception)
            {
                CommunicationRuntimeLog.StopFailed(_logger, runtime.DeviceId.Value, exception);
            }
        }
    }

    private static async Task StopConnectionsAsync(ConnectionRuntime[] connections)
    {
        foreach (var connection in connections.Reverse())
        {
            await connection.DisposeAsync();
        }
    }

    private RuntimeActivation CreateRuntimes(DeviceCatalog catalog, CancellationToken stoppingToken)
    {
        ValidateSharedConnectionOptions(catalog);
        var runtimeLogger = _loggerFactory.CreateLogger(RuntimeLogCategory);
        var runtimes = new List<DeviceRuntime>();
        var connections = new Dictionary<string, ConnectionRuntime>(StringComparer.OrdinalIgnoreCase);

        // 启动顺序：Critical 优先，其次按 DeviceId 稳定排序（停机按逆序）。
        var orderedEntries = catalog.Devices.Values
            .OrderBy(entry => entry.Criticality)
            .ThenBy(entry => entry.DeviceId.Value, StringComparer.Ordinal);

        foreach (var entry in orderedEntries)
        {
            stoppingToken.ThrowIfCancellationRequested();

            var driver = _drivers.Resolve(entry.Bindings.ProtocolId);
            if (!connections.TryGetValue(entry.ConnectionId, out var connectionRuntime))
            {
                connectionRuntime = new ConnectionRuntime(
                    entry.ConnectionId,
                    driver,
                    entry.ConnectionOptions,
                    _options,
                    _timeProvider,
                    runtimeLogger);
                connections.Add(entry.ConnectionId, connectionRuntime);
            }
            else if (!string.Equals(connectionRuntime.ProtocolId, driver.ProtocolId, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"ConnectionRuntime {entry.ConnectionId} 的协议不一致：" +
                    $"{connectionRuntime.ProtocolId} / {driver.ProtocolId}");
            }

            var runtime = new DeviceRuntime(
                entry.Bindings,
                connectionRuntime,
                entry.ConnectionOptions,
                runtimeLogger,
                _timeProvider,
                _options,
                _auditSink);
            runtime.Enable();
            runtime.StartAsync(stoppingToken);
            runtimes.Add(runtime);
        }

        return new RuntimeActivation(runtimes.ToArray(), connections);
    }

    private static void ValidateSharedConnectionOptions(DeviceCatalog catalog)
    {
        foreach (var group in catalog.Devices.Values.GroupBy(
                     entry => entry.ConnectionId,
                     StringComparer.OrdinalIgnoreCase))
        {
            var baseline = group.First().ConnectionOptions;
            if (group.Skip(1).Any(entry =>
                    !Equals(entry.ConnectionOptions.ConnectionProfile, baseline.ConnectionProfile) ||
                    !Equals(entry.ConnectionOptions.Timing, baseline.Timing) ||
                    !Equals(entry.ConnectionOptions.RetryPolicy, baseline.RetryPolicy)))
            {
                throw new InvalidOperationException(
                    $"ConnectionRuntime {group.Key} 的共享 Connection/Timing/Retry 预算不一致");
            }
        }
    }

    private sealed record RuntimeActivation(
        DeviceRuntime[] Runtimes,
        IReadOnlyDictionary<string, ConnectionRuntime> Connections);

    private sealed record RuntimeCandidate(
        DeviceCatalog Catalog,
        ActiveRuntimeGraphSnapshot Graph,
        DeviceRuntime[] Runtimes,
        IReadOnlyDictionary<string, ConnectionRuntime> Connections);

    private sealed record RuntimeProbeResult(int ReadyCount, IReadOnlyList<string> UnreadyDevices);

    private async Task<RuntimeProbeResult> WaitForRuntimesReadyAsync(DeviceRuntime[] runtimes, CancellationToken stoppingToken)
    {
        // 并行等待：慢/故障设备不拖累整体启动汇总。
        var waits = runtimes
            .Select(runtime => (Runtime: runtime, Task: runtime.WaitForReadyAsync(_startupReadyTimeout, stoppingToken)))
            .ToArray();

        try
        {
            await Task.WhenAll(waits.Select(item => item.Task));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            var unreadyOnCancel = waits
                .Where(item => !item.Task.IsCompletedSuccessfully || !item.Task.Result)
                .Select(item => item.Runtime.DeviceId.Value)
                .ToList();
            return new RuntimeProbeResult(waits.Length - unreadyOnCancel.Count, unreadyOnCancel);
        }

        var unready = new List<string>();
        foreach (var (runtime, task) in waits)
        {
            if (!task.IsCompletedSuccessfully || !task.Result)
            {
                unready.Add(runtime.DeviceId.Value);
                CommunicationRuntimeLog.WaitForReadyTimeout(_logger, runtime.DeviceId.Value, runtime.State.ToString());
            }
        }

        return new RuntimeProbeResult(waits.Length - unready.Count, unready);
    }

    private async Task ConsumeRuntimeAsync(DeviceRuntime runtime)
    {
        var changesTask = ConsumeChangesAsync(runtime);
        var stateChangesTask = ConsumeStateChangesAsync(runtime);
        await Task.WhenAll(changesTask, stateChangesTask).ConfigureAwait(false);
    }

    private async Task ConsumeStateChangesAsync(DeviceRuntime runtime)
    {
        try
        {
            await foreach (var stateChange in runtime.StateChanges.ReadAllAsync())
            {
                // 当设备脱离正常可信运行态（Ready/Degraded），进入断线重连或故障时，
                // 立即通知 DeviceStateStore 将所有点位标记为失鲜（Stale），杜绝操作员界面与上层脏读。
                if (stateChange.To is DeviceRuntimeState.Reconnecting or DeviceRuntimeState.Faulted)
                {
                    _store.MarkDeviceStale(runtime.DeviceId, stateChange.Timestamp, stateChange.Reason, stateChange.Epoch);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 停机路径。
        }
    }

    private async Task ConsumeChangesAsync(DeviceRuntime runtime)
    {
        try
        {
            await foreach (var change in runtime.Changes.ReadAllAsync())
            {
                if (!await _store.UpdateAsync(change))
                {
                    CommunicationRuntimeLog.StoreStaleUpdateDropped(
                        _logger, change.DeviceId.Value, change.ConnectionEpoch, change.Version);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 停机路径。
        }
    }
}