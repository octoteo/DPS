using System.Reflection;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Contracts.Devices;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Simulation.Modbus;
using Domec.DPS.Simulation.OpcUa;
using Domec.DPS.Simulation.Tcp;
using Xunit.Abstractions;
using DeviceRuntimeState = Domec.DPS.Communication.Runtime.Runtime.DeviceRuntimeState;

namespace Domec.DPS.Communication.IntegrationTests;

/// <summary>
/// Protocol Switching P0 集成测试（文档 #59）：
/// CAM-01 先以 Custom TCP（CodeReader 剧本）运行，执行同一 Trigger 用例；
/// 台账切换为 OPC UA（模拟器 OpcUa 侧预置对应 NodeId）→ IDeviceCatalogReloader 在线重载后，
/// 同一 InvokeAsync(Trigger) / ReadAsync(Data.LastCode) 调用代码一字不改再次通过——
/// 验证协议替换对 Application 层零影响（COM-ADR-006：内置协议之间切换纯配置完成）。
/// 第二用例 CONVEYOR-01 ModbusTcp → CustomTcp 反向切换，双向证明设备类型与协议正交（COM-ADR-002）。
/// </summary>
public sealed class ProtocolSwitchingTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private CustomTcpDeviceSimulator _tcpSimulator = null!;
    private OpcUaDeviceSimulator _opcUaSimulator = null!;
    private ModbusSlaveSimulator _conveyorModbusSimulator = null!;
    private CustomTcpDeviceSimulator _conveyorTcpSimulator = null!;
    private CommunicationTestHost _host = null!;

    public ProtocolSwitchingTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        // 进程内双协议对端：同一台 CAM-01 的两种连接方式（Custom TCP 读码器剧本 + OPC UA CodeReader 预置 NodeId）。
        _tcpSimulator = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "CAM-01",
            Preset = CustomTcpPreset.CodeReader,
            PushIntervalMs = 200,
        });

        _opcUaSimulator = await OpcUaDeviceSimulator.StartAsync(new OpcUaDeviceSimulatorOptions
        {
            DeviceId = "CAM-01-OPCUA",
            ExecutionDelayMs = 100,
            Variables = CommunicationTestKit.CodeReaderOpcUaVariables(),
        });

        _conveyorModbusSimulator = await ModbusSlaveSimulator.StartAsync(new ModbusSlaveSimulatorOptions
        {
            DeviceId = "CONVEYOR-01-Modbus",
            UnitId = 1,
            InitialCoils = new Dictionary<ushort, bool> { [0] = false, [1] = false },
            InitialHoldingRegisters = new Dictionary<ushort, ushort> { [100] = 0 },
            InitialInputRegisters = new Dictionary<ushort, ushort> { [200] = 0, [201] = 0, [202] = 0, [203] = 0 },
        });

        // CONVEYOR-01 的 Custom TCP 侧：Echo 剧本（read/write 内存值字典 + 未识别命令空应答）。
        _conveyorTcpSimulator = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "CONVEYOR-01-CustomTcp",
            Preset = CustomTcpPreset.Echo,
            PushIntervalMs = 0,
            InitialValues = CommunicationTestKit.ConveyorCustomTcpInitialValues(),
        });

        _host = await CommunicationTestHost.StartAsync(
            [CommunicationTestKit.CamCustomTcpEntry(_tcpSimulator.Port), CommunicationTestKit.ConveyorEntry(_conveyorModbusSimulator.Port)],
            [
                CommunicationTestKit.CodeReaderCustomTcpBinding(),
                CommunicationTestKit.CodeReaderOpcUaBinding(_opcUaSimulator.NamespaceIndex),
                CommunicationTestKit.ConveyorModbusBinding(),
                CommunicationTestKit.ConveyorCustomTcpBinding(),
            ],
            [
                (CommunicationTestKit.CamCustomTcpConnectionId, CommunicationTestKit.CustomTcpConnection(_tcpSimulator.Port)),
                (CommunicationTestKit.CamOpcUaConnectionId, CommunicationTestKit.OpcUaConnection(_opcUaSimulator.Port)),
                (CommunicationTestKit.ConveyorModbusConnectionId, CommunicationTestKit.ModbusConnection(_conveyorModbusSimulator.Port, _conveyorModbusSimulator.UnitId)),
                (CommunicationTestKit.ConveyorCustomTcpConnectionId, CommunicationTestKit.CustomTcpConnection(_conveyorTcpSimulator.Port)),
            ],
            [
                (CommunicationTestKit.CamTimingId, CommunicationTestKit.FastTiming()),
                (CommunicationTestKit.ConveyorTimingId, CommunicationTestKit.FastTiming()),
            ]);

        // 运维式显式信任模拟器服务端证书（客户端绝不自动信任未知证书，文档 #46）。
        _host.TrustOpcUaSimulatorCertificate(_opcUaSimulator);
    }

    public async Task DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }

        if (_tcpSimulator is not null)
        {
            await _tcpSimulator.DisposeAsync();
        }

        if (_opcUaSimulator is not null)
        {
            await _opcUaSimulator.DisposeAsync();
        }

        if (_conveyorModbusSimulator is not null)
        {
            await _conveyorModbusSimulator.DisposeAsync();
        }

        if (_conveyorTcpSimulator is not null)
        {
            await _conveyorTcpSimulator.DisposeAsync();
        }
    }

    [Fact]
    public async Task 协议切换_CustomTcp到OpcUa_同一Trigger用例与点位签名零修改通过()
    {
        var cam = CommunicationTestKit.CamId;
        var context = new DeviceIoContext(User: "acceptance-engineer", Priority: DeviceIoPriority.P1Control);

        // ---- Application 调用代码：切换前后一字不改（文档 #59 验收口径） ----
        async Task<DeviceInvokeResult<Unit>> TriggerAsync() =>
            await _host.Io.InvokeAsync(cam, CodeReaderProfile.Operation.Trigger, string.Empty, context);

        async Task<DeviceValue<string>> ReadLastCodeAsync() =>
            await _host.Io.ReadAsync(cam, CodeReaderProfile.Data.LastCode);

        // ---- 阶段一：Custom TCP（CodeReader.V1.LineJson 绑定）----
        var customTcpReady = await _host.WaitForReadyAsync(cam);
        Assert.Equal("CustomTcp", customTcpReady.ProtocolId);
        Assert.Equal(DeviceRuntimeState.Ready, customTcpReady.State);
        _output.WriteLine($"阶段一 CustomTcp Ready：epoch={customTcpReady.ConnectionEpoch}");

        // 操作签名断言基准：切换前后必须一致（同一 DevicePointKey / 同一操作键）。
        var pointKeyBefore = CodeReaderProfile.Data.LastCode.Key;
        var operationKeyBefore = CodeReaderProfile.Operation.Trigger.Key;

        var triggerBefore = await TriggerAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, triggerBefore.TransportStatus);

        // Observe Data.LastCode 有值：CodeReader 剧本推送（PushIntervalMs=200）。
        using var observePhase1 = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var observedBefore = await WaitForChangeAsync(
            [CodeReaderProfile.Data.LastCode.Key],
            change => change.Value is string code && code.Length > 0,
            "阶段一应观察到非空 Data.LastCode 推送",
            observePhase1.Token);
        Assert.Equal(DeviceQuality.Good, observedBefore.Quality);

        var lastCodeBefore = await ReadLastCodeAsync();
        Assert.True(!string.IsNullOrEmpty(lastCodeBefore.Value), $"CustomTcp 阶段 Data.LastCode 应有值：{lastCodeBefore.Value ?? "null"}");
        _output.WriteLine($"阶段一 Trigger 成功，Data.LastCode={lastCodeBefore.Value}，epoch={lastCodeBefore.ConnectionEpoch}");

        // ---- 阶段二：台账切换 protocol=OpcUa + CodeReader.V1.OpcUa 绑定 → 在线重载（文档 #43）----
        _host.Ledger.SetEntries([CommunicationTestKit.CamOpcUaEntry(_opcUaSimulator.Port)]);
        await _host.Reloader.ReloadAsync(CancellationToken.None);

        var opcUaReady = await _host.WaitForReadyAsync(cam, TimeSpan.FromSeconds(40));
        Assert.Equal("OpcUa", opcUaReady.ProtocolId);
        Assert.Equal(DeviceRuntimeState.Ready, opcUaReady.State);
        _output.WriteLine($"阶段二 OpcUa Ready：epoch={opcUaReady.ConnectionEpoch}");

        // 切换前后逻辑点位键与操作键一致（Application 侧签名零变化）。
        Assert.Equal(pointKeyBefore, CodeReaderProfile.Data.LastCode.Key);
        Assert.Equal(operationKeyBefore, CodeReaderProfile.Operation.Trigger.Key);

        // OpcUa 侧先建立观察：Trigger（映射 Command.Reset Method）会把预置 Status.Fault=true 置 false，触发订阅通知。
        using var observePhase2 = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var observeTask = Task.Run(async () =>
        {
            await foreach (var change in _host.Io.ObserveAsync(
                cam, [CodeReaderProfile.Status.Fault.Key, CodeReaderProfile.Data.LastCode.Key], observePhase2.Token))
            {
                if (change.Point == CodeReaderProfile.Status.Fault.Key && change.Value is false)
                {
                    observePhase2.Cancel();
                    return change;
                }
            }

            return null;
        });

        // ---- 同一 Trigger 调用代码一字不改再次通过（协议已替换为 OPC UA Method 调用）----
        var triggerAfter = await TriggerAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, triggerAfter.TransportStatus);

        // 阶段二读数必须来自 OpcUa 新链路快照（模拟器初值 DPS-OPCUA-INITIAL）：
        // 重载后 Store 基线已重置，不得再读到阶段一 CustomTcp 残留值（DPSxxxxxx 序列）。
        string? lastCodeAfterValue = null;
        using (var readDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            while (!readDeadline.IsCancellationRequested)
            {
                try
                {
                    lastCodeAfterValue = (await ReadLastCodeAsync()).Value;
                }
                catch (DeviceIoException)
                {
                    // 新会话快照尚未泵入 Store：轮询等待。
                    await Task.Delay(50, readDeadline.Token);
                    continue;
                }

                if (lastCodeAfterValue == "DPS-OPCUA-INITIAL")
                {
                    break;
                }

                await Task.Delay(50, readDeadline.Token);
            }
        }

        Assert.Equal("DPS-OPCUA-INITIAL", lastCodeAfterValue);
        var lastCodeAfter = await ReadLastCodeAsync();
        _output.WriteLine($"阶段二 Trigger 成功，Data.LastCode={lastCodeAfter.Value}，epoch={lastCodeAfter.ConnectionEpoch}");

        var faultChange = await observeTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(faultChange);
        Assert.Equal(DeviceQuality.Good, faultChange!.Quality);
        _output.WriteLine("阶段二 Observe 收到 Trigger 副作用通知：Status.Fault=false（OPC UA Subscription）");

        // 模拟器侧确认 Trigger 副作用已生效（Command.Reset 语义：清除 Fault）。
        Assert.False((bool)_opcUaSimulator.GetVariableValue("Status.Fault")!);

        // 新会话 epoch 从 1 重新计（滚动替换产生全新 DeviceRuntime，文档 #43）。
        Assert.True(opcUaReady.ConnectionEpoch >= 1);
    }

    [Fact]
    public void 应用层契约类型_未引入协议字段_协议替换对上层零影响()
    {
        // REST 契约（DeviceContracts DTO）不得出现 NodeId/寄存器地址/Codec 命令等协议字段（COM-ADR-004）。
        var ledgerProperties = typeof(DeviceLedgerItem).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("Protocol", ledgerProperties);
        foreach (var forbidden in new[] { "NodeId", "Area", "Address", "Register", "WriteSequence", "Source", "Command", "CodecId", "EndpointUrl", "UnitId" })
        {
            Assert.DoesNotContain(forbidden, ledgerProperties);
        }

        // 统一结果模型只携带传输状态/类型化响应/协议状态文本/协议无关故障分类，不暴露协议结构（按声明序断言）。
        Assert.Equal(
            (string[])["TransportStatus", "Response", "ProtocolStatus", "CompletedAt", "FaultKind"],
            typeof(DeviceInvokeResult<Unit>).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToArray());
        Assert.Equal(
            (string[])["TransportStatus", "ProtocolStatus", "CompletedAt", "FaultKind"],
            typeof(DeviceWriteResult).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToArray());

        // 统一数据模型字段（文档 #28/#29）：SourceTimestamp/ProtocolStatus 属统一语义，非协议特定字段。
        Assert.Equal(
            (string[])["Value", "Quality", "Freshness", "SourceTimestamp", "ReceivedAt", "ConnectionEpoch", "Version", "ProtocolStatus"],
            typeof(DeviceValue<string>).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToArray());

        // DeviceTransportStatus 为协议无关统一枚举（不出现 OpcUa/Modbus/Tcp 字样成员）。
        var statusMembers = Enum.GetNames<DeviceTransportStatus>();
        Assert.DoesNotContain(statusMembers, name => name.Contains("Opc", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(statusMembers, name => name.Contains("Modbus", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(statusMembers, name => name.Contains("Tcp", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task 协议切换_ModbusTcp到CustomTcp_同一Write与Invoke用例零修改通过()
    {
        var conveyor = CommunicationTestKit.ConveyorId;
        var context = new DeviceIoContext(User: "acceptance-engineer", Priority: DeviceIoPriority.P1Control);

        // ---- Application 调用代码：切换前后一字不改（文档 #59 验收口径，第二用例）----
        async Task<DeviceWriteResult> WriteRunningAsync(bool value) =>
            await _host.Io.WriteAsync(conveyor, ConveyorProfile.Status.Running, value, context);

        async Task<DeviceInvokeResult<Unit>> StartAsync() =>
            await _host.Io.InvokeAsync(conveyor, ConveyorProfile.Command.Start, new Unit(), context);

        // ---- 阶段一：Modbus TCP（Coil 0 写 + Holding 100 命令字）----
        var modbusReady = await _host.WaitForReadyAsync(conveyor);
        Assert.Equal("ModbusTcp", modbusReady.ProtocolId);
        _output.WriteLine($"阶段一 ModbusTcp Ready：epoch={modbusReady.ConnectionEpoch}");

        var writeBefore = await WriteRunningAsync(true);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, writeBefore.TransportStatus);

        var startBefore = await StartAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, startBefore.TransportStatus);

        // Modbus 周期读计划（PollIntervalMs=200）将 Coil 0=true 读回快照：ReadAsync 观察到写入生效。
        var runningObserved = false;
        using var pollDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!pollDeadline.IsCancellationRequested && !runningObserved)
        {
            try
            {
                runningObserved = (await _host.Io.ReadAsync(conveyor, ConveyorProfile.Status.Running)).Value;
            }
            catch (DeviceIoException)
            {
                // 快照尚未生成（初始同步前的窗口）：继续轮询。
                await Task.Delay(50, pollDeadline.Token);
            }
        }

        Assert.True(runningObserved, "阶段一写入 Status.Running=true 应经周期读计划反映到快照");
        _output.WriteLine($"阶段一 Write/Invoke 成功，Status.Running=true（Modbus Coil 0）");

        // ---- 阶段二：台账切换 protocol=CustomTcp（Echo 剧本）→ 在线重载（文档 #43）----
        _host.Ledger.SetEntries([
            CommunicationTestKit.CamOpcUaEntry(_opcUaSimulator.Port),
            CommunicationTestKit.ConveyorCustomTcpEntry(_conveyorTcpSimulator.Port)]);
        await _host.Reloader.ReloadAsync(CancellationToken.None);

        var customTcpReady = await _host.WaitForReadyAsync(conveyor, TimeSpan.FromSeconds(40));
        Assert.Equal("CustomTcp", customTcpReady.ProtocolId);
        Assert.Equal(DeviceRuntimeState.Ready, customTcpReady.State);
        _output.WriteLine($"阶段二 CustomTcp Ready：epoch={customTcpReady.ConnectionEpoch}");

        // ---- 同一 Write / Invoke 调用代码一字不改再次通过（协议已替换为 Custom TCP 帧）----
        var writeAfter = await WriteRunningAsync(true);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, writeAfter.TransportStatus);

        var startAfter = await StartAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, startAfter.TransportStatus);

        // Echo 剧本副作用：write 帧写入模拟器内存字典（source=Status.Running）。
        Assert.True((bool)_conveyorTcpSimulator.GetPointValue("Status.Running")!, "写入应落到 Custom TCP 模拟器内存");
        _output.WriteLine($"阶段二 Write/Invoke 成功，模拟器 Status.Running={_conveyorTcpSimulator.GetPointValue("Status.Running")}");

        // 初始同步（Synchronizing）后 CustomTcp 快照可读：Speed 初值 1.25（Echo read 语义）。
        // 重载后 Store 基线重置，新会话快照可能尚未泵入（DeviceIoException）：轮询至可读。
        DeviceValue<double>? speed = null;
        using (var readDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            while (!readDeadline.IsCancellationRequested)
            {
                try
                {
                    speed = await _host.Io.ReadAsync(conveyor, ConveyorProfile.Speed);
                    break;
                }
                catch (DeviceIoException)
                {
                    await Task.Delay(50, readDeadline.Token);
                }
            }
        }

        Assert.NotNull(speed);
        Assert.Equal(1.25, speed!.Value);
        Assert.Equal(DeviceQuality.Good, speed.Quality);
        _output.WriteLine($"阶段二 Read Speed={speed.Value}（Custom TCP Echo 初值）");
    }

    /// <summary>从观察流等待首条满足条件的变化（超时抛 TimeoutException）。</summary>
    private async Task<DeviceChange> WaitForChangeAsync(
        IReadOnlyCollection<DevicePointKey> points,
        Func<DeviceChange, bool> predicate,
        string context,
        CancellationToken cancellationToken)
    {
        await using var enumerator = _host.Io.ObserveAsync(CommunicationTestKit.CamId, points, cancellationToken)
            .GetAsyncEnumerator(CancellationToken.None);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            var moved = await enumerator.MoveNextAsync().AsTask().WaitAsync(timeout.Token);
            if (!moved)
            {
                throw new TimeoutException($"观察流提前结束：{context}");
            }

            if (predicate(enumerator.Current))
            {
                return enumerator.Current;
            }
        }
    }
}
