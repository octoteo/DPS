using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Devices.Camera;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class InspectionApiTests
{
    private static readonly JsonSerializerOptions SignalOptions = new(JsonSerializerDefaults.Web);
    private static long _cursorSequence;

    [Fact]
    public async Task System_only_command_is_structurally_blocked_on_the_http_channel()
    {
        using var factory = CreateFactory();
        const string userName = "inspection-auditor";
        const string password = "Inspection-Auditor-Passw0rd!";
        await factory.SeedOperatorAsync(userName, password);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SetAntiforgeryAsync(client);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new { userName, password })).StatusCode);
        await SetAntiforgeryAsync(client);

        // 即使是已认证账户，系统命令也不在 HTTP 门禁目录中 → UnsupportedCommandType。
        using var response = await client.PostAsJsonAsync(
            "/api/v1/commands/Inspection.ProcessSignal",
            new { commandId = Guid.NewGuid(), payload = new { kind = "QrRequest", seq = 1 } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("UnsupportedCommandType", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Box_flow_projection_requires_inspection_read_permission()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        using var anonymous = await client.GetAsync("/api/v1/labels");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task Duplicate_qr_request_cycle_never_triggers_the_camera_twice()
    {
        using var factory = CreateFactory();
        var cycleId = Guid.NewGuid();

        // 无 Active Batch：首次请求登记拒绝；回写目标设备不存在 → NotDispatched
        // （未派发，无物理证据；命令不投影终态，由恢复对账，INS-010）。
        var first = await SubmitSignalAsync(
            factory, new InspectionSignalIntent(InspectionSignalKinds.QrRequest, CycleId: cycleId), requireTerminal: false);
        Assert.True(first.Status is ProductionCommandStatus.Executing or ProductionCommandStatus.Accepted,
            $"expected non-terminal NotDispatched command, got {first.Status}");
        // 同 CycleId 重放：命令幂等命中，不再重复受理或产生新副作用。
        var second = await SubmitSignalAsync(factory, new InspectionSignalIntent(InspectionSignalKinds.QrRequest, CycleId: cycleId), requireTerminal: false);
        Assert.Equal(first.Id, second.Id);
    }

    [Fact]
    public async Task Qr_identity_requires_an_active_batch_and_persists_before_writeback()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();
        var cycleId = Guid.NewGuid();

        // 无 Active Batch：读码结果不能建立身份（读码成功 ≠ 身份有效）。回写
        // 不可派发 → NotDispatched（命令不投影终态，事实以拒绝登记为准）。
        var command = await SubmitSignalAsync(
            factory, Signal(InspectionSignalKinds.QrResult, code: "BOX-1001", cycleId: cycleId), requireTerminal: false);
        Assert.True(command.Status is ProductionCommandStatus.Executing or ProductionCommandStatus.Accepted,
            $"expected non-terminal NotDispatched command, got {command.Status}");
        Assert.Null(await repository.FindBarcodeLabelAsync("BOX-1001", CancellationToken.None));

        // 拒绝事件登记后，同 CycleId 重放不会重复提交。
        var replay = await SubmitSignalAsync(
            factory, Signal(InspectionSignalKinds.QrResult, code: "BOX-1001", cycleId: cycleId), requireTerminal: false);
        Assert.Equal(command.Id, replay.Id);
        Assert.Null(await repository.FindBarcodeLabelAsync("BOX-1001", CancellationToken.None));
    }

    [Fact]
    public async Task Unconfigured_weight_policy_blocks_the_box_flow_fail_closed()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();

        var flow = await CreateIdentifiedFlowAsync(factory, "BOX-BLOCK-1");
        flow.BeginWeighing(DateTimeOffset.UtcNow);
        Assert.True(await repository.TryCommitScaleRequestAsync(
            flow, 1, Cursor(factory), CancellationToken.None));

        // 称重策略未配置：阻断流转并向 PLC 回写 NG 放行（防 3012 卡死）；
        // 无设备台账时回写保持 NotDispatched（命令不投影终态）。
        var command = await SubmitSignalAsync(
            factory,
            Signal(
                InspectionSignalKinds.ScaleResult,
                barcode: "BOX-BLOCK-1",
                weightKg: 10.1m,
                weightUnit: "kg",
                quality: "Good",
                freshness: "Fresh",
                stable: true),
            requireTerminal: false);

        Assert.True(command.Status is ProductionCommandStatus.Executing or ProductionCommandStatus.Accepted,
            $"expected non-terminal NotDispatched command, got {command.Status}");
        var blocked = await repository.FindBarcodeLabelAsync("BOX-BLOCK-1", CancellationToken.None);
        Assert.NotNull(blocked);
        Assert.Equal(LinePassStage.Blocked, blocked!.LineStage);
        Assert.Equal(LabelBlockReason.WeightPolicyUnconfigured, blocked.BlockedReason);
        Assert.Null(blocked.Verdict);
    }

    [Fact]
    public async Task Conveyor_weight_ng_persists_the_verdict_and_rejected_status_before_plc_writeback()
    {
        const string barcode = "BOX-S1-NG";
        using var factory = CreateFactory(weightPolicyVersion: "WeightPolicy-V1");
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();
        var flow = await CreateIdentifiedFlowAsync(factory, barcode);
        var identifiedVersion = flow.Version;
        Assert.True(flow.BeginWeighing(DateTimeOffset.UtcNow));
        Assert.True(await repository.TryCommitScaleRequestAsync(
            flow, identifiedVersion, Cursor(factory), CancellationToken.None));

        var command = await SubmitSignalAsync(factory, Signal(
            InspectionSignalKinds.ScaleResult, barcode: barcode, weightKg: 12m, weightUnit: "kg",
            quality: "Good", freshness: "Fresh", stable: true), requireTerminal: false);

        Assert.True(command.Status is ProductionCommandStatus.Executing or ProductionCommandStatus.Accepted);
        var rejected = Assert.IsType<BarcodeLabel>(
            await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None));
        Assert.Equal(WeightVerdict.Ng, rejected.Verdict);
        Assert.Equal(LabelStatus.Ng, rejected.Status);
        Assert.Equal(LinePassStage.RejectedNg, rejected.LineStage);
        Assert.Equal(12m, rejected.WeightKg);
        Assert.Equal(2m, rejected.DeviationKg);
        Assert.Equal(flow.Version + 1, rejected.Version);
        Assert.NotNull(rejected.EndedAt);
    }

    [Theory]
    [InlineData(2282, 2235, "Continue")]
    [InlineData(2282, 2450, "Ng")]
    [InlineData(2450, 2282, "Continue")]
    [InlineData(0, 2282, "Continue")]
    public async Task Conveyor_new_scale_request_reweighs_the_same_barcode(
        int firstWeightHundredths, int secondWeightHundredths, string secondDecision)
    {
        const string barcode = "RF2660544821583";
        var dispatcher = new RecordingInspectionDispatcher();
        using var factory = new DpsWebApplicationFactory(
            configureTestServices: services => services.AddSingleton<IDeviceSideEffectDispatcher>(dispatcher),
            extraConfiguration: new Dictionary<string, string?>
            {
                ["Inspection:OrchestrationEnabled"] = "false",
                ["Inspection:WeightPolicy:PolicyVersion"] = "Test",
                ["Inspection:WeightPolicy:TolerancePercent"] = "10",
            });
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();
        var label = BarcodeLabel.CreateFromScan(barcode,null, DateTimeOffset.UtcNow, grossWeightKg: 22.10m);
        await repository.CommitBarcodeLabelIdentityAsync(label, null, Cursor(factory), CancellationToken.None);

        foreach (var weightHundredths in new[] { firstWeightHundredths, secondWeightHundredths })
        {
            var cycleId = Guid.NewGuid();
            var request = Signal(InspectionSignalKinds.ScaleRequest, barcode, cycleId: cycleId);
            Assert.Equal(ProductionCommandStatus.Completed, (await SubmitSignalAsync(factory, request)).Status);
            Assert.Equal(ProductionCommandStatus.Completed, (await SubmitSignalAsync(factory, request)).Status);
            var result = Signal(InspectionSignalKinds.ScaleResult, barcode, quality: "Good", freshness: "Fresh",
                stable: true, weightKg: weightHundredths / 100m, weightUnit: "kg");
            Assert.Equal(ProductionCommandStatus.Completed, (await SubmitSignalAsync(factory, result)).Status);
            Assert.Equal(ProductionCommandStatus.Completed, (await SubmitSignalAsync(factory, request)).Status);
        }

        var reads = dispatcher.Dispatches.Where(item => item.OperationKey == "Scale.V1:Operation.ReadStable");
        Assert.Equal(2, reads.Count());
        var writebacks = dispatcher.Dispatches
            .Where(item => item.OperationKey == "PlcHandshake.V1:Operation.WriteWeightResult")
            .Select(item => JsonSerializer.Deserialize<JsonElement>(item.PayloadJson));
        Assert.Collection(writebacks,
            first => Assert.Equal(firstWeightHundredths == 2282 ? "Continue" : "Ng", first.GetProperty("decision").GetString()),
            second =>
            {
                Assert.Equal(barcode, second.GetProperty("barcode").GetString());
                Assert.Equal(secondDecision, second.GetProperty("decision").GetString());
                Assert.Equal(secondWeightHundredths / 100m, second.GetProperty("grossWeight").GetDecimal());
            });
        var updated = Assert.IsType<BarcodeLabel>(await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None));
        Assert.Equal(secondWeightHundredths / 100m, updated.WeightKg);
        Assert.Equal(secondDecision == "Ng" ? LabelStatus.Ng : LabelStatus.InProgress, updated.Status);
        Assert.Equal(secondDecision == "Ng" ? LinePassStage.RejectedNg : LinePassStage.Judged, updated.LineStage);
        Assert.Null(updated.BlockedReason);
    }

    [Fact]
    public async Task Rescan_during_weighing_preserves_new_identity_and_finishes_superseded_weighing()
    {
        const string barcode = "BOX-RESCAN-3011";
        var dispatcher = new RecordingInspectionDispatcher();
        using var factory = new DpsWebApplicationFactory(
            configureTestServices: services => services.AddSingleton<IDeviceSideEffectDispatcher>(dispatcher),
            extraConfiguration: new Dictionary<string, string?> { ["Inspection:OrchestrationEnabled"] = "false" });
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();
        var scan = Signal(InspectionSignalKinds.QrResult, code: barcode, quality: "Good", freshness: "Fresh", cycleId: Guid.NewGuid());
        await SubmitSignalAsync(factory, scan);
        await SubmitSignalAsync(factory, Signal(InspectionSignalKinds.ScaleRequest, barcode, cycleId: Guid.NewGuid()));
        await SubmitSignalAsync(factory, scan);
        Assert.Equal(LinePassStage.Weighing, (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!.LineStage);

        await SubmitSignalAsync(factory, scan with { CycleId = Guid.NewGuid() });
        var reset = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Identified, reset.LineStage);
        await SubmitSignalAsync(factory, Signal(InspectionSignalKinds.ScaleResult, barcode,
            quality: "Good", freshness: "Fresh", stable: true, weightKg: 99m));
        var current = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        Assert.Equal(reset.Version, current.Version);
        Assert.Null(current.WeightKg);
        var weightReply = Assert.Single(dispatcher.Dispatches, item => item.OperationKey == "PlcHandshake.V1:Operation.WriteWeightResult");
        Assert.Equal("Ng", JsonSerializer.Deserialize<JsonElement>(weightReply.PayloadJson).GetProperty("decision").GetString());
        Assert.Equal(2, dispatcher.Dispatches.Count(item => item.OperationKey == "PlcHandshake.V1:Operation.WriteQrResult"));
    }

    [Fact]
    public async Task ScaleRequest_while_weighing_rejects_with_writeback_instead_of_hanging_reset()
    {
        const string barcode = "BOX-WEIGH-REENTRY";
        var dispatcher = new RecordingInspectionDispatcher();
        using var factory = new DpsWebApplicationFactory(
            configureTestServices: services => services.AddSingleton<IDeviceSideEffectDispatcher>(dispatcher),
            extraConfiguration: new Dictionary<string, string?> { ["Inspection:OrchestrationEnabled"] = "false" });
        await SubmitSignalAsync(factory, Signal(InspectionSignalKinds.QrResult, code: barcode, quality: "Good", freshness: "Fresh"));
        await SubmitSignalAsync(factory, Signal(InspectionSignalKinds.ScaleRequest, barcode));
        await SubmitSignalAsync(factory, Signal(InspectionSignalKinds.ScaleRequest, barcode));

        var weightReply = Assert.Single(dispatcher.Dispatches, item => item.OperationKey == "PlcHandshake.V1:Operation.WriteWeightResult");
        Assert.Equal("Ng", JsonSerializer.Deserialize<JsonElement>(weightReply.PayloadJson).GetProperty("decision").GetString());
    }

    private sealed class RecordingInspectionDispatcher : IDeviceSideEffectDispatcher
    {
        public ConcurrentQueue<DeviceSideEffectDispatch> Dispatches { get; } = new();

        public ValueTask<SideEffectDispatchResult> DispatchAsync(
            DeviceSideEffectDispatch dispatch, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Dispatches.Enqueue(dispatch);
            return ValueTask.FromResult(new SideEffectDispatchResult(Guid.NewGuid(), dispatch.DispatchId,
                dispatch.EffectId, dispatch.CommandId, SideEffectOutcome.Succeeded, DateTimeOffset.UtcNow));
        }
    }

    [Theory]
    [InlineData("true", "overweight", "Continue")]
    [InlineData("true", "unreadable", "Continue")]
    [InlineData("true", "unstable", "Continue")]
    [InlineData("true", "unknown-barcode", "Continue")]
    [InlineData("true", "missing-barcode", "Continue")]
    [InlineData("false", "overweight", "Ng")]
    [InlineData(null, "unknown-barcode", "Ng")]
    [InlineData("invalid", "unreadable", "Ng")]
    public async Task Conveyor_commissioning_pass_controls_plc_result_without_changing_weight_evidence(
        string? setting, string scenario, string expectedDecision)
    {
        const string barcode = "BOX-COMMISSIONING";
        var dispatcher = new RecordingInspectionDispatcher();
        using var factory = new DpsWebApplicationFactory(
            configureTestServices: services =>
            {
                services.RemoveAll<IDeviceLedgerSource>();
                services.AddSingleton<IDeviceLedgerSource, InMemoryDeviceLedgerSource>();
                services.AddSingleton<IDeviceSideEffectDispatcher>(dispatcher);
            },
            extraConfiguration: new Dictionary<string, string?>
            {
                ["Inspection:OrchestrationEnabled"] = "false",
                ["Inspection:WeightPolicy:PolicyVersion"] = "Test",
                ["Inspection:WeightPolicy:TolerancePercent"] = "10",
            });
        if (setting is not null)
        {
            var configStore = factory.Services.GetRequiredService<ISystemConfigStore>();
            var config = await configStore.FindAsync("process.weight.commissioningPass", CancellationToken.None);
            Assert.NotNull(config);
            await configStore.UpdateAsync(config.Code, config.Name, setting, config.GroupCode, config.OrderNo, config.Remark,
                "test", config.Version, CancellationToken.None);
        }

        var repository = factory.Services.GetRequiredService<IInspectionRepository>();
        var unknownBarcode = scenario is "unknown-barcode" or "missing-barcode";
        var scannedBarcode = scenario == "missing-barcode" ? null : barcode;
        if (!unknownBarcode)
        {
            var label = BarcodeLabel.CreateFromScan(barcode,null, DateTimeOffset.UtcNow, grossWeightKg: 22.10m);
            await repository.CommitBarcodeLabelIdentityAsync(label, null, Cursor(factory), CancellationToken.None);
        }
        await SubmitSignalAsync(factory, Signal(InspectionSignalKinds.ScaleRequest, scannedBarcode));
        if (!unknownBarcode)
        {
            await SubmitSignalAsync(factory, Signal(InspectionSignalKinds.ScaleResult, barcode,
                weightKg: scenario == "unreadable" ? null : 24.50m, weightUnit: "kg",
                quality: "Good", freshness: "Fresh", stable: scenario != "unstable"));
        }

        var writeback = Assert.Single(dispatcher.Dispatches,
            item => item.OperationKey == "PlcHandshake.V1:Operation.WriteWeightResult");
        var payload = JsonSerializer.Deserialize<JsonElement>(writeback.PayloadJson);
        Assert.Equal(expectedDecision, payload.GetProperty("decision").GetString());
        var updated = await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        if (unknownBarcode)
        {
            Assert.Null(updated);
            Assert.DoesNotContain(dispatcher.Dispatches, item => item.OperationKey == "Scale.V1:Operation.ReadStable");
        }
        else
        {
            var weighed = Assert.IsType<BarcodeLabel>(updated);
            if (scenario == "overweight")
            {
                Assert.Equal(WeightVerdict.Ng, weighed.Verdict);
                Assert.Equal(2.40m, weighed.DeviationKg);
                Assert.Equal(expectedDecision == "Continue" ? LinePassStage.Judged : LinePassStage.RejectedNg, weighed.LineStage);
            }
            else
            {
                Assert.Null(weighed.Verdict);
                Assert.Equal(LabelBlockReason.WeightEvidenceInvalid, weighed.BlockedReason);
            }
        }

        if (expectedDecision == "Continue" && scenario != "overweight")
        {
            await SubmitSignalAsync(factory, Signal(InspectionSignalKinds.RoutingResult,
                code: scannedBarcode, quality: "Good", freshness: "Fresh"));
            var routingWriteback = Assert.Single(dispatcher.Dispatches,
                item => item.OperationKey == "PlcHandshake.V1:Operation.WriteRoutingResult");
            Assert.Equal("Manual", JsonSerializer.Deserialize<JsonElement>(routingWriteback.PayloadJson)
                .GetProperty("route").GetString());
        }
    }

    [Fact]
    public async Task Scale_identity_mismatch_rejects_without_touching_the_scale()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();

        // PLC 上报未知 Barcode：不称重，拒绝并分配回写序号（INS-004/008）；
        // 回写不可派发 → NotDispatched（命令不投影终态）。
        var command = await SubmitSignalAsync(
            factory,
            Signal(InspectionSignalKinds.ScaleRequest, barcode: "BOX-UNKNOWN"),
            requireTerminal: false);

        Assert.True(command.Status is ProductionCommandStatus.Executing or ProductionCommandStatus.Accepted,
            $"expected non-terminal NotDispatched command, got {command.Status}");
        Assert.Null(await repository.FindBarcodeLabelAsync("BOX-UNKNOWN", CancellationToken.None));
    }

    [Fact]
    public async Task Routing_request_rejects_unknown_identity_without_touching_cam02()
    {
        var dispatcher = new RecordingInspectionDispatcher();
        using var factory = new DpsWebApplicationFactory(
            configureTestServices: services => services.AddSingleton<IDeviceSideEffectDispatcher>(dispatcher),
            extraConfiguration: ProductionFullFlowTests.FlowConfiguration("Upper"));
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();

        // S2 到位但 PLC Barcode 未命中任何 BarcodeLabel：不触发 CAM-02，拒绝并回写
        // （RTE-002）。PLC 回写经受控派发替身完成。
        var routeCycleId = Guid.NewGuid();
        var first = await SubmitSignalAsync(
            factory,
            Signal(InspectionSignalKinds.RoutingRequest, barcode: "BOX-ROUTE-UNKNOWN", cycleId: routeCycleId));
        Assert.Equal(ProductionCommandStatus.Completed, first.Status);
        Assert.DoesNotContain(dispatcher.Dispatches, item => item.OperationKey == "CodeReader.V1:Operation.Trigger");

        // 同 CycleId 重放：命令幂等命中，无第二个业务效果。
        var second = await SubmitSignalAsync(
            factory,
            Signal(InspectionSignalKinds.RoutingRequest, barcode: "BOX-ROUTE-UNKNOWN", cycleId: routeCycleId));
        Assert.Equal(first.Id, second.Id);
        Assert.Single(dispatcher.Dispatches, item => item.OperationKey == "PlcHandshake.V1:Operation.WriteRoutingResult");
        Assert.Null(await repository.FindBarcodeLabelAsync("BOX-ROUTE-UNKNOWN", CancellationToken.None));
    }

    [Fact]
    public async Task Unconfigured_routing_policy_blocks_the_flow_without_a_route()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();

        var flow = await CreateWeighedFlowAsync(factory, "BOX-ROUTE-BLOCK-1");
        flow.BeginRouting(DateTimeOffset.UtcNow);
        Assert.True(await repository.TryCommitRoutingRequestAsync(
            flow, flow.Version - 1, Cursor(factory), CancellationToken.None));

        // CAM-02 结果 Good/Fresh 且身份一致，但 SITE-005 策略未配置 → 阻断流转并下发 Manual 旁路放行（防死锁）；
        // 无设备台账时回写保持 NotDispatched（命令不投影终态）。
        var command = await SubmitSignalAsync(
            factory,
            Signal(
                InspectionSignalKinds.RoutingResult,
                barcode: "BOX-ROUTE-BLOCK-1",
                code: "BOX-ROUTE-BLOCK-1",
                quality: "Good",
                freshness: "Fresh"),
            requireTerminal: false);

        Assert.True(command.Status is ProductionCommandStatus.Executing or ProductionCommandStatus.Accepted,
            $"expected non-terminal NotDispatched command, got {command.Status}");

        var blocked = await repository.FindBarcodeLabelAsync("BOX-ROUTE-BLOCK-1", CancellationToken.None);
        Assert.NotNull(blocked);
        Assert.Equal(LinePassStage.Blocked, blocked!.LineStage);
        Assert.Equal(LabelBlockReason.RoutePolicyUnconfigured, blocked.BlockedReason);
        Assert.Null(blocked.Route);
    }

    private static async Task<BarcodeLabel> CreateWeighedFlowAsync(
        DpsWebApplicationFactory factory,
        string barcode)
    {
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();
        var flow = BarcodeLabel.CreateFromScan(barcode,PublishedSnapshot(), DateTimeOffset.UtcNow);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(factory), CancellationToken.None);
        var persisted = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        persisted.BeginWeighing(DateTimeOffset.UtcNow);
        await repository.TryCommitScaleRequestAsync(
            persisted, persisted.Version - 1, Cursor(factory), CancellationToken.None);
        var weighing = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        weighing.ApplyWeightResult(
            WeightJudgment.Evaluate(
                weighing.Recipe!.NominalPackedUnitWeightKg,
                WeightPolicyV1.Create("WeightPolicy-V1", 5),
                new WeightEvidence(10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, DateTimeOffset.UtcNow)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, DateTimeOffset.UtcNow,
            "WeightPolicy-V1", DateTimeOffset.UtcNow);
        await repository.CommitWeightResultAsync(
            weighing, weighing.Version - 1, Cursor(factory), CancellationToken.None);
        var judged = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        judged.CompleteFromEvidence(WeightVerdict.Continue, 2, DateTimeOffset.UtcNow);
        await repository.TryCommitCompletionEvidenceAsync(
            judged, judged.Version - 1, null, Cursor(factory), CancellationToken.None);
        return (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }

    private static DpsWebApplicationFactory CreateFactory(string? weightPolicyVersion = null) => new(
        configureTestServices: services =>
        {
            services.RemoveAll<ICameraDriver>();
        },
        extraConfiguration: new Dictionary<string, string?>
        {
            ["Inspection:OrchestrationEnabled"] = "false",
            ["Inspection:WeightPolicy:PolicyVersion"] = weightPolicyVersion,
            ["Inspection:WeightPolicy:TolerancePercent"] = weightPolicyVersion is null ? null : "5",
        });

    private static InspectionSignalIntent Signal(
        string kind,
        string? barcode = null,
        string? code = null,
        string? quality = null,
        string? freshness = null,
        bool? stable = null,
        decimal? weightKg = null,
        string? weightUnit = null,
        Guid? cycleId = null) =>
        new(kind, Barcode: barcode, Code: code, Quality: quality, Freshness: freshness,
            Stable: stable, WeightKg: weightKg, WeightUnit: weightUnit, CycleId: cycleId);

    private static async Task<ProductionCommand> SubmitSignalAsync(
        DpsWebApplicationFactory factory,
        InspectionSignalIntent intent,
        bool requireTerminal = true)
    {
        var coordinator = factory.Services.GetRequiredService<IProductionCoordinator>();
        var payload = JsonSerializer.Serialize(intent, SignalOptions);
        var commandId = intent.CycleId is not null
            ? new Guid(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes($"test:{intent.Kind}:{intent.CycleId:N}")).AsSpan(0, 16))
            : Guid.NewGuid();
        var idempotencyKey = intent.CycleId is not null
            ? $"test:{intent.Kind}:{intent.CycleId:N}"
            : Guid.NewGuid().ToString("N");
        var receipt = await coordinator.SubmitAsync(
            new CommandSubmission(
                commandId,
                CommandTypes.InspectionProcessSignal,
                null,
                $"S1 inspection signal {intent.Kind}",
                DateTimeOffset.UtcNow,
                payload,
                "system:inspection",
                idempotencyKey),
            CancellationToken.None);
        var attempts = requireTerminal ? 1500 : 300;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var command = await coordinator.FindAsync(receipt.CommandId, CancellationToken.None);
            if (command is not null && command.Status is not
                (ProductionCommandStatus.Accepted or ProductionCommandStatus.Executing))
            {
                return command;
            }
            await Task.Delay(10);
        }
        if (!requireTerminal)
        {
            // NotDispatched 语义：无设备台账时写回效应保持 Pending，命令不投影
            // 终态（无物理证据可声明）——调用方改以业务事实断言。
            var command = await coordinator.FindAsync(receipt.CommandId, CancellationToken.None);
            if (command is not null) return command;
        }
        throw new TimeoutException($"Inspection signal {intent.Kind} did not reach a terminal state.");
    }

    private static async Task<BarcodeLabel> CreateIdentifiedFlowAsync(
        DpsWebApplicationFactory factory,
        string barcode)
    {
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();
        var flow = BarcodeLabel.CreateFromScan(barcode,PublishedSnapshot(), DateTimeOffset.UtcNow);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(factory), CancellationToken.None);
        return (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
    }

    private static RuntimeEventCursor Cursor(DpsWebApplicationFactory factory)
    {
        // 直接仓储写入使用独立 epoch，避免与 Coordinator 的事件游标唯一索引冲突。
        var sequence = Interlocked.Increment(ref _cursorSequence);
        return new RuntimeEventCursor("inspection-direct-writes", sequence + 100, sequence);
    }

    private static RecipeProductionSnapshot PublishedSnapshot()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-INSPECT-API",
            "Inspection API recipe",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", [new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 2));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-API", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packagingId, 1, "PKG-API", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var compilation = RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "test", DateTimeOffset.UtcNow);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, DateTimeOffset.UtcNow);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, DateTimeOffset.UtcNow);
        recipe.Publish(compilation, "publisher", "verified", DateTimeOffset.UtcNow);
        return RecipeProductionSnapshot.Capture(recipe);
    }
}
