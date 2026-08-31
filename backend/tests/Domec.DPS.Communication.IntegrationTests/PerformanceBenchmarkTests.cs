using System.Diagnostics;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Simulation.OpcUa;
using Domec.DPS.Simulation.Tcp;
using Xunit.Abstractions;

namespace Domec.DPS.Communication.IntegrationTests;

/// <summary>
/// 通信层性能基准（文档 #61，对三协议进程内模拟器）：
/// Read RTT（应用视角 = StateStore 快照读，文档 #30 读不触发设备 I/O）/ Write RTT / Invoke RTT /
/// Observe DataAge（OPC UA SourceTimestamp→Received；Custom TCP 无源时间戳，统计推送到达间隔）/
/// QueueDelay（审计入队→完成，含排队与协议执行）/ Reconnect Duration。
/// 规则：不设硬性能断言，仅输出 ITestOutputHelper 供分析；唯一 sanity = P99 &lt; 10s 防挂死。
/// 真实基线必须由 HIL/FAT 性能数据确认（架构文档 #61），模拟器数据不作为现场性能承诺。
/// </summary>
public sealed class PerformanceBenchmarkTests : IAsyncLifetime
{
    private const int ReadSamples = 200;
    private const int WriteSamples = 100;
    private const int InvokeSamples = 100;
    private const int ObserveTarget = 60;
    private const int ReconnectRounds = 3;

    private readonly ITestOutputHelper _output;
    private CustomTcpDeviceSimulator _tcpSimulator = null!;
    private OpcUaDeviceSimulator _robotSimulator = null!;
    private CommunicationTestHost _host = null!;

    public PerformanceBenchmarkTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        // CAM-01：CodeReader 剧本 + 100ms 主动推送（Observe 推送间隔统计）。
        _tcpSimulator = await CustomTcpDeviceSimulator.StartAsync(new CustomTcpDeviceSimulatorOptions
        {
            DeviceId = "CAM-01",
            Preset = CustomTcpPreset.CodeReader,
            PushIntervalMs = 100,
        });

        // ROBOT-01：GantryRobot 预置（OPC UA 原生 Subscription，SourceTimestamp→Received DataAge 统计）。
        _robotSimulator = await OpcUaDeviceSimulator.StartAsync(new OpcUaDeviceSimulatorOptions
        {
            DeviceId = "ROBOT-01",
            ExecutionDelayMs = 100,
        });

        _host = await CommunicationTestHost.StartAsync(
            [CommunicationTestKit.CamCustomTcpEntry(_tcpSimulator.Port), CommunicationTestKit.RobotEntry(_robotSimulator.Port)],
            [CommunicationTestKit.CodeReaderCustomTcpBinding(), CommunicationTestKit.GantryRobotOpcUaBinding(_robotSimulator.NamespaceIndex)],
            [
                (CommunicationTestKit.CamCustomTcpConnectionId, CommunicationTestKit.CustomTcpConnection(_tcpSimulator.Port)),
                (CommunicationTestKit.RobotOpcUaConnectionId, CommunicationTestKit.OpcUaConnection(_robotSimulator.Port)),
            ],
            [
                (CommunicationTestKit.CamTimingId, CommunicationTestKit.FastTiming()),
                (CommunicationTestKit.RobotTimingId, CommunicationTestKit.FastTiming()),
            ]);

        _host.TrustOpcUaSimulatorCertificate(_robotSimulator);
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

        if (_robotSimulator is not null)
        {
            await _robotSimulator.DisposeAsync();
        }
    }

    [Fact]
    public async Task 性能基准_模拟器对端_各环节延迟分位数与重连时长统计()
    {
        var cam = CommunicationTestKit.CamId;
        var robot = CommunicationTestKit.RobotId;
        await _host.WaitForReadyAsync(cam, TimeSpan.FromSeconds(30));
        await _host.WaitForReadyAsync(robot, TimeSpan.FromSeconds(40));

        var context = new DeviceIoContext(User: "benchmark", Priority: DeviceIoPriority.P1Control);

        // ---- Observe 采样（与命令采样并行）：CAM 推送间隔 + ROBOT DataAge ----
        using var observeCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var camPushIntervals = new List<double>();
        var robotDataAges = new List<double>();
        var camObserveTask = Task.Run(async () =>
        {
            try
            {
                DateTimeOffset? previous = null;
                await foreach (var change in _host.Io.ObserveAsync(cam, [CodeReaderProfile.Data.LastCode.Key], observeCancellation.Token))
                {
                    if (previous is { } last)
                    {
                        lock (camPushIntervals)
                        {
                            camPushIntervals.Add((change.ReceivedAt - last).TotalMilliseconds);
                        }
                    }

                    previous = change.ReceivedAt;
                    lock (camPushIntervals)
                    {
                        if (camPushIntervals.Count >= ObserveTarget)
                        {
                            return;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // 采样时限兜底退出：统计已采样部分。
            }
        });

        // ROBOT 侧周期改值（200ms），订阅通知 SourceTimestamp→ReceivedAt 即 DataAge。
        using var mutationCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var mutationTask = Task.Run(async () =>
        {
            var position = 0d;
            while (!mutationCancellation.IsCancellationRequested)
            {
                position += 1d;
                _robotSimulator.SetVariable("Position.X", position);
                try
                {
                    await Task.Delay(200, mutationCancellation.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        });
        var robotObserveTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var change in _host.Io.ObserveAsync(robot, [GantryRobotProfile.Position.X.Key], observeCancellation.Token))
                {
                    if (change.SourceTimestamp is { } source)
                    {
                        lock (robotDataAges)
                        {
                            robotDataAges.Add((change.ReceivedAt - source).TotalMilliseconds);
                            if (robotDataAges.Count >= ObserveTarget)
                            {
                                return;
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // 采样时限兜底退出：统计已采样部分。
            }
        });

        // ---- Read RTT：应用视角快照读（读路径不触发设备 I/O，文档 #30）----
        var readLatencies = new List<double>(ReadSamples);
        var lastCode = CodeReaderProfile.Data.LastCode;
        for (var index = 0; index < ReadSamples; index++)
        {
            var watch = Stopwatch.StartNew();
            var value = await _host.Io.ReadAsync(cam, lastCode);
            watch.Stop();
            Assert.Equal(DeviceQuality.Good, value.Quality);
            readLatencies.Add(watch.Elapsed.TotalMilliseconds);
        }

        // ---- Write RTT（Custom TCP write 帧）----
        var writeLatencies = new List<double>(WriteSamples);
        for (var index = 0; index < WriteSamples; index++)
        {
            var watch = Stopwatch.StartNew();
            var result = await _host.Io.WriteAsync(cam, lastCode, $"BENCH-{index:D4}", context);
            watch.Stop();
            Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
            writeLatencies.Add(watch.Elapsed.TotalMilliseconds);
        }

        // ---- Invoke RTT（Custom TCP Trigger：入队→执行→应答全链路）----
        var invokeLatencies = new List<double>(InvokeSamples);
        for (var index = 0; index < InvokeSamples; index++)
        {
            var watch = Stopwatch.StartNew();
            var result = await _host.Io.InvokeAsync(cam, CodeReaderProfile.Operation.Trigger, string.Empty, context);
            watch.Stop();
            Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
            invokeLatencies.Add(watch.Elapsed.TotalMilliseconds);
        }

        // 等待 Observe 采样完成（不足目标数由 CTS 时限兜底——统计已采样部分），随后停止改值任务。
        await Task.WhenAll(camObserveTask, robotObserveTask).WaitAsync(TimeSpan.FromSeconds(50));
        observeCancellation.Cancel();
        mutationCancellation.Cancel();
        await mutationTask.WaitAsync(TimeSpan.FromSeconds(5));

        // ---- Reconnect Duration：模拟器主动断连 → Runtime 自动恢复 Ready ----
        var reconnectDurations = new List<double>(ReconnectRounds);
        for (var round = 0; round < ReconnectRounds; round++)
        {
            var watch = Stopwatch.StartNew();
            _tcpSimulator.DisconnectAll();
            await _host.WaitForStateAsync(cam, state => state != Domec.DPS.Communication.Runtime.Runtime.DeviceRuntimeState.Ready, TimeSpan.FromSeconds(10));
            var recovered = await _host.WaitForReadyAsync(cam, TimeSpan.FromSeconds(20));
            watch.Stop();
            reconnectDurations.Add(watch.Elapsed.TotalMilliseconds);
            _output.WriteLine($"重连第 {round + 1} 轮：{watch.Elapsed.TotalMilliseconds:0.#}ms（epoch={recovered.ConnectionEpoch}）");
        }

        // ---- QueueDelay（审计视角：入队→完成，含排队与协议执行；近似上界 = DurationMs − Invoke RTT 中位数）----
        var auditDurations = _host.AuditSink.Entries
            .Select(entry => (double)entry.DurationMs)
            .OrderBy(value => value)
            .ToList();

        // ---- 输出（无硬断言，供分析）----
        _output.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"样本：Read={readLatencies.Count} Write={writeLatencies.Count} Invoke={invokeLatencies.Count} Observe(CAM推送)={camPushIntervals.Count} Observe(ROBOT DataAge)={robotDataAges.Count} Audit={auditDurations.Count} Reconnect={reconnectDurations.Count}"));
        _output.WriteLine($"| 指标 | P50 (ms) | P95 (ms) | P99 (ms) | Max (ms) |");
        _output.WriteLine($"| --- | --- | --- | --- | --- |");
        Render(_output, "Read RTT（快照读，无设备 I/O）", readLatencies);
        Render(_output, "Write RTT（Custom TCP）", writeLatencies);
        Render(_output, "Invoke RTT（Custom TCP Trigger 全链路）", invokeLatencies);
        Render(_output, "Observe 推送间隔（Custom TCP CAM，配置 100ms）", SnapshotList(camPushIntervals));
        Render(_output, "Observe DataAge（OPC UA SourceTimestamp→Received）", SnapshotList(robotDataAges));
        Render(_output, "QueueDelay 上界（审计入队→完成）", auditDurations);
        Render(_output, "Reconnect Duration（断连→Ready）", reconnectDurations);

        // ---- sanity（仅防挂死，非性能门槛）----
        Assert.True(Percentile(readLatencies, 0.99) < 10_000, "Read RTT P99 应远小于 10s（疑似挂死）");
        Assert.True(Percentile(writeLatencies, 0.99) < 10_000, "Write RTT P99 应远小于 10s（疑似挂死）");
        Assert.True(Percentile(invokeLatencies, 0.99) < 10_000, "Invoke RTT P99 应远小于 10s（疑似挂死）");
        Assert.True(reconnectDurations.Count == ReconnectRounds && reconnectDurations.Max() < 30_000, "重连应在 30s 内恢复（疑似挂死）");
        Assert.True(auditDurations.Count >= WriteSamples + InvokeSamples, "审计应覆盖全部 Write/Invoke 命令");
    }

    private static List<double> SnapshotList(List<double> values)
    {
        lock (values)
        {
            return [.. values];
        }
    }

    private static void Render(ITestOutputHelper output, string label, List<double> samples)
    {
        if (samples.Count == 0)
        {
            output.WriteLine($"| {label} | 无样本 | - | - | - |");
            return;
        }

        var ordered = samples.Order().ToList();
        output.WriteLine(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"| {label} | {Percentile(ordered, 0.50):0.##} | {Percentile(ordered, 0.95):0.##} | {Percentile(ordered, 0.99):0.##} | {ordered[^1]:0.##} |"));
    }

    /// <summary>分位数（nearest-rank；samples 须已排序或任意顺序——内部排序）。</summary>
    private static double Percentile(List<double> samples, double percentile)
    {
        var ordered = samples.Order().ToList();
        var rank = (int)Math.Ceiling(percentile * ordered.Count);
        return ordered[Math.Clamp(rank, 1, ordered.Count) - 1];
    }
}
