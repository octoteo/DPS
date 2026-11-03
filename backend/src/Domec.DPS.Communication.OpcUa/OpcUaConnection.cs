using System.Collections.Concurrent;
using System.Threading.Channels;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.OpcUa.Security;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Domain.Devices;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Client;

namespace Domec.DPS.Communication.OpcUa;

/// <summary>
/// OPC UA 协议连接（文档 #24）：一设备一长连接 Session。
/// - KeepAlive 周期保活探测；链路异常时主动收敛会话并触发 ConnectionEvents，由 Runtime 统一主控指数退避重连；
/// - Read/Write/Method 走 SDK Service；StatusCode 按统一模型映射（文档 #28/#29）；
/// - Observe 用原生 Subscription + MonitoredItem（文档 #12）；
/// - 身份凭据通过 <see cref="IOpcUaUserIdentityFactory"/> 灵活装配，当前支持现场正式基线 Anonymous，为未来扩展预留插槽；
/// - 未知对端证书一律拒绝，不自动信任（文档 #46）。
/// </summary>
internal sealed class OpcUaConnection : IProtocolConnection
{
    private readonly DeviceId _deviceId;
    private readonly ApplicationConfiguration _configuration;
    private readonly OpcUaConnectionSettings _settings;
    private readonly ILogger<OpcUaConnection> _logger;
    private readonly IOpcUaUserIdentityFactory _userIdentityFactory;
    private readonly Channel<ProtocolConnectionEvent> _events = Channel.CreateUnbounded<ProtocolConnectionEvent>(
        new UnboundedChannelOptions { SingleReader = true });

    private readonly object _gate = new();
    private readonly ConcurrentDictionary<NodeId, NodeId> _methodParents = new();
    private readonly CancellationTokenSource _connectionCts = new();
    private volatile ProtocolConnectionState _state;
    private ISession? _session;
    private Task? _teardownTask;
    private long _epoch;

    public OpcUaConnection(
        DeviceId deviceId,
        ApplicationConfiguration configuration,
        OpcUaConnectionSettings settings,
        ILogger<OpcUaConnection> logger,
        IOpcUaUserIdentityFactory? userIdentityFactory = null)
    {
        _deviceId = deviceId;
        _configuration = configuration;
        _settings = settings;
        _logger = logger;
        _userIdentityFactory = userIdentityFactory ?? new DefaultOpcUaUserIdentityFactory();
    }

    /// <summary>已选端点的安全策略（集成测试断言“拒绝 None、选择 Basic256Sha256”用）。</summary>
    internal string? SelectedSecurityPolicy { get; private set; }

    public ProtocolConnectionState State => _state;

    public long CurrentEpoch => Interlocked.Read(ref _epoch);

    public ChannelReader<ProtocolConnectionEvent> ConnectionEvents => _events.Reader;

    /// <summary>
    /// 建立会话：端点发现 → 安全基线过滤 → 会话创建（结合用户身份工厂组装凭据）。
    /// 失败分类：配置/证书/超时/连接（文档 #52）。
    /// </summary>
    public async Task OpenAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_state != ProtocolConnectionState.Disconnected)
            {
                throw new DeviceIoException(
                    DeviceIoFaultKind.ConfigurationError,
                    $"设备 {_deviceId} 的 OPC UA 连接状态为 {_state}，不能重复建连");
            }

            _state = ProtocolConnectionState.Connecting;
        }

        try
        {
            var endpoints = await DiscoverEndpointsAsync(cancellationToken).ConfigureAwait(false);
            var selected = OpcUaEndpointSelector.Select(endpoints, _deviceId.ToString(), _settings.SecurityPolicyUri);
            // 固定允许 Endpoint：以台账配置的 URL 为准，不跟随服务器广播地址（文档 #46）。
            selected.EndpointUrl = _settings.EndpointUrl;
            SelectedSecurityPolicy = selected.SecurityPolicyUri;
            OpcUaLog.EndpointSelected(
                _logger, _deviceId.ToString(), selected.EndpointUrl, selected.SecurityPolicyUri,
                rejectedCount: endpoints.Count - 1);

            var endpointConfiguration = EndpointConfiguration.Create(_configuration);
            endpointConfiguration.OperationTimeout = _settings.RequestTimeoutMs;
            var configuredEndpoint = new ConfiguredEndpoint(null, selected, endpointConfiguration)
            {
                UpdateBeforeConnect = false,
            };

            // 用户身份解耦组装（支持现场 Anonymous 及预留的 UserNamePassword）
            var userIdentity = _userIdentityFactory.CreateIdentity(_settings.Authentication, selected);

            // TODO_SITE_CONFIRMATION：checkDomain=false 允许 IP/主机名与证书 CN 不一致的现场网络，
            // 严格域名校验策略待现场签署（文档 #46 固定允许 Endpoint）。
            var session = await new DefaultSessionFactory(telemetry: null!).CreateAsync(
                _configuration,
                configuredEndpoint,
                updateBeforeConnect: false,
                checkDomain: false,
                sessionName: $"{_configuration.ApplicationName}:{_deviceId}",
                sessionTimeout: (uint)_settings.SessionTimeoutMs,
                identity: userIdentity,
                preferredLocales: null,
                cancellationToken).ConfigureAwait(false);

            session.KeepAliveInterval = _settings.KeepAliveIntervalMs;
            session.KeepAlive += OnKeepAlive;

            lock (_gate)
            {
                _session = session;
                _epoch = 1;
                _state = ProtocolConnectionState.Connected;
            }

            OpcUaLog.SessionEstablished(
                _logger, _deviceId.ToString(), CurrentEpoch, selected.SecurityPolicyUri);
        }
        catch (DeviceIoException)
        {
            MarkClosed("建连失败");
            throw;
        }
        catch (OperationCanceledException)
        {
            MarkClosed("建连被取消");
            throw;
        }
        catch (ServiceResultException exception)
        {
            MarkClosed($"建连失败：{OpcUaValueConverter.ToProtocolStatus(new StatusCode(exception.StatusCode))}");
            throw MapConnectFailure(exception);
        }
        catch (Exception exception)
        {
            MarkClosed($"建连失败：{exception.Message}");
            throw new DeviceIoException(
                DeviceIoFaultKind.ConnectionFailed,
                $"设备 {_deviceId} OPC UA 会话建立失败：{exception.Message}",
                innerException: exception);
        }
    }

    public async ValueTask<ProtocolOperationResult> ReadPointAsync(
        CompiledPointBinding binding,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);

        if (!EnsureConnected(out var failure))
        {
            return failure;
        }

        var tag = RequirePointTag(binding);
        try
        {
            var nodesToRead = new ReadValueIdCollection
            {
                new ReadValueId
                {
                    NodeId = tag.NodeId,
                    AttributeId = Attributes.Value,
                },
            };

            var response = await _session!.ReadAsync(
                null, 0, TimestampsToReturn.Both, nodesToRead, cancellationToken).ConfigureAwait(false);
            var dataValue = response.Results[0];
            return new ProtocolOperationResult(
                DeviceTransportStatus.ProtocolSucceeded,
                OpcUaValueConverter.ToClrValue(dataValue, binding.Definition.Type),
                OpcUaValueConverter.ToProtocolStatusIfNotGood(dataValue.StatusCode),
                OpcUaValueConverter.ToSourceTimestamp(dataValue.SourceTimestamp),
                OpcUaValueConverter.ToQuality(dataValue.StatusCode));
        }
        catch (ServiceResultException exception)
        {
            return MapServiceFailure(exception);
        }
    }

    public async ValueTask<ProtocolOperationResult> WritePointAsync(
        CompiledPointBinding binding,
        object? value,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);

        if (!EnsureConnected(out var failure))
        {
            return failure;
        }

        var tag = RequirePointTag(binding);
        try
        {
            var valuesToWrite = new WriteValueCollection
            {
                new WriteValue
                {
                    NodeId = tag.NodeId,
                    AttributeId = Attributes.Value,
                    Value = new DataValue
                    {
                        Value = OpcUaValueConverter.ToVariant(value, tag.ExpectedBuiltInType),
                        StatusCode = StatusCodes.Good,
                    },
                },
            };

            var response = await _session!.WriteAsync(null, valuesToWrite, cancellationToken).ConfigureAwait(false);
            return ToWriteResult(response.Results[0], value);
        }
        catch (ServiceResultException exception)
        {
            return MapServiceFailure(exception);
        }
    }

    public async ValueTask<ProtocolOperationResult> InvokeOperationAsync(
        CompiledOperationBinding binding,
        object? request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);

        if (!EnsureConnected(out var failure))
        {
            return failure;
        }

        if (binding.Tag is not OpcUaOperationTag tag)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"操作 {binding.OperationKey} 的绑定未由 OpcUaDriver 编译（Tag 类型 {binding.Tag?.GetType().Name ?? "null"}）");
        }

        return tag.IsMethodCall
            ? await InvokeMethodAsync(tag, request, cancellationToken).ConfigureAwait(false)
            : await InvokeWriteStrategyAsync(tag, request, cancellationToken).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<ProtocolNotification> StartObservationAsync(
        IReadOnlyCollection<CompiledPointBinding> bindings,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bindings);

        var session = _session;
        if (_state != ProtocolConnectionState.Connected || session is null)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.Disconnected,
                $"设备 {_deviceId} 的 OPC UA 会话未建立，无法启动观察流");
        }

        var subscription = new Subscription(
            telemetry: null!,
            new SubscriptionOptions
            {
                DisplayName = $"DPS.Observe.{_deviceId}",
                PublishingInterval = _settings.PublishingIntervalMs,
                PublishingEnabled = true,
                TimestampsToReturn = TimestampsToReturn.Both,
            });

        var registry = new Dictionary<uint, (string PointKey, Type ClrType)>();
        foreach (var binding in bindings)
        {
            var tag = RequirePointTag(binding);
            var item = new MonitoredItem(
                telemetry: null!,
                new MonitoredItemOptions
                {
                    StartNodeId = tag.NodeId,
                    AttributeId = Attributes.Value,
                    SamplingInterval = _settings.SamplingIntervalMs,
                    MonitoringMode = MonitoringMode.Reporting,
                    QueueSize = 10,
                    DiscardOldest = true,
                });
            item.Handle = binding.PointKey;
            subscription.AddItem(item);
            registry[item.ClientHandle] = (binding.PointKey, binding.Definition.Type);
        }

        var notifications = Channel.CreateBounded<ProtocolNotification>(
            new BoundedChannelOptions(4096)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            });
        var droppedCount = 0;

        void OnDataChange(Subscription sender, DataChangeNotification change, IList<string> stringTable)
        {
            foreach (var monitored in change.MonitoredItems)
            {
                if (!registry.TryGetValue(monitored.ClientHandle, out var entry))
                {
                    continue;
                }

                var value = monitored.Value;
                var notification = new ProtocolNotification(
                    entry.PointKey,
                    OpcUaValueConverter.ToClrValue(value, entry.ClrType),
                    OpcUaValueConverter.ToQuality(value.StatusCode),
                    Interlocked.Read(ref _epoch),
                    OpcUaValueConverter.ToSourceTimestamp(value.SourceTimestamp),
                    DateTimeOffset.UtcNow,
                    OpcUaValueConverter.ToProtocolStatusIfNotGood(value.StatusCode));
                if (!notifications.Writer.TryWrite(notification))
                {
                    droppedCount = Interlocked.Increment(ref droppedCount);
                    OpcUaLog.NotificationDropped(_logger, _deviceId.ToString(), droppedCount);
                }
            }
        }

        subscription.FastDataChangeCallback = OnDataChange;
        session.AddSubscription(subscription);

        CancellationTokenSource? streamCts = null;
        CancellationToken streamToken;
        try
        {
            streamCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _connectionCts.Token);
            streamToken = streamCts.Token;
        }
        catch (ObjectDisposedException)
        {
            streamToken = cancellationToken;
        }

        try
        {
            await subscription.CreateAsync(streamToken).ConfigureAwait(false);
            OpcUaLog.ObservationStarted(
                _logger, _deviceId.ToString(), registry.Count,
                _settings.PublishingIntervalMs, _settings.SamplingIntervalMs);

            await foreach (var notification in notifications.Reader.ReadAllAsync(streamToken).ConfigureAwait(false))
            {
                yield return notification;
            }
        }
        finally
        {
            streamCts?.Dispose();
            subscription.FastDataChangeCallback = null;
            var timeoutMs = Math.Min(_settings.RequestTimeoutMs, 2000);
            CancellationTokenSource? cleanupCts = null;
            CancellationToken budgetToken;
            try
            {
                cleanupCts = CancellationTokenSource.CreateLinkedTokenSource(_connectionCts.Token);
                cleanupCts.CancelAfter(timeoutMs);
                budgetToken = cleanupCts.Token;
            }
            catch (ObjectDisposedException)
            {
                cleanupCts = new CancellationTokenSource(timeoutMs);
                budgetToken = cleanupCts.Token;
            }

            try
            {
                await session.RemoveSubscriptionAsync(subscription, budgetToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is ServiceResultException or InvalidOperationException or OperationCanceledException or ObjectDisposedException)
            {
                // 会话已由关闭路径接管、超时预算耗尽或订阅已失效，忽略移除失败。
            }
            finally
            {
                cleanupCts?.Dispose();
            }

            notifications.Writer.TryComplete();
            OpcUaLog.ObservationStopped(_logger, _deviceId.ToString(), registry.Count);
        }
    }

    public async ValueTask CloseAsync(CancellationToken cancellationToken)
    {
        Task? teardownTask = null;
        lock (_gate)
        {
            if (_state != ProtocolConnectionState.Closed)
            {
                _state = ProtocolConnectionState.Closed;
                try
                {
                    _connectionCts.Cancel();
                }
                catch { }

                var sessionToClose = _session;
                _session = null;
                if (sessionToClose is not null)
                {
                    try
                    {
                        sessionToClose.KeepAlive -= OnKeepAlive;
                    }
                    catch { }

                    var timeoutMs = Math.Min(_settings.RequestTimeoutMs, 2000);
                    _teardownTask = TeardownSessionAsync(sessionToClose, timeoutMs, _logger, _deviceId.ToString(), cancellationToken);
                }
            }

            teardownTask = _teardownTask;
        }

        _events.Writer.TryWrite(new ProtocolConnectionEvent(DateTimeOffset.UtcNow, "主动关闭"));
        _events.Writer.TryComplete();

        if (teardownTask is not null)
        {
            try
            {
                await teardownTask.ConfigureAwait(false);
            }
            catch
            {
                // TeardownSessionAsync 内部已做兜底日志记录，此处避免异常外抛影响上层资源清理
            }
        }
    }

    /// <summary>
    /// 统一有界异步会话拆卸：
    /// 1. 尝试优雅向服务端发送 CloseSession 销毁 Session，避免 PLC/服务端 Session 残留泄露；
    /// 2. 在有界超时内保护，防止底层网络断开时请求死锁；
    /// 3. 在 finally 块中绝对保证 Dispose 本地 Client 资源。
    /// </summary>
    private static async Task TeardownSessionAsync(
        ISession session,
        int timeoutMs,
        ILogger logger,
        string deviceId,
        CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeoutMs);
        var budgetToken = cts.Token;

        try
        {
            foreach (var subscription in session.Subscriptions.ToArray())
            {
                try
                {
                    await session.RemoveSubscriptionAsync(subscription, budgetToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (budgetToken.IsCancellationRequested)
                {
                    // 预算耗尽，立即终止后续订阅网络删除，快速进入释放
                    break;
                }
                catch
                {
                    // 忽略单个订阅清理异常
                }
            }

            if (!budgetToken.IsCancellationRequested)
            {
                await session.CloseAsync(timeoutMs, closeChannel: true, budgetToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            OpcUaLog.CloseFailed(logger, deviceId, exception);
        }
        finally
        {
            try
            {
                session.Dispose();
            }
            catch (Exception exception)
            {
                OpcUaLog.CloseFailed(logger, deviceId, exception);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            _connectionCts.Dispose();
        }
        catch { }
    }

    /// <summary>
    /// KeepAlive 失败 → 通知 Runtime 连接丢失。
    /// 遵循 Single Writer / Single Controller 架构准则：OPC UA 驱动层不创建多余的 SessionReconnectHandler，
    /// 避免与上层 DeviceRuntime / ConnectionRuntime 的重连退避状态机产生竞争或 Session 悬空泄漏。
    /// </summary>
    private void OnKeepAlive(ISession session, KeepAliveEventArgs eventArgs)
    {
        if (!ReferenceEquals(session, _session) || !ServiceResult.IsBad(eventArgs.Status))
        {
            return;
        }
        eventArgs.CancelKeepAlive = true;
        OpcUaLog.KeepAliveFailed(
            _logger, _deviceId.ToString(), eventArgs.Status?.ToString() ?? "Unknown");

        MarkClosed($"KeepAlive 失败：{eventArgs.Status}");
    }

    private async Task<EndpointDescriptionCollection> DiscoverEndpointsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var configuration = EndpointConfiguration.Create();
            configuration.OperationTimeout = _settings.RequestTimeoutMs;
            var client = await DiscoveryClient.CreateAsync(
                new Uri(_settings.EndpointUrl),
                telemetry: null!,
                DiagnosticsMasks.None,
                cancellationToken).ConfigureAwait(false);
            try
            {
                return await client.GetEndpointsAsync(null, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                client.Dispose();
            }
        }
        catch (ServiceResultException exception)
        {
            throw MapConnectFailure(exception);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConnectionFailed,
                $"设备 {_deviceId} OPC UA 端点发现失败（{_settings.EndpointUrl}）：{exception.Message}",
                innerException: exception);
        }
    }

    private async Task<ProtocolOperationResult> InvokeMethodAsync(
        OpcUaOperationTag tag,
        object? request,
        CancellationToken cancellationToken)
    {
        var objectId = await ResolveMethodParentAsync(tag.MethodNodeId!, cancellationToken).ConfigureAwait(false);
        var callRequest = new CallMethodRequest
        {
            ObjectId = objectId,
            MethodId = tag.MethodNodeId!,
            InputArguments = BuildInputArguments(tag.UseRequestAsInput ? request : null),
        };

        try
        {
            var response = await _session!.CallAsync(
                null, new CallMethodRequestCollection { callRequest }, cancellationToken).ConfigureAwait(false);
            var result = response.Results[0];
            if (ServiceResult.IsBad(result.StatusCode))
            {
                var protocolStatus = OpcUaValueConverter.ToProtocolStatus(result.StatusCode);
                return new ProtocolOperationResult(
                    DeviceTransportStatus.ProtocolRejected,
                    ProtocolStatus: protocolStatus,
                    Quality: DeviceQuality.Bad,
                    FaultKind: ClassifyRemoteFailure(protocolStatus));
            }

            var output = result.OutputArguments.Count > 0 ? result.OutputArguments[0].Value : null;
            return new ProtocolOperationResult(
                DeviceTransportStatus.ProtocolSucceeded,
                output,
                SourceTimestamp: DateTimeOffset.UtcNow);
        }
        catch (ServiceResultException exception)
        {
            return MapServiceFailure(exception);
        }
    }

    private async Task<ProtocolOperationResult> InvokeWriteStrategyAsync(
        OpcUaOperationTag tag,
        object? request,
        CancellationToken cancellationToken)
    {
        if (request is null or Unit)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"设备 {_deviceId} 的写策略调用需要非空标量请求值（TODO_SITE_CONFIRMATION：写序列语义待现场签署）");
        }

        var variant = OpcUaValueConverter.ToVariant(request, request.GetType());
        var valuesToWrite = new WriteValueCollection();
        foreach (var nodeId in tag.WriteStrategyNodeIds)
        {
            valuesToWrite.Add(new WriteValue
            {
                NodeId = nodeId,
                AttributeId = Attributes.Value,
                Value = new DataValue { Value = variant, StatusCode = StatusCodes.Good },
            });
        }

        try
        {
            var response = await _session!.WriteAsync(null, valuesToWrite, cancellationToken).ConfigureAwait(false);
            foreach (var statusCode in response.Results)
            {
                if (OpcUaValueConverter.ToQuality(statusCode) != DeviceQuality.Good)
                {
                    return ToWriteResult(statusCode, request);
                }
            }

            return new ProtocolOperationResult(
                DeviceTransportStatus.ProtocolSucceeded,
                request,
                SourceTimestamp: DateTimeOffset.UtcNow);
        }
        catch (ServiceResultException exception)
        {
            return MapServiceFailure(exception);
        }
    }

    private async Task<NodeId> ResolveMethodParentAsync(NodeId methodId, CancellationToken cancellationToken)
    {
        if (_methodParents.TryGetValue(methodId, out var cached))
        {
            return cached;
        }

        var resolved = ObjectIds.ObjectsFolder;
        try
        {
            var response = await _session!.BrowseAsync(
                null,
                null,
                1,
                new BrowseDescriptionCollection
                {
                    new BrowseDescription
                    {
                        NodeId = methodId,
                        BrowseDirection = BrowseDirection.Inverse,
                        ReferenceTypeId = ReferenceTypeIds.HasComponent,
                        IncludeSubtypes = true,
                        NodeClassMask = 0,
                        ResultMask = (uint)BrowseResultMask.None,
                    },
                },
                cancellationToken).ConfigureAwait(false);

            var references = response.Results.Count > 0 ? response.Results[0].References : null;
            if (references is { Count: > 0 })
            {
                resolved = ExpandedNodeId.ToNodeId(references[0].NodeId, _session.NamespaceUris) ?? resolved;
            }
        }
        catch (ServiceResultException exception)
        {
            OpcUaLog.MethodParentResolutionFailed(
                _logger,
                _deviceId.ToString(),
                methodId.ToString(),
                OpcUaValueConverter.ToProtocolStatus(new StatusCode(exception.StatusCode)));
        }

        _methodParents[methodId] = resolved;
        return resolved;
    }

    private static VariantCollection BuildInputArguments(object? request)
    {
        if (request is null or Unit)
        {
            return new VariantCollection();
        }

        if (request is string or DateTimeOffset or IConvertible)
        {
            return new VariantCollection { OpcUaValueConverter.ToVariant(request, request.GetType()) };
        }

        throw new DeviceIoException(
            DeviceIoFaultKind.ConfigurationError,
            $"OPC UA Method 输入参数仅支持标量/无参（收到 {request.GetType().Name}）；复杂负载映射 TODO_SITE_CONFIRMATION");
    }

    private static ProtocolOperationResult ToWriteResult(StatusCode statusCode, object? writtenValue) =>
        OpcUaValueConverter.ToQuality(statusCode) == DeviceQuality.Good
            ? new ProtocolOperationResult(
                DeviceTransportStatus.ProtocolSucceeded,
                writtenValue,
                SourceTimestamp: DateTimeOffset.UtcNow)
            : new ProtocolOperationResult(
                DeviceTransportStatus.ProtocolRejected,
                writtenValue,
                ProtocolStatus: OpcUaValueConverter.ToProtocolStatus(statusCode),
                Quality: DeviceQuality.Bad,
                FaultKind: ClassifyRemoteFailure(OpcUaValueConverter.ToProtocolStatus(statusCode)));

    private bool EnsureConnected(out ProtocolOperationResult failure)
    {
        if (_state == ProtocolConnectionState.Connected && _session is not null)
        {
            failure = null!;
            return true;
        }

        failure = new ProtocolOperationResult(
            DeviceTransportStatus.ConnectionLost,
            ProtocolStatus: _state == ProtocolConnectionState.Closed ? "ConnectionClosed" : "NotConnected",
            Quality: DeviceQuality.Unknown);
        return false;
    }

    private ProtocolOperationResult MapServiceFailure(ServiceResultException exception)
    {
        var status = DeviceTransportStatus.ProtocolRejected;
        var code = exception.StatusCode;
        if (code is StatusCodes.BadSessionIdInvalid
            or StatusCodes.BadSecureChannelIdInvalid
            or StatusCodes.BadSecureChannelClosed
            or StatusCodes.BadConnectionClosed
            or StatusCodes.BadCommunicationError
            or StatusCodes.BadServerNotConnected
            or StatusCodes.BadNotConnected)
        {
            status = DeviceTransportStatus.ConnectionLost;
        }
        else if (code == StatusCodes.BadTimeout)
        {
            status = DeviceTransportStatus.TimedOut;
        }

        var protocolStatus = OpcUaValueConverter.ToProtocolStatus(new StatusCode(code));
        if (status == DeviceTransportStatus.ConnectionLost)
        {
            MarkClosed($"主动通信中断：{protocolStatus}");
        }
        return new ProtocolOperationResult(
            status,
            ProtocolStatus: protocolStatus,
            Quality: DeviceQuality.Bad,
            FaultKind: status == DeviceTransportStatus.ProtocolRejected
                ? ClassifyRemoteFailure(protocolStatus)
                : null);
    }

    private static DeviceIoFaultKind ClassifyRemoteFailure(string protocolStatus) =>
        protocolStatus.Contains("InternalError", StringComparison.OrdinalIgnoreCase) ||
        protocolStatus.Contains("OutOfMemory", StringComparison.OrdinalIgnoreCase) ||
        protocolStatus.Contains("ResourceUnavailable", StringComparison.OrdinalIgnoreCase) ||
        protocolStatus.Contains("DeviceFailure", StringComparison.OrdinalIgnoreCase) ||
        protocolStatus.Contains("UnexpectedError", StringComparison.OrdinalIgnoreCase)
            ? DeviceIoFaultKind.RemoteFailed
            : DeviceIoFaultKind.RemoteRejected;

    private DeviceIoException MapConnectFailure(ServiceResultException exception)
    {
        var rawStatus = OpcUaValueConverter.ToProtocolStatus(new StatusCode(exception.StatusCode));
        var code = exception.StatusCode;
        var faultKind = code switch
        {
            StatusCodes.BadCertificateUntrusted or StatusCodes.BadCertificateInvalid
            or StatusCodes.BadCertificateHostNameInvalid or StatusCodes.BadCertificateUriInvalid
            or StatusCodes.BadCertificateTimeInvalid or StatusCodes.BadCertificatePolicyCheckFailed
            or StatusCodes.BadCertificateChainIncomplete or StatusCodes.BadCertificateRevoked
            or StatusCodes.BadCertificateIssuerRevoked or StatusCodes.BadCertificateRevocationUnknown
            or StatusCodes.BadCertificateIssuerRevocationUnknown or StatusCodes.BadCertificateIssuerTimeInvalid
            or StatusCodes.BadSecurityChecksFailed or StatusCodes.BadApplicationSignatureInvalid
                => DeviceIoFaultKind.AuthenticationFailed,
            StatusCodes.BadTimeout => DeviceIoFaultKind.Timeout,
            _ => DeviceIoFaultKind.ConnectionFailed,
        };

        OpcUaLog.ConnectFailed(_logger, _deviceId.ToString(), $"{faultKind}: {rawStatus}");
        return new DeviceIoException(
            faultKind,
            $"设备 {_deviceId} OPC UA 建连失败：{rawStatus}",
            rawProtocolError: rawStatus,
            innerException: exception);
    }

    private void MarkClosed(string reason)
    {
        ISession? sessionToClose = null;
        lock (_gate)
        {
            if (_state == ProtocolConnectionState.Closed)
            {
                return;
            }

            _state = ProtocolConnectionState.Closed;
            try
            {
                _connectionCts.Cancel();
            }
            catch { }

            sessionToClose = _session;
            _session = null;

            if (sessionToClose is not null)
            {
                try
                {
                    sessionToClose.KeepAlive -= OnKeepAlive;
                }
                catch { }

                var timeoutMs = Math.Min(_settings.RequestTimeoutMs, 2000);
                _teardownTask = Task.Run(() => TeardownSessionAsync(sessionToClose, timeoutMs, _logger, _deviceId.ToString(), CancellationToken.None));
            }
        }

        _events.Writer.TryWrite(new ProtocolConnectionEvent(DateTimeOffset.UtcNow, reason));
        _events.Writer.TryComplete();
    }

    private static OpcUaPointTag RequirePointTag(CompiledPointBinding binding)
    {
        if (binding.Tag is OpcUaPointTag tag)
        {
            return tag;
        }

        throw new DeviceIoException(
            DeviceIoFaultKind.ConfigurationError,
            $"点位 {binding.PointKey} 的绑定未由 OpcUaDriver 编译（Tag 类型 {binding.Tag?.GetType().Name ?? "null"}）");
    }
}








