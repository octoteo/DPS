using Domec.DPS.Application.Production;
using Domec.DPS.Application.Realtime;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Application.Recipes;

using System.Text.Json;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Domec.DPS.Persistence.SqlSugar.Production;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarInspectionRepositoryTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "Domec.DPS.Tests.Inspection", Guid.NewGuid().ToString("N"));
    private ServiceProvider _provider = null!;
    private static readonly DateTimeOffset Now = new(2026, 8, 29, 4, 0, 0, TimeSpan.Zero);

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "production.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        _provider = services.BuildServiceProvider(validateScopes: true);
        await _provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TryDeleteDirectory(_directory);
    }

    private static void TryDeleteDirectory(string path)
    {
        for (var i = 0; i < 5; i++)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(50);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }

    [Fact]
    public async Task Duplicate_qr_request_seq_does_not_produce_a_second_trigger()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();

        Assert.True(await repository.TryCommitQrTriggerAsync(5, Cursor(1), CancellationToken.None));
        Assert.False(await repository.TryCommitQrTriggerAsync(5, Cursor(2), CancellationToken.None));

        // 游标前的历史 Seq 同样被忽略；事件只登记一次。
        Assert.True(await repository.TryCommitQrTriggerAsync(6, Cursor(3), CancellationToken.None));
        Assert.True(await repository.IsSeqProcessedAsync(InspectionSeqCursors.QrRequest, 6, CancellationToken.None));
    }

    [Fact]
    public async Task Identity_is_persisted_before_writeback_and_duplicate_barcodes_are_rejected()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var flow = NewFlow("BOX-ID-0001", 5);

        var resultSeq = await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(1), CancellationToken.None);
        Assert.Equal(1, resultSeq);

        var persisted = await repository.FindBarcodeLabelAsync("BOX-ID-0001", CancellationToken.None);
        Assert.NotNull(persisted);
        Assert.Equal(LinePassStage.Identified, persisted!.LineStage);
        Assert.Equal(10m, persisted.Recipe!.NominalPackedUnitWeightKg);

        // INS-013：活动窗口内重复身份必须被唯一索引阻断，不能创建并行同身份流程。
        var duplicate = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await repository.CommitBarcodeLabelIdentityAsync(NewFlow("BOX-ID-0001", 9), null, Cursor(2), CancellationToken.None));
        Assert.Equal("IdentityDuplicate", duplicate.Code);

        // 未持久化前查询不到（"先持久化再回写" 的读侧验证）。
        Assert.Null(await repository.FindBarcodeLabelAsync("BOX-ID-0002", CancellationToken.None));
    }

    [Fact]
    public async Task Weight_result_commit_allocates_unique_result_seqs_and_persists_judgment()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var flow = NewFlow("BOX-WT-0001", 5);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(1), CancellationToken.None);
        var persisted = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;

        persisted.BeginWeighing(Now.AddMinutes(1));
        Assert.True(await repository.TryCommitScaleRequestAsync(persisted, 1, 7, Cursor(2), CancellationToken.None));
        var cycleKey = InspectionSeqCursors.ScaleRequestFor(flow.Id);
        Assert.True(await repository.IsSeqProcessedAsync(cycleKey, 7, CancellationToken.None));
        Assert.False(await repository.IsSeqProcessedAsync(cycleKey, 8, CancellationToken.None));
        Assert.False(await repository.IsSeqProcessedAsync(InspectionSeqCursors.ScaleRequestFor("OTHER"), 7, CancellationToken.None));

        var stored = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Weighing, stored.LineStage);

        var expectedVersion = stored.Version;
        stored.ApplyWeightResult(
            WeightJudgment.Evaluate(stored.Recipe!.NominalPackedUnitWeightKg, WeightPolicyV1.Create("WeightPolicy-V1", 5), Evidence(10.2m)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "WeightPolicy-V1", Now.AddMinutes(2));
        var weightResultSeq = await repository.CommitWeightResultAsync(stored, expectedVersion, Cursor(3), CancellationToken.None);
        Assert.Equal(1, weightResultSeq);

        var judged = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Judged, judged.LineStage);
        Assert.Equal(WeightVerdict.Continue, judged.Verdict);

        // 完成证据消费（INS-007）：终态事实与 Done 游标同事务提交。
        var expectedFinalVersion = judged.Version;
        judged.CompleteFromEvidence(WeightVerdict.Continue, 3, Now.AddMinutes(3));
        Assert.True(await repository.TryCommitCompletionEvidenceAsync(
            judged, expectedFinalVersion, null, 3, Cursor(4), CancellationToken.None));
        var final = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Weighed, final.LineStage);
        Assert.False(await repository.TryCommitCompletionEvidenceAsync(
            null, null, null, 3, Cursor(5), CancellationToken.None));
    }

    [Fact]
    public async Task Rejection_events_are_idempotent_per_seq_and_allocate_result_seqs()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var rejection = NewEvent(InspectionEventKinds.QrReadFailed, 5, "ReadFailed");

        var first = await repository.TryCommitQrRejectionAsync(rejection, Cursor(1), CancellationToken.None);
        var second = await repository.TryCommitQrRejectionAsync(rejection, Cursor(2), CancellationToken.None);

        Assert.True(first.Committed);
        Assert.Equal(1, first.ResultSeq);
        Assert.False(second.Committed);
        Assert.Equal(first.ResultSeq, second.ResultSeq);

        var scaleRejection = NewEvent(InspectionEventKinds.ScaleIdentityMismatch, 5, "IdentityMismatch");
        var scaleCommit = await repository.TryCommitScaleRejectionAsync(scaleRejection, Cursor(3), CancellationToken.None);
        Assert.True(scaleCommit.Committed);
        Assert.Equal(1, scaleCommit.ResultSeq);
    }

    [Fact]
    public async Task Snapshot_roundtrip_preserves_judgment_evidence_and_blocked_reasons()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var flow = NewFlow("BOX-RT-0001", 5);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(1), CancellationToken.None);
        var stored = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        stored.BeginWeighing(Now.AddMinutes(1));
        await repository.TryCommitScaleRequestAsync(stored, 1, 7, Cursor(2), CancellationToken.None);
        var roundtripped = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        roundtripped.ApplyWeightResult(
            new WeightJudgmentOutcome.NotJudgable("WeightPolicyUnconfigured", "no policy"),
            null, null, DeviceQuality.Unknown, DeviceFreshness.Unknown, false, Now.AddMinutes(2),
            "Unconfigured", Now.AddMinutes(2));
        await repository.CommitWeightResultAsync(roundtripped, 2, Cursor(3), CancellationToken.None);

        var blocked = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Blocked, blocked.LineStage);
        Assert.Equal(LabelBlockReason.WeightPolicyUnconfigured, blocked.BlockedReason);
        Assert.Equal("Unconfigured", blocked.PolicyVersion);
        Assert.Null(blocked.WeightKg);
        Assert.NotNull(blocked.EndedAt);

        var page = await repository.ReadBarcodeLabelsAsync(
            new BarcodeLabelQuery(1, 50, LineStage: LinePassStage.Blocked), CancellationToken.None);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task Routing_facts_commit_idempotently_and_persist_route_decision()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var flow = NewFlow("BOX-ROUTE-0001", 3);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(1), CancellationToken.None);

        // Weighed → Routing：游标与流程同事务推进（RTE-001）。
        var stored = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        stored.BeginWeighing(Now.AddMinutes(1));
        await repository.TryCommitScaleRequestAsync(stored, 1, 5, Cursor(2), CancellationToken.None);
        var weighed = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        weighed.ApplyWeightResult(
            WeightJudgment.Evaluate(weighed.Recipe!.NominalPackedUnitWeightKg, WeightPolicyV1.Create("WeightPolicy-V1", 5), Evidence(10.2m)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "WeightPolicy-V1", Now.AddMinutes(2));
        await repository.CommitWeightResultAsync(weighed, weighed.Version - 1, Cursor(3), CancellationToken.None);
        var judged = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        judged.CompleteFromEvidence(WeightVerdict.Continue, 2, Now.AddMinutes(3));
        await repository.TryCommitCompletionEvidenceAsync(judged, judged.Version - 1, null, 2, Cursor(4), CancellationToken.None);

        var weighedFlow = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Weighed, weighedFlow.LineStage);
        weighedFlow.BeginRouting(Now.AddMinutes(4));
        Assert.True(await repository.TryCommitRoutingRequestAsync(weighedFlow, weighedFlow.Version - 1, 7, Cursor(5), CancellationToken.None));
        Assert.False(await repository.TryCommitRoutingRequestAsync(weighedFlow, weighedFlow.Version - 1, 7, Cursor(6), CancellationToken.None));

        // 路由决策提交（RTE-003）：分配回写序号并持久化 RouteCommitted。
        var routing = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Routing, routing.LineStage);
        routing.ApplyRouteDecision(PalletRoute.Upper, "RoutingPolicy-V1", Now.AddMinutes(5));
        var routeResultSeq = await repository.CommitRouteDecisionAsync(routing, routing.Version - 1, Cursor(7), CancellationToken.None);
        Assert.Equal(1, routeResultSeq);

        // 路由完成证据（RTE-005）：证据一致才提交 Routed；同 Seq 幂等。
        var committed = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.RouteCommitted, committed.LineStage);
        Assert.Equal(PalletRoute.Upper, committed.Route);
        committed.CompleteRouting(PalletRoute.Upper, 3, Now.AddMinutes(6));
        Assert.True(await repository.TryCommitRoutingCompletionAsync(committed, committed.Version - 1, null, 3, Cursor(8), CancellationToken.None));
        var routed = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Routed, routed.LineStage);
        Assert.NotNull(routed.RoutedAt);
        Assert.False(await repository.TryCommitRoutingCompletionAsync(null, null, null, 3, Cursor(9), CancellationToken.None));
    }

    [Fact]
    public async Task Routing_rejections_are_idempotent_per_seq_and_allocate_result_seqs()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var rejection = NewEvent(InspectionEventKinds.RouteIdentityMismatch, 6, "RouteIdentityMismatch");

        var first = await repository.TryCommitRoutingRejectionAsync(rejection, Cursor(1), CancellationToken.None);
        var second = await repository.TryCommitRoutingRejectionAsync(rejection, Cursor(2), CancellationToken.None);

        Assert.True(first.Committed);
        Assert.Equal(1, first.ResultSeq);
        Assert.False(second.Committed);
        Assert.Equal(first.ResultSeq, second.ResultSeq);
    }

    [Fact]
    public async Task Pick_task_lifecycle_persists_and_blocks_concurrent_robot_work()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var flow = NewFlow("BOX-PICK-0001", 2);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(1), CancellationToken.None);
        var routed = await AdvanceToRoutedAsync(repository, flow.Id);

        // Pick 任务创建：TaskSeq 事务内分配并 Submitted（PLZ-002）。
        var task = PickTask.Create(Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", 5, Now);
        var routedVersion = routed.Version;
        routed.BeginPicking(Now.AddMinutes(1));
        var taskSeq = await repository.TryCommitPickRequestAsync(task, routed, routedVersion, 5, Cursor(2), CancellationToken.None);
        Assert.Equal(1, taskSeq);
        Assert.Equal(RobotTaskStatus.Submitted, task.Status);

        // PLZ-004：Robot1 有未终结任务期间被判定忙碌。
        Assert.True(await repository.HasUnfinishedTaskForRobotAsync("Robot1", CancellationToken.None));
        Assert.False(await repository.HasUnfinishedTaskForRobotAsync("Robot2", CancellationToken.None));

        // Accepted → Executing；Done 后释放 Robot。每次更新前从 DB 取最新持久化版本。
        var stored = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        var executingVersion = stored.Version;
        stored.MarkExecuting(Now.AddMinutes(2));
        await repository.UpdatePickTaskAsync(stored, executingVersion, Cursor(3), CancellationToken.None);
        var active = await repository.FindActivePickTaskForRobotAsync("Robot1", CancellationToken.None);
        Assert.NotNull(active);
        Assert.Equal(RobotTaskStatus.Executing, active!.Status);
        Assert.Equal(task.Id, active.Id);
        var reloaded = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        var doneVersion = reloaded.Version;
        reloaded.MarkDone(Now.AddMinutes(3));
        await repository.UpdatePickTaskAsync(reloaded, doneVersion, Cursor(4), CancellationToken.None);
        Assert.False(await repository.HasUnfinishedTaskForRobotAsync("Robot1", CancellationToken.None));
    }

    [Fact]
    public async Task Place_done_commits_task_station_and_box_flow_atomically()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var production = _provider.GetRequiredService<IProductionRepository>();
        var recipes = _provider.GetRequiredService<IRecipeRepository>();
        var recipe = await SavePublishedRecipeAsync(recipes);

        // 活动工位 + 持箱流程。
        var station = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        station.SetPalletPresence(true, Now, station.StateVersion);
        await production.UpdatePalletStationAsync(station, station.StateVersion - 1, Cursor(90), CancellationToken.None);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", Now, station.StateVersion);
        await production.StartPalletCycleAsync(station, station.StateVersion - 1, Cursor(3), CancellationToken.None);

        var flow = NewFlow("BOX-PLACE-0001", 2);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(4), CancellationToken.None);
        var routed = await AdvanceToRoutedAsync(repository, flow.Id);
        var routedVersion = routed.Version;
        routed.BeginPicking(Now);
        await repository.UpdateBarcodeLabelSimpleAsync(routed, routedVersion, Cursor(5), CancellationToken.None);
        var held = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var heldVersion = held.Version;
        held.MarkHeldByRobot(Now);
        await repository.UpdateBarcodeLabelSimpleAsync(held, heldVersion, Cursor(6), CancellationToken.None);
        var placing = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var placingVersion = placing.Version;
        placing.BeginPlacing(Now);
        await repository.UpdateBarcodeLabelSimpleAsync(placing, placingVersion, Cursor(7), CancellationToken.None);

        var target = placing.Recipe!.Positions[0];
        var placeTask = PlaceTask.Create(
            Guid.NewGuid(), flow.Id, PalletRoute.Lower, "Robot2", "A101", PalletRouteDomain.Lower, target, Now);
        var placingFlow = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var placingFlowVersion = placingFlow.Version;
        var taskSeq = await repository.TryCommitPlaceTaskAsync(
            placeTask, placingFlow, placingFlowVersion, 0, Cursor(8), CancellationToken.None);
        Assert.Equal(1, taskSeq);

        // 原子码放提交（PLZ-007）：任务/工位/流程同一事务。
        var currentStation = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        var currentFlow = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var placeTaskVersion = placeTask.Version;
        var stationVersion = currentStation.StateVersion;
        var placedFlowVersion = currentFlow.Version;
        placeTask.MarkExecuting(Now);
        placeTask.MarkDone(Now);
        currentStation.RecordPlacement(target.GlobalSequence, Now, stationVersion);
        currentFlow.MarkPlaced(Now);
        Assert.True(await repository.TryCommitPlaceDoneAsync(
            placeTask, placeTaskVersion,
            currentStation, stationVersion,
            currentFlow, placedFlowVersion,
            9, Cursor(9), Cursor(10), CancellationToken.None));

        var finalStation = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Equal(1, finalStation.CurrentCycle!.TotalPlacedCount);
        var finalFlow = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Placed, finalFlow.LineStage);
        var finalTask = (await repository.FindPlaceTaskAsync(placeTask.Id, CancellationToken.None))!;
        Assert.Equal(RobotTaskStatus.Done, finalTask.Status);

        // 重复 Done 不重复计数（PLZ-007）。
        Assert.False(await repository.TryCommitPlaceDoneAsync(
            placeTask, placeTask.Version - 1,
            finalStation, finalStation.StateVersion - 1,
            finalFlow, finalFlow.Version - 1,
            9, Cursor(10), Cursor(11), CancellationToken.None));
        Assert.Equal(1, (await production.FindPalletStationAsync("A101", CancellationToken.None))!.CurrentCycle!.TotalPlacedCount);
    }

    private static async Task<RecipeVersion> SavePublishedRecipeAsync(IRecipeRepository repository)
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "DPS-RCP-ROBOT-RT",
            "RobotRoundtrip",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", [
                new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-01", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packagingId, 1, "PKG-01", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", Now);
        await repository.SaveDraftAsync(recipe, null, Cursor(900), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, Now);
        await repository.SaveDraftAsync(recipe, 1, Cursor(901), CancellationToken.None);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, Now);
        await repository.SaveDraftAsync(recipe, 2, Cursor(902), CancellationToken.None);
        recipe.Publish(RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion), "publisher", "verified", Now);
        await repository.PublishAsync(recipe, 3, Cursor(903), CancellationToken.None);
        return recipe;
    }

    /// <summary>把已建身份流程推进到 Routed（称重合格 + 路由 Upper 提交 + 完成证据），供任务测试使用。</summary>
    private static async Task<BarcodeLabel> AdvanceToRoutedAsync(IInspectionRepository repository, string barcode)
    {
        var current = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var identifiedVersion = current.Version;
        current.BeginWeighing(Now);
        await repository.TryCommitScaleRequestAsync(current, identifiedVersion, 3, Cursor(940), CancellationToken.None);
        var weighing = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var weighingVersion = weighing.Version;
        weighing.ApplyWeightResult(
            WeightJudgment.Evaluate(weighing.Recipe!.NominalPackedUnitWeightKg, WeightPolicyV1.Create("WeightPolicy-V1", 5), Evidence(10.2m)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now,
            "WeightPolicy-V1", Now);
        await repository.CommitWeightResultAsync(weighing, weighingVersion, Cursor(941), CancellationToken.None);
        var judged = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var judgedVersion = judged.Version;
        judged.CompleteFromEvidence(WeightVerdict.Continue, 1, Now);
        await repository.TryCommitCompletionEvidenceAsync(judged, judgedVersion, null, 1, Cursor(942), CancellationToken.None);
        var weighed = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var weighedVersion = weighed.Version;
        weighed.BeginRouting(Now);
        await repository.TryCommitRoutingRequestAsync(weighed, weighedVersion, 4, Cursor(943), CancellationToken.None);
        var routing = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var routingVersion = routing.Version;
        routing.ApplyRouteDecision(PalletRoute.Upper, "RoutingPolicy-V1", Now);
        await repository.CommitRouteDecisionAsync(routing, routingVersion, Cursor(945), CancellationToken.None);
        var committed = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var committedVersion = committed.Version;
        committed.CompleteRouting(PalletRoute.Upper, 2, Now);
        await repository.TryCommitRoutingCompletionAsync(committed, committedVersion, null, 2, Cursor(944), CancellationToken.None);
        return (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
    }

    private static BarcodeLabel NewFlow(string barcode, long qrReqSeq) =>
        BarcodeLabel.CreateFromScan(barcode,ProductionSnapshot, Now);

    private static readonly RecipeProductionSnapshot ProductionSnapshot = RecipeProductionSnapshot.Capture(
        PublishedRecipe());

    private static WeightEvidence Evidence(decimal weightKg) =>
        new(weightKg, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now);

    private static InspectionEvent NewEvent(string kind, long seq, string code) =>
        new(Guid.NewGuid(), kind, seq, null, code, $"{code} for seq {seq}", Now);

    private static RuntimeEventCursor Cursor(long sequence) =>
        new("production-epoch", sequence + 100, sequence);

    private static RecipeVersion PublishedRecipe()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "DPS-RCP-INSPECT",
            "Inspection",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", [
                new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-01", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packagingId, 1, "PKG-01", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000), 0m);
        var compilation = RecipeCompiler.Compile(definition, dependencies, constraints, RecipeGeometry.RuleSetVersion);
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", Now);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, Now);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, Now);
        recipe.Publish(compilation, "publisher", "verified", Now);
        return recipe;
    }

    [Fact]
    public void BoxFlowEntity_SerializationRoundtrip_PreservesDecimalPrecisionWithoutCast()
    {
        var recipe = PublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);

        var flow = BarcodeLabel.CreateFromScan("BOX-PRECISION-01",snapshot, Now,
            grossWeightKg: 10.123456m,
            netWeightKg: 8.654321m);

        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0.123456m, 1.2345m, "Precise"),
            10.123456m,
            "kg",
            DeviceQuality.Good,
            DeviceFreshness.Fresh,
            true,
            Now,
            "WeightPolicy-V1",
            Now);

        var options = new JsonSerializerOptions();
        var entity = BarcodeLabelEntity.FromDomain(flow, options);
        Assert.Equal(10.123456m, entity.GrossWeightKg);
        Assert.Equal(8.654321m, entity.NetWeightKg);
        Assert.Equal(10.123456m, entity.WeightKg);
        Assert.Equal(0.123456m, entity.DeviationKg);
        Assert.Equal(1.2345m, entity.DeviationPercent);

        var restored = entity.ToDomain(options);
        Assert.Equal(10.123456m, restored.GrossWeightKg);
        Assert.Equal(8.654321m, restored.NetWeightKg);
        Assert.Equal(10.123456m, restored.WeightKg);
        Assert.Equal(0.123456m, restored.DeviationKg);
        Assert.Equal(1.2345m, restored.DeviationPercent);
    }

    [Fact]
    public async Task BoxFlow_PersistenceRoundtrip_PreservesDecimalPrecisionInDatabase()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var recipe = PublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(recipe);

        var flow = BarcodeLabel.CreateFromScan("BOX-DB-PRECISION-01",snapshot, Now,
            grossWeightKg: 12.345678m,
            netWeightKg: 9.876543m);

        flow.BeginWeighing(Now);
        flow.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0.345678m, 2.3456m, "PreciseDb"),
            12.345678m,
            "kg",
            DeviceQuality.Good,
            DeviceFreshness.Fresh,
            true,
            Now,
            "WeightPolicy-V1",
            Now);

        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(701), CancellationToken.None);
        await repository.UpdateBarcodeLabelSimpleAsync(flow, flow.Version, Cursor(702), CancellationToken.None);

        var fromDb = await repository.FindBarcodeLabelAsync("BOX-DB-PRECISION-01", CancellationToken.None);
        Assert.NotNull(fromDb);
        Assert.Equal(12.345678m, fromDb!.GrossWeightKg);
        Assert.Equal(9.876543m, fromDb.NetWeightKg);
        Assert.Equal(12.345678m, fromDb.WeightKg);
        Assert.Equal(0.345678m, fromDb.DeviationKg);
        Assert.Equal(2.3456m, fromDb.DeviationPercent);
    }

    [Fact]
    public async Task BatchUpsertBarcodeLabels_MultipleItems_SharesSingleCursorWithoutOutboxUniqueViolation()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var outboxStore = _provider.GetRequiredService<IRealtimeOutboxStore>();

        var labels = new[]
        {
            BarcodeLabel.CreatePreRegistered("BATCH-SQLITE-01", LabelSource.ExcelImport, Now, "WO-01", "FG-01", "成品1"),
            BarcodeLabel.CreatePreRegistered("BATCH-SQLITE-02", LabelSource.ExcelImport, Now, "WO-01", "FG-01", "成品1"),
            BarcodeLabel.CreatePreRegistered("BATCH-SQLITE-03", LabelSource.ExcelImport, Now, "WO-01", "FG-01", "成品1"),
        };

        var result = await repository.BatchUpsertBarcodeLabelsAsync(labels, [], Cursor(810), CancellationToken.None);
        Assert.Equal(3, result.CreatedCount);

        foreach (var item in labels)
        {
            Assert.NotNull(await repository.FindBarcodeLabelAsync(item.Id, CancellationToken.None));
        }

        // 验证仅写出 1 条合法代表性 BarcodeLabelChanged Outbox 且可被正常读取消费，绝不触发唯一索引冲突
        var pending = await outboxStore.GetPendingAsync("production-epoch", 20, CancellationToken.None);
        Assert.Single(pending);
        Assert.Equal("BarcodeLabelChanged", pending[0].Notification.EventType);
    }

    [Fact]
    public async Task DeleteBarcodeLabelPermanently_RemovesLabelAndProducesConsumableOutboxEvent()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var outboxStore = _provider.GetRequiredService<IRealtimeOutboxStore>();

        var label = BarcodeLabel.CreatePreRegistered("DEL-SQLITE-01", LabelSource.Manual, Now, "WO-DEL", "FG-01", "成品1");
        await repository.BatchUpsertBarcodeLabelsAsync([label], [], Cursor(820), CancellationToken.None);

        var deleted = await repository.DeleteBarcodeLabelPermanentlyAsync("DEL-SQLITE-01", Cursor(821), CancellationToken.None);
        Assert.True(deleted);
        Assert.Null(await repository.FindBarcodeLabelAsync("DEL-SQLITE-01", CancellationToken.None));

        // OutboxStore 必须能顺利反序列化该事件的 Notification 而不抛出 unsupported type 异常
        var pending = await outboxStore.GetPendingAsync("production-epoch", 20, CancellationToken.None);
        Assert.Equal(2, pending.Count);
        Assert.All(pending, p => Assert.Equal("BarcodeLabelChanged", p.Notification.EventType));
    }

    [Fact]
    public async Task DeleteBarcodeLabelPermanently_WhenRobotTasksExist_ThrowsChineseDomainRuleException()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var flow = NewFlow("DEL-FK-GUARD-01", 2);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(830), CancellationToken.None);
        var routed = await AdvanceToRoutedAsync(repository, flow.Id);

        var task = PickTask.Create(Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", 5, Now);
        var routedVersion = routed.Version;
        routed.BeginPicking(Now.AddMinutes(1));
        await repository.TryCommitPickRequestAsync(task, routed, routedVersion, 5, Cursor(831), CancellationToken.None);

        var storedTask = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        var execVer = storedTask.Version;
        storedTask.MarkExecuting(Now.AddMinutes(2));
        await repository.UpdatePickTaskAsync(storedTask, execVer, Cursor(832), CancellationToken.None);
        var executingTask = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        var doneVer = executingTask.Version;
        executingTask.MarkDone(Now.AddMinutes(3));
        await repository.UpdatePickTaskAsync(executingTask, doneVer, Cursor(833), CancellationToken.None);

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            repository.DeleteBarcodeLabelPermanentlyAsync(flow.Id, Cursor(834), CancellationToken.None).AsTask());

        Assert.Equal("BarcodeLabelHasRobotTasks", ex.Code);
        Assert.Contains("禁止物理删除", ex.Message);
        Assert.NotNull(await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None));
    }

    [Fact]
    public async Task BatchRemoveBarcodeLabels_PhysicalDeleteMultiple_CommitsAtomicallyWithSingleOutbox()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var outboxStore = _provider.GetRequiredService<IRealtimeOutboxStore>();

        var labels = new[]
        {
            BarcodeLabel.CreatePreRegistered("BATCH-PHY-01", LabelSource.Manual, Now, "WO-B", "FG-01", "成品1"),
            BarcodeLabel.CreatePreRegistered("BATCH-PHY-02", LabelSource.Manual, Now, "WO-B", "FG-01", "成品1"),
            BarcodeLabel.CreatePreRegistered("BATCH-PHY-03", LabelSource.Manual, Now, "WO-B", "FG-01", "成品1"),
        };
        await repository.BatchUpsertBarcodeLabelsAsync(labels, [], Cursor(840), CancellationToken.None);

        var result = await repository.BatchRemoveBarcodeLabelsAsync(
            [],
            ["BATCH-PHY-01", "BATCH-PHY-02"],
            Cursor(841),
            CancellationToken.None);

        Assert.Equal(0, result.SoftVoidedCount);
        Assert.Equal(2, result.PhysicalDeletedCount);
        Assert.Null(await repository.FindBarcodeLabelAsync("BATCH-PHY-01", CancellationToken.None));
        Assert.Null(await repository.FindBarcodeLabelAsync("BATCH-PHY-02", CancellationToken.None));
        Assert.NotNull(await repository.FindBarcodeLabelAsync("BATCH-PHY-03", CancellationToken.None));

        var pending = await outboxStore.GetPendingAsync("production-epoch", 20, CancellationToken.None);
        Assert.Equal(2, pending.Count);
        Assert.All(pending, p => Assert.Equal("BarcodeLabelChanged", p.Notification.EventType));
    }

    [Fact]
    public async Task BatchRemoveBarcodeLabels_WhenAnyHasRobotTasks_RollsBackEntirePhysicalBatch()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var safeLabel = BarcodeLabel.CreatePreRegistered("BATCH-FK-SAFE", LabelSource.Manual, Now, "WO-FK", "FG-01", "成品1");
        await repository.BatchUpsertBarcodeLabelsAsync([safeLabel], [], Cursor(850), CancellationToken.None);

        var flow = NewFlow("BATCH-FK-GUARD", 2);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(851), CancellationToken.None);
        var routed = await AdvanceToRoutedAsync(repository, flow.Id);

        var task = PickTask.Create(Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", 5, Now);
        var routedVer = routed.Version;
        routed.BeginPicking(Now.AddMinutes(1));
        await repository.TryCommitPickRequestAsync(task, routed, routedVer, 5, Cursor(852), CancellationToken.None);

        var storedTask = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        var execVer = storedTask.Version;
        storedTask.MarkExecuting(Now.AddMinutes(2));
        await repository.UpdatePickTaskAsync(storedTask, execVer, Cursor(853), CancellationToken.None);
        var executingTask = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        var doneVer = executingTask.Version;
        executingTask.MarkDone(Now.AddMinutes(3));
        await repository.UpdatePickTaskAsync(executingTask, doneVer, Cursor(854), CancellationToken.None);

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            repository.BatchRemoveBarcodeLabelsAsync([], [safeLabel.Id, flow.Id], Cursor(855), CancellationToken.None).AsTask());

        Assert.Equal("BarcodeLabelHasRobotTasks", ex.Code);
        // 整批回滚：同批传入的安全条码也不得被部分删除
        Assert.NotNull(await repository.FindBarcodeLabelAsync(safeLabel.Id, CancellationToken.None));
        Assert.NotNull(await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None));
    }
}
