using Domec.DPS.Communication.Runtime.Bindings;
using Domec.DPS.Communication.Runtime.Catalog;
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
/// 启动时序：Load Ledger → BindingCompiler 批量编译（失败设备跳过并日志）→
/// 为每台合法设备创建 DeviceRuntime → Enable+Start → 等待 Ready 或超时（不阻塞启动，后台继续重连）→
/// 聚合 DeviceChange 流进 DeviceStateStore；停机时逆序有序 Stop 全部 Runtime。
/// 台账激活（Revision N+1）通过 <see cref="IDeviceCatalogReloader"/> 触发在线重载：
/// 停旧 Runtime → 重建 Catalog → 起新 Runtime（滚动替换，文档 #43）。
/// 单设备故障隔离（文档 #54）：任何设备层故障不影响其他设备与宿主进程。
/// </summary>
internal sealed class DeviceRuntimeHost : BackgroundService, IDeviceCatalogReloader, IDeviceRuntimeHealthReader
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
    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    private readonly object _reloadSignalGate = new();
    private TaskCompletionSource _reloadSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _reloadCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile DeviceRuntime[] _activationOrder = [];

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
        Domec.DPS.Communication.Runtime.Auditing.IDeviceWriteAuditSink? auditSink = null)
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
    }

    /// <inheritdoc cref="IDeviceRuntimeHealthReader.CaptureSnapshot" />
    public Domec.DPS.Communication.Runtime.Health.DeviceRuntimeHealthSnapshot CaptureSnapshot() =>
        _registry.CaptureHealthSnapshot(_timeProvider);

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

        lock (_reloadSignalGate)
        {
            // 通知潜在等待者：宿主已停机，不再产生重载。
            _reloadCompletion.TrySetCanceled(cancellationToken);
        }

        await base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var entries = await _ledgerSource.LoadActiveAsync(stoppingToken);
                var rebuild = await _catalog.RebuildAsync(entries, stoppingToken);

                foreach (var failure in rebuild.FailedDevices)
                {
                    CommunicationRuntimeLog.CompileFailed(
                        _logger, failure.DeviceId.Value, string.Join("；", failure.Errors));
                }

                var runtimes = CreateRuntimes(rebuild.Catalog, stoppingToken);
                _activationOrder = runtimes;
                _registry.Activate(rebuild.Catalog, runtimes);

                // 先启动聚合消费（单设备不 Ready 不得阻塞其他设备数据流，文档 #54）。
                var consumers = runtimes.Select(ConsumeChangesAsync).ToArray();

                Task reloadSignal;
                lock (_reloadSignalGate)
                {
                    reloadSignal = _reloadSignal.Task;
                }

                // 等待 Ready 仅用于启动汇总日志（超时不阻塞、后台继续重连，文档 #42）；
                // 台账重载信号可随时中断该等待，避免激活命令被启动等待期拖住。
                using var readyWaitCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var readyWait = WaitForRuntimesReadyAsync(runtimes, readyWaitCts.Token);
                var readyCount = 0;
                if (await Task.WhenAny(readyWait, reloadSignal) == reloadSignal)
                {
                    readyWaitCts.Cancel();
                }
                else
                {
                    readyCount = await readyWait;
                }

                CommunicationRuntimeLog.HostStartupSummary(
                    _logger, readyCount, runtimes.Length, rebuild.FailedDevices.Count);

                // 等待重载信号或任一 consumer 结束（停机由 Task.Delay 取消唤醒）：
                // 不得使用 WhenAll(consumers + reloadSignal)——consumer 仅在 Runtime 停止后结束，
                // 而 Runtime 停止又由本分支的重载路径触发，WhenAll 语义自锁死（重载永不完成）。
                var finished = await Task.WhenAny(
                    Task.WhenAny(consumers.Append(reloadSignal).ToArray()),
                    Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken));
                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                if (reloadSignal.IsCompleted)
                {
                    // 台账重载：有序停旧（consumer 随 Changes 通道完成而退出）→ 回到循环重建。
                    await StopRuntimesAsync(runtimes, stoppingToken);
                    try
                    {
                        await Task.WhenAll(consumers);
                    }
                    catch (OperationCanceledException)
                    {
                        // 停机路径。
                    }

                    // 清旧会话快照（必须在 consumer 泵完残留变更后，否则新会话 Epoch/Version 基线
                    // 被旧会话 Version 高水位拒绝——新 Runtime 的 epoch/version 均从 1 重新计，文档 #23）。
                    foreach (var runtime in runtimes)
                    {
                        _store.ResetDevice(runtime.DeviceId);
                    }

                    lock (_reloadSignalGate)
                    {
                        _reloadSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        _reloadCompletion.TrySetResult();
                        _reloadCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    }

                    continue;
                }

                // consumers 全部结束且无重载信号：仅停机场景可达，等待取消。
                await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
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

    private DeviceRuntime[] CreateRuntimes(DeviceCatalog catalog, CancellationToken stoppingToken)
    {
        var runtimeLogger = _loggerFactory.CreateLogger(RuntimeLogCategory);
        var runtimes = new List<DeviceRuntime>();

        // 启动顺序：Critical 优先，其次按 DeviceId 稳定排序（停机按逆序）。
        var orderedEntries = catalog.Devices.Values
            .OrderBy(entry => entry.Criticality)
            .ThenBy(entry => entry.DeviceId.Value, StringComparer.Ordinal);

        foreach (var entry in orderedEntries)
        {
            stoppingToken.ThrowIfCancellationRequested();

            var driver = _drivers.Resolve(entry.Bindings.ProtocolId);
            var runtime = new DeviceRuntime(
                entry.Bindings,
                driver,
                entry.ConnectionOptions,
                runtimeLogger,
                _timeProvider,
                _options,
                _auditSink);
            runtime.Enable();
            runtime.StartAsync(stoppingToken);
            runtimes.Add(runtime);
        }

        return runtimes.ToArray();
    }

    private async Task<int> WaitForRuntimesReadyAsync(DeviceRuntime[] runtimes, CancellationToken stoppingToken)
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
            return waits.Count(item => item.Task.IsCompletedSuccessfully && item.Task.Result);
        }

        foreach (var (runtime, task) in waits)
        {
            if (task.IsCompletedSuccessfully && !task.Result)
            {
                CommunicationRuntimeLog.WaitForReadyTimeout(_logger, runtime.DeviceId.Value, runtime.State.ToString());
            }
        }

        return waits.Count(item => item.Task.IsCompletedSuccessfully && item.Task.Result);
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
