using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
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
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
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

        var resultSeq = await repository.CommitBoxFlowIdentityAsync(flow, Cursor(1), CancellationToken.None);
        Assert.Equal(1, resultSeq);

        var persisted = await repository.FindBoxFlowAsync("BOX-ID-0001", CancellationToken.None);
        Assert.NotNull(persisted);
        Assert.Equal(BoxFlowStage.Identified, persisted!.Stage);
        Assert.Equal(resultSeq, persisted.QrResultSeq);
        Assert.Equal(10m, persisted.Recipe.NominalPackedUnitWeightKg);

        // INS-013：活动窗口内重复身份必须被唯一索引阻断，不能创建并行同身份流程。
        var duplicate = await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await repository.CommitBoxFlowIdentityAsync(
                NewFlow("BOX-ID-0001", 9), Cursor(2), CancellationToken.None));
        Assert.Equal("IdentityDuplicate", duplicate.Code);

        // 未持久化前查询不到（"先持久化再回写" 的读侧验证）。
        Assert.Null(await repository.FindBoxFlowAsync("BOX-ID-0002", CancellationToken.None));
    }

    [Fact]
    public async Task Weight_result_commit_allocates_unique_result_seqs_and_persists_judgment()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var flow = NewFlow("BOX-WT-0001", 5);
        await repository.CommitBoxFlowIdentityAsync(flow, Cursor(1), CancellationToken.None);
        var persisted = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;

        persisted.BeginWeighing(7, Now.AddMinutes(1));
        Assert.True(await repository.TryCommitScaleRequestAsync(persisted, 1, 7, Cursor(2), CancellationToken.None));

        var stored = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(BoxFlowStage.Weighing, stored.Stage);
        Assert.Equal(7, stored.ScaleReqSeq);

        var expectedVersion = stored.Version;
        stored.ApplyWeightResult(
            WeightJudgment.Evaluate(stored.Recipe.NominalPackedUnitWeightKg, WeightPolicyV1.Create("WeightPolicy-V1", 5), Evidence(10.2m)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "WeightPolicy-V1", Now.AddMinutes(2));
        var weightResultSeq = await repository.CommitWeightResultAsync(stored, expectedVersion, Cursor(3), CancellationToken.None);
        Assert.Equal(1, weightResultSeq);

        var judged = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(BoxFlowStage.Judged, judged.Stage);
        Assert.Equal(WeightVerdict.Continue, judged.Verdict);
        Assert.Equal(weightResultSeq, judged.WeightResultSeq);

        // 完成证据消费（INS-007）：终态事实与 Done 游标同事务提交。
        var expectedFinalVersion = judged.Version;
        judged.CompleteFromEvidence(WeightVerdict.Continue, 3, Now.AddMinutes(3));
        Assert.True(await repository.TryCommitCompletionEvidenceAsync(
            judged, expectedFinalVersion, null, 3, Cursor(4), CancellationToken.None));
        var final = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(BoxFlowStage.Weighed, final.Stage);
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
        await repository.CommitBoxFlowIdentityAsync(flow, Cursor(1), CancellationToken.None);
        var stored = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        stored.BeginWeighing(7, Now.AddMinutes(1));
        await repository.TryCommitScaleRequestAsync(stored, 1, 7, Cursor(2), CancellationToken.None);
        var roundtripped = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        roundtripped.ApplyWeightResult(
            new WeightJudgmentOutcome.NotJudgable("WeightPolicyUnconfigured", "no policy"),
            null, null, DeviceQuality.Unknown, DeviceFreshness.Unknown, false, Now.AddMinutes(2),
            "Unconfigured", Now.AddMinutes(2));
        await repository.CommitWeightResultAsync(roundtripped, 2, Cursor(3), CancellationToken.None);

        var blocked = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(BoxFlowStage.Blocked, blocked.Stage);
        Assert.Equal(BoxFlowBlockReason.WeightPolicyUnconfigured, blocked.BlockedReason);
        Assert.Equal("Unconfigured", blocked.PolicyVersion);
        Assert.Null(blocked.WeightKg);
        Assert.NotNull(blocked.EndedAt);

        var page = await repository.ReadBoxFlowsAsync(
            new BoxFlowQuery(1, 50, BoxFlowStage.Blocked, null), CancellationToken.None);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task Routing_facts_commit_idempotently_and_persist_route_decision()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var flow = NewFlow("BOX-ROUTE-0001", 3);
        await repository.CommitBoxFlowIdentityAsync(flow, Cursor(1), CancellationToken.None);

        // Weighed → Routing：游标与流程同事务推进（RTE-001）。
        var stored = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        stored.BeginWeighing(5, Now.AddMinutes(1));
        await repository.TryCommitScaleRequestAsync(stored, 1, 5, Cursor(2), CancellationToken.None);
        var weighed = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        weighed.ApplyWeightResult(
            WeightJudgment.Evaluate(weighed.Recipe.NominalPackedUnitWeightKg, WeightPolicyV1.Create("WeightPolicy-V1", 5), Evidence(10.2m)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "WeightPolicy-V1", Now.AddMinutes(2));
        await repository.CommitWeightResultAsync(weighed, weighed.Version - 1, Cursor(3), CancellationToken.None);
        var judged = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        judged.CompleteFromEvidence(WeightVerdict.Continue, 2, Now.AddMinutes(3));
        await repository.TryCommitCompletionEvidenceAsync(judged, judged.Version - 1, null, 2, Cursor(4), CancellationToken.None);

        var weighedFlow = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(BoxFlowStage.Weighed, weighedFlow.Stage);
        weighedFlow.BeginRouting(7, Now.AddMinutes(4));
        Assert.True(await repository.TryCommitRoutingRequestAsync(weighedFlow, weighedFlow.Version - 1, 7, Cursor(5), CancellationToken.None));
        Assert.False(await repository.TryCommitRoutingRequestAsync(weighedFlow, weighedFlow.Version - 1, 7, Cursor(6), CancellationToken.None));

        // 路由决策提交（RTE-003）：分配回写序号并持久化 RouteCommitted。
        var routing = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(BoxFlowStage.Routing, routing.Stage);
        routing.ApplyRouteDecision(PalletRoute.Upper, "RoutingPolicy-V1", Now.AddMinutes(5));
        var routeResultSeq = await repository.CommitRouteDecisionAsync(routing, routing.Version - 1, Cursor(7), CancellationToken.None);
        Assert.Equal(1, routeResultSeq);

        // 路由完成证据（RTE-005）：证据一致才提交 Routed；同 Seq 幂等。
        var committed = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(BoxFlowStage.RouteCommitted, committed.Stage);
        Assert.Equal(PalletRoute.Upper, committed.Route);
        committed.CompleteRouting(PalletRoute.Upper, 3, Now.AddMinutes(6));
        Assert.True(await repository.TryCommitRoutingCompletionAsync(committed, committed.Version - 1, null, 3, Cursor(8), CancellationToken.None));
        var routed = (await repository.FindBoxFlowAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(BoxFlowStage.Routed, routed.Stage);
        Assert.Equal(routeResultSeq, routed.RouteResultSeq);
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

    private static BoxFlow NewFlow(string barcode, long qrReqSeq) =>
        BoxFlow.Create(barcode, null, ProductionSnapshot, qrReqSeq, Now);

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
                new BoxPlacement(Guid.NewGuid(), 1, 200, 150, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 650, 150, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-01", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packagingId, 1, "PKG-01", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000));
        var compilation = RecipeCompiler.Compile(definition, dependencies, constraints, "recipe-rules/1");
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "engineer", Now);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, Now);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, Now);
        recipe.Publish(compilation, "publisher", "verified", Now);
        return recipe;
    }
}
