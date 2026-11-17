using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Simulation.Modbus;
using Domec.DPS.Simulation.Tcp;
using Xunit.Abstractions;

namespace Domec.DPS.Communication.IntegrationTests;

/// <summary>
/// 故障注入矩阵（文档 #60 可自动化子集，device-simulation based）：
/// TCP 断连 / Modbus Timeout / Modbus Exception / Custom TCP 粘包/半包/非法帧 /
/// 延迟响应（迟到孤儿）/ 重复响应（重复孤儿）/ 宿主停止重启收敛。
/// 现场不可注入项（拔网线、交换机重启、设备断电、错误 CRC/帧头等物理层故障）仍需 HIL 证据（system-tests/fault-matrix.md）。
/// </summary>
public sealed class FaultInjectionMatrixTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private CustomTcpDeviceSimulator _tcpSimulator = null!;
    private ModbusSlaveSimulator _modbusSimulator = null!;
    private CommunicationTestHost _host = null!;

    public FaultInjectionMatrixTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        _tcpSimulator = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "CAM-01",
            Preset = CustomTcpPreset.CodeReader,
            PushIntervalMs = 0,
        });

        _modbusSimulator = await ModbusSlaveSimulator.StartAsync(new ModbusSlaveSimulatorOptions
        {
            DeviceId = "CONVEYOR-01",
            UnitId = 1,
            InitialCoils = new Dictionary<ushort, bool> { [0] = false, [1] = false },
            InitialHoldingRegisters = new Dictionary<ushort, ushort> { [100] = 0 },
            InitialInputRegisters = new Dictionary<ushort, ushort> { [200] = 0, [201] = 0, [202] = 0, [203] = 0 },
        });

        _host = await CommunicationTestHost.StartAsync(
            [CommunicationTestKit.CamCustomTcpEntry(_tcpSimulator.Port), CommunicationTestKit.ConveyorEntry(_modbusSimulator.Port)],
            [CommunicationTestKit.CodeReaderCustomTcpBinding(), CommunicationTestKit.ConveyorModbusBinding()],
            [
                (CommunicationTestKit.CamCustomTcpConnectionId, CommunicationTestKit.CustomTcpConnection(_tcpSimulator.Port)),
                (CommunicationTestKit.ConveyorModbusConnectionId, CommunicationTestKit.ModbusConnection(_modbusSimulator.Port, _modbusSimulator.UnitId)),
            ],
            [
                (CommunicationTestKit.CamTimingId, CommunicationTestKit.FastTiming()),
                (CommunicationTestKit.ConveyorTimingId, CommunicationTestKit.FastTiming()),
            ]);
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

        if (_modbusSimulator is not null)
        {
            await _modbusSimulator.DisposeAsync();
        }
    }

    private async Task<DeviceInvokeResult<Unit>> TriggerAsync() =>
        await _host.Io.InvokeAsync(
            CommunicationTestKit.CamId,
            CodeReaderProfile.Operation.Trigger,
            string.Empty,
            new DeviceIoContext(User: "fault-matrix", Priority: DeviceIoPriority.P1Control));

    private async Task<DeviceWriteResult> WriteConveyorRunningAsync(bool value) =>
        await _host.Io.WriteAsync(
            CommunicationTestKit.ConveyorId,
            ConveyorProfile.Watchdog.RemoteHeartbeat,
            value,
            new DeviceIoContext(User: "fault-matrix", Priority: DeviceIoPriority.P1Control));

    [Fact]
    public async Task FT_TCP断连_状态离开Ready收敛Reconnecting_恢复后重连Epoch递增命令可用()
    {
        var cam = CommunicationTestKit.CamId;
        var before = await _host.WaitForReadyAsync(cam);
        _output.WriteLine($"断连前：State={before.State} Epoch={before.ConnectionEpoch}");

        // 模拟器主动断开全部会话（设备侧断电/网线拔出等价注入）。
        _tcpSimulator.DisconnectAll();

        // Runtime 感知 ConnectionLost：状态离开 Ready（Reconnecting/Connecting/Synchronizing）。
        var departure = await _host.WaitForStateAsync(
            cam, state => state != DeviceRuntimeState.Ready, TimeSpan.FromSeconds(10));
        _output.WriteLine($"断连后状态收敛：{departure.State}（LastError={departure.LastError ?? "无"}）");
        Assert.True(
            departure.State is DeviceRuntimeState.Reconnecting
                or DeviceRuntimeState.Connecting
                or DeviceRuntimeState.Synchronizing,
            $"断连后应离开 Ready，实际 {departure.State}");

        // 模拟器仍在监听：Runtime 指数退避自动重连，恢复 Ready 且 Epoch 递增（文档 #23）。
        var after = await _host.WaitForReadyAsync(cam, TimeSpan.FromSeconds(20));
        Assert.True(
            after.ConnectionEpoch > before.ConnectionEpoch,
            $"重连后 Epoch 应递增：before={before.ConnectionEpoch} after={after.ConnectionEpoch}");
        _output.WriteLine($"重连恢复：State={after.State} Epoch={after.ConnectionEpoch}");

        // 重连后命令链路可用（新会话新连接）。
        var trigger = await TriggerAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, trigger.TransportStatus);
    }

    [Fact]
    public async Task FT_ModbusSilentDrop_ResultsTimedOutOrUnknown_NeverImplicitSuccess()
    {
        await _host.WaitForReadyAsync(CommunicationTestKit.ConveyorId);

        _modbusSimulator.SetSilentDrop(true);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = await WriteConveyorRunningAsync(true);
        watch.Stop();

        // 事务超时 → TimedOut；经 Runtime 映射为 Unknown（发送后结果不可知，文档 #53）——两者都绝不等于 ProtocolSucceeded。
        Assert.True(
            result.TransportStatus is DeviceTransportStatus.TimedOut or DeviceTransportStatus.Unknown,
            $"静默丢请求应 TimedOut/Unknown，实际 {result.TransportStatus}");
        Assert.NotEqual(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
        _output.WriteLine($"Modbus 静默丢请求：{result.TransportStatus} / {result.ProtocolStatus} / 耗时 {watch.ElapsedMilliseconds}ms");

        // 恢复后写命令立即可用。
        _modbusSimulator.Resume();
        var recovered = await WriteConveyorRunningAsync(true);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, recovered.TransportStatus);
    }

    [Fact]
    public async Task FT_Modbus异常码注入_结果ProtocolRejected且ProtocolStatus保留异常码()
    {
        await _host.WaitForReadyAsync(CommunicationTestKit.ConveyorId);

        _modbusSimulator.InjectGlobalException(0x02);
        var result = await WriteConveyorRunningAsync(false);

        Assert.Equal(DeviceTransportStatus.ProtocolRejected, result.TransportStatus);
        Assert.NotNull(result.ProtocolStatus);
        Assert.Contains("ModbusException:0x02", result.ProtocolStatus, StringComparison.Ordinal);
        _output.WriteLine($"Modbus 异常注入：{result.TransportStatus} / {result.ProtocolStatus}");

        _modbusSimulator.ClearExceptionInjections();
        var recovered = await WriteConveyorRunningAsync(false);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, recovered.TransportStatus);
    }

    [Fact]
    public async Task FT_CustomTcp粘包半包与非法帧_链路不崩溃_命令持续可用()
    {
        var cam = CommunicationTestKit.CamId;
        await _host.WaitForReadyAsync(cam);

        // 粘包：应答帧与主动推送帧一次发送——分帧器正确切分，应答正常配对。
        _tcpSimulator.InjectStickyPush();
        var sticky = await TriggerAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, sticky.TransportStatus);
        _output.WriteLine("粘包应答：Trigger 成功（分帧器正确切分）");

        // 半包：应答拆两半、中间延迟 100ms——分帧器拼装完整行后配对。
        _tcpSimulator.InjectSplitFrame(TimeSpan.FromMilliseconds(100));
        var split = await TriggerAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, split.TransportStatus);
        _output.WriteLine("半包延迟拼装：Trigger 成功");

        // 非法帧：应答前发送非 JSON 字节，污染本行 → 解码失败整帧丢弃 → 本次请求超时（TimedOut/Unknown），链路与进程不崩溃。
        _tcpSimulator.InjectGarbageFrame();
        var polluted = await TriggerAsync();
        Assert.True(
            polluted.TransportStatus is DeviceTransportStatus.TimedOut or DeviceTransportStatus.Unknown,
            $"被污染帧的请求应 TimedOut/Unknown，实际 {polluted.TransportStatus}");
        _output.WriteLine($"非法帧注入：{polluted.TransportStatus}（DecodeError 帧被丢弃，未崩溃）");

        // 后续帧恢复正常：命令立即可用（故障隔离，文档 #54）。
        var after = await TriggerAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, after.TransportStatus);
        var stillReady = await _host.WaitForReadyAsync(cam);
        Assert.Equal(DeviceRuntimeState.Ready, stillReady.State);
    }

    [Fact]
    public async Task FT_CustomTcp延迟响应_超时后到达按孤儿丢弃_不误配对后续请求()
    {
        var cam = CommunicationTestKit.CamId;
        await _host.WaitForReadyAsync(cam);

        // 请求超时 2000ms（Timing），模拟器延迟 2600ms 才应答：第一次 Invoke 超时收敛。
        _tcpSimulator.InjectReplyDelay(TimeSpan.FromMilliseconds(2_600));
        var first = await TriggerAsync();
        Assert.True(
            first.TransportStatus is DeviceTransportStatus.TimedOut or DeviceTransportStatus.Unknown,
            $"延迟响应应使请求超时，实际 {first.TransportStatus}");
        _output.WriteLine($"第一次请求超时收敛：{first.TransportStatus} / {first.ProtocolStatus}");

        // 立即清除延迟并发起第二次请求：迟到响应（第一次的 id）到达时 pending 已空 → 孤儿丢弃，
        // 第二次请求必须配对自己的应答（不误配对）。
        _tcpSimulator.ClearFaults();
        var second = await TriggerAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, second.TransportStatus);

        // 迟到响应（t≈2600ms）落地后再发一次，链路依旧正确配对。
        await Task.Delay(1_000);
        var third = await TriggerAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, third.TransportStatus);
        _output.WriteLine("迟到响应孤儿丢弃：后续两次 Trigger 均正确配对");
    }

    [Fact]
    public async Task FT_CustomTcp重复响应_第二帧按孤儿丢弃_剧本只执行一次()
    {
        var cam = CommunicationTestKit.CamId;
        await _host.WaitForReadyAsync(cam);

        var sequenceBefore = _tcpSimulator.ScriptSequence;
        _tcpSimulator.InjectDuplicateReply();

        // 模拟器对同一请求发送两份相同 id 的应答：第一份完成配对，第二份为孤儿（文档 #58.2）。
        var first = await TriggerAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, first.TransportStatus);
        await CommunicationTestKit.WaitForAsync(
            () => _tcpSimulator.ScriptSequence >= sequenceBefore + 1,
            context: "重复响应剧本执行");

        // 重复帧仅是传输层重复：设备剧本只执行一次（code 序号 +1，而非 +2）。
        Assert.Equal(sequenceBefore + 1, _tcpSimulator.ScriptSequence);

        // 第二份重复帧到达后不产生任何配对副作用：下一次请求正常。
        await Task.Delay(300);
        var second = await TriggerAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, second.TransportStatus);
        Assert.Equal(sequenceBefore + 2, _tcpSimulator.ScriptSequence);
        _output.WriteLine($"重复响应：两次 Trigger 各执行一次剧本（seq {sequenceBefore}→{_tcpSimulator.ScriptSequence}）");
    }

    [Fact]
    public async Task FT_宿主停止重启_Runtime收敛Stopped_重启后恢复Ready()
    {
        var cam = CommunicationTestKit.CamId;
        await _host.WaitForReadyAsync(cam);

        // 模拟 DPS 进程停止设备子系统：逆序有序 Stop（文档 #42），Runtime 收敛到 Stopped/Disabled。
        await _host.StopAsync(CancellationToken.None);
        var snapshot = _host.Health.CaptureSnapshot();
        var stopped = snapshot.Devices.Single(entry => entry.DeviceId == cam);
        Assert.True(
            stopped.State is DeviceRuntimeState.Stopped or DeviceRuntimeState.Disabled,
            $"停止后应收敛 Stopped/Disabled，实际 {stopped.State}");
        _output.WriteLine($"宿主停止：CAM-01 State={stopped.State}");

        // 停止状态下命令确定性失败（Disconnected，不隐式成功）。
        await Assert.ThrowsAsync<DeviceCommandNotDispatchedException>(() => TriggerAsync());

        // “重启”：释放旧宿主后按同一台账重新组装——Ready 恢复、命令可用。
        await _host.DisposeAsync();
        _host = await CommunicationTestHost.StartAsync(
            [CommunicationTestKit.CamCustomTcpEntry(_tcpSimulator.Port)],
            [CommunicationTestKit.CodeReaderCustomTcpBinding()],
            [(CommunicationTestKit.CamCustomTcpConnectionId, CommunicationTestKit.CustomTcpConnection(_tcpSimulator.Port))],
            [(CommunicationTestKit.CamTimingId, CommunicationTestKit.FastTiming())]);

        var restarted = await _host.WaitForReadyAsync(cam, TimeSpan.FromSeconds(20));
        Assert.Equal(DeviceRuntimeState.Ready, restarted.State);
        var trigger = await TriggerAsync();
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, trigger.TransportStatus);
        _output.WriteLine($"重启恢复：State={restarted.State} Epoch={restarted.ConnectionEpoch}");
    }
}
