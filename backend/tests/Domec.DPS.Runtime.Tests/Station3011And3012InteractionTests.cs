using System.Text.Json;
using System.Threading.Channels;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Devices.InteractionLogs;
using Domec.DPS.Runtime.Devices.StationHandlers;
using Domec.DPS.Runtime.Inspection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Tests;

public sealed class Station3011And3012InteractionTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(false, "BOX-FLOW")]
    [InlineData(true, "BOX-CHANGED")]
    public async Task Conveyor_pick_retries_while_request_remains_high_with_current_barcode(bool lower, string liveBarcode)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pick = lower ? ConveyorProfile.Station3032.PickRequest : ConveyorProfile.Station3028.PickRequest;
        var ready = lower ? ConveyorProfile.Station3032.DataReady : ConveyorProfile.Station3028.DataReady;
        var barcode = lower ? ConveyorProfile.Station3032.Barcode : ConveyorProfile.Station3028.Barcode;
        var station = lower ? "3032" : "3028";
        var conveyor = new DeviceId("CONVEYOR-01");
        var repository = new RejectingInspectionRepository();
        var widthKey = $"Station{station}.BoxWidth";
        var widthReads = 0;
        var io = new RecordingDeviceIo
        {
            BeforeReadAsync = (point, _) =>
            {
                if (point.Key == widthKey)
                {
                    widthReads++;
                }
                return Task.CompletedTask;
            },
            ReadQuality = point => lower && point.Key == widthKey && widthReads == 1 ? DeviceQuality.Bad : DeviceQuality.Good,
        };
        io.StringReads[barcode.Key.Key] = "BOX-FLOW";
        io.HighReads.Add(pick.Key);
        io.HighReads.Add(ready.Key);
        io.ConfiguredReads[$"Station{station}.GrossWeight"] = 12f;
        io.ConfiguredReads[$"Station{station}.NetWeight"] = 11f;
        io.ConfiguredReads[$"Station{station}.BoxLength"] = 600f;
        io.ConfiguredReads[widthKey] = 400f;
        io.ConfiguredReads[$"Station{station}.BoxHeight"] = 300f;
        if (lower)
        {
            io.ConfiguredReads[ConveyorProfile.Station3032.QualityFlag.Key.Key] = (short)1;
        }
        var now = DateTimeOffset.UtcNow;
        var request = new DeviceChange(conveyor, pick.Key, true, DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1);
        io.QueuedChanges.Add(request);
        io.QueuedChanges.Add(request with { Point = ready.Key });

        InspectionSignalIntent? originalRequest = null;
        var retried = new TaskCompletionSource<InspectionSignalIntent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new RecordingProductionCoordinator
        {
            BeforeSubmitAsync = (submission, _) =>
            {
                var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(submission.PayloadJson, JsonOptions)!;
                if (intent.Kind == InspectionSignalKinds.PickArrivalData)
                {
                    Assert.NotNull(originalRequest);
                    Assert.Equal(originalRequest.CycleId, intent.CycleId);
                    Assert.Equal(lower ? 2 : 1, widthReads);
                    Assert.Equal(lower ? (short?)1 : null, intent.ArrivalQualityFlag);
                    repository.Arrival = ConveyorArrivalCycle.RecordDataReady(Guid.NewGuid(), conveyor.Value, intent.ConveyorPoint!,
                        station, lower ? PalletRoute.Lower : PalletRoute.Upper, intent.CycleId!.Value,
                        intent.Barcode, intent.GrossWeightKg, intent.NetWeightKg,
                        intent.BoxLengthMm, intent.BoxWidthMm, intent.BoxHeightMm, intent.ArrivalQualityFlag, now);
                    io.StringReads[barcode.Key.Key] = liveBarcode;
                }
                if (intent.Kind == InspectionSignalKinds.PickRequest)
                {
                    if (intent.RetryAttempt is null)
                    {
                        originalRequest = intent;
                    }
                    else
                    {
                        retried.TrySetResult(intent);
                    }
                }
                return ValueTask.CompletedTask;
            },
        };
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator, Options.Create(new InspectionRuntimeOptions()),
            Options.Create(new InspectionHardwareOptions()), NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(timeout.Token);
        try
        {
            var retry = await retried.Task.WaitAsync(timeout.Token);
            Assert.NotNull(originalRequest);
            Assert.Equal(originalRequest.CycleId, retry.CycleId);
            Assert.Equal(pick.Key.Key, retry.ConveyorPoint);
            Assert.Equal(liveBarcode, retry.Barcode);
            Assert.Equal("BOX-FLOW", repository.Arrival!.Barcode);
            Assert.NotNull(retry.ObservedAt);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// 机械手由忙转闲后，PLC 不会重新产生边沿；订阅侧必须继续按工位重试。
    /// 重试信号携带递增重试序号、沿用同一到位周期，并使用循环中重新读取的新鲜箱号。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Conveyor_pick_retry_resumes_after_robot_becomes_idle_without_new_edge(bool lower)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var pick = lower ? ConveyorProfile.Station3032.PickRequest : ConveyorProfile.Station3028.PickRequest;
        var ready = lower ? ConveyorProfile.Station3032.DataReady : ConveyorProfile.Station3028.DataReady;
        var barcode = lower ? ConveyorProfile.Station3032.Barcode : ConveyorProfile.Station3028.Barcode;
        var station = lower ? "3032" : "3028";
        var conveyor = new DeviceId("CONVEYOR-01");
        // 前两次占用判断返回忙，模拟机械手正在完成上一箱；随后转为空闲。
        var repository = new RejectingInspectionRepository { BusyChecks = 2 };
        var io = new RecordingDeviceIo();
        io.StringReads[barcode.Key.Key] = "BOX-BUSY-IDLE";
        io.HighReads.Add(pick.Key);
        io.HighReads.Add(ready.Key);
        io.ConfiguredReads[$"Station{station}.GrossWeight"] = 12f;
        io.ConfiguredReads[$"Station{station}.NetWeight"] = 11f;
        io.ConfiguredReads[$"Station{station}.BoxLength"] = 600f;
        io.ConfiguredReads[$"Station{station}.BoxWidth"] = 400f;
        io.ConfiguredReads[$"Station{station}.BoxHeight"] = 300f;
        if (lower)
        {
            io.ConfiguredReads[ConveyorProfile.Station3032.QualityFlag.Key.Key] = (short)1;
        }
        var now = DateTimeOffset.UtcNow;
        var request = new DeviceChange(conveyor, pick.Key, true, DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1);
        io.QueuedChanges.Add(request);
        io.QueuedChanges.Add(request with { Point = ready.Key });

        InspectionSignalIntent? originalRequest = null;
        var retried = new TaskCompletionSource<InspectionSignalIntent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new RecordingProductionCoordinator
        {
            BeforeSubmitAsync = (submission, _) =>
            {
                var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(submission.PayloadJson, JsonOptions)!;
                if (intent.Kind == InspectionSignalKinds.PickArrivalData)
                {
                    repository.Arrival = ConveyorArrivalCycle.RecordDataReady(Guid.NewGuid(), conveyor.Value,
                        intent.ConveyorPoint!, station, lower ? PalletRoute.Lower : PalletRoute.Upper,
                        intent.CycleId!.Value, intent.Barcode, intent.GrossWeightKg, intent.NetWeightKg,
                        intent.BoxLengthMm, intent.BoxWidthMm, intent.BoxHeightMm, intent.ArrivalQualityFlag, now);
                }
                if (intent.Kind == InspectionSignalKinds.PickRequest)
                {
                    if (intent.RetryAttempt is null)
                    {
                        originalRequest = intent;
                    }
                    else
                    {
                        retried.TrySetResult(intent);
                    }
                }
                return ValueTask.CompletedTask;
            },
        };
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions()),
            Options.Create(new InspectionHardwareOptions()), NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(timeout.Token);
        try
        {
            var retry = await retried.Task.WaitAsync(timeout.Token);
            Assert.NotNull(originalRequest);
            Assert.Equal(originalRequest.CycleId, retry.CycleId);
            Assert.Equal(originalRequest.Barcode, retry.Barcode);
            Assert.Equal(pick.Key.Key, retry.ConveyorPoint);
            Assert.True(retry.RetryAttempt is > 0);
            // 重试发生在机械手由忙转闲之后，且循环中未依赖任何新边沿。
            Assert.True(repository.BusyChecks < 0, "机械手仍处于忙状态时不应派发重试。");
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// P1-02：周期重试不得饿死已就绪的输送线订阅事件。
    /// 定时器到期后到达的边沿必须优先于 tick 处理，否则慢设备读取会让 3011/3012/3022 事件持续排队。
    /// </summary>
    [Fact]
    public async Task Pick_retry_ticks_do_not_starve_ready_subscription_events()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var conveyor = new DeviceId("CONVEYOR-01");
        var source = new ControllableDeviceChangeSource();
        var now = DateTimeOffset.UtcNow;
        var high = new DeviceChange(
            conveyor, ConveyorProfile.Station3011.ScanRequest.Key, true,
            DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1);
        var low = high with { Value = false, ReceivedAt = now.AddMilliseconds(1) };

        await using var enumerator = InspectionOrchestrationWorker
            .ObserveWithPickRetryTicksAsync(source, TimeSpan.FromMilliseconds(80), timeout.Token)
            .GetAsyncEnumerator(timeout.Token);

        source.Push(high);
        Assert.True(await enumerator.MoveNextAsync());
        var first = enumerator.Current;
        Assert.NotNull(first);

        // 定时器已到期后再到达的边沿必须优先处理。
        await Task.Delay(150, timeout.Token);
        source.Push(low);
        Assert.True(await enumerator.MoveNextAsync());
        var second = enumerator.Current;
        Assert.NotNull(second);
        Assert.Equal(low.Point, second!.Point);
        Assert.False((bool)second.Value!);
        source.Push(high);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Null(enumerator.Current);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(high.Point, enumerator.Current!.Point);
    }

    /// <summary>可手动推入事件的设备变更源：用于验证订阅边沿与周期 tick 的调度优先级。</summary>
    private sealed class ControllableDeviceChangeSource : IAsyncEnumerable<DeviceChange>
    {
        private readonly Channel<DeviceChange> _channel = Channel.CreateUnbounded<DeviceChange>();

        public void Push(DeviceChange change) => _channel.Writer.TryWrite(change);

        public IAsyncEnumerator<DeviceChange> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            _channel.Reader.ReadAllAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
    }

    /// <summary>
    /// P1：重启后数据已保存但 DataAck 因旧计划被隔离未落设备；PLC 持续保持 DataReady 高电平
    /// 不会产生新边沿，订阅侧必须按已保存的到位周期重新生成接收确认。
    /// </summary>
    [Fact]
    public async Task Restart_with_saved_arrival_data_reissues_data_ack_for_sustained_high_ready()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var conveyor = new DeviceId("CONVEYOR-01");
        var cycleId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, cycleId, "BOX-ACK-RECOVERY", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var io = new RecordingDeviceIo();
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        // 补写前必须核对当前到位箱号：现场条码与本周期记录一致才允许确认。
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-ACK-RECOVERY";
        var checkpoint = new WritebackCheckpoint
        {
            Completed = true,
            Restored =
            [
                new ConveyorCheckpoint(ConveyorProfile.Station3028.DataReady.Key.Key, true, cycleId),
            ],
        };
        InspectionSignalIntent? ack = null;
        var submitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new RecordingProductionCoordinator
        {
            BeforeSubmitAsync = (submission, _) =>
            {
                var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(submission.PayloadJson, JsonOptions)!;
                if (intent.Kind == InspectionSignalKinds.PickArrivalAck)
                {
                    ack = intent;
                    submitted.TrySetResult();
                }
                return ValueTask.CompletedTask;
            },
        };
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository)
            .AddSingleton<IConveyorCheckpointReader>(checkpoint).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions()), Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(timeout.Token);
        try
        {
            await submitted.Task.WaitAsync(timeout.Token);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.NotNull(ack);
        Assert.Equal(cycleId, ack!.CycleId);
        Assert.Equal(ConveyorProfile.Station3028.DataReady.Key.Key, ack.ConveyorPoint);
        Assert.NotNull(ack.RetryAttempt);
        Assert.NotNull(ack.ObservedAt);
    }

    /// <summary>
    /// P1：DataReady 已撤销但 DataAck 仍残留（旧复位指令被重启隔离）时，重启对账必须重新生成复位写入。
    /// </summary>
    [Fact]
    public async Task Restart_with_stale_data_ack_reissues_handshake_reset()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var cycleId = Guid.NewGuid();
        var repository = new RejectingInspectionRepository();
        var io = new RecordingDeviceIo();
        io.HighReads.Add(ConveyorProfile.Station3028.DataAck.Key);
        var checkpoint = new WritebackCheckpoint
        {
            Completed = true,
            Restored =
            [
                new ConveyorCheckpoint(ConveyorProfile.Station3028.DataReady.Key.Key, false, cycleId),
            ],
        };
        InspectionSignalIntent? reset = null;
        var submitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new RecordingProductionCoordinator
        {
            BeforeSubmitAsync = (submission, _) =>
            {
                var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(submission.PayloadJson, JsonOptions)!;
                if (intent.Kind == InspectionSignalKinds.ConveyorReset)
                {
                    reset = intent;
                    submitted.TrySetResult();
                }
                return ValueTask.CompletedTask;
            },
        };
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository)
            .AddSingleton<IConveyorCheckpointReader>(checkpoint).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions()), Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(timeout.Token);
        try
        {
            await submitted.Task.WaitAsync(timeout.Token);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.NotNull(reset);
        Assert.Equal("DataReady", reset!.Code);
        Assert.Equal(cycleId, reset.CycleId);
        Assert.Equal(ConveyorProfile.Station3028.DataReady.Key.Key, reset.ConveyorPoint);
        Assert.NotNull(reset.RetryAttempt);
    }

    /// <summary>
    /// P2：设备台账把 DataAck 声明为只写，现场 OPC UA 服务器可能拒绝对它读取
    /// （BadUserAccessDenied）。此时重启对账不得因读取异常而放弃补写：
    /// 已保存数据 + DataReady 仍高就必须照常生成接收确认。
    /// </summary>
    [Fact]
    public async Task Restart_with_unreadable_write_only_ack_still_reissues_data_ack()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var conveyor = new DeviceId("CONVEYOR-01");
        var cycleId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, cycleId, "BOX-ACK-DENIED", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var ackKey = ConveyorProfile.Station3028.DataAck.Key;
        var io = new RecordingDeviceIo
        {
            // 真机拒绝读取只写握手标志：模拟 BadUserAccessDenied。
            BeforeReadAsync = (point, _) => point == ackKey
                ? throw new DeviceIoException(DeviceIoFaultKind.BadQuality, "BadUserAccessDenied")
                : Task.CompletedTask,
        };
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        // 补写前必须核对当前到位箱号：现场条码与本周期记录一致才允许确认。
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-ACK-DENIED";
        var checkpoint = new WritebackCheckpoint
        {
            Completed = true,
            Restored =
            [
                new ConveyorCheckpoint(ConveyorProfile.Station3028.DataReady.Key.Key, true, cycleId),
            ],
        };
        InspectionSignalIntent? ack = null;
        var submitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new RecordingProductionCoordinator
        {
            BeforeSubmitAsync = (submission, _) =>
            {
                var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(submission.PayloadJson, JsonOptions)!;
                if (intent.Kind == InspectionSignalKinds.PickArrivalAck)
                {
                    ack = intent;
                    submitted.TrySetResult();
                }
                return ValueTask.CompletedTask;
            },
        };
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository)
            .AddSingleton<IConveyorCheckpointReader>(checkpoint).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions()), Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(timeout.Token);
        try
        {
            await submitted.Task.WaitAsync(timeout.Token);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.NotNull(ack);
        Assert.Equal(cycleId, ack!.CycleId);
    }

    /// <summary>
    /// P0：数据已保存、取料请求尚未升起，且 PickDone 只写不可读（电平未知）。
    /// 此时绝不能生成 PickRequest 复位指令——该指令会关闭仍在等待取料的周期，
    /// 随后 PLC 正式发出的取料请求将查到一个已关闭的周期，纸箱永久卡在抓取位。
    /// </summary>
    [Fact]
    public async Task HandshakeReconcile_WithoutPickRequest_DoesNotResetOrCloseCycle()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var conveyor = new DeviceId("CONVEYOR-01");
        var cycleId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, cycleId, "BOX-AWAITING-PICK", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var doneKey = ConveyorProfile.Station3028.PickDone.Key;
        var io = new RecordingDeviceIo
        {
            BeforeReadAsync = (point, _) => point == doneKey
                ? throw new DeviceIoException(DeviceIoFaultKind.BadQuality, "BadUserAccessDenied")
                : Task.CompletedTask,
        };
        // 数据请求保持高，取料请求始终为低（尚未到来）。
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-AWAITING-PICK";
        var checkpoint = new WritebackCheckpoint
        {
            Completed = true,
            Restored =
            [
                new ConveyorCheckpoint(ConveyorProfile.Station3028.DataReady.Key.Key, true, cycleId),
            ],
        };
        var coordinator = new RecordingProductionCoordinator();
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository)
            .AddSingleton<IConveyorCheckpointReader>(checkpoint).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions()), Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(timeout.Token);
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), timeout.Token);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        var intents = coordinator.Submitted
            .Select(item => JsonSerializer.Deserialize<InspectionSignalIntent>(item.PayloadJson, JsonOptions)!)
            .ToArray();
        // 关键断言：不得出现 PickRequest 范围的复位（它会结案周期）。
        Assert.DoesNotContain(intents,
            intent => intent.Kind == InspectionSignalKinds.ConveyorReset && intent.Code == "PickRequest");
        // 数据确认补写本身仍应发生（数据已保存且条码一致）。
        Assert.Contains(intents, intent => intent.Kind == InspectionSignalKinds.PickArrivalAck);
    }

    /// <summary>
    /// P1：重启后 DataReady 持续为高，但现场已是另一箱（条码变化）。
    /// 按历史周期补写确认会让 PLC 误认为新箱数据已被接收，必须拒绝补写。
    /// </summary>
    [Fact]
    public async Task Restart_with_changed_barcode_does_not_reissue_data_ack()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var conveyor = new DeviceId("CONVEYOR-01");
        var cycleId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, cycleId, "BOX-A-ORIGINAL", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var io = new RecordingDeviceIo();
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        // 现场已是 B 箱：与已保存的 A 箱不一致。
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-B-NEW";
        var checkpoint = new WritebackCheckpoint
        {
            Completed = true,
            Restored =
            [
                new ConveyorCheckpoint(ConveyorProfile.Station3028.DataReady.Key.Key, true, cycleId),
            ],
        };
        var coordinator = new RecordingProductionCoordinator();
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository)
            .AddSingleton<IConveyorCheckpointReader>(checkpoint).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions()), Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(timeout.Token);
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), timeout.Token);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        var intents = coordinator.Submitted
            .Select(item => JsonSerializer.Deserialize<InspectionSignalIntent>(item.PayloadJson, JsonOptions)!)
            .ToArray();
        Assert.DoesNotContain(intents, intent => intent.Kind == InspectionSignalKinds.PickArrivalAck);
    }

    /// <summary>
    /// P1：DataAck 处理器在写入前必须复核当前条码与数据请求电平。
    /// 现场条码已变更时写入确认会让 PLC 误认为新箱数据已被接收。
    /// </summary>
    [Fact]
    public async Task ArrivalDataAckHandler_RejectsWhenLiveBarcodeDiffersFromPayload()
    {
        var io = new RecordingDeviceIo();
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-B-NEW";
        var handler = new StationArrivalDataAckHandler();

        var result = await handler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            CreateDispatch("Conveyor.V1:Operation.StationArrivalDataAck",
                JsonSerializer.Serialize(new { barcode = "BOX-A-ORIGINAL", area = "Upper", cycleId = Guid.NewGuid() })),
            new DeviceIoContext(Guid.NewGuid(), "corr-ack-identity", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("ArrivalDataOwnershipLost", result.ProtocolCode);
        Assert.DoesNotContain(io.Writes, write => write.Key == ConveyorProfile.Station3028.DataAck.Key.Key);
    }

    /// <summary>条码一致且数据请求仍为高时，确认写入必须正常放行。</summary>
    [Fact]
    public async Task ArrivalDataAckHandler_WritesWhenOwnershipProven()
    {
        var io = new RecordingDeviceIo();
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-A-ORIGINAL";
        var handler = new StationArrivalDataAckHandler();

        var result = await handler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            CreateDispatch("Conveyor.V1:Operation.StationArrivalDataAck",
                JsonSerializer.Serialize(new { barcode = "BOX-A-ORIGINAL", area = "Upper", cycleId = Guid.NewGuid() })),
            new DeviceIoContext(Guid.NewGuid(), "corr-ack-ok", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.Contains(io.Writes,
            write => write.Key == ConveyorProfile.Station3028.DataAck.Key.Key && write.Value is true);
    }

    /// <summary>数据请求已撤销时，即使条码相同也不能补写确认——那会落到下一箱。</summary>
    [Fact]
    public async Task ArrivalDataAckHandler_RejectsWhenDataReadyAlreadyLow()
    {
        var io = new RecordingDeviceIo();
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-A-ORIGINAL";
        var handler = new StationArrivalDataAckHandler();

        var result = await handler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            CreateDispatch("Conveyor.V1:Operation.StationArrivalDataAck",
                JsonSerializer.Serialize(new { barcode = "BOX-A-ORIGINAL", area = "Upper", cycleId = Guid.NewGuid() })),
            new DeviceIoContext(Guid.NewGuid(), "corr-ack-low", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.DoesNotContain(io.Writes, write => write.Key == ConveyorProfile.Station3028.DataAck.Key.Key);
    }

    /// <summary>
    /// P1：条码质量不良或暂时读不到只是「读取不可用」，不得把仍在等待取料的有效周期误标为身份冲突。
    /// </summary>
    [Fact]
    public async Task ArrivalDataAckHandler_UnreadableBarcode_DoesNotBlockAwaitingCycle()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-A-ORIGINAL", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var io = new RecordingDeviceIo
        {
            ReadQuality = key => key == ConveyorProfile.Station3028.Barcode.Key
                ? DeviceQuality.Bad
                : DeviceQuality.Good,
        };
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        var handler = new StationArrivalDataAckHandler(inspection: repository);

        var result = await handler.HandleAsync(
            conveyor,
            CreateDispatch("Conveyor.V1:Operation.StationArrivalDataAck",
                JsonSerializer.Serialize(new
                {
                    barcode = "BOX-A-ORIGINAL",
                    area = "Upper",
                    cycleId = cycle.CycleId,
                    conveyorPoint = cycle.StationPoint,
                })),
            new DeviceIoContext(Guid.NewGuid(), "corr-ack-quality", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("ArrivalDataOwnershipLost", result.ProtocolCode);
        Assert.DoesNotContain(io.Writes, write => write.Key == ConveyorProfile.Station3028.DataAck.Key.Key);
        Assert.Equal(ArrivalCycleStatus.AwaitingPick, cycle.Status);
        Assert.Null(cycle.BlockedReason);
    }

    /// <summary>
    /// P1：DataReady 已撤销时，即使现场条码已经换成下一箱，也只是本轮确认过期，不得阻断或改写原周期。
    /// </summary>
    [Fact]
    public async Task ArrivalDataAckHandler_RevokedDataReady_DoesNotBlockCycleEvenWhenBarcodeChanged()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-A-ORIGINAL", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var io = new RecordingDeviceIo();
        // DataReady 保持低电平，现场条码已是下一箱。
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-B-NEW";
        var handler = new StationArrivalDataAckHandler(inspection: repository);

        var result = await handler.HandleAsync(
            conveyor,
            CreateDispatch("Conveyor.V1:Operation.StationArrivalDataAck",
                JsonSerializer.Serialize(new
                {
                    barcode = "BOX-A-ORIGINAL",
                    area = "Upper",
                    cycleId = cycle.CycleId,
                    conveyorPoint = cycle.StationPoint,
                })),
            new DeviceIoContext(Guid.NewGuid(), "corr-ack-revoked", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("ArrivalDataOwnershipLost", result.ProtocolCode);
        Assert.DoesNotContain(io.Writes, write => write.Key == ConveyorProfile.Station3028.DataAck.Key.Key);
        Assert.Equal(ArrivalCycleStatus.AwaitingPick, cycle.Status);
        Assert.Null(cycle.BlockedReason);
    }

    /// <summary>只有 DataReady 仍为高且条码新鲜可读并明确不同的真实冲突才阻断有效周期。</summary>
    [Fact]
    public async Task ArrivalDataAckHandler_ExplicitIdentityConflict_BlocksAwaitingCycle()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-A-ORIGINAL", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var io = new RecordingDeviceIo();
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-B-NEW";
        var handler = new StationArrivalDataAckHandler(inspection: repository);

        var result = await handler.HandleAsync(
            conveyor,
            CreateDispatch("Conveyor.V1:Operation.StationArrivalDataAck",
                JsonSerializer.Serialize(new
                {
                    barcode = "BOX-A-ORIGINAL",
                    area = "Upper",
                    cycleId = cycle.CycleId,
                    conveyorPoint = cycle.StationPoint,
                })),
            new DeviceIoContext(Guid.NewGuid(), "corr-ack-conflict", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("ArrivalDataOwnershipLost", result.ProtocolCode);
        Assert.DoesNotContain(io.Writes, write => write.Key == ConveyorProfile.Station3028.DataAck.Key.Key);
        Assert.Equal(ArrivalCycleStatus.Blocked, cycle.Status);
        Assert.Equal("PickArrivalIdentityConflict", cycle.BlockedReason);
        Assert.Contains("重新采集当前到位数据", cycle.BlockDetail);
    }

    /// <summary>迟到确认命中已结案周期时不得写入确认，也不得改变终态。</summary>
    [Theory]
    [InlineData(ArrivalCycleStatus.Closed)]
    [InlineData(ArrivalCycleStatus.Planning)]
    [InlineData(ArrivalCycleStatus.PickDispatched)]
    public async Task ArrivalDataAckHandler_LateAckOnAdvancedCycle_KeepsStatus(ArrivalCycleStatus status)
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.Rehydrate(
            Guid.NewGuid(), conveyor.Value, "Station3028.Arrival", "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-A-ORIGINAL", 12m, 11m, 600m, 400m, 300m, null,
            status, null, null, 1, now, null, now, null, null, now, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var io = new RecordingDeviceIo();
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-A-ORIGINAL";
        var handler = new StationArrivalDataAckHandler(inspection: repository);

        var result = await handler.HandleAsync(
            conveyor,
            CreateDispatch("Conveyor.V1:Operation.StationArrivalDataAck",
                JsonSerializer.Serialize(new
                {
                    barcode = "BOX-A-ORIGINAL",
                    area = "Upper",
                    cycleId = cycle.CycleId,
                    conveyorPoint = cycle.StationPoint,
                })),
            new DeviceIoContext(Guid.NewGuid(), "corr-ack-closed", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("ArrivalDataOwnershipLost", result.ProtocolCode);
        Assert.DoesNotContain(io.Writes, write => write.Key == ConveyorProfile.Station3028.DataAck.Key.Key);
        Assert.Equal(status, cycle.Status);
        Assert.Null(cycle.BlockedReason);
    }

    /// <summary>
    /// P1：延迟执行的旧复位计划在写入前发现工位已有新的活动周期，必须停止派发，
    /// 不得在当前周期的握手阶段清除 DataAck / PickDone 输出。
    /// </summary>
    [Fact]
    public async Task ArrivalHandshakeResetHandler_RejectsStalePlanWhenNewOpenCycleExists()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var closedCycle = ClosedPickDoneCycle(conveyor, "BOX-OLD", now);
        var openCycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-NEXT", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository();
        repository.Arrivals[(closedCycle.StationPoint, closedCycle.CycleId)] = closedCycle;
        repository.Arrivals[(openCycle.StationPoint, openCycle.CycleId)] = openCycle;
        var io = new RecordingDeviceIo();
        var handler = new StationArrivalHandshakeResetHandler(inspection: repository);

        var result = await handler.HandleAsync(
            conveyor,
            CreateDispatch("Conveyor.V1:Operation.StationArrivalHandshakeReset",
                JsonSerializer.Serialize(new
                {
                    barcode = closedCycle.Barcode,
                    area = "Upper",
                    scope = "PickRequest",
                    cycleId = closedCycle.CycleId,
                    conveyorPoint = ConveyorProfile.Station3028.PickRequest.Key.Key,
                    pickDoneAt = closedCycle.PickDoneAt?.ToString("O"),
                    resetOrigin = "Recovery",
                })),
            new DeviceIoContext(Guid.NewGuid(), "corr-reset-stale-cycle", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("StaleArrivalHandshakeReset", result.ProtocolCode);
        Assert.Empty(io.Writes);
    }

    /// <summary>旧复位计划延迟到下一轮取料请求已升高时执行，不得清除新一轮的取料完成标志。</summary>
    [Fact]
    public async Task ArrivalHandshakeResetHandler_RejectsResetWhenPickRequestIsHighAgain()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var closedCycle = ClosedPickDoneCycle(conveyor, "BOX-OLD", now);
        var repository = new RejectingInspectionRepository { Arrival = closedCycle };
        var io = new RecordingDeviceIo();
        io.HighReads.Add(ConveyorProfile.Station3028.PickRequest.Key);
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-OLD";
        var handler = new StationArrivalHandshakeResetHandler(inspection: repository);

        var result = await handler.HandleAsync(
            conveyor,
            CreateDispatch("Conveyor.V1:Operation.StationArrivalHandshakeReset",
                JsonSerializer.Serialize(new
                {
                    barcode = closedCycle.Barcode,
                    area = "Upper",
                    scope = "PickRequest",
                    cycleId = closedCycle.CycleId,
                    conveyorPoint = ConveyorProfile.Station3028.PickRequest.Key.Key,
                    pickDoneAt = closedCycle.PickDoneAt?.ToString("O"),
                    resetOrigin = "Recovery",
                })),
            new DeviceIoContext(Guid.NewGuid(), "corr-reset-request-high", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("StaleArrivalHandshakeReset", result.ProtocolCode);
        Assert.Empty(io.Writes);
    }

    /// <summary>
    /// 请求电平已确认撤销时，即使读码器已扫到下一箱，清理旧周期残留输出仍是正常收尾：
    /// 条码不同本身不构成拒绝依据，否则旧 DataAck/PickDone 将永久保留。
    /// </summary>
    [Fact]
    public async Task ArrivalHandshakeResetHandler_ResetsOldOutputWhenRequestIsLowEvenIfBarcodeChanged()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var closedCycle = ClosedPickDoneCycle(conveyor, "BOX-OLD", now);
        var repository = new RejectingInspectionRepository { Arrival = closedCycle };
        var io = new RecordingDeviceIo();
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-NEXT";
        var handler = new StationArrivalHandshakeResetHandler(inspection: repository);

        var result = await handler.HandleAsync(
            conveyor,
            CreateDispatch("Conveyor.V1:Operation.StationArrivalHandshakeReset",
                JsonSerializer.Serialize(new
                {
                    barcode = closedCycle.Barcode,
                    area = "Upper",
                    scope = "PickRequest",
                    cycleId = closedCycle.CycleId,
                    conveyorPoint = ConveyorProfile.Station3028.PickRequest.Key.Key,
                    pickDoneAt = closedCycle.PickDoneAt?.ToString("O"),
                    resetOrigin = "Recovery",
                })),
            new DeviceIoContext(Guid.NewGuid(), "corr-reset-barcode", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        var write = Assert.Single(io.Writes);
        Assert.Equal(ConveyorProfile.Station3028.PickDone.Key.Key, write.Key);
        Assert.Equal(false, write.Value);
    }

    /// <summary>
    /// 缺少周期号的历史下降沿复位没有周期归属可比对：请求电平新鲜为低时保留幂等复位；
    /// 请求电平不可读时无法证明新一轮尚未开始，必须 fail-closed 停止派发。
    /// </summary>
    [Fact]
    public async Task ArrivalHandshakeResetHandler_MissingCycleIdKeepsIdempotentResetWithLevelGuard()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var repository = new RejectingInspectionRepository();
        var io = new RecordingDeviceIo();
        var handler = new StationArrivalHandshakeResetHandler(inspection: repository);
        var dispatch = CreateDispatch("Conveyor.V1:Operation.StationArrivalHandshakeReset",
            JsonSerializer.Serialize(new
            {
                area = "Upper",
                scope = "PickRequest",
                conveyorPoint = ConveyorProfile.Station3028.PickRequest.Key.Key,
            }));

        var allowed = await handler.HandleAsync(
            conveyor, dispatch, new DeviceIoContext(Guid.NewGuid(), "corr-reset-legacy-ok", "test"),
            new DispatchEvidence(), io, CancellationToken.None);
        Assert.Equal(SideEffectOutcome.Succeeded, allowed.Outcome);
        Assert.Contains(io.Writes, write =>
            write.Key == ConveyorProfile.Station3028.PickDone.Key.Key && Equals(write.Value, false));

        // 请求电平读取不可信：无法证明旧复位仍属于原握手，必须停止派发。
        var unreadable = new RecordingDeviceIo
        {
            ReadQuality = key => key == ConveyorProfile.Station3028.PickRequest.Key
                ? DeviceQuality.Bad
                : DeviceQuality.Good,
        };
        var rejected = await handler.HandleAsync(
            conveyor, dispatch, new DeviceIoContext(Guid.NewGuid(), "corr-reset-legacy-unreadable", "test"),
            new DispatchEvidence(), unreadable, CancellationToken.None);
        Assert.Equal(SideEffectOutcome.NotDispatched, rejected.Outcome);
        Assert.Equal("StaleArrivalHandshakeReset", rejected.ProtocolCode);
        Assert.Empty(unreadable.Writes);
    }

    /// <summary>仍能证明属于原握手（无新周期、请求已撤销、条码一致）时，正常复位必须放行。</summary>
    [Fact]
    public async Task ArrivalHandshakeResetHandler_StillResetsWhenOwnershipProven()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var closedCycle = ClosedPickDoneCycle(conveyor, "BOX-OLD", now);
        var repository = new RejectingInspectionRepository { Arrival = closedCycle };
        var io = new RecordingDeviceIo();
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-OLD";
        var handler = new StationArrivalHandshakeResetHandler(inspection: repository);

        var result = await handler.HandleAsync(
            conveyor,
            CreateDispatch("Conveyor.V1:Operation.StationArrivalHandshakeReset",
                JsonSerializer.Serialize(new
                {
                    barcode = closedCycle.Barcode,
                    area = "Upper",
                    scope = "PickRequest",
                    cycleId = closedCycle.CycleId,
                    conveyorPoint = ConveyorProfile.Station3028.PickRequest.Key.Key,
                    pickDoneAt = closedCycle.PickDoneAt?.ToString("O"),
                    resetOrigin = "Recovery",
                })),
            new DeviceIoContext(Guid.NewGuid(), "corr-reset-ok", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        var write = Assert.Single(io.Writes);
        Assert.Equal(ConveyorProfile.Station3028.PickDone.Key.Key, write.Key);
        Assert.Equal(false, write.Value);
    }

    /// <summary>
    /// P1：已结案周期的复位补偿必须按「本次取料完成之后的最近复位结果」决定：
    /// 成功/派发中不补偿；未派发或明确失败在归属可证时补偿；结果未知仅在现场仍能证明是原箱时补偿；
    /// 旧复位从未成功时，早期成功记录不会掩盖最终状态。
    /// </summary>
    [Theory]
    [InlineData(ArrivalHandshakeResetState.NotDispatched, "BOX-OLD", true)]
    [InlineData(ArrivalHandshakeResetState.Failed, "BOX-OLD", true)]
    [InlineData(ArrivalHandshakeResetState.NotDispatched, null, true)]
    [InlineData(ArrivalHandshakeResetState.Unknown, "BOX-OLD", true)]
    [InlineData(ArrivalHandshakeResetState.Unknown, null, false)]
    [InlineData(ArrivalHandshakeResetState.Unknown, "BOX-OTHER", false)]
    [InlineData(ArrivalHandshakeResetState.Succeeded, "BOX-OLD", false)]
    [InlineData(ArrivalHandshakeResetState.InFlight, "BOX-OLD", false)]
    public async Task ClosedCycleResetCompensation_UsesLatestResetStateAndStrictOwnership(
        ArrivalHandshakeResetState resetState,
        string? liveBarcode,
        bool expectReset)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycle = ClosedPickDoneCycle(conveyor, "BOX-OLD", now);
        var repository = new RejectingInspectionRepository { Arrival = cycle, ResetState = resetState };
        var io = new RecordingDeviceIo
        {
            // PickDone 在设备台账中为只写点位：模拟 OPC UA 拒绝读取，电平按「未知」处理。
            BeforeReadAsync = (point, _) => point == ConveyorProfile.Station3028.PickDone.Key
                ? throw new DeviceIoException(DeviceIoFaultKind.BadQuality, "BadUserAccessDenied")
                : Task.CompletedTask,
        };
        if (liveBarcode is not null)
        {
            io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = liveBarcode;
        }
        var checkpoint = new WritebackCheckpoint
        {
            Completed = true,
            Restored =
            [
                new ConveyorCheckpoint(ConveyorProfile.Station3028.PickRequest.Key.Key, false, cycle.CycleId),
            ],
        };
        InspectionSignalIntent? reset = null;
        var submitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new RecordingProductionCoordinator
        {
            BeforeSubmitAsync = (submission, _) =>
            {
                var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(submission.PayloadJson, JsonOptions)!;
                if (intent.Kind == InspectionSignalKinds.ConveyorReset && intent.Code == "PickRequest")
                {
                    reset = intent;
                    submitted.TrySetResult();
                }
                return ValueTask.CompletedTask;
            },
        };
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository)
            .AddSingleton<IConveyorCheckpointReader>(checkpoint).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions
            {
                HandshakeRetryInterval = TimeSpan.FromMilliseconds(50),
                PickRetryTickInterval = TimeSpan.FromMilliseconds(20),
            }), Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(timeout.Token);
        try
        {
            await Task.WhenAny(submitted.Task, Task.Delay(TimeSpan.FromMilliseconds(400), timeout.Token));
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.Equal(expectReset, reset is not null);
        if (reset is not null)
        {
            Assert.Equal(cycle.CycleId, reset.CycleId);
            Assert.True((reset.RetryAttempt ?? 0) > 0);
        }
    }

    /// <summary>
    /// P1：身份冲突且 DataReady 持续高电平时，人工确认重新采集成功后的读取结果必须回送
    /// PickArrivalData 信号，携带新周期号与被替换的旧阻断周期，不依赖新的上升沿。
    /// </summary>
    [Fact]
    public async Task RecollectSideEffectCompleted_SubmitsPickArrivalDataForNewCycleWithoutRisingEdge()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var io = new RecordingDeviceIo();
        var now = DateTimeOffset.UtcNow;
        var winner = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-B-NEW", 12.5m, 11.5m, 600m, 400m, 300m, null, now);
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-B-NEW";
        var repository = new RejectingInspectionRepository();
        var coordinator = new RecordingProductionCoordinator();
        using var provider = new ServiceCollection()
            .AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository)
            .AddSingleton<IConveyorCheckpointReader>(new WritebackCheckpoint { Completed = true })
            .BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions()), Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);
        var newCycleId = winner.CycleId;
        var supersededCycleId = Guid.NewGuid();
        var dispatch = CreateDispatch("Conveyor.V1:Operation.RecollectPickArrival",
            JsonSerializer.Serialize(new
            {
                barcode = "BOX-A-ORIGINAL",
                area = "Upper",
                newCycleId,
                supersedesCycleId = supersededCycleId,
                stationPoint = "Station3028.Arrival",
            }));
        var readingJson = JsonSerializer.Serialize(new
        {
            barcode = "BOX-B-NEW",
            grossWeightKg = 12.5m,
            netWeightKg = 11.5m,
            boxLengthMm = 600m,
            boxWidthMm = 400m,
            boxHeightMm = 300m,
            arrivalQualityFlag = (short?)null,
        }, JsonOptions);
        var result = new SideEffectDispatchResult(
            Guid.NewGuid(), dispatch.DispatchId, dispatch.EffectId, dispatch.CommandId,
            SideEffectOutcome.Succeeded, DateTimeOffset.UtcNow, null, null, readingJson);

        await worker.OnSideEffectCompletedAsync(dispatch, result, CancellationToken.None);

        var submission = Assert.Single(coordinator.Submitted);
        var signal = JsonSerializer.Deserialize<InspectionSignalIntent>(submission.PayloadJson, JsonOptions)!;
        Assert.Equal(InspectionSignalKinds.PickArrivalData, signal.Kind);
        Assert.Equal(newCycleId, signal.CycleId);
        Assert.Equal(supersededCycleId, signal.SupersedesCycleId);
        Assert.Equal("BOX-B-NEW", signal.Barcode);
        Assert.Equal(12.5m, signal.GrossWeightKg);
        Assert.Equal(300m, signal.BoxHeightMm);

        // 第二次读取先于第一次落库完成，第二个周期被幂等丢弃。
        var late = CreateDispatch(dispatch.OperationKey,
            dispatch.PayloadJson.Replace(newCycleId.ToString(), Guid.NewGuid().ToString(), StringComparison.Ordinal));
        await worker.OnSideEffectCompletedAsync(late, result with
        {
            DispatchId = late.DispatchId, EffectId = late.EffectId, CommandId = late.CommandId,
        }, CancellationToken.None);
        repository.Arrivals[(winner.StationPoint, winner.CycleId)] = winner;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(timeout.Token);
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), timeout.Token);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
        var signals = coordinator.Submitted.Select(item =>
            JsonSerializer.Deserialize<InspectionSignalIntent>(item.PayloadJson, JsonOptions)!).ToArray();
        Assert.Contains(signals, item => item.Kind == InspectionSignalKinds.PickArrivalAck && item.CycleId == winner.CycleId);
        Assert.Equal(2, signals.Count(item => item.Kind == InspectionSignalKinds.PickArrivalData));
    }

    /// <summary>
    /// 人工确认重新采集必须读取当前持续高电平的 DataReady 与条码、毛净重、箱规原始数据，
    /// 返回读数供新周期落库；任一读数不可用即拒绝，不猜测、不写确认。
    /// </summary>
    [Fact]
    public async Task RecollectPickArrivalHandler_ReadsCurrentDataAndReturnsReadingForIdentityConflictCycle()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-A-ORIGINAL", 12m, 11m, 600m, 400m, 300m, null, now);
        cycle.Block("PickArrivalIdentityConflict", "现场箱号与本轮记录不同，请核对后重新采集。", now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var io = new RecordingDeviceIo();
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-B-NEW";
        io.ConfiguredReads[ConveyorProfile.Station3028.GrossWeight.Key.Key] = 12.5f;
        io.ConfiguredReads[ConveyorProfile.Station3028.NetWeight.Key.Key] = 11.5f;
        io.ConfiguredReads[ConveyorProfile.Station3028.BoxLength.Key.Key] = 600f;
        io.ConfiguredReads[ConveyorProfile.Station3028.BoxWidth.Key.Key] = 400f;
        io.ConfiguredReads[ConveyorProfile.Station3028.BoxHeight.Key.Key] = 300f;
        var newCycleId = Guid.NewGuid();
        var handler = new StationPickArrivalRecollectHandler(inspection: repository);

        var result = await handler.HandleAsync(
            conveyor,
            CreateDispatch("Conveyor.V1:Operation.RecollectPickArrival",
                JsonSerializer.Serialize(new
                {
                    barcode = "BOX-A-ORIGINAL",
                    area = "Upper",
                    newCycleId,
                    supersedesCycleId = cycle.CycleId,
                    stationPoint = "Station3028.Arrival",
                })),
            new DeviceIoContext(Guid.NewGuid(), "corr-recollect-read", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.NotNull(result.ResponseJson);
        using var reading = JsonDocument.Parse(result.ResponseJson!);
        var root = reading.RootElement;
        Assert.Equal("BOX-B-NEW", root.GetProperty("barcode").GetString());
        Assert.Equal(12.5m, root.GetProperty("grossWeightKg").GetDecimal());
        Assert.Equal(11.5m, root.GetProperty("netWeightKg").GetDecimal());
        Assert.Equal(600m, root.GetProperty("boxLengthMm").GetDecimal());
        Assert.Equal(400m, root.GetProperty("boxWidthMm").GetDecimal());
        Assert.Equal(300m, root.GetProperty("boxHeightMm").GetDecimal());
        Assert.Empty(io.Writes);
    }

    [Fact]
    public async Task RecollectPickArrivalHandler_WhenBarcodeQualityBad_RejectsWithoutReadingRest()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-A-ORIGINAL", 12m, 11m, 600m, 400m, 300m, null, now);
        cycle.Block("PickArrivalIdentityConflict", "现场箱号与本轮记录不同，请核对后重新采集。", now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var io = new RecordingDeviceIo
        {
            ReadQuality = key => key == ConveyorProfile.Station3028.Barcode.Key
                ? DeviceQuality.Bad
                : DeviceQuality.Good,
        };
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-B-NEW";
        var handler = new StationPickArrivalRecollectHandler(inspection: repository);

        var result = await handler.HandleAsync(
            conveyor,
            CreateDispatch("Conveyor.V1:Operation.RecollectPickArrival",
                JsonSerializer.Serialize(new
                {
                    barcode = "BOX-A-ORIGINAL",
                    area = "Upper",
                    newCycleId = Guid.NewGuid(),
                    supersedesCycleId = cycle.CycleId,
                    stationPoint = "Station3028.Arrival",
                })),
            new DeviceIoContext(Guid.NewGuid(), "corr-recollect-bad-barcode", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.NotEqual(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.Equal("PickArrivalBarcodeUnavailable", result.ProtocolCode);
        Assert.Null(result.ResponseJson);
        Assert.Empty(io.Writes);
    }

    [Fact]
    public async Task RecollectPickArrivalHandler_RejectsWhenSupersededCycleIsNoLongerIdentityConflict()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-A-ORIGINAL", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var io = new RecordingDeviceIo();
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        var handler = new StationPickArrivalRecollectHandler(inspection: repository);

        var result = await handler.HandleAsync(
            conveyor,
            CreateDispatch("Conveyor.V1:Operation.RecollectPickArrival",
                JsonSerializer.Serialize(new
                {
                    barcode = "BOX-A-ORIGINAL",
                    area = "Upper",
                    newCycleId = Guid.NewGuid(),
                    supersedesCycleId = cycle.CycleId,
                    stationPoint = "Station3028.Arrival",
                })),
            new DeviceIoContext(Guid.NewGuid(), "corr-recollect-stale", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.NotDispatched, result.Outcome);
        Assert.Equal("StalePickArrivalRecollect", result.ProtocolCode);
        Assert.Empty(io.Writes);
    }

    /// <summary>
    /// 人工重新采集命令只接受仍处于身份冲突阻断、同区且当前无其他活动周期的到位周期。
    /// </summary>
    [Fact]
    public async Task RecollectPickArrivalCommandExecutor_CreatesPlanForBlockedConflictCycle()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-A-ORIGINAL", 12m, 11m, 600m, 400m, 300m, null, now);
        cycle.Block("PickArrivalIdentityConflict", "现场箱号与本轮记录不同，请核对后重新采集。", now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var executor = new RecollectPickArrivalCommandExecutor(
            repository, TimeProvider.System, Options.Create(new InspectionRuntimeOptions()));
        var command = ProductionCommand.Create(
            Guid.NewGuid(), CommandTypes.InspectionRecollectPickArrival,
            JsonSerializer.Serialize(new { barcode = "BOX-A-ORIGINAL", area = "Upper", physicalBoxConfirmed = true }),
            "hash", "test-user", Guid.NewGuid().ToString("N"), "manual-recollect", null, now);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        var plan = Assert.IsType<ProductionSideEffectPlan>(result.SideEffectPlan);
        Assert.Equal("Conveyor.V1:Operation.RecollectPickArrival", plan.SideEffect.OperationKey);
        using var payload = JsonDocument.Parse(plan.SideEffect.PayloadJson);
        Assert.Equal(cycle.CycleId.ToString("D"), payload.RootElement.GetProperty("supersedesCycleId").GetString());
        Assert.Equal("BOX-A-ORIGINAL", payload.RootElement.GetProperty("barcode").GetString());
        Assert.Equal("Upper", payload.RootElement.GetProperty("area").GetString());
        Assert.NotEqual(Guid.Empty, payload.RootElement.GetProperty("newCycleId").GetGuid());
        Assert.Equal(cycle.StationPoint, payload.RootElement.GetProperty("stationPoint").GetString());
    }

    [Fact]
    public async Task RecollectPickArrivalCommandExecutor_RejectsWithoutPhysicalConfirmationOrIdentityConflict()
    {
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-A-ORIGINAL", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var executor = new RecollectPickArrivalCommandExecutor(
            repository, TimeProvider.System, Options.Create(new InspectionRuntimeOptions()));
        ProductionCommand Command(bool confirmed) => ProductionCommand.Create(
            Guid.NewGuid(), CommandTypes.InspectionRecollectPickArrival,
            JsonSerializer.Serialize(new { barcode = "BOX-A-ORIGINAL", area = "Upper", physicalBoxConfirmed = confirmed }),
            "hash", "test-user", Guid.NewGuid().ToString("N"), "manual-recollect", null, now);

        var missingConfirmation = await executor.ExecuteAsync(Command(false), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, missingConfirmation.FinalState);
        Assert.Equal("PickArrivalPhysicalConfirmationRequired", missingConfirmation.FailureCode);
        Assert.Null(missingConfirmation.SideEffectPlan);

        // 周期仍在等待取料，不是身份冲突阻断：无需重新采集。
        var notBlocked = await executor.ExecuteAsync(Command(true), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, notBlocked.FinalState);
        Assert.Equal("PickArrivalNotIdentityConflict", notBlocked.FailureCode);
        Assert.Null(notBlocked.SideEffectPlan);
    }

    private static ConveyorArrivalCycle ClosedPickDoneCycle(DeviceId conveyor, string barcode, DateTimeOffset now)
    {
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), barcode, 12m, 11m, 600m, 400m, 300m, null, now);
        cycle.MarkPickRequestConsumed(now);
        cycle.MarkPickCompleted(now.AddSeconds(1));
        Assert.True(cycle.TryCloseAfterPickHandshake(now.AddSeconds(2)));
        return cycle;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(20, cancellationToken);
        }
    }

    /// <summary>
    /// P1：补偿预算按到位周期隔离必须由真实订阅对账流程证明。
    /// 场景：A 箱连续多轮对账耗尽 3 次预算后结案，B 箱随后进入同一工位，
    /// 仍必须获得自己的补写机会。若生产代码退回「按工位共享预算」，本用例会失败。
    /// </summary>
    [Fact]
    public async Task HandshakeRecoveryBudget_NextCycleStillCompensatesAfterPreviousExhausted()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycleA = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-BUDGET-A", 12m, 11m, 600m, 400m, 300m, null, now);
        var recoveryInterval = TimeSpan.FromMilliseconds(120);
        var tickInterval = TimeSpan.FromMilliseconds(25);
        // A 箱阶段：现场条码与周期一致，DataAck 恒不可读 → 每轮都满足补写条件。
        var repository = new RejectingInspectionRepository { Arrival = cycleA };
        var ackKey = ConveyorProfile.Station3028.DataAck.Key;
        var io = new RecordingDeviceIo
        {
            UseContinuousConveyorSubscription = true,
            BeforeReadAsync = (point, _) => point == ackKey
                ? throw new DeviceIoException(DeviceIoFaultKind.BadQuality, "BadUserAccessDenied")
                : Task.CompletedTask,
        };
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-BUDGET-A";
        // 下一箱数据读取所需的设备点位。
        io.ConfiguredReads[ConveyorProfile.Station3028.GrossWeight.Key.Key] = 12f;
        io.ConfiguredReads[ConveyorProfile.Station3028.NetWeight.Key.Key] = 11f;
        io.ConfiguredReads[ConveyorProfile.Station3028.BoxLength.Key.Key] = 600f;
        io.ConfiguredReads[ConveyorProfile.Station3028.BoxWidth.Key.Key] = 400f;
        io.ConfiguredReads[ConveyorProfile.Station3028.BoxHeight.Key.Key] = 300f;
        var cycleBTcs = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new RecordingProductionCoordinator
        {
            BeforeSubmitAsync = (submission, _) =>
            {
                var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(submission.PayloadJson, JsonOptions);
                if (intent is { Kind: InspectionSignalKinds.PickArrivalData, CycleId: Guid newCycleId } &&
                    !cycleBTcs.Task.IsCompleted)
                {
                    // 模拟真实命令执行为新周期落库：DataReady 持续高电平后重新采集的新周期。
                    var cycleB = ConveyorArrivalCycle.RecordDataReady(
                        Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
                        PalletRoute.Upper, newCycleId, intent.Barcode,
                        intent.GrossWeightKg, intent.NetWeightKg,
                        intent.BoxLengthMm, intent.BoxWidthMm, intent.BoxHeightMm,
                        intent.ArrivalQualityFlag, DateTimeOffset.UtcNow);
                    repository.Arrivals[(cycleB.StationPoint, cycleB.CycleId)] = cycleB;
                    cycleBTcs.TrySetResult(newCycleId);
                }
                return ValueTask.CompletedTask;
            },
        };
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository)
            .AddSingleton<IConveyorCheckpointReader>(new WritebackCheckpoint
            {
                Completed = true,
                Restored = [new ConveyorCheckpoint(ConveyorProfile.Station3028.DataReady.Key.Key, true, cycleA.CycleId)],
            }).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions
            {
                HandshakeRetryInterval = recoveryInterval,
                PickRetryTickInterval = tickInterval,
            }), Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        int AckCount(Guid cycleId)
        {
            lock (coordinator.Submitted)
            {
                return coordinator.Submitted
                    .Select(item => JsonSerializer.Deserialize<InspectionSignalIntent>(item.PayloadJson, JsonOptions)!)
                    .Count(intent => intent.Kind == InspectionSignalKinds.PickArrivalAck && intent.CycleId == cycleId);
            }
        }

        await worker.StartAsync(timeout.Token);
        try
        {
            // 同一 Worker、同一订阅连接内，A 箱必须真正耗尽 3 次预算并被第 4 次限制。
            await WaitUntilAsync(() => AckCount(cycleA.CycleId) == 3, timeout.Token);
            await Task.Delay(recoveryInterval + recoveryInterval + recoveryInterval, timeout.Token);
            Assert.Equal(3, AckCount(cycleA.CycleId));

            // 不停止 Worker：A 箱结案后在同一工位送入 B 箱（DataReady 低→高），
            // B 箱必须重新获得完整的 3 次补偿预算。
            cycleA.Close(DateTimeOffset.UtcNow);
            io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-BUDGET-B";
            var changeTime = DateTimeOffset.UtcNow;
            await io.ContinuousConveyorChanges.Writer.WriteAsync(
                new DeviceChange(conveyor, ConveyorProfile.Station3028.DataReady.Key, false,
                    DeviceQuality.Good, DeviceFreshness.Fresh, changeTime, changeTime, 2, 2), timeout.Token);
            await io.ContinuousConveyorChanges.Writer.WriteAsync(
                new DeviceChange(conveyor, ConveyorProfile.Station3028.DataReady.Key, true,
                    DeviceQuality.Good, DeviceFreshness.Fresh, changeTime, changeTime, 2, 3), timeout.Token);
            var cycleBId = await cycleBTcs.Task.WaitAsync(timeout.Token);
            await WaitUntilAsync(() => AckCount(cycleBId) == 3, timeout.Token);
            await Task.Delay(recoveryInterval + recoveryInterval, timeout.Token);
            Assert.Equal(3, AckCount(cycleBId));
            // A 箱的旧预算不得被继续消费，也不得影响 B 箱。
            Assert.Equal(3, AckCount(cycleA.CycleId));
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// P1：取料请求撤销但周期尚未结案时，运行时不得丢弃原周期关联。
    /// 否则 PLC 在同一周期内重发请求会生成新周期，纸箱因查不到已保存数据而卡住。
    /// </summary>
    [Fact]
    public async Task PickRequestDropKeepsCycle_WhenCycleNotClosed()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        // 周期仍在等待取料（未结案），且已保存整箱数据。
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-KEEP-CYCLE", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var io = new RecordingDeviceIo();
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-KEEP-CYCLE";
        io.ConveyorSubscriptions.Enqueue([]);
        io.ConveyorSubscriptions.Enqueue(
        [
            new DeviceChange(conveyor, ConveyorProfile.Station3028.PickRequest.Key, true,
                DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1),
            new DeviceChange(conveyor, ConveyorProfile.Station3028.PickRequest.Key, false,
                DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1),
            // 同一周期内 PLC 重发请求：必须复用原周期号。
            new DeviceChange(conveyor, ConveyorProfile.Station3028.PickRequest.Key, true,
                DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1),
        ]);
        var coordinator = new RecordingProductionCoordinator();
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository)
            .AddSingleton<IConveyorCheckpointReader>(new WritebackCheckpoint
            {
                Completed = true,
                Restored = [new ConveyorCheckpoint(ConveyorProfile.Station3028.DataReady.Key.Key, true, cycle.CycleId)],
            })
            .BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions()), Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(timeout.Token);
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), timeout.Token);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        var requests = coordinator.Submitted
            .Select(item => JsonSerializer.Deserialize<InspectionSignalIntent>(item.PayloadJson, JsonOptions)!)
            .Where(intent => intent.Kind == InspectionSignalKinds.PickRequest)
            .ToArray();
        // 两次请求升高都必须被处理，且都关联原始到位周期；命令身份按请求轮次区分。
        Assert.Equal(2, requests.Length);
        Assert.All(requests, request => Assert.Equal(cycle.CycleId, request.CycleId));
        Assert.Equal(new int?[] { 1, 2 }, requests.Select(request => request.RequestRound).ToArray());
        // 请求轮次必须真正改变命令身份，否则第二轮会被命令日志的幂等去重丢弃。
        var firstCommandId = InspectionSignalIdentity.CommandId("system:inspection", requests[0]);
        var secondCommandId = InspectionSignalIdentity.CommandId("system:inspection", requests[1]);
        Assert.NotEqual(firstCommandId, secondCommandId);
    }

    /// <summary>
    /// P1：现场箱号与本周期记录冲突时必须阻断周期并给出处置依据，
    /// 不得静默跳过，也不得误写确认。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IdentityConflict_RequiresReadyAfterBarcode(bool revoke)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), conveyor.Value, ConveyorProfile.Station3028.DataReady.Key.Key, "3028",
            PalletRoute.Upper, Guid.NewGuid(), "BOX-A-ORIGINAL", 12m, 11m, 600m, 400m, 300m, null, now);
        var repository = new RejectingInspectionRepository { Arrival = cycle };
        var io = new RecordingDeviceIo();
        var barcodeReads = 0;
        io.BeforeReadAsync = (point, _) =>
        {
            if (point == ConveyorProfile.Station3028.Barcode.Key && revoke)
            {
                barcodeReads++;
                io.HighReads.Remove(ConveyorProfile.Station3028.DataReady.Key);
            }
            return Task.CompletedTask;
        };
        io.HighReads.Add(ConveyorProfile.Station3028.DataReady.Key);
        // 现场已是另一箱。
        io.StringReads[ConveyorProfile.Station3028.Barcode.Key.Key] = "BOX-B-NEW";
        var coordinator = new RecordingProductionCoordinator();
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<IInspectionRepository>(repository)
            .AddSingleton<IConveyorCheckpointReader>(new WritebackCheckpoint
            {
                Completed = true,
                Restored = [new ConveyorCheckpoint(ConveyorProfile.Station3028.DataReady.Key.Key, true, cycle.CycleId)],
            }).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions()), Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(timeout.Token);
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), timeout.Token);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        // 不得补写确认。
        Assert.DoesNotContain(coordinator.Submitted,
            item => JsonSerializer.Deserialize<InspectionSignalIntent>(item.PayloadJson, JsonOptions)!.Kind
                == InspectionSignalKinds.PickArrivalAck);
        if (revoke)
        {
            Assert.Equal(1, barcodeReads);
            Assert.Equal(ArrivalCycleStatus.AwaitingPick, cycle.Status);
            return;
        }
        // 必须阻断并留下可读依据，供操作员处置。
        Assert.Equal(ArrivalCycleStatus.Blocked, cycle.Status);
        Assert.Equal("PickArrivalIdentityConflict", cycle.BlockedReason);
        Assert.Contains("箱号不同", cycle.BlockDetail);
    }

    /// <summary>
    /// P1：机器人与 PLC 任务指令派发结果未知时，运行期必须立即建立恢复工单，
    /// 且与启动对账共用去重规则（重复通知不产生第二张工单），禁止自动重发机器人动作。
    /// </summary>
    [Fact]
    public async Task Unknown_robot_dispatch_creates_recovery_case_immediately_and_deduplicates()
    {
        var task = PickTask.Create(
            Guid.NewGuid(), "BOX-UNKNOWN-RUNTIME", PalletRoute.Upper, "Robot1", 1,
            SpatialPoint4D.Zero, 2, DateTimeOffset.UtcNow);
        var repository = new RejectingInspectionRepository { PickTaskToFind = task };
        var recovery = new RecordingRecoveryRepository();
        using var provider = new ServiceCollection()
            .AddSingleton<IDeviceIo>(new RecordingDeviceIo())
            .AddSingleton<IInspectionRepository>(repository)
            .AddSingleton<IRecoveryRepository>(recovery)
            .BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, new RecordingProductionCoordinator(),
            Options.Create(new InspectionRuntimeOptions()), Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);
        var dispatch = CreateDispatch(
            "PalletizerRobot.V1:Operation.WritePickTask",
            JsonSerializer.Serialize(new { taskId = task.Id }, JsonOptions));
        var unknown = new SideEffectDispatchResult(
            Guid.NewGuid(), dispatch.DispatchId, dispatch.EffectId, dispatch.CommandId,
            SideEffectOutcome.DispatchedButUnknown, DateTimeOffset.UtcNow, null, "dispatch outcome unknown");

        await worker.OnSideEffectCompletedAsync(dispatch, unknown, CancellationToken.None);
        await worker.OnSideEffectCompletedAsync(dispatch, unknown, CancellationToken.None);

        var created = Assert.Single(recovery.Cases);
        Assert.Equal(RecoveryTargetKind.PickTask, created.TargetKind);
        Assert.Equal(task.Id.ToString("D"), created.TargetId);
        Assert.Equal("BOX-UNKNOWN-RUNTIME", created.Barcode);
        Assert.Equal(RecoveryReason.RobotTaskUnknown, created.Reason);
        Assert.Equal(RecoveryCaseStatus.Open, created.Status);
    }

    [Fact]
    public async Task Station3011WriteScanResult_Success_WritesBarcodeGrossNetThenScanDone()
    {
        var io = new RecordingDeviceIo();
        var handler = new Station3011WriteScanResultHandler();
        var dispatch = CreateDispatch(
            "Conveyor.V1:Operation.Station3011WriteScanResult",
            JsonSerializer.Serialize(new
            {
                resultSeq = 1L,
                barcode = "RF2668421656990",
                success = true,
                grossWeight = 17.9,
                netWeight = 16.9,
            }));

        var result = await handler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            dispatch,
            new DeviceIoContext(Guid.NewGuid(), "test", "system"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.Equal(
            [
                ("Station3011.Barcode", (object?)"RF2668421656990"),
                ("Station3012.GrossWeight", 17.9f),
                ("Station3012.NetWeight", 16.9f),
                ("Station3011.ScanDone", true),
            ],
            io.Writes);
    }

    [Fact]
    public async Task Station3011WriteScanResult_NoRead_WritesZeroWeightsAndScanFailed()
    {
        var io = new RecordingDeviceIo();
        var handler = new Station3011WriteScanResultHandler();
        var dispatch = CreateDispatch(
            "Conveyor.V1:Operation.Station3011WriteScanResult",
            JsonSerializer.Serialize(new
            {
                resultSeq = 2L,
                barcode = "NoRead",
                rejectReason = "ReadFailed",
                success = false,
                grossWeight = 17.9,
                netWeight = 16.9,
            }));

        var result = await handler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            dispatch,
            new DeviceIoContext(Guid.NewGuid(), "test", "system"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.Equal(
            [
                ("Station3011.Barcode", (object?)"NoRead"),
                ("Station3012.GrossWeight", 0.0f),
                ("Station3012.NetWeight", 0.0f),
                ("Station3011.ScanFailed", true),
            ],
            io.Writes);
    }

    [Theory]
    [InlineData("Continue", (short)1)]
    [InlineData("Ng", (short)2)]
    public async Task Station3012WriteScaleResult_WritesOnlyQualityFlagAndScaleDone(string decision, short expectedFlag)
    {
        var io = new RecordingDeviceIo();
        var handler = new Station3012WriteScaleResultHandler();
        var dispatch = CreateDispatch(
            "Conveyor.V1:Operation.Station3012WriteScaleResult",
            JsonSerializer.Serialize(new
            {
                resultSeq = 3L,
                decision,
                grossWeight = (double?)null,
                netWeight = (double?)null,
            }));

        var result = await handler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            dispatch,
            new DeviceIoContext(Guid.NewGuid(), "test", "system"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.Equal(
            [
                ("Station3012.QualityFlag", (object?)expectedFlag),
                ("Station3012.ScaleDone", true),
            ],
            io.Writes);
    }

    [Fact]
    public async Task ResolveDeviceStringLength_ReadsConfiguredLengthFromLedger_AndFallsBackWhenMissing()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo>(new RecordingDeviceIo());
        services.AddSingleton<IDeviceLedgerRepository>(new StubLedgerRepository("""
            {"points":{"Station3011.Barcode":{"kind":"Point","nodeId":"ns=3;s=\"TO_PLC\".\"3011条码\"","stringLength":64}}}
            """));
        using var provider = services.BuildServiceProvider();

        var worker = new InspectionOrchestrationWorker(
            provider,
            new RecordingProductionCoordinator(),
            Options.Create(new InspectionRuntimeOptions()),
            Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        var configured = await worker.ResolveDeviceStringLengthAsync(
            new DeviceId("CONVEYOR-01"),
            ConveyorProfile.Station3011.Barcode.Key.Key,
            40,
            CancellationToken.None);

        var fallback = await worker.ResolveDeviceStringLengthAsync(
            new DeviceId("CONVEYOR-01"),
            "Station3022.Barcode",
            40,
            CancellationToken.None);

        Assert.Equal(64, configured);
        Assert.Equal(40, fallback);
    }

    [Fact]
    public async Task OnSideEffectCompleted_CameraTriggerTimeout_SubmitsBadQrResult()
    {
        var coordinator = new RecordingProductionCoordinator();
        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo>(new RecordingDeviceIo());
        using var provider = services.BuildServiceProvider();

        var worker = new InspectionOrchestrationWorker(
            provider,
            coordinator,
            Options.Create(new InspectionRuntimeOptions()),
            Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        var dispatch = CreateDispatch("CodeReader.V1:Operation.Trigger", $"{{\"qrCycleId\":\"{Guid.NewGuid():D}\"}}");
        var result = new SideEffectDispatchResult(
            Guid.NewGuid(),
            dispatch.DispatchId,
            dispatch.EffectId,
            dispatch.CommandId,
            SideEffectOutcome.DispatchedButUnknown,
            DateTimeOffset.UtcNow,
            "TriggerTimeout",
            "Trigger timed out after 2000ms without response");

        await worker.OnSideEffectCompletedAsync(dispatch, result, CancellationToken.None);

        var submitted = Assert.Single(coordinator.Submitted);
        var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(submitted.PayloadJson, JsonOptions);
        Assert.NotNull(intent);
        Assert.Equal(InspectionSignalKinds.QrResult, intent.Kind);
        Assert.Equal("Bad", intent.Quality);
        Assert.Null(intent.Code);
    }

    [Theory]
    [InlineData(SideEffectOutcome.DispatchedButUnknown, false)]
    [InlineData(SideEffectOutcome.Succeeded, true)]
    public async Task OnSideEffectCompleted_ScaleReadTimeout_SubmitsBadScaleResult(
        SideEffectOutcome outcome, bool failWeightRead)
    {
        var coordinator = new RecordingProductionCoordinator();
        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo>(new RecordingDeviceIo { FailWeightRead = failWeightRead });
        using var provider = services.BuildServiceProvider();

        var worker = new InspectionOrchestrationWorker(
            provider,
            coordinator,
            Options.Create(new InspectionRuntimeOptions()),
            Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        var dispatch = CreateDispatch("Scale.V1:Operation.ReadStable", "{\"barcode\":\"RF001\"}");
        var result = new SideEffectDispatchResult(
            Guid.NewGuid(),
            dispatch.DispatchId,
            dispatch.EffectId,
            dispatch.CommandId,
            outcome,
            DateTimeOffset.UtcNow,
            "ScaleTimeout",
            "Scale read timed out");

        await worker.OnSideEffectCompletedAsync(dispatch, result, CancellationToken.None);

        var submitted = Assert.Single(coordinator.Submitted);
        var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(submitted.PayloadJson, JsonOptions);
        Assert.NotNull(intent);
        Assert.Equal(InspectionSignalKinds.ScaleResult, intent.Kind);
        Assert.Equal("RF001", intent.Barcode);
        Assert.Equal("Bad", intent.Quality);
        Assert.Null(intent.WeightKg);
    }

    [Fact]
    public async Task SideEffectDispatcher_ScaleReadStable_ReadsDataWeightDirectly()
    {
        var io = new RecordingDeviceIo { NextDoubleRead = 982.0 };
        var dispatcher = new DeviceIoSideEffectDispatcher(io);
        var dispatch = new DeviceSideEffectDispatch(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "SCALE-01",
            "Scale.V1:Operation.ReadStable",
            "{\"barcode\":\"RF001\",\"scaleReqSeq\":3001}",
            Guid.NewGuid().ToString("N"),
            1,
            "test-epoch",
            DateTimeOffset.UtcNow);

        var result = await dispatcher.DispatchAsync(dispatch, CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.Equal("982", result.ResponseJson);
        Assert.Contains("Data.Weight", io.Reads);
        Assert.Empty(io.Invokes);
    }

    [Fact]
    public async Task ConfiguredWeightPolicyProvider_PrefersSystemConfigTolerance_AndFallsBackToOptions()
    {
        var providerWithConfig = new ConfiguredWeightJudgmentPolicyProvider(
            Options.Create(new InspectionWeightPolicyOptions { PolicyVersion = "opt-v1", TolerancePercent = 2m }),
            new StubSystemConfigReader("7.5"));

        var fromConfig = await providerWithConfig.GetPolicyAsync(CancellationToken.None);
        Assert.NotNull(fromConfig);
        Assert.Equal("system-config", fromConfig.PolicyVersion);
        Assert.Equal(7.5m, fromConfig.TolerancePercent);

        var providerWithoutConfig = new ConfiguredWeightJudgmentPolicyProvider(
            Options.Create(new InspectionWeightPolicyOptions { PolicyVersion = "opt-v1", TolerancePercent = 3m }),
            new StubSystemConfigReader(null));

        var fromOptions = await providerWithoutConfig.GetPolicyAsync(CancellationToken.None);
        Assert.NotNull(fromOptions);
        Assert.Equal("opt-v1", fromOptions.PolicyVersion);
        Assert.Equal(3m, fromOptions.TolerancePercent);
    }

    [Fact]
    public async Task Worker_ScaleReadStable_Succeeded_MarksStableTrue_WhenWeightIsGoodFreshPositive_WithoutReadingStatusStable()
    {
        var coordinator = new RecordingProductionCoordinator();
        var io = new RecordingDeviceIo { NextDoubleRead = 976.0 };
        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo>(io);
        using var provider = services.BuildServiceProvider();

        var worker = new InspectionOrchestrationWorker(
            provider,
            coordinator,
            Options.Create(new InspectionRuntimeOptions()),
            Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        var dispatch = CreateDispatch("Scale.V1:Operation.ReadStable", "{\"barcode\":\"RF2667162727800\",\"scaleReqSeq\":3002}");
        var result = new SideEffectDispatchResult(
            Guid.NewGuid(),
            dispatch.DispatchId,
            dispatch.EffectId,
            dispatch.CommandId,
            SideEffectOutcome.Succeeded,
            DateTimeOffset.UtcNow,
            null,
            null);

        await worker.OnSideEffectCompletedAsync(dispatch, result, CancellationToken.None);

        var submitted = Assert.Single(coordinator.Submitted);
        var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(submitted.PayloadJson, JsonOptions);
        Assert.NotNull(intent);
        Assert.Equal(InspectionSignalKinds.ScaleResult, intent.Kind);
        Assert.Equal("RF2667162727800", intent.Barcode);
        Assert.Equal(9.76m, intent.WeightKg);
        Assert.Equal("Good", intent.Quality);
        Assert.Equal("Fresh", intent.Freshness);
        Assert.True(intent.Stable);
        Assert.DoesNotContain("Status.Stable", io.Reads);
    }

    [Theory]
    [InlineData("Upper", null, "RF2667162727800", (short)2)]
    [InlineData("Lower", null, "RF2667162727800", (short)1)]
    [InlineData("Manual", null, "RF2667162727800", (short)1)]
    [InlineData("", "RouteReadFailed", "RF2667162727800", (short)1)]
    public async Task Station3022WriteRoutingResult_WritesAllDataBeforeScanDone(
        string route,
        string? rejectReason,
        string barcode,
        short expectedDestination)
    {
        var io = new RecordingDeviceIo();
        var logSink = new RecordingInteractionLogger();
        var handler = new Station3022WriteRoutingResultHandler(logSink);
        var payload = JsonSerializer.Serialize(new
        {
            resultSeq = 101L,
            route,
            barcode,
            rejectReason = rejectReason ?? string.Empty,
            boxLengthMm = 300,
            boxWidthMm = 250,
            boxHeightMm = 200,
        });

        var dispatch = CreateDispatch("Conveyor.V1:Operation.Station3022WriteRoutingResult", payload);
        var result = await handler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            dispatch,
            new DeviceIoContext(dispatch.CommandId, "test:s2", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.Collection(
            io.Writes,
            w => Assert.Equal(("Station3022.Barcode", (object?)barcode), w),
            w => Assert.Equal(("Recipe.BoxLength", (object?)300f), w),
            w => Assert.Equal(("Recipe.BoxWidth", (object?)250f), w),
            w => Assert.Equal(("Recipe.BoxHeight", (object?)200f), w),
            w => Assert.Equal(("Station3032.WriteQualityFlag", (object?)(short)(route == "Manual" || rejectReason is not null ? 2 : 1)), w),
            w => Assert.Equal(("Station3026.Destination", (object?)expectedDestination), w),
            w => Assert.Equal(("Station3022.ScanDone", (object?)true), w));

        Assert.Contains(logSink.Entries, e => e.Type == Domain.Devices.DeviceInteractionType.ConveyorDivert && e.StationId == "3026");
        Assert.Contains(logSink.Entries, e => e.Type == Domain.Devices.DeviceInteractionType.ResultWriteback && e.StationId == "3022");
    }

    [Fact]
    public async Task Station3022WriteRoutingResult_PartialWriteDoesNotSignalDone()
    {
        var io = new RecordingDeviceIo { RejectedWrite = "Station3032.WriteQualityFlag" };
        var dispatch = CreateDispatch("Conveyor.V1:Operation.Station3022WriteRoutingResult", "{\"route\":\"Manual\"}");
        var dispatcher = new DeviceIoSideEffectDispatcher(io, stationHandlers: [new Station3022WriteRoutingResultHandler()]);

        var result = await dispatcher.DispatchAsync(dispatch, CancellationToken.None);

        Assert.Equal(SideEffectOutcome.DispatchedButUnknown, result.Outcome);
        Assert.Equal(("Station3022.Barcode", (object?)"NoRead"), io.Writes[0]);
        Assert.DoesNotContain(io.Writes, write => write.Key == "Station3022.ScanDone");
    }

    [Theory]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public async Task Station3022Trigger_CapturesBaselineAndRearmsOnlyMatchingRegister(ushort resetAddress, bool rearm)
    {
        var io = new RecordingDeviceIo { StringReads = { ["Data.LastCode"] = "previous" } };
        io.OnInvoke = () => io.StringReads["Data.LastCode"] = "current";
        var device = new DeviceId("CAM-02");
        var operations = new Dictionary<string, CompiledOperationBinding>
        {
            ["Operation.Trigger"] = new("Operation.Trigger", CodeReaderProfile.Descriptor.Operations[0],
                OperationBindingEntry.ModbusWriteSequence([7], [1])),
            ["Operation.Reset"] = new("Operation.Reset", CodeReaderProfile.Descriptor.Operations[1],
                OperationBindingEntry.ModbusWriteSequence([resetAddress], [0])),
        };
        var bindings = new CompiledDeviceBindings(device, "ModbusTcp", CodeReaderProfile.ProfileId,
            new Dictionary<string, CompiledPointBinding>(), operations);
        var connection = new ProtocolConnectionOptions(device,
            new ConnectionProfileDescriptor("ModbusTcp", "127.0.0.1", 502, new Dictionary<string, string?>()),
            new TimingProfile(null, null, null, 100, 1, 3));
        var catalog = DeviceCatalog.CreateForTesting(new DeviceCatalogEntry(device, "test", bindings, connection, default, 1));
        var dispatcher = new DeviceIoSideEffectDispatcher(io, activeCatalog: () => catalog);
        var dispatch = CreateDispatch("CodeReader.V1:Operation.Trigger", $"{{\"routingCycleId\":\"{Guid.NewGuid():D}\"}}") with { DeviceId = "CAM-02" };

        var result = await dispatcher.DispatchAsync(dispatch, CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.Equal("previous", JsonSerializer.Deserialize<string>(result.ResponseJson!));
        string[] expected = rearm ? ["Operation.Reset", "Operation.Trigger"] : ["Operation.Trigger"];
        Assert.Equal(expected, io.Invokes);
        Assert.Equal("current", io.StringReads["Data.LastCode"]);
    }

    [Theory]
    [InlineData("Conveyor.V1:Operation.StationPickDoneWriteback", SideEffectOutcome.NotDispatched)]
    [InlineData("Conveyor.V1:Operation.PickChannelAdmission", SideEffectOutcome.DispatchedButUnknown)]
    public async Task FailedHandshakeSubmitsRecoverySignalInsteadOfPlace(string operation, SideEffectOutcome outcome)
    {
        var coordinator = new RecordingProductionCoordinator();
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(new RecordingDeviceIo()).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(
            provider, coordinator, Options.Create(new InspectionRuntimeOptions()),
            Options.Create(new InspectionHardwareOptions()), NullLogger<InspectionOrchestrationWorker>.Instance);
        var taskId = Guid.NewGuid();
        var cycleId = Guid.NewGuid();
        var dispatch = CreateDispatch(operation, JsonSerializer.Serialize(new { taskId, cycleId, area = "Lower", barcode = "A" }));
        var result = new SideEffectDispatchResult(Guid.NewGuid(), dispatch.DispatchId, dispatch.EffectId,
            dispatch.CommandId, outcome, DateTimeOffset.UtcNow, "PickRequestOwnershipLost");

        await worker.OnSideEffectCompletedAsync(dispatch, result, CancellationToken.None);

        var signal = JsonSerializer.Deserialize<InspectionSignalIntent>(Assert.Single(coordinator.Submitted).PayloadJson, JsonOptions)!;
        Assert.Equal(InspectionSignalKinds.PickHandshakeFailed, signal.Kind);
        Assert.Equal(taskId, signal.RobotTaskId);
        Assert.Equal(cycleId, signal.CycleId);
    }

    [Theory]
    [InlineData("Success", "RF2667162762909", "Good")]
    [InlineData("OpticalNoRead", "NoRead", "Bad")]
    public async Task Station3022_ManagedReadSubmitsRoutingResultWithoutPolling(
        string protocolCode, string response, string quality)
    {
        var coordinator = new RecordingProductionCoordinator();
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(new RecordingDeviceIo()).BuildServiceProvider();
        var worker = new InspectionOrchestrationWorker(
            provider, coordinator, Options.Create(new InspectionRuntimeOptions()),
            Options.Create(new InspectionHardwareOptions()), NullLogger<InspectionOrchestrationWorker>.Instance);
        var dispatch = CreateDispatch("CodeReader.V1:Operation.Trigger", $"{{\"routingCycleId\":\"{Guid.NewGuid():D}\"}}")
            with { DeviceId = "CAM-02" };
        var result = DeviceIoSideEffectDispatcher.Succeeded(dispatch, protocolCode, response);

        await worker.OnSideEffectCompletedAsync(dispatch, result, CancellationToken.None);

        using var signal = JsonDocument.Parse(Assert.Single(coordinator.Submitted).PayloadJson);
        Assert.Equal("RoutingResult", signal.RootElement.GetProperty("kind").GetString());
        Assert.Equal(quality, signal.RootElement.GetProperty("quality").GetString());
        Assert.Equal(quality == "Good" ? response : null, signal.RootElement.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("Station3011.ScanRequest", InspectionSignalKinds.QrRequest)]
    [InlineData("Station3012.ScaleRequest", InspectionSignalKinds.ScaleRequest)]
    [InlineData("Station3022.ScanRequest", InspectionSignalKinds.RoutingRequest)]
    [InlineData("Station3028.PickRequest", InspectionSignalKinds.PickRequest)]
    [InlineData("Station3032.PickRequest", InspectionSignalKinds.PickRequest)]
    public async Task ConveyorRequest_ResubscribeRequiresFreshReset(string key, string kind)
    {
        const string barcode = "RF2660544821583";
        var point = ConveyorProfile.Station3012.ScaleRequest.Key with { Key = key };
        var conveyor = new DeviceId("CONVEYOR-01");
        var now = DateTimeOffset.UtcNow;
        var high = new DeviceChange(conveyor, point, true, DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1);
        var low = high with { Value = false };
        var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var io = new RecordingDeviceIo
        {
            StringReads =
            {
                [ConveyorProfile.Station3012.Barcode.Key.Key] = barcode,
                [ConveyorProfile.Station3028.Barcode.Key.Key] = barcode,
                [ConveyorProfile.Station3032.Barcode.Key.Key] = barcode,
            },
            OnConveyorSubscriptionsExhausted = () => processed.TrySetResult(),
        };
        io.ConveyorSubscriptions.Enqueue([high]);
        io.ConveyorSubscriptions.Enqueue([low with { Freshness = DeviceFreshness.Stale }, high, low with { Quality = DeviceQuality.Bad }, high, low with { Value = null }, high, low, high]);
        var coordinator = new RecordingProductionCoordinator();
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io).BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(
            provider, coordinator, Options.Create(new InspectionRuntimeOptions()),
            Options.Create(new InspectionHardwareOptions()), NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            await processed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        var requests = coordinator.Submitted.Select(item =>
            JsonSerializer.Deserialize<InspectionSignalIntent>(item.PayloadJson, JsonOptions)!).ToList();
        Assert.Equal(new[] { kind, InspectionSignalKinds.ConveyorReset, kind }, requests.Select(item => item.Kind));
        Assert.NotNull(requests[0].CycleId);
        Assert.Equal(requests[0].CycleId, requests[1].CycleId);
        Assert.All(requests, item => Assert.Equal(key, item.ConveyorPoint));
        requests.RemoveAt(1);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request =>
        {
            Assert.Equal(kind, request.Kind);
            if (kind == InspectionSignalKinds.ScaleRequest)
            {
                Assert.Equal(barcode, request.Barcode);
            }
        });
        Assert.NotEqual(requests[0].CycleId, requests[1].CycleId);
        if (kind == InspectionSignalKinds.ScaleRequest)
        {
            Assert.Equal(
                new (string Key, object? Value)[]
                {
                    ("Station3012.ScaleDone", false),
                    ("Station3012.QualityFlag", (short)0),
                    ("Station3012.ScaleDone", false),
                    ("Station3012.QualityFlag", (short)0),
                    ("Station3012.GrossWeight", 0.0f),
                    ("Station3012.NetWeight", 0.0f),
                    ("Station3012.ScaleDone", false),
                    ("Station3012.QualityFlag", (short)0),
                },
                io.Writes);
        }
    }

    [Fact]
    public async Task Station3022ScanRequest_RisingEdge_SubmitsRoutingRequestWithoutReadingBarcodeOutput()
    {
        const string previousBarcode = "RF2667162762909";
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var io = new RecordingDeviceIo
        {
            StringReads = { ["Station3022.Barcode"] = previousBarcode },
        };
        io.QueuedChanges.Add(new DeviceChange(
            new DeviceId("CONVEYOR-01"),
            ConveyorProfile.Station3022.ScanRequest.Key,
            true,
            DeviceQuality.Good,
            DeviceFreshness.Fresh,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            1,
            1));

        var coordinator = new RecordingProductionCoordinator();
        coordinator.OnSubmit = () => cts.Cancel();

        var services = new ServiceCollection();
        services.AddSingleton<IDeviceIo>(io);
        services.AddSingleton<TraceRegistry>();
        services.AddSingleton<IDeviceInteractionLogger, DeviceInteractionLogger>();
        using var provider = services.BuildServiceProvider();

        var worker = new InspectionOrchestrationWorker(
            provider,
            coordinator,
            Options.Create(new InspectionRuntimeOptions()),
            Options.Create(new InspectionHardwareOptions()),
            NullLogger<InspectionOrchestrationWorker>.Instance);

        await worker.StartAsync(cts.Token);
        try
        {
            await Task.Delay(500, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        await worker.StopAsync(CancellationToken.None);

        Assert.Contains(io.Writes, w => w.Key == "Station3022.ScanDone" && Equals(w.Value, false));
        Assert.DoesNotContain(io.Writes, w => w.Key == "Station3022.Barcode");
        Assert.DoesNotContain("Station3022.Barcode", io.Reads);

        var submitted = Assert.Single(coordinator.Submitted);
        var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(submitted.PayloadJson, JsonOptions);
        Assert.NotNull(intent);
        Assert.Equal(InspectionSignalKinds.RoutingRequest, intent.Kind);
        Assert.Null(intent.Barcode);

        var entry = Assert.Single(provider.GetRequiredService<IDeviceInteractionLogger>().GetRecentInMemory());
        Assert.StartsWith("TRC-3022-", entry.CorrelationId);
        Assert.Null(entry.Barcode);
        using var arrival = JsonDocument.Parse(entry.RawData!);
        Assert.Equal("Station3022.ScanRequest", arrival.RootElement.GetProperty("pointKey").GetString());
        Assert.True(arrival.RootElement.GetProperty("value").GetBoolean());
    }

    [Fact]
    public async Task Station3011WriteScanResult_SpecialCharactersInBarcode_ProducesValidJsonPayloadSummary()
    {
        var io = new RecordingDeviceIo();
        var registry = new TraceRegistry();
        var logger = new DeviceInteractionLogger(registry);
        registry.CreateTraceId("3011");
        var handler = new Station3011WriteScanResultHandler(logger);

        const string rawBarcode = "BC\"123\\456\nLINE2";
        var dispatch = CreateDispatch(
            "Conveyor.V1:Operation.Station3011WriteScanResult",
            JsonSerializer.Serialize(new
            {
                resultSeq = 21L,
                barcode = rawBarcode,
                success = true,
                grossWeight = 10.5,
                netWeight = 9.5,
            }));

        var result = await handler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            dispatch,
            new DeviceIoContext(Guid.NewGuid(), "corr-special", "test"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        var log = Assert.Single(logger.GetRecentInMemory(10));
        Assert.NotNull(log.PayloadSummary);
        using var doc = JsonDocument.Parse(log.PayloadSummary!);
        Assert.Equal(rawBarcode, doc.RootElement.GetProperty("barcode").GetString());
    }

    [Fact]
    public async Task TelemetryDeviceIoDecorator_InfersStation3022And3026()
    {
        var inner = new RecordingDeviceIo();
        var registry = new TraceRegistry();
        var logger = new DeviceInteractionLogger(registry);
        registry.CreateTraceId("3022");
        registry.CreateTraceId("3026");
        var decorator = new TelemetryDeviceIoDecorator(inner, logger);
        var ctx = new DeviceIoContext(Guid.NewGuid(), "corr-telemetry", "test");

        await decorator.WriteAsync(new DeviceId("CONVEYOR-01"), ConveyorProfile.Station3022.ScanDone, true, ctx, CancellationToken.None);
        await decorator.WriteAsync(new DeviceId("CONVEYOR-01"), ConveyorProfile.Station3026.Destination, (short)1, ctx, CancellationToken.None);

        var logs = logger.GetRecentInMemory(10);
        Assert.Contains(logs, l => l.StationId == "3022");
        Assert.Contains(logs, l => l.StationId == "3026");
    }

    private sealed class RecordingInteractionLogger : Devices.InteractionLogs.IDeviceInteractionLogger
    {
        private readonly System.Threading.Channels.Channel<Domain.Devices.DeviceInteractionEntry> _ch =
            System.Threading.Channels.Channel.CreateUnbounded<Domain.Devices.DeviceInteractionEntry>();

        public List<(Domain.Devices.DeviceInteractionType Type, string? StationId)> Entries { get; } = [];
        public System.Threading.Channels.ChannelReader<Domain.Devices.DeviceInteractionEntry> Reader => _ch.Reader;
        public long SuppressedCount => 0;

        public void Log(
            string deviceId,
            Domain.Devices.DeviceInteractionType interactionType,
            Domain.Devices.InteractionDirection direction,
            Domain.Devices.InteractionStatus status,
            int durationMs = 0,
            string? stationId = null,
            string? correlationId = null,
            string? payloadSummary = null,
            string? detail = null,
            string? barcode = null,
            string? rawData = null) => Entries.Add((interactionType, stationId));

        public void Log(Domain.Devices.DeviceInteractionEntry entry) => Entries.Add((entry.InteractionType, entry.StationId));
        public IReadOnlyList<Domain.Devices.DeviceInteractionEntry> GetRecentInMemory(int count = 50) => [];
    }

    private static DeviceSideEffectDispatch CreateDispatch(string operationKey, string payloadJson) =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "CONVEYOR-01",
            operationKey,
            payloadJson,
            Guid.NewGuid().ToString("N"),
            1,
            "test-epoch",
            DateTimeOffset.UtcNow);

    private sealed class RecordingDeviceIo : IDeviceIo
    {
        public List<(string Key, object? Value)> Writes { get; } = [];
        public List<string> Reads { get; } = [];
        public List<string> Invokes { get; } = [];
        public Dictionary<string, string?> StringReads { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, object> ConfiguredReads { get; } = new(StringComparer.Ordinal);
        public List<DeviceChange> QueuedChanges { get; } = [];
        public Queue<List<DeviceChange>> ConveyorSubscriptions { get; } = new();
        public bool UseContinuousConveyorSubscription { get; init; }
        public Channel<DeviceChange> ContinuousConveyorChanges { get; } = Channel.CreateUnbounded<DeviceChange>();
        public Channel<DeviceChange> IndependentPlcChanges { get; } = Channel.CreateUnbounded<DeviceChange>();
        public Func<DevicePointKey, CancellationToken, Task>? BeforeReadAsync { get; set; }
        public Func<DevicePointKey, DeviceQuality>? ReadQuality { get; init; }
        public Action? OnIndependentPlcSubscribe { get; init; }
        private bool _independentPlcSubscribed;
        public Action? OnConveyorSubscriptionsExhausted { get; init; }
        public double NextDoubleRead { get; init; }
        public bool FailWeightRead { get; init; }
        public HashSet<DevicePointKey> HighReads { get; } = [];
        public string? RejectedWrite { get; init; }
        public Action? OnInvoke { get; set; }
        public Action? OnWrite { get; set; }

        public DeviceValue<T> Read<T>(DeviceId device, DevicePoint<T> point, DeviceIoOptions? options = null, CancellationToken cancellationToken = default)
        {
            Reads.Add(point.Key.Key);
            if (FailWeightRead && point.Key == ScaleProfile.Data.Weight.Key)
            {
                throw new DeviceIoException(DeviceIoFaultKind.Timeout, "Scale read timed out");
            }
            object? val = ConfiguredReads.TryGetValue(point.Key.Key, out var configured) ? configured : typeof(T) == typeof(double)
                ? NextDoubleRead
                : typeof(T) == typeof(string) && StringReads.TryGetValue(point.Key.Key, out var strVal)
                    ? strVal
                    : typeof(T) == typeof(bool) ? HighReads.Contains(point.Key) : default(T);
            return new DeviceValue<T>((T)val!, ReadQuality?.Invoke(point.Key) ?? DeviceQuality.Good,
                DeviceFreshness.Fresh, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, null);
        }

        public ValueTask<DeviceValue<T>> ReadAsync<T>(DeviceId device, DevicePoint<T> point, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(device, point, null, cancellationToken));

        public async ValueTask<DeviceValue<T>> ReadAsync<T>(DeviceId device, DevicePoint<T> point, DeviceIoOptions options, CancellationToken cancellationToken = default)
        {
            if (BeforeReadAsync is not null)
            {
                await BeforeReadAsync(point.Key, cancellationToken);
            }
            var read = Read(device, point, options, cancellationToken);
            // 模拟统一 I/O 将启动扫描的高电平样本发布到已登记的观察流。
            if (_independentPlcSubscribed && options.ReadMode == ReadMode.RequireFresh && read.Value is true)
            {
                await IndependentPlcChanges.Writer.WriteAsync(new DeviceChange(device, point.Key, true,
                    read.Quality, read.Freshness, read.SourceTimestamp, read.ReceivedAt, read.ConnectionEpoch, read.Version), cancellationToken);
            }
            return read;
        }

        public DeviceWriteResult Write<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, DeviceIoOptions? options = null, CancellationToken cancellationToken = default)
        {
            Writes.Add((point.Key.Key, value));
            OnWrite?.Invoke();
            var status = point.Key.Key == RejectedWrite
                ? DeviceTransportStatus.ProtocolRejected : DeviceTransportStatus.ProtocolSucceeded;
            return new DeviceWriteResult(status, null, DateTimeOffset.UtcNow);
        }

        public ValueTask<DeviceWriteResult> WriteAsync<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Write(device, point, value, context, null, cancellationToken));

        public ValueTask<DeviceWriteResult> WriteAsync<T>(DeviceId device, DevicePoint<T> point, T value, DeviceIoContext context, DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Write(device, point, value, context, options, cancellationToken));

        public IDisposable Observe(DeviceId device, IReadOnlyCollection<DevicePointKey> points, Action<DeviceChange> callback, DeviceIoOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<DeviceChange> ObserveAsync(DeviceId device, IReadOnlyCollection<DevicePointKey> points, CancellationToken cancellationToken = default)
        {
            if (points.Contains(ConveyorProfile.Station3012.ScaleRequest.Key))
            {
                if (UseContinuousConveyorSubscription)
                {
                    return ContinuousConveyorChanges.Reader.ReadAllAsync(cancellationToken);
                }
                if (ConveyorSubscriptions.TryDequeue(out var changes))
                {
                    return StreamChanges(changes, complete: true, cancellationToken);
                }
                OnConveyorSubscriptionsExhausted?.Invoke();
            }
            if (points.Contains(PlcHandshakeProfile.Inspection.QrRequest.Key))
            {
                _independentPlcSubscribed = true;
                OnIndependentPlcSubscribe?.Invoke();
                foreach (var change in QueuedChanges)
                {
                    IndependentPlcChanges.Writer.TryWrite(change);
                }
                return IndependentPlcChanges.Reader.ReadAllAsync(cancellationToken);
            }
            return StreamChanges(QueuedChanges, complete: false, cancellationToken);
        }

        public IAsyncEnumerable<DeviceChange> ObserveAsync(DeviceId device, IReadOnlyCollection<DevicePointKey> points, DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            StreamChanges(QueuedChanges, complete: false, cancellationToken);

        public DeviceInvokeResult<TResponse> Invoke<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, DeviceIoOptions? options = null, CancellationToken cancellationToken = default)
        {
            Invokes.Add(operation.Key);
            OnInvoke?.Invoke();
            object? val = typeof(TResponse) == typeof(double) ? NextDoubleRead : default(TResponse);
            return new DeviceInvokeResult<TResponse>(DeviceTransportStatus.ProtocolSucceeded, (TResponse)val!, null, DateTimeOffset.UtcNow);
        }

        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Invoke(device, operation, request, context, null, cancellationToken));

        public ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(DeviceId device, DeviceOperation<TRequest, TResponse> operation, TRequest request, DeviceIoContext context, DeviceIoOptions options, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Invoke(device, operation, request, context, options, cancellationToken));

        private static async IAsyncEnumerable<DeviceChange> StreamChanges(
            List<DeviceChange> changes,
            bool complete,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var change in changes)
            {
                yield return change;
            }
            if (complete)
            {
                yield break;
            }
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    [Fact]
    public async Task Early_reset_does_not_rearm_camera_or_delay_other_station()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var scan = ConveyorProfile.Station3011.ScanRequest.Key;
        var scale = ConveyorProfile.Station3012.ScaleRequest.Key;
        var now = DateTimeOffset.UtcNow;
        var low = new DeviceChange(new DeviceId("CONVEYOR-01"), scan, false, DeviceQuality.Good,
            DeviceFreshness.Fresh, now, now, 1, 1);
        var source = System.Threading.Channels.Channel.CreateUnbounded<DeviceChange>();
        var checkpoints = new WritebackCheckpoint();
        var active = new Dictionary<string, Guid> { [scan.Key] = Guid.NewGuid() };
        await using var changes = ConveyorHandshake.ConfirmResetsAsync(source.Reader.ReadAllAsync(), active,
            checkpoints, timeout.Token).GetAsyncEnumerator();
        source.Writer.TryWrite(low);
        source.Writer.TryWrite(low with { Point = scale, Value = true });
        Assert.True(await changes.MoveNextAsync());
        Assert.Equal(scale, changes.Current.Point);
        source.Writer.TryWrite(low with { Value = true });
        Assert.True(await changes.MoveNextAsync());
        Assert.True((bool)changes.Current.Value!);
        source.Writer.TryWrite(low);
        checkpoints.Completed = true;
        Assert.True(await changes.MoveNextAsync());
        Assert.Equal(low, changes.Current);
    }

    [Fact]
    public async Task Early_reset_keeps_deferred_low_until_writeback_completes_even_after_high_bounce()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var scan = ConveyorProfile.Station3011.ScanRequest.Key;
        var now = DateTimeOffset.UtcNow;
        var low = new DeviceChange(new DeviceId("CONVEYOR-01"), scan, false, DeviceQuality.Good,
            DeviceFreshness.Fresh, now, now, 1, 1);
        var source = System.Threading.Channels.Channel.CreateUnbounded<DeviceChange>();
        var checkpoints = new WritebackCheckpoint();
        var active = new Dictionary<string, Guid> { [scan.Key] = Guid.NewGuid() };
        await using var changes = ConveyorHandshake.ConfirmResetsAsync(source.Reader.ReadAllAsync(), active,
            checkpoints, timeout.Token).GetAsyncEnumerator();
        source.Writer.TryWrite(low);
        source.Writer.TryWrite(low with { Value = true });
        Assert.True(await changes.MoveNextAsync());
        Assert.True((bool)changes.Current.Value!);
        checkpoints.Completed = true;
        Assert.True(await changes.MoveNextAsync());
        Assert.Equal(low, changes.Current);
    }

    [Fact]
    public async Task RestartWithHighRequestRestoresTraceForResetWithoutLoggingAnotherArrival()
    {
        var cycleId = Guid.NewGuid();
        var point = ConveyorProfile.Station3012.ScaleRequest.Key;
        var now = DateTimeOffset.UtcNow;
        var high = new DeviceChange(new DeviceId("CONVEYOR-01"), point, true,
            DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1);
        var io = new RecordingDeviceIo();
        io.ConveyorSubscriptions.Enqueue([high, high with { Value = false }]);
        var checkpoint = new WritebackCheckpoint { Completed = true, Restored = [new(point.Key, true, cycleId)] };
        var (signals, logs) = await RunArrivalScenarioAsync(io, new InspectionRuntimeOptions(), checkpoint);

        var reset = Assert.Single(signals);
        Assert.Equal(InspectionSignalKinds.ConveyorReset, reset.Kind);
        Assert.Equal(cycleId, reset.CycleId);
        var log = Assert.Single(logs);
        Assert.Equal(DeviceInteractionType.HandshakeClear, log.InteractionType);
        Assert.Equal(TraceRegistry.FormatTraceId("3012", cycleId), log.CorrelationId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentPlcArrivalAndCameraResultShareTrace(bool highAtStartup)
    {
        var now = DateTimeOffset.UtcNow;
        var plc = new DeviceId("PLC-01");
        var high = new DeviceChange(plc, PlcHandshakeProfile.Inspection.QrRequest.Key, true,
            DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1);
        var io = new RecordingDeviceIo { QueuedChanges = { high } };
        if (highAtStartup) io.HighReads.Add(high.Point);
        var (signals, logs) = await RunArrivalScenarioAsync(io,
            new InspectionRuntimeOptions { PlcDeviceId = plc.Value }, cameraResult: true);

        Assert.Equal(new[] { InspectionSignalKinds.QrRequest, InspectionSignalKinds.QrResult }, signals.Select(s => s.Kind));
        var traceId = TraceRegistry.FormatTraceId("3011", signals[0].CycleId!.Value);
        Assert.Equal(2, logs.Count);
        Assert.All(logs, log => Assert.Equal(traceId, log.CorrelationId));
        Assert.Contains(logs, log => log.InteractionType == DeviceInteractionType.ArrivalRequest &&
            log.DeviceId == plc.Value && log.RawData!.Contains(high.Point.Key, StringComparison.Ordinal));
    }

    [Fact]
    public async Task IndependentPlcRetriesInitialFailureWithSameCycleAndCommand()
    {
        var io = new RecordingDeviceIo();
        io.HighReads.Add(PlcHandshakeProfile.Inspection.QrRequest.Key);
        var coordinator = new RecordingProductionCoordinator { FailFirstSubmission = true };
        var (signals, logs) = await RunArrivalScenarioAsync(io,
            new InspectionRuntimeOptions { PlcDeviceId = "PLC-01" }, coordinator: coordinator);

        Assert.Equal(2, signals.Length);
        Assert.NotNull(signals[0].CycleId);
        Assert.Equal(signals[0], signals[1]);
        Assert.Equal(coordinator.Submitted[0].CommandId, coordinator.Submitted[1].CommandId);
        var arrival = Assert.Single(logs);
        Assert.Equal(TraceRegistry.FormatTraceId("3011", signals[0].CycleId!.Value), arrival.CorrelationId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentPlcWithdrawsFailedArrivalWhileAnotherPointStillAdvances(bool duringStartup)
    {
        var plc = new DeviceId("PLC-01");
        var now = DateTimeOffset.UtcNow;
        var pickHigh = new DeviceChange(plc, PlcHandshakeProfile.Inspection.PickRequest.Key, true,
            DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1);
        var qrHigh = pickHigh with { Point = PlcHandshakeProfile.Inspection.QrRequest.Key };
        var scanPaused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scanFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var io = new RecordingDeviceIo
        {
            BeforeReadAsync = async (point, token) =>
            {
                if (duringStartup && point == PlcHandshakeProfile.Inspection.Done.Key)
                {
                    scanPaused.TrySetResult();
                    await finishScan.Task.WaitAsync(token);
                }
                if (point == PlcHandshakeProfile.Inspection.PlaceDone.Key)
                {
                    scanFinished.TrySetResult();
                }
            },
            StringReads = { [PlcHandshakeProfile.Inspection.PickArea.Key.Key] = "Upper",
                [PlcHandshakeProfile.Inspection.PickBarcode.Key.Key] = "BOX-OLD" },
        };
        var oldKind = duringStartup ? InspectionSignalKinds.ScaleRequest : InspectionSignalKinds.PickRequest;
        var oldPoint = duringStartup ? pickHigh with { Point = PlcHandshakeProfile.Inspection.ScaleRequest.Key } : pickHigh;
        if (duringStartup) io.HighReads.Add(oldPoint.Point);
        var changes = io.IndependentPlcChanges;
        var firstFailure = new TaskCompletionSource<CommandSubmission>(TaskCreationOptions.RunContinuationsAsynchronously);
        var retryStarted = new TaskCompletionSource<CommandSubmission>(TaskCreationOptions.RunContinuationsAsynchronously);
        var qrAccepted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var accepted = new System.Collections.Concurrent.ConcurrentQueue<CommandSubmission>();
        var coordinator = new RecordingProductionCoordinator
        {
            BeforeSubmitAsync = async (command, token) =>
            {
                var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(command.PayloadJson, JsonOptions)!;
                if (intent.Kind == oldKind)
                {
                    if (firstFailure.TrySetResult(command))
                    {
                        throw new IOException("Temporary command store failure.");
                    }

                    retryStarted.TrySetResult(command);
                    try
                    {
                        await recovered.Task.WaitAsync(token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        oldCanceled.TrySetResult();
                        throw;
                    }
                }
                token.ThrowIfCancellationRequested();
                accepted.Enqueue(command);
                if (intent.Kind == InspectionSignalKinds.QrRequest) qrAccepted.TrySetResult();
            },
        };
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<TraceRegistry>().AddSingleton<IDeviceInteractionLogger, DeviceInteractionLogger>()
            .BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions { PlcDeviceId = plc.Value }),
            Options.Create(new InspectionHardwareOptions()), NullLogger<InspectionOrchestrationWorker>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(CancellationToken.None);
        try
        {
            if (duringStartup)
            {
                await scanPaused.Task.WaitAsync(timeout.Token);
            }
            else
            {
                await changes.Writer.WriteAsync(oldPoint, timeout.Token);
            }
            var first = await firstFailure.Task.WaitAsync(timeout.Token);
            var retry = await retryStarted.Task.WaitAsync(timeout.Token);
            Assert.Equal(first, retry);
            Assert.True(retry.CancelBeforeAcceptance);
            await changes.Writer.WriteAsync(oldPoint with { Value = false, Freshness = DeviceFreshness.Stale }, timeout.Token);
            await changes.Writer.WriteAsync(qrHigh, timeout.Token);
            await qrAccepted.Task.WaitAsync(timeout.Token);
            Assert.False(oldCanceled.Task.IsCompleted);

            await changes.Writer.WriteAsync(oldPoint with { Value = false }, timeout.Token);
            await oldCanceled.Task.WaitAsync(timeout.Token);
            recovered.SetResult();
            Assert.False(duringStartup && scanFinished.Task.IsCompleted);
            finishScan.SetResult();
            await scanFinished.Task.WaitAsync(timeout.Token);

            var traceId = TraceRegistry.FormatTraceId(duringStartup ? "3012" : "3028",
                JsonSerializer.Deserialize<InspectionSignalIntent>(first.PayloadJson, JsonOptions)!.CycleId!.Value);
            Assert.Single(provider.GetRequiredService<IDeviceInteractionLogger>().GetRecentInMemory(),
                log => log.CorrelationId == traceId && log.InteractionType == DeviceInteractionType.ArrivalRequest);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        var dispatched = Assert.Single(accepted);
        Assert.Equal(InspectionSignalKinds.QrRequest,
            JsonSerializer.Deserialize<InspectionSignalIntent>(dispatched.PayloadJson, JsonOptions)!.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentPlcPausesUnacceptedArrivalAcrossObservationFailure(bool highAfterReconnect)
    {
        var plc = new DeviceId("PLC-01");
        var now = DateTimeOffset.UtcNow;
        var pick = new DeviceChange(plc, PlcHandshakeProfile.Inspection.PickRequest.Key, true,
            DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1);
        var sessionCount = 0;
        var resubscribed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var serviceRecovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retryStarted = new TaskCompletionSource<CommandSubmission>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumed = new TaskCompletionSource<CommandSubmission>(TaskCreationOptions.RunContinuationsAsynchronously);
        var qrAccepted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var accepted = new System.Collections.Concurrent.ConcurrentQueue<CommandSubmission>();
        var io = new RecordingDeviceIo
        {
            OnIndependentPlcSubscribe = () =>
            {
                if (Interlocked.Increment(ref sessionCount) == 2) resubscribed.TrySetResult();
            },
            BeforeReadAsync = (point, _) => point == PlcHandshakeProfile.Inspection.DoneDecision.Key
                ? Task.FromException(new DeviceIoException(DeviceIoFaultKind.Timeout, "PLC result point is unavailable."))
                : Task.CompletedTask,
            StringReads = { [PlcHandshakeProfile.Inspection.PickArea.Key.Key] = "Upper",
                [PlcHandshakeProfile.Inspection.PickBarcode.Key.Key] = "BOX-HELD" },
        };
        var pickAttempts = 0;
        var coordinator = new RecordingProductionCoordinator
        {
            BeforeSubmitAsync = async (command, token) =>
            {
                var intent = JsonSerializer.Deserialize<InspectionSignalIntent>(command.PayloadJson, JsonOptions)!;
                if (intent.Kind == InspectionSignalKinds.PickRequest)
                {
                    var attempt = Interlocked.Increment(ref pickAttempts);
                    if (attempt == 1)
                    {
                        throw new IOException("Temporary command store failure.");
                    }
                    if (attempt == 2)
                    {
                        retryStarted.TrySetResult(command);
                        try
                        {
                            await serviceRecovered.Task.WaitAsync(token);
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            pendingCanceled.TrySetResult();
                            throw;
                        }
                    }
                }
                token.ThrowIfCancellationRequested();
                accepted.Enqueue(command);
                if (intent.Kind == InspectionSignalKinds.PickRequest) resumed.TrySetResult(command);
                if (intent.Kind == InspectionSignalKinds.QrRequest) qrAccepted.TrySetResult();
            },
        };
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(io)
            .AddSingleton<TraceRegistry>().AddSingleton<IDeviceInteractionLogger, DeviceInteractionLogger>()
            .BuildServiceProvider();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator,
            Options.Create(new InspectionRuntimeOptions { PlcDeviceId = plc.Value }),
            Options.Create(new InspectionHardwareOptions()), NullLogger<InspectionOrchestrationWorker>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var changes = io.IndependentPlcChanges.Writer;
        await worker.StartAsync(CancellationToken.None);
        try
        {
            await changes.WriteAsync(pick, timeout.Token);
            var previous = await retryStarted.Task.WaitAsync(timeout.Token);
            await changes.WriteAsync(pick with { Point = PlcHandshakeProfile.Inspection.Done.Key }, timeout.Token);
            await pendingCanceled.Task.WaitAsync(timeout.Token);

            // 观察空窗内 PLC 改变电平，只在重订阅后的可信样本中得到该电平。
            var latestLevel = pick with { Value = highAfterReconnect, ConnectionEpoch = 2 };
            Assert.False(resubscribed.Task.IsCompleted);
            serviceRecovered.SetResult();
            await resubscribed.Task.WaitAsync(timeout.Token);
            Assert.False(resumed.Task.IsCompleted);

            await changes.WriteAsync(latestLevel with { Value = true, Freshness = DeviceFreshness.Stale }, timeout.Token);
            await changes.WriteAsync(latestLevel with { Point = PlcHandshakeProfile.Inspection.QrRequest.Key, Value = true }, timeout.Token);
            await qrAccepted.Task.WaitAsync(timeout.Token);
            Assert.False(resumed.Task.IsCompleted);

            await changes.WriteAsync(latestLevel, timeout.Token);
            if (highAfterReconnect)
            {
                Assert.Equal(previous, await resumed.Task.WaitAsync(timeout.Token));
            }
            else
            {
                // 用后续上升沿作为处理屏障，确认旧周期已被低电平结束。
                await changes.WriteAsync(latestLevel with { Value = true }, timeout.Token);
                var next = await resumed.Task.WaitAsync(timeout.Token);
                Assert.NotEqual(previous.CommandId, next.CommandId);
                Assert.DoesNotContain(accepted, command => command.CommandId == previous.CommandId);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.Equal(3, pickAttempts);
        Assert.Equal(2, accepted.Count);
    }

    [Theory]
    [InlineData("Upper", "3028", false)]
    [InlineData("Lower", "3032", false)]
    [InlineData("Upper", "3028", true)]
    [InlineData("Lower", "3032", true)]
    public async Task IndependentPlcPickArrivalRecordsRawAreaAndBarcode(string area, string station, bool highAtStartup)
    {
        const string rawBarcode = "BOX-PICK  ";
        var plc = new DeviceId("PLC-01");
        var point = PlcHandshakeProfile.Inspection.PickRequest.Key;
        var now = DateTimeOffset.UtcNow;
        var high = new DeviceChange(plc, point, true, DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1);
        var io = new RecordingDeviceIo
        {
            QueuedChanges = { high },
            StringReads = { [PlcHandshakeProfile.Inspection.PickArea.Key.Key] = area,
                [PlcHandshakeProfile.Inspection.PickBarcode.Key.Key] = rawBarcode },
        };
        if (highAtStartup) io.HighReads.Add(point);
        var (signals, logs) = await RunArrivalScenarioAsync(io, new InspectionRuntimeOptions { PlcDeviceId = plc.Value },
            decorateIo: true);

        var request = Assert.Single(signals);
        Assert.Equal(InspectionSignalKinds.PickRequest, request.Kind);
        Assert.Equal(area, request.Area);
        Assert.Equal(rawBarcode, request.Barcode);
        var traceId = TraceRegistry.FormatTraceId(station, request.CycleId!.Value);
        Assert.Equal(3, logs.Count);
        Assert.All(logs, log =>
        {
            Assert.Equal(plc.Value, log.DeviceId);
            Assert.Equal(station, log.StationId);
            Assert.Equal(traceId, log.CorrelationId);
        });
        Assert.Equal(DeviceInteractionType.ArrivalRequest, logs[^1].InteractionType);
        using var areaSnapshot = JsonDocument.Parse(logs[1].RawData!);
        Assert.Equal("Inspection.PickArea", areaSnapshot.RootElement.GetProperty("pointKey").GetString());
        Assert.Equal(area, areaSnapshot.RootElement.GetProperty("value").GetString());
        using var barcodeSnapshot = JsonDocument.Parse(logs[0].RawData!);
        Assert.Equal("Inspection.PickBarcode", barcodeSnapshot.RootElement.GetProperty("pointKey").GetString());
        Assert.Equal(rawBarcode, barcodeSnapshot.RootElement.GetProperty("value").GetString());
        Assert.Equal(rawBarcode.Trim(), logs[0].Barcode);
    }

    [Fact]
    public async Task LateWritebackDoesNotAttachOldBarcodeToNextArrival()
    {
        var registry = new TraceRegistry();
        var logger = new DeviceInteractionLogger(registry);
        var io = new RecordingDeviceIo();
        var dispatcher = new DeviceIoSideEffectDispatcher(
            new TelemetryDeviceIoDecorator(io, logger, registry),
            stationHandlers: [new Station3011WriteScanResultHandler(logger)], interactionLogger: logger);
        var firstCycle = Guid.NewGuid();
        var firstTrace = registry.CreateTraceId("3011", firstCycle);
        string? secondTrace = null;
        io.OnWrite = () =>
        {
            if (secondTrace is null)
            {
                registry.Close("3011", firstTrace);
                secondTrace = registry.CreateTraceId("3011");
            }
        };

        var dispatch = CreateDispatch("PlcHandshake.V1:Operation.WriteQrResult",
            JsonSerializer.Serialize(new { cycleId = firstCycle, barcode = "BOX-A", success = true }, JsonOptions));
        var result = await dispatcher.DispatchAsync(dispatch, CancellationToken.None);
        Assert.Equal(SideEffectOutcome.Succeeded, result.Outcome);
        Assert.NotNull(secondTrace);
        Assert.Empty(registry.GetAliasesByTraceId(secondTrace));
        Assert.DoesNotContain(logger.GetRecentInMemory(), log => log.CorrelationId == secondTrace);
    }

    private static async Task<(InspectionSignalIntent[] Signals, IReadOnlyList<DeviceInteractionEntry> Logs)> RunArrivalScenarioAsync(
        RecordingDeviceIo io, InspectionRuntimeOptions options, IConveyorCheckpointReader? checkpoint = null,
        bool cameraResult = false, bool decorateIo = false, RecordingProductionCoordinator? coordinator = null)
    {
        using var provider = new ServiceCollection().AddSingleton<IDeviceIo>(services => decorateIo
                ? new TelemetryDeviceIoDecorator(io, services.GetRequiredService<IDeviceInteractionLogger>(), services.GetRequiredService<TraceRegistry>())
                : io)
            .AddSingleton<TraceRegistry>().AddSingleton<IDeviceInteractionLogger, DeviceInteractionLogger>()
            .AddSingleton<IConveyorCheckpointReader>(_ => checkpoint ?? new WritebackCheckpoint { Completed = true })
            .BuildServiceProvider();
        coordinator ??= new RecordingProductionCoordinator();
        var submitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.OnSubmit = () => submitted.TrySetResult();
        using var worker = new InspectionOrchestrationWorker(provider, coordinator, Options.Create(options),
            Options.Create(new InspectionHardwareOptions()), NullLogger<InspectionOrchestrationWorker>.Instance);
        await worker.StartAsync(CancellationToken.None);
        try
        {
            await submitted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (cameraResult)
            {
                var cycleId = JsonSerializer.Deserialize<InspectionSignalIntent>(coordinator.Submitted[0].PayloadJson, JsonOptions)!.CycleId;
                var dispatch = CreateDispatch("CodeReader.V1:Operation.Trigger", JsonSerializer.Serialize(new { qrCycleId = cycleId }, JsonOptions));
                var failed = new SideEffectDispatchResult(Guid.NewGuid(), dispatch.DispatchId, dispatch.EffectId,
                    dispatch.CommandId, SideEffectOutcome.RemoteFailed, DateTimeOffset.UtcNow, null, null);
                await worker.OnSideEffectCompletedAsync(dispatch, failed, CancellationToken.None);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
        return (coordinator.Submitted.Select(item => JsonSerializer.Deserialize<InspectionSignalIntent>(item.PayloadJson, JsonOptions)!).ToArray(),
            provider.GetRequiredService<IDeviceInteractionLogger>().GetRecentInMemory());
    }

    private sealed class WritebackCheckpoint : IConveyorCheckpointReader
    {
        public bool Completed { get; set; }
        public IReadOnlyList<ConveyorCheckpoint> Restored { get; init; } = [];
        public ValueTask<IReadOnlyList<ConveyorCheckpoint>> ReadAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(Restored);
        public ValueTask<bool> HasWritebackAsync(Guid requestId, Guid resultId, string intentType, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Completed);
    }

    private sealed class RecordingProductionCoordinator : IProductionCoordinator
    {
        public List<CommandSubmission> Submitted { get; } = [];
        public Action? OnSubmit { get; set; }
        public bool FailFirstSubmission { get; init; }
        public Func<CommandSubmission, CancellationToken, ValueTask>? BeforeSubmitAsync { get; init; }

        public async ValueTask<CommandReceipt> SubmitAsync(CommandSubmission submission, CancellationToken cancellationToken)
        {
            int attempt;
            lock (Submitted)
            {
                Submitted.Add(submission);
                attempt = Submitted.Count;
            }
            if (FailFirstSubmission && attempt == 1)
            {
                throw new IOException("Temporary command store failure.");
            }
            if (BeforeSubmitAsync is not null)
            {
                await BeforeSubmitAsync(submission, cancellationToken);
            }
            OnSubmit?.Invoke();
            return new CommandReceipt(
                submission.CommandId,
                submission.CorrelationId,
                ProductionCommandStatus.Accepted,
                DateTimeOffset.UtcNow,
                1,
                false);
        }

        public ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<ProductionCommand?>(null);

        public ValueTask<CommandExecutionResult> ExecuteCommandAsync(Guid commandId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask RecordOutcomeAsync(Guid commandId, CommandExecutionResult result, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask RecordSideEffectResultAsync(SideEffectDispatchResult result, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubLedgerRepository(string bindingProfileJson) : IDeviceLedgerRepository
    {
        public ValueTask<DeviceLedgerDraft?> FindAsync(string deviceId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<DeviceLedgerDraft?>(new DeviceLedgerDraft(
                deviceId,
                deviceId,
                "Conveyor",
                "Conveyor.V1",
                "OpcUa",
                "{}",
                bindingProfileJson,
                null,
                true,
                "Critical",
                1,
                1,
                null,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));

        public ValueTask<DeviceLedgerPage> ReadPageAsync(DeviceLedgerQuery query, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public ValueTask SaveDraftAsync(DeviceLedgerDraft draft, long? expectedVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public ValueTask StageCandidateAsync(CandidateActivationIdentity identity, long expectedVersion, IReadOnlyList<DeviceConfigAsset> assets, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public ValueTask CommitDecisionAsync(CandidateActivationIdentity identity, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public ValueTask ConfirmCommitAsync(CandidateActivationIdentity identity, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public ValueTask AbortPreparedAsync(string deviceId, string activationId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public ValueTask<IReadOnlyList<DeviceLedgerDraft>> GetPendingActivationsAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public ValueTask ActivateAsync(string deviceId, long expectedVersion, string configurationSha256, IReadOnlyList<DeviceConfigAsset> activationAssets, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public ValueTask<int?> GetActiveRevisionAsync(string deviceId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public ValueTask DiscardDraftAsync(string deviceId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubSystemConfigReader(string? rawValue) : ISystemConfigReader
    {
        public ValueTask<string?> GetValueAsync(string code, CancellationToken cancellationToken) =>
            ValueTask.FromResult(rawValue);

        public ValueTask<T?> GetValueAsync<T>(string code, CancellationToken cancellationToken) where T : struct
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                return ValueTask.FromResult<T?>(null);
            }
            return ValueTask.FromResult((T?)Convert.ChangeType(rawValue, typeof(T), System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public async Task Station3012Handlers_WriteAndClear_LogCorrelationIdAndNgReason()
    {
        var io = new RecordingDeviceIo();
        var registry = new TraceRegistry();
        var interactionLogger = new DeviceInteractionLogger(registry);
        var traceId = registry.CreateTraceId("3012");
        var writeHandler = new Station3012WriteScaleResultHandler(interactionLogger);
        var clearHandler = new Station3012ClearHandshakeHandler(interactionLogger);

        const string barcode = "RF2667162761573";
        const string ngReason = "Weight 19.07 kg deviates -6.9756% from nominal 20.5 kg and exceeds ±5% per policy system-config.";

        var writeDispatch = CreateDispatch(
            "Conveyor.V1:Operation.Station3012WriteScaleResult",
            JsonSerializer.Serialize(new
            {
                resultSeq = 10L,
                decision = "Ng",
                reason = ngReason,
                barcode,
            }));

        var writeResult = await writeHandler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            writeDispatch,
            new DeviceIoContext(Guid.NewGuid(), barcode, "test:write"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, writeResult.Outcome);

        var clearDispatch = CreateDispatch("Conveyor.V1:Operation.Station3012ClearHandshake", "{}");
        var clearResult = await clearHandler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            clearDispatch,
            new DeviceIoContext(Guid.NewGuid(), barcode, "test:clear"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, clearResult.Outcome);

        var logs = interactionLogger.GetRecentInMemory(10);
        var writeLog = Assert.Single(logs, l => l.InteractionType == DeviceInteractionType.ResultWriteback);
        Assert.Equal("3012", writeLog.StationId);
        Assert.Equal(traceId, writeLog.CorrelationId);
        Assert.Equal(barcode, writeLog.Barcode);
        Assert.Equal(InteractionStatus.Success, writeLog.Status);
        Assert.Contains("NG(2)", writeLog.Detail);
        Assert.Contains(ngReason, writeLog.Detail);

        var clearLog = Assert.Single(logs, l => l.InteractionType == DeviceInteractionType.HandshakeClear);
        Assert.Equal("3012", clearLog.StationId);
        Assert.Equal(traceId, clearLog.CorrelationId);
        Assert.Equal(barcode, clearLog.Barcode);
        Assert.Equal(InteractionStatus.Success, clearLog.Status);
    }

    [Fact]
    public async Task Station3011Handlers_WriteAndClear_LogCorrelationIdAndStatus()
    {
        var io = new RecordingDeviceIo();
        var registry = new TraceRegistry();
        var interactionLogger = new DeviceInteractionLogger(registry);
        var traceId = registry.CreateTraceId("3011");
        var writeHandler = new Station3011WriteScanResultHandler(interactionLogger);
        var clearHandler = new Station3011ClearHandshakeHandler(interactionLogger);

        const string barcode = "RF2667162761573";

        var writeDispatch = CreateDispatch(
            "Conveyor.V1:Operation.Station3011WriteScanResult",
            JsonSerializer.Serialize(new
            {
                resultSeq = 11L,
                barcode,
                success = true,
                grossWeight = 20.5,
                netWeight = 18.7,
            }));

        var writeResult = await writeHandler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            writeDispatch,
            new DeviceIoContext(Guid.NewGuid(), barcode, "test:write3011"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, writeResult.Outcome);

        var clearDispatch = CreateDispatch("Conveyor.V1:Operation.Station3011ClearHandshake", "{}");
        var clearResult = await clearHandler.HandleAsync(
            new DeviceId("CONVEYOR-01"),
            clearDispatch,
            new DeviceIoContext(Guid.NewGuid(), barcode, "test:clear3011"),
            new DispatchEvidence(),
            io,
            CancellationToken.None);

        Assert.Equal(SideEffectOutcome.Succeeded, clearResult.Outcome);

        var logs = interactionLogger.GetRecentInMemory(10);
        var writeLog = Assert.Single(logs, l => l.InteractionType == DeviceInteractionType.ResultWriteback);
        Assert.Equal("3011", writeLog.StationId);
        Assert.Equal(traceId, writeLog.CorrelationId);
        Assert.Equal(barcode, writeLog.Barcode);
        Assert.Equal(InteractionStatus.Success, writeLog.Status);
        Assert.Contains("OK/ScanDone", writeLog.Detail);

        var clearLog = Assert.Single(logs, l => l.InteractionType == DeviceInteractionType.HandshakeClear);
        Assert.Equal("3011", clearLog.StationId);
        Assert.Equal(traceId, clearLog.CorrelationId);
        Assert.Equal(barcode, clearLog.Barcode);
        Assert.Equal(InteractionStatus.Success, clearLog.Status);
    }

    [Fact]
    public async Task LateQrRejectionDoesNotAttachToNextArrival()
    {
        var registry = new TraceRegistry();
        var logger = new DeviceInteractionLogger(registry);
        var firstCycle = Guid.NewGuid();
        var firstTrace = registry.CreateTraceId("3011", firstCycle);
        registry.Close("3011", firstTrace);
        var secondTrace = registry.CreateTraceId("3011");

        var executor = new InspectionProcessSignalCommandExecutor(
            new RejectingInspectionRepository(),
            new StubProductionRepository(),
            new ConfiguredWeightJudgmentPolicyProvider(Options.Create(new InspectionWeightPolicyOptions())),
            new ConfiguredRoutingPolicyProvider(Options.Create(new InspectionRoutingPolicyOptions())),
            Options.Create(new InspectionRuntimeOptions { PlcDeviceId = "CONVEYOR-01", CameraDeviceId = "CAM-01" }),
            new FixedVersionClock(),
            TimeProvider.System,
            interactionLogger: logger);

        var command = ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.InspectionProcessSignal,
            JsonSerializer.Serialize(new InspectionSignalIntent(
                InspectionSignalKinds.QrResult,
                Code: "NoRead",
                Quality: DeviceQuality.Bad.ToString(),
                Freshness: DeviceFreshness.Fresh.ToString(),
                CycleId: firstCycle), JsonOptions),
            "hash",
            "system:inspection",
            Guid.NewGuid().ToString("N"),
            "late-qr-reject",
            null,
            DateTimeOffset.UtcNow);

        await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.DoesNotContain(logger.GetRecentInMemory(), log => log.CorrelationId == secondTrace);
    }

    [Fact]
    public async Task IndependentPlcPickArrivalWithUnknownAreaUsesShortStationFallback()
    {
        var plc = new DeviceId("PLC-01");
        var point = PlcHandshakeProfile.Inspection.PickRequest.Key;
        var now = DateTimeOffset.UtcNow;
        var high = new DeviceChange(plc, point, true, DeviceQuality.Good, DeviceFreshness.Fresh, now, now, 1, 1);
        var io = new RecordingDeviceIo
        {
            QueuedChanges = { high },
            StringReads = { [PlcHandshakeProfile.Inspection.PickArea.Key.Key] = "UnknownArea" },
        };

        var (_, logs) = await RunArrivalScenarioAsync(io, new InspectionRuntimeOptions { PlcDeviceId = plc.Value });
        Assert.Contains(logs, log => log.StationId == "Pick" && log.InteractionType == DeviceInteractionType.ArrivalRequest);
    }

    private sealed class FixedVersionClock : IRuntimeVersionClock
    {
        private long _seq;
        public string ServerEpoch => "test-epoch";
        public long SnapshotVersion => _seq;
        public long LastStreamSequence => _seq;
        public (long SnapshotVersion, long StreamSequence) Advance() => (++_seq, _seq);
    }

    private sealed class StubProductionRepository : IProductionRepository
    {
        public ValueTask<PalletStation?> FindPalletStationAsync(string palletStationId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<PalletStation?>(null);
        public ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PalletStation>>([]);
        public ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<PalletCycle?>(null);
        public ValueTask<PalletCyclePage> ReadCompletedPalletCyclesAsync(int page, int pageSize, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new PalletCyclePage([], page, pageSize, 0, []));
        public ValueTask RegisterPalletStationAsync(PalletStation station, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
        public ValueTask StartPalletCycleAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
        public ValueTask UpdatePalletStationAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    private sealed class RejectingInspectionRepository : IInspectionRepository
    {
        public ConveyorArrivalCycle? Arrival { get; set; }

        /// <summary>多周期/多箱测试用：按（工位键, 周期 ID）保存历史与活动周期。</summary>
        public Dictionary<(string StationPoint, Guid CycleId), ConveyorArrivalCycle> Arrivals { get; } = [];

        public List<ConveyorArrivalCycle> UpdatedArrivals { get; } = [];

        public ArrivalHandshakeResetState ResetState { get; set; } = ArrivalHandshakeResetState.NotDispatched;

        /// <summary>前 N 次机械手占用判断返回忙：用于验证忙转闲后无需新边沿即可继续重试。</summary>
        public int BusyChecks { get; set; }

        /// <summary>运行期 Unknown 建案测试：按任务 ID 返回的取料任务。</summary>
        public PickTask? PickTaskToFind { get; set; }

        public Guid LastMarkedUnknownTaskId { get; private set; }

        public ValueTask<ConveyorArrivalCycle?> FindArrivalCycleAsync(string stationPoint, Guid cycleId, CancellationToken cancellationToken)
        {
            var key = ArrivalPointKeys.For(stationPoint);
            if (Arrivals.TryGetValue((key, cycleId), out var stored))
            {
                return ValueTask.FromResult<ConveyorArrivalCycle?>(stored);
            }
            return ValueTask.FromResult<ConveyorArrivalCycle?>(Arrival is { } arrival &&
                arrival.StationPoint == key && arrival.CycleId == cycleId ? arrival : null);
        }

        public ValueTask<ConveyorArrivalCycle> UpsertArrivalDataAsync(ConveyorArrivalCycle cycle, CancellationToken cancellationToken)
        {
            var key = (ArrivalPointKeys.For(cycle.StationPoint), cycle.CycleId);
            if (Arrivals.TryGetValue(key, out var existing))
            {
                return ValueTask.FromResult(existing);
            }
            Arrivals[key] = cycle;
            if (Arrival is { } current && current.CycleId == cycle.CycleId && current.StationPoint == cycle.StationPoint)
            {
                Arrival = cycle;
            }
            return ValueTask.FromResult(cycle);
        }

        public ValueTask UpdateArrivalCycleAsync(ConveyorArrivalCycle cycle, long expectedVersion, CancellationToken cancellationToken)
        {
            UpdatedArrivals.Add(cycle);
            var key = (ArrivalPointKeys.For(cycle.StationPoint), cycle.CycleId);
            if (Arrivals.ContainsKey(key))
            {
                Arrivals[key] = cycle;
            }
            if (Arrival is { } current && current.CycleId == cycle.CycleId)
            {
                Arrival = cycle;
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask<ConveyorArrivalCycle?> FindOpenArrivalCycleAsync(string stationPoint, CancellationToken cancellationToken)
        {
            var key = ArrivalPointKeys.For(stationPoint);
            var fromList = Arrivals.Values
                .Where(cycle => cycle.StationPoint == key &&
                    cycle.Status is not (ArrivalCycleStatus.Closed or ArrivalCycleStatus.Blocked))
                .OrderByDescending(cycle => cycle.UpdatedAt)
                .FirstOrDefault();
            if (fromList is not null)
            {
                return ValueTask.FromResult<ConveyorArrivalCycle?>(fromList);
            }
            return ValueTask.FromResult<ConveyorArrivalCycle?>(Arrival is { } arrival && arrival.StationPoint == key &&
                arrival.Status is not (ArrivalCycleStatus.Closed or ArrivalCycleStatus.Blocked) ? arrival : null);
        }

        public ValueTask<ConveyorArrivalCycle?> FindCurrentArrivalCycleByBarcodeAsync(string barcode, CancellationToken cancellationToken)
        {
            var fromList = Arrivals.Values
                .Where(cycle => string.Equals(cycle.Barcode, barcode, StringComparison.OrdinalIgnoreCase) &&
                    cycle.Status != ArrivalCycleStatus.Closed)
                .OrderByDescending(cycle => cycle.UpdatedAt)
                .FirstOrDefault();
            if (fromList is not null)
            {
                return ValueTask.FromResult<ConveyorArrivalCycle?>(fromList);
            }
            return ValueTask.FromResult<ConveyorArrivalCycle?>(Arrival is { } arrival &&
                string.Equals(arrival.Barcode, barcode, StringComparison.OrdinalIgnoreCase) &&
                arrival.Status != ArrivalCycleStatus.Closed ? arrival : null);
        }

        public ValueTask<ArrivalHandshakeResetState> GetArrivalHandshakeResetStateAsync(
            Guid cycleId, DateTimeOffset? pickDoneAt, string scope, CancellationToken cancellationToken) =>
            ValueTask.FromResult(ResetState);

        public ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken) => ValueTask.FromResult<BarcodeLabel?>(null);
        public ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken) => ValueTask.FromResult<BarcodeLabel?>(null);
        public ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitBarcodeLabelIdentityAsync(BarcodeLabel label, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new InspectionRejectionCommit(true, 1L));
        public ValueTask<bool> TryCommitScaleRequestAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitWeightResultAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitCompletionEvidenceAsync(BarcodeLabel? label, long? expectedVersion, InspectionEvent? orphanEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingRequestAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitRouteDecisionAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken, PalletCycleStart? cycleStart = null) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingCompletionAsync(BarcodeLabel? label, long? expectedVersion, InspectionEvent? orphanEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPickRequestAsync(PickTask task, BarcodeLabel label, long expectedFlowVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(PickTaskToFind?.Id == taskId ? PickTaskToFind : null);
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(BusyChecks-- > 0);
        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BarcodeLabel label, long expectedLabelVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken, PalletCycleStart? cycleStart = null) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BarcodeLabel flow, long expectedFlowVersion, RuntimeEventCursor cursor, RuntimeEventCursor stationCursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> MarkRobotTaskUnknownAsync(Guid taskId, bool isPickTask, string reason, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            LastMarkedUnknownTaskId = taskId;
            return ValueTask.FromResult(true);
        }
    }

    /// <summary>恢复工单建案记录替身：只实现运行期 Unknown 建案与去重所需方法。</summary>
    private sealed class RecordingRecoveryRepository : IRecoveryRepository
    {
        public List<RecoveryCase> Cases { get; } = [];

        public ValueTask<RecoveryCase?> FindCaseAsync(Guid caseId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Cases.FirstOrDefault(item => item.Id == caseId));

        public ValueTask<RecoveryCase?> FindOpenCaseForTargetAsync(
            RecoveryTargetKind targetKind, string targetId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Cases.FirstOrDefault(item =>
                item.TargetKind == targetKind && item.TargetId == targetId &&
                item.Status == RecoveryCaseStatus.Open));

        public ValueTask<RecoveryCase?> FindOpenCaseForTargetAsync(
            RecoveryTargetKind targetKind, string targetId, RecoveryReason reason, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Cases.FirstOrDefault(item =>
                item.TargetKind == targetKind && item.TargetId == targetId &&
                item.Reason == reason && item.Status == RecoveryCaseStatus.Open));

        public ValueTask<IReadOnlyList<RecoveryCase>> ReadOpenCasesAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<RecoveryCase>>(
                Cases.Where(item => item.Status == RecoveryCaseStatus.Open).ToArray());

        public ValueTask<RecoveryCasePage> ReadCasesAsync(RecoveryCaseQuery query, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new RecoveryCasePage(Cases.ToArray(), 1, Cases.Count, Cases.Count));

        public ValueTask CreateCaseAsync(RecoveryCase recoveryCase, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Cases.Add(recoveryCase);
            return ValueTask.CompletedTask;
        }

        public ValueTask UpdateCaseAsync(
            RecoveryCase recoveryCase, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            var index = Cases.FindIndex(item => item.Id == recoveryCase.Id);
            if (index >= 0)
            {
                Cases[index] = recoveryCase;
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<PickTask>> ReadUnknownPickTasksAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PickTask>>([]);

        public ValueTask<IReadOnlyList<PlaceTask>> ReadUnknownPlaceTasksAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<PlaceTask>>([]);

        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadStalledBarcodeLabelsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<BarcodeLabel>>([]);
    }
}
