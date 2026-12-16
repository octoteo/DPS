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
using SqlSugar;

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
        Assert.True(await repository.TryCommitScaleRequestAsync(persisted, 1, Cursor(2), CancellationToken.None));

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

        // 完成证据消费（INS-007）：终态事实同事务提交，乐观锁防止重复提交。
        var expectedFinalVersion = judged.Version;
        judged.CompleteFromEvidence(WeightVerdict.Continue, 3, Now.AddMinutes(3));
        Assert.True(await repository.TryCommitCompletionEvidenceAsync(
            judged, expectedFinalVersion, null, Cursor(4), CancellationToken.None));
        var final = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Weighed, final.LineStage);
        await Assert.ThrowsAsync<DomainRuleException>(() => repository.TryCommitCompletionEvidenceAsync(
            judged, expectedFinalVersion, null, Cursor(5), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task Rejection_events_allocate_result_seqs()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var rejection = NewEvent(InspectionEventKinds.QrReadFailed, 0, "ReadFailed");

        var first = await repository.TryCommitQrRejectionAsync(rejection, Cursor(1), CancellationToken.None);
        var second = await repository.TryCommitQrRejectionAsync(NewEvent(InspectionEventKinds.QrReadFailed, 0, "ReadFailed"), Cursor(2), CancellationToken.None);

        Assert.True(first.Committed);
        Assert.Equal(1, first.ResultSeq);
        Assert.True(second.Committed);
        Assert.Equal(2, second.ResultSeq);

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
        await repository.TryCommitScaleRequestAsync(stored, 1, Cursor(2), CancellationToken.None);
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
        await repository.TryCommitScaleRequestAsync(stored, 1, Cursor(2), CancellationToken.None);
        var weighed = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        weighed.ApplyWeightResult(
            WeightJudgment.Evaluate(weighed.Recipe!.NominalPackedUnitWeightKg, WeightPolicyV1.Create("WeightPolicy-V1", 5), Evidence(10.2m)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now.AddMinutes(2),
            "WeightPolicy-V1", Now.AddMinutes(2));
        await repository.CommitWeightResultAsync(weighed, weighed.Version - 1, Cursor(3), CancellationToken.None);
        var judged = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        judged.CompleteFromEvidence(WeightVerdict.Continue, 2, Now.AddMinutes(3));
        await repository.TryCommitCompletionEvidenceAsync(judged, judged.Version - 1, null, Cursor(4), CancellationToken.None);

        var weighedFlow = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Weighed, weighedFlow.LineStage);
        weighedFlow.BeginRouting(Now.AddMinutes(4));
        Assert.True(await repository.TryCommitRoutingRequestAsync(weighedFlow, weighedFlow.Version - 1, Cursor(5), CancellationToken.None));
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            repository.TryCommitRoutingRequestAsync(weighedFlow, weighedFlow.Version - 1, Cursor(6), CancellationToken.None).AsTask());

        // 路由决策提交（RTE-003）：分配回写序号并持久化 RouteCommitted。
        var routing = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Routing, routing.LineStage);
        routing.ApplyRouteDecision(PalletRoute.Upper, "RoutingPolicy-V1", Now.AddMinutes(5));
        var routeResultSeq = await repository.CommitRouteDecisionAsync(routing, routing.Version - 1, Cursor(7), CancellationToken.None);
        Assert.Equal(1, routeResultSeq);

        // 路由完成证据（RTE-005）：证据一致才提交 Routed；重复提交被版本冲突拦截。
        var committed = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.RouteCommitted, committed.LineStage);
        Assert.Equal(PalletRoute.Upper, committed.Route);
        committed.CompleteRouting(PalletRoute.Upper, 3, Now.AddMinutes(6));
        Assert.True(await repository.TryCommitRoutingCompletionAsync(committed, committed.Version - 1, null, Cursor(8), CancellationToken.None));
        var routed = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Routed, routed.LineStage);
        Assert.NotNull(routed.RoutedAt);
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            repository.TryCommitRoutingCompletionAsync(committed, committed.Version - 1, null, Cursor(9), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task Routing_rejections_allocate_result_seqs()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var rejection = NewEvent(InspectionEventKinds.RouteIdentityMismatch, 0, "RouteIdentityMismatch");

        var first = await repository.TryCommitRoutingRejectionAsync(rejection, Cursor(1), CancellationToken.None);
        var second = await repository.TryCommitRoutingRejectionAsync(NewEvent(InspectionEventKinds.RouteIdentityMismatch, 0, "RouteIdentityMismatch"), Cursor(2), CancellationToken.None);

        Assert.True(first.Committed);
        Assert.Equal(1, first.ResultSeq);
        Assert.True(second.Committed);
        Assert.Equal(2, second.ResultSeq);
    }

    [Fact]
    public async Task Pick_task_coordinates_and_box_dimensions_survive_reload()
    {
        // 缺口径曾把坐标与箱规留空：重载后坐标被零值重建，机械手镜像比对必然失配。
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var flow = NewFlow("BOX-PICK-COORD-0001", 2);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(1), CancellationToken.None);
        var routed = await AdvanceToRoutedAsync(repository, flow.Id);

        var coordinate = new SpatialPoint4D(1300m, 2200m, 1150m, 90m);
        var task = PickTask.Create(
            Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", 7, coordinate, 2, Now,
            new BoxDimensions(600m, 400m, 300m), "A101");
        var routedVersion = routed.Version;
        routed.BeginPicking(Now.AddMinutes(1));
        await repository.TryCommitPickRequestAsync(task, routed, routedVersion, Cursor(2), CancellationToken.None);

        var reloaded = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;

        Assert.Equal(coordinate, reloaded.PickCoord);
        Assert.Equal(2, reloaded.SuctionCups);
        Assert.Equal(600m, reloaded.BoxLengthMm);
        Assert.Equal(400m, reloaded.BoxWidthMm);
        Assert.Equal(300m, reloaded.BoxHeightMm);
        Assert.Equal("A101", reloaded.StationId);
    }

    [Fact]
    public async Task Place_task_coordinates_and_cycle_link_survive_reload()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var production = _provider.GetRequiredService<IProductionRepository>();
        var recipes = _provider.GetRequiredService<IRecipeRepository>();
        var recipe = await SavePublishedRecipeAsync(recipes);

        var station = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        station.SetPalletPresence(true, Now, station.StateVersion);
        await production.UpdatePalletStationAsync(station, station.StateVersion - 1, Cursor(90), CancellationToken.None);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", Now, station.StateVersion);
        await production.StartPalletCycleAsync(station, station.StateVersion - 1, Cursor(3), CancellationToken.None);

        var flow = NewFlow("BOX-PLACE-COORD-0001", 2);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(4), CancellationToken.None);
        var routed = await AdvanceToRoutedAsync(repository, flow.Id);
        var routedVersion = routed.Version;
        routed.BeginPicking(Now);
        await repository.UpdateBarcodeLabelSimpleAsync(routed, routedVersion, Cursor(5), CancellationToken.None);
        var held = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        held.MarkHeldByRobot(Now);
        var heldVersion = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!.Version;
        await repository.UpdateBarcodeLabelSimpleAsync(held, heldVersion, Cursor(6), CancellationToken.None);

        var live = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        var position = live.CurrentCycle!.Recipe.Positions.OrderBy(item => item.GlobalSequence).First();
        var placeTask = PlaceTask.Create(
            Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", live.Id, live.Configuration.RouteDomain, position,
            new SpatialPoint4D(1500m, 2400m, 900m, 0m),
            new SpatialPoint4D(1500m, 2400m, 700m, 0m),
            suctionCups: 2, Now, palletCode: "A101", totalLayers: 5, totalBoxes: 30, palletCycleId: live.CurrentCycle.Id);
        var submitting = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var submittingVersion = submitting.Version;
        submitting.BeginPlacing(Now);
        await repository.TryCommitPlaceTaskAsync(placeTask, submitting, submittingVersion, Cursor(7), CancellationToken.None);

        var reloaded = (await repository.FindPlaceTaskAsync(placeTask.Id, CancellationToken.None))!;

        Assert.Equal(new SpatialPoint4D(1500m, 2400m, 900m, 0m), reloaded.PrePlaceCoord);
        Assert.Equal(new SpatialPoint4D(1500m, 2400m, 700m, 0m), reloaded.TargetCoord);
        Assert.Equal(2, reloaded.SuctionCups);
        Assert.Equal("A101", reloaded.PalletCode);
        Assert.Equal(5, reloaded.TotalLayers);
        Assert.Equal(30, reloaded.TotalBoxes);
        Assert.Equal(live.CurrentCycle.Id, reloaded.PalletCycleId);
    }

    [Fact]
    public async Task Place_task_layer_sequence_survives_reload_so_target_box_keeps_layer_scope()
    {
        // TargetBox 以层内箱序为准：第二层第 1 箱读回后仍应为 1，而不是全托第 9 箱。
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var production = _provider.GetRequiredService<IProductionRepository>();
        var recipes = _provider.GetRequiredService<IRecipeRepository>();
        var recipe = await SavePublishedRecipeAsync(recipes);

        var station = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        station.SetPalletPresence(true, Now, station.StateVersion);
        await production.UpdatePalletStationAsync(station, station.StateVersion - 1, Cursor(91), CancellationToken.None);
        station.StartCycle(Guid.NewGuid(), RecipeProductionSnapshot.Capture(recipe), new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, recipe.Publication!.Dependencies.FinishedMaterial.Code, recipe.Publication!.Dependencies.FinishedMaterial.Name), "operator", Now, station.StateVersion);
        await production.StartPalletCycleAsync(station, station.StateVersion - 1, Cursor(92), CancellationToken.None);

        var flow = NewFlow("BOX-LAYER-SEQ-0001", 2);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(93), CancellationToken.None);
        var routed = await AdvanceToRoutedAsync(repository, flow.Id);
        var routedVersion = routed.Version;
        routed.BeginPicking(Now);
        await repository.UpdateBarcodeLabelSimpleAsync(routed, routedVersion, Cursor(94), CancellationToken.None);
        var held = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        held.MarkHeldByRobot(Now);
        var heldVersion = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!.Version;
        await repository.UpdateBarcodeLabelSimpleAsync(held, heldVersion, Cursor(95), CancellationToken.None);

        var live = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        var position = new PalletPositionSnapshot(
            GlobalSequence: 9,
            LayerNumber: 2,
            PlacementId: Guid.NewGuid(),
            LayerSequence: 1,
            XMm: 0m,
            YMm: 0m,
            ZMm: 0m,
            Rotation: Domec.DPS.Domain.Recipes.BoxRotation.Deg0,
            LabelFace: "Front");
        var placeTask = PlaceTask.Create(
            Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", live.Id, live.Configuration.RouteDomain, position,
            new SpatialPoint4D(1500m, 2400m, 900m, 0m),
            new SpatialPoint4D(1500m, 2400m, 700m, 0m),
            suctionCups: 2, Now, palletCode: "A101", totalLayers: 5, totalBoxes: 30, palletCycleId: live.CurrentCycle!.Id);
        var submitting = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var submittingVersion = submitting.Version;
        submitting.BeginPlacing(Now);
        await repository.TryCommitPlaceTaskAsync(placeTask, submitting, submittingVersion, Cursor(96), CancellationToken.None);

        var reloaded = (await repository.FindPlaceTaskAsync(placeTask.Id, CancellationToken.None))!;

        Assert.Equal(9, reloaded.GlobalSequence);
        Assert.Equal(1, reloaded.LayerSequence);
        Assert.Equal(1, reloaded.TargetBox);
    }

    [Fact]
    public async Task Arrival_cycle_upsert_is_idempotent_for_same_station_and_cycle()
    {
        // 重订阅或 PLC 重发同轮 DataReady 时，首份数据事实不得被覆盖。
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var cycleId = Guid.NewGuid();
        var first = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), "CONVEYOR-01", "Station3028.PickRequest", "3028", PalletRoute.Upper, cycleId,
            "BOX-ARRIVAL-0001", 12.5m, 12.0m, 600m, 400m, 300m, null, Now);
        var stored = await repository.UpsertArrivalDataAsync(first, CancellationToken.None);
        Assert.Equal(first.Id, stored.Id);

        var replay = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), "CONVEYOR-01", "Station3028.PickRequest", "3028", PalletRoute.Upper, cycleId,
            "BOX-OTHER", 99m, 99m, 1m, 1m, 1m, null, Now.AddSeconds(1));
        var replayed = await repository.UpsertArrivalDataAsync(replay, CancellationToken.None);

        Assert.Equal(first.Id, replayed.Id);
        Assert.Equal("BOX-ARRIVAL-0001", replayed.Barcode);

        var found = (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!;
        Assert.Equal("BOX-ARRIVAL-0001", found.Barcode);
        Assert.Equal(600m, found.BoxLengthMm);
    }

    [Fact]
    public async Task Pick_baseline_locating_frame_round_trips_through_repository()
    {
        var repository = _provider.GetRequiredService<IPalletStationCalibrationRepository>();
        var baseline = (await repository.GetPickBaselineAsync(PalletRoute.Upper, CancellationToken.None))!;

        // 迁移后历史记录保留原值，但语义明确标记为「历史示教点」。
        Assert.Equal(PickFrameKind.LegacyTeachPoint, baseline.FrameKind);
        Assert.False(baseline.PickBaseline.IsLocatingFrame);

        baseline.ConfirmLocatingFaces(
            new PickBaseline(baseline.X, baseline.Y, baseline.Z, 0m,
                PickFrameKind.LocatingFaces, InwardUDeg: 0m, InwardVDeg: 90m, ApproachRDeg: 0m),
            "engineer:alice",
            Now,
            "定位面确认");
        await repository.SaveAsync(baseline, baseline.Version - 1, CancellationToken.None);

        var reloaded = (await repository.GetPickBaselineAsync(PalletRoute.Upper, CancellationToken.None))!;
        Assert.Equal(PickFrameKind.LocatingFaces, reloaded.FrameKind);
        Assert.Equal(0m, reloaded.InwardUDeg);
        Assert.Equal(90m, reloaded.InwardVDeg);
        Assert.Equal(0m, reloaded.ApproachRDeg);
        Assert.True(reloaded.PickBaseline.IsLocatingFrame);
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
        var taskSeq = await repository.TryCommitPickRequestAsync(task, routed, routedVersion, Cursor(2), CancellationToken.None);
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
    public async Task Pick_done_commit_updates_task_label_and_arrival_cycle_atomically()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var flow = NewFlow("BOX-PICK-DONE-ATOMIC", 2);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(1), CancellationToken.None);
        var routed = await AdvanceToRoutedAsync(repository, flow.Id);
        var routedVersion = routed.Version;
        routed.BeginPicking(Now.AddMinutes(1));
        var task = PickTask.Create(Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", 5, Now);
        await repository.TryCommitPickRequestAsync(task, routed, routedVersion, Cursor(2), CancellationToken.None);

        // 本轮抓取位到位周期：取料完成必须与任务、标签同事务推进为 PickDone。
        var cycleId = Guid.NewGuid();
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), "CONVEYOR-01", "Station3028.PickRequest", "3028", PalletRoute.Upper, cycleId,
            flow.Id, 12m, 11m, 400m, 300m, 250m, null, Now);
        await repository.UpsertArrivalDataAsync(cycle, CancellationToken.None);
        var stored = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        var executingVersion = stored.Version;
        stored.MarkExecuting(Now.AddMinutes(2));
        await repository.UpdatePickTaskAsync(stored, executingVersion, Cursor(3), CancellationToken.None);

        var executingTask = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        var pickingLabel = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var arrival = (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!;
        var expectedTaskVersion = executingTask.Version;
        var expectedLabelVersion = pickingLabel.Version;
        var expectedArrivalVersion = arrival.Version;
        executingTask.MarkDone(Now.AddMinutes(3));
        pickingLabel.MarkHeldByRobot(Now.AddMinutes(3));
        arrival.MarkPickCompleted(Now.AddMinutes(3));

        // 任一写入失败整体回滚：取料任务、持箱事实与到位周期不得出现部分提交。
        var failure = await Assert.ThrowsAsync<DomainRuleException>(() => repository.TryCommitPickDoneAsync(
            executingTask, expectedTaskVersion,
            pickingLabel, expectedLabelVersion - 1,
            arrival, expectedArrivalVersion,
            Cursor(4), CancellationToken.None).AsTask());
        Assert.Equal("BarcodeLabelVersionConflict", failure.Code);

        Assert.Equal(RobotTaskStatus.Executing,
            (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!.Status);
        Assert.Equal(LinePassStage.Picking,
            (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!.LineStage);
        Assert.Equal(ArrivalCycleStatus.AwaitingPick,
            (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!.Status);

        // 版本一致时三张表在同一事务提交成功。
        var retryTask = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        var retryLabel = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var retryCycle = (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!;
        var retryTaskVersion = retryTask.Version;
        var retryLabelVersion = retryLabel.Version;
        var retryCycleVersion = retryCycle.Version;
        retryTask.MarkDone(Now.AddMinutes(4));
        retryLabel.MarkHeldByRobot(Now.AddMinutes(4));
        retryCycle.MarkPickCompleted(Now.AddMinutes(4));
        Assert.True(await repository.TryCommitPickDoneAsync(
            retryTask, retryTaskVersion,
            retryLabel, retryLabelVersion,
            retryCycle, retryCycleVersion,
            Cursor(5), CancellationToken.None));

        Assert.Equal(RobotTaskStatus.Done,
            (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!.Status);
        Assert.Equal(LinePassStage.HeldByRobot,
            (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!.LineStage);
        Assert.Equal(ArrivalCycleStatus.PickDone,
            (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!.Status);
    }

    /// <summary>
    /// P1：人工确认仍在抓取位时，取料任务终态、标签回退与到位周期重新等待取料必须同事务提交；
    /// 周期版本冲突时整体回滚，避免「任务已取消但周期仍判定已消费」导致无法重新取料。
    /// </summary>
    [Fact]
    public async Task Pick_failure_commit_reopens_arrival_cycle_atomically_with_task_and_label()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var flow = NewFlow("BOX-STILL-AT-PICK-ATOMIC", 2);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(1), CancellationToken.None);
        var routed = await AdvanceToRoutedAsync(repository, flow.Id);
        var routedVersion = routed.Version;
        routed.BeginPicking(Now.AddMinutes(1));
        var task = PickTask.Create(Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", 5, Now);
        await repository.TryCommitPickRequestAsync(task, routed, routedVersion, Cursor(2), CancellationToken.None);

        var cycleId = Guid.NewGuid();
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), "CONVEYOR-01", "Station3028.PickRequest", "3028", PalletRoute.Upper, cycleId,
            flow.Id, 12m, 11m, 400m, 300m, 250m, null, Now);
        await repository.UpsertArrivalDataAsync(cycle, CancellationToken.None);
        var consumed = (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!;
        var consumedVersion = consumed.Version;
        consumed.MarkPickRequestConsumed(Now.AddMinutes(2));
        await repository.UpdateArrivalCycleAsync(consumed, consumedVersion, CancellationToken.None);

        var failingTask = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        var failingLabel = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var failingCycle = (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!;
        var taskVersion = failingTask.Version;
        var labelVersion = failingLabel.Version;
        var cycleVersion = failingCycle.Version;
        failingTask.MarkUnknown("人工确认仍在抓取位，受理回执缺失", Now.AddMinutes(3));
        failingTask.MarkFailed("人工确认仍在抓取位", Now.AddMinutes(3));
        failingLabel.ReturnToRouted(Now.AddMinutes(3));
        failingCycle.ReopenForPickRequest(Now.AddMinutes(3));

        var failure = await Assert.ThrowsAsync<DomainRuleException>(() => repository.TryCommitPickFailureAsync(
            failingTask, taskVersion,
            failingLabel, labelVersion,
            "人工确认仍在抓取位", Cursor(3),
            failingCycle, cycleVersion - 1,
            CancellationToken.None).AsTask());
        Assert.Equal("ArrivalCycleVersionConflict", failure.Code);
        Assert.Equal(LinePassStage.Picking,
            (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!.LineStage);
        Assert.Equal(ArrivalCycleStatus.PickDispatched,
            (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!.Status);

        var retryTask = (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!;
        var retryLabel = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var retryCycle = (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!;
        var retryTaskVersion = retryTask.Version;
        var retryLabelVersion = retryLabel.Version;
        var retryCycleVersion = retryCycle.Version;
        retryTask.MarkUnknown("人工确认仍在抓取位，受理回执缺失", Now.AddMinutes(4));
        retryTask.MarkFailed("人工确认仍在抓取位", Now.AddMinutes(4));
        retryLabel.ReturnToRouted(Now.AddMinutes(4));
        retryCycle.ReopenForPickRequest(Now.AddMinutes(4));
        Assert.True(await repository.TryCommitPickFailureAsync(
            retryTask, retryTaskVersion,
            retryLabel, retryLabelVersion,
            "人工确认仍在抓取位", Cursor(4),
            retryCycle, retryCycleVersion,
            CancellationToken.None));

        Assert.Equal(RobotTaskStatus.Failed,
            (await repository.FindPickTaskAsync(task.Id, CancellationToken.None))!.Status);
        Assert.Equal(LinePassStage.Routed,
            (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!.LineStage);
        Assert.Equal(ArrivalCycleStatus.AwaitingPick,
            (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!.Status);
    }

    /// <summary>
    /// P0 回归：0054 迁移后真实 SQLite 必须允许到位周期从 PickDone 推进到 PickChannelReleased。
    /// 修复前该写入会触发 CHECK constraint failed，导致机械手持箱后命令 15 无法派发。
    /// </summary>
    [Fact]
    public async Task Pick_channel_released_status_persists_on_real_sqlite()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var cycleId = Guid.NewGuid();
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(), "CONVEYOR-01", "Station3028.PickRequest", "3028", PalletRoute.Upper, cycleId,
            "BOX-CHANNEL-RELEASED", 12m, 11m, 400m, 300m, 250m, null, Now);
        await repository.UpsertArrivalDataAsync(cycle, CancellationToken.None);

        var done = (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!;
        var doneVersion = done.Version;
        done.MarkPickCompleted(Now.AddMinutes(1));
        await repository.UpdateArrivalCycleAsync(done, doneVersion, CancellationToken.None);

        var releasing = (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!;
        var releasingVersion = releasing.Version;
        releasing.MarkPickChannelReleased(Now.AddMinutes(2));
        Assert.True(await repository.TryMarkPickChannelReleasedAsync(releasing, releasingVersion, CancellationToken.None));

        var stored = (await repository.FindArrivalCycleAsync("Station3028.PickRequest", cycleId, CancellationToken.None))!;
        Assert.Equal(ArrivalCycleStatus.PickChannelReleased, stored.Status);
        Assert.NotNull(stored.PickDoneAt);
    }

    [Fact]
    public async Task Pick_request_commit_rejects_second_pick_while_area_still_holds_a_box()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var heldFlow = NewFlow("BOX-HELD-GUARD-A", 2);
        await repository.CommitBarcodeLabelIdentityAsync(heldFlow, null, Cursor(1), CancellationToken.None);
        var heldRouted = await AdvanceToRoutedAsync(repository, heldFlow.Id);
        var heldRoutedVersion = heldRouted.Version;
        heldRouted.BeginPicking(Now.AddMinutes(1));
        var heldTask = PickTask.Create(Guid.NewGuid(), heldFlow.Id, PalletRoute.Upper, "Robot1", 5, Now);
        await repository.TryCommitPickRequestAsync(heldTask, heldRouted, heldRoutedVersion, Cursor(2), CancellationToken.None);

        // 取料任务 Done、放料任务尚未提交：纸箱仍在机械手上，只体现在标签持箱阶段。
        var storedTask = (await repository.FindPickTaskAsync(heldTask.Id, CancellationToken.None))!;
        var executingVersion = storedTask.Version;
        storedTask.MarkExecuting(Now.AddMinutes(2));
        await repository.UpdatePickTaskAsync(storedTask, executingVersion, Cursor(3), CancellationToken.None);
        var doneTask = (await repository.FindPickTaskAsync(heldTask.Id, CancellationToken.None))!;
        var doneVersion = doneTask.Version;
        doneTask.MarkDone(Now.AddMinutes(3));
        await repository.UpdatePickTaskAsync(doneTask, doneVersion, Cursor(4), CancellationToken.None);
        var heldLabel = (await repository.FindBarcodeLabelAsync(heldFlow.Id, CancellationToken.None))!;
        var heldLabelVersion = heldLabel.Version;
        heldLabel.MarkHeldByRobot(Now.AddMinutes(3));
        await repository.UpdateBarcodeLabelSimpleAsync(heldLabel, heldLabelVersion, Cursor(5), CancellationToken.None);

        Assert.True(await repository.HasHeldBoxForAreaAsync(PalletRoute.Upper, CancellationToken.None));
        Assert.False(await repository.HasHeldBoxForAreaAsync(PalletRoute.Lower, CancellationToken.None));
        Assert.True(await repository.IsRobotOccupiedAsync("Robot1", PalletRoute.Upper, CancellationToken.None));
        Assert.False(await repository.IsRobotOccupiedAsync("Robot2", PalletRoute.Lower, CancellationToken.None));

        var next = NewFlow("BOX-NEXT-GUARD-B", 2);
        await repository.CommitBarcodeLabelIdentityAsync(next, null, Cursor(6), CancellationToken.None);
        var nextRouted = await AdvanceToRoutedAsync(repository, next.Id, cursorBase: 950);
        var nextVersion = nextRouted.Version;
        nextRouted.BeginPicking(Now.AddMinutes(4));
        var nextTask = PickTask.Create(Guid.NewGuid(), next.Id, PalletRoute.Upper, "Robot1", 6, Now);
        var nextSeq = await repository.TryCommitPickRequestAsync(
            nextTask, nextRouted, nextVersion, Cursor(7), CancellationToken.None);
        Assert.Equal(0, nextSeq);
        Assert.Empty(await repository.ReadPickTasksByBarcodeAsync(next.Id, CancellationToken.None));

        // 确认放下（Placed）后才释放本区通道。
        var placingLabel = (await repository.FindBarcodeLabelAsync(heldFlow.Id, CancellationToken.None))!;
        var placingVersion = placingLabel.Version;
        placingLabel.BeginPlacing(Now.AddMinutes(5));
        await repository.UpdateBarcodeLabelSimpleAsync(placingLabel, placingVersion, Cursor(8), CancellationToken.None);
        Assert.True(await repository.HasHeldBoxForAreaAsync(PalletRoute.Upper, CancellationToken.None));
        var placedLabel = (await repository.FindBarcodeLabelAsync(heldFlow.Id, CancellationToken.None))!;
        var placedVersion = placedLabel.Version;
        placedLabel.MarkPlaced(Now.AddMinutes(6));
        await repository.UpdateBarcodeLabelSimpleAsync(placedLabel, placedVersion, Cursor(9), CancellationToken.None);
        Assert.False(await repository.HasHeldBoxForAreaAsync(PalletRoute.Upper, CancellationToken.None));
    }

    [Fact]
    public async Task Route_decision_and_new_pallet_cycle_commit_and_roll_back_together()
    {
        var inspection = _provider.GetRequiredService<IInspectionRepository>();
        var production = _provider.GetRequiredService<IProductionRepository>();
        var outbox = _provider.GetRequiredService<IRealtimeOutboxStore>();
        var recipe = await SavePublishedRecipeAsync(_provider.GetRequiredService<IRecipeRepository>());
        var snapshot = RecipeProductionSnapshot.Capture(recipe);
        var finished = recipe.Publication!.Dependencies.FinishedMaterial;
        var material = new PalletCycleMaterial(recipe.Definition.FinishedMaterialId, finished.Code, finished.Name);

        var station = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        station.SetPalletPresence(true, Now, station.StateVersion);
        await production.UpdatePalletStationAsync(station, station.StateVersion - 1, Cursor(907), CancellationToken.None);
        var expectedStationVersion = station.StateVersion;

        var label = BarcodeLabel.CreateFromScan("BOX-S2-ATOMIC", snapshot, Now);
        await inspection.CommitBarcodeLabelIdentityAsync(label, null, Cursor(908), CancellationToken.None);
        var routing = await AdvanceToRoutingAsync(inspection, label.Id);
        var expectedLabelVersion = routing.Version;
        var pendingBefore = await outbox.GetPendingAsync("production-epoch", 30, CancellationToken.None);
        var rejectedCycle = Guid.NewGuid();
        station.StartCycle(rejectedCycle, snapshot, material, "operator", Now, expectedStationVersion);
        routing.ApplyRouteDecision(PalletRoute.Lower, "RoutingPolicy-V1", Now, station.Id, rejectedCycle);

        var exception = await Assert.ThrowsAsync<DomainRuleException>(() => inspection.CommitRouteDecisionAsync(
            routing, expectedLabelVersion - 1, Cursor(947), CancellationToken.None,
            new PalletCycleStart(station, expectedStationVersion, Cursor(946))).AsTask());

        Assert.Equal("BarcodeLabelVersionConflict", exception.Code);
        var restoredStation = (await production.FindPalletStationAsync(station.Id, CancellationToken.None))!;
        Assert.Equal(PalletStationState.Empty, restoredStation.State);
        Assert.Equal(expectedStationVersion, restoredStation.StateVersion);
        Assert.Null(await production.FindPalletCycleAsync(rejectedCycle, CancellationToken.None));
        var restoredLabel = (await inspection.FindBarcodeLabelAsync(label.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Routing, restoredLabel.LineStage);
        Assert.Null(restoredLabel.ReservedPalletStationId);
        Assert.Null(restoredLabel.ReservedPalletCycleId);
        Assert.Equal(pendingBefore.Count, (await outbox.GetPendingAsync("production-epoch", 30, CancellationToken.None)).Count);

        var committedCycle = Guid.NewGuid();
        restoredStation.StartCycle(committedCycle, snapshot, material, "operator", Now, expectedStationVersion);
        restoredLabel.ApplyRouteDecision(PalletRoute.Lower, "RoutingPolicy-V1", Now, station.Id, committedCycle);
        var routeSequence = await inspection.CommitRouteDecisionAsync(
            restoredLabel, expectedLabelVersion, Cursor(949), CancellationToken.None,
            new PalletCycleStart(restoredStation, expectedStationVersion, Cursor(948)));

        Assert.Equal(1, routeSequence);
        var activeStation = (await production.FindPalletStationAsync(station.Id, CancellationToken.None))!;
        Assert.Equal(PalletStationState.Active, activeStation.State);
        Assert.Equal(committedCycle, activeStation.CurrentCycle!.Id);
        Assert.EndsWith("0001", activeStation.CurrentCycle.DocumentNo);
        Assert.Equal(0, activeStation.CurrentCycle.TotalPlacedCount);
        var reservedLabel = (await inspection.FindBarcodeLabelAsync(label.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.RouteCommitted, reservedLabel.LineStage);
        Assert.Equal(station.Id, reservedLabel.ReservedPalletStationId);
        Assert.Equal(committedCycle, reservedLabel.ReservedPalletCycleId);
        Assert.Equal(pendingBefore.Count + 2, (await outbox.GetPendingAsync("production-epoch", 30, CancellationToken.None)).Count);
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
            placeTask, placingFlow, placingFlowVersion, Cursor(8), CancellationToken.None);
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
            Cursor(9), Cursor(10), CancellationToken.None));

        var finalStation = (await production.FindPalletStationAsync("A101", CancellationToken.None))!;
        Assert.Equal(1, finalStation.CurrentCycle!.TotalPlacedCount);
        var finalFlow = (await repository.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        Assert.Equal(LinePassStage.Placed, finalFlow.LineStage);
        var finalTask = (await repository.FindPlaceTaskAsync(placeTask.Id, CancellationToken.None))!;
        Assert.Equal(RobotTaskStatus.Done, finalTask.Status);

        // 重复 Done 不重复计数（PLZ-007）。
        await Assert.ThrowsAsync<DomainRuleException>(() => repository.TryCommitPlaceDoneAsync(
            placeTask, placeTask.Version - 1,
            finalStation, finalStation.StateVersion - 1,
            finalFlow, finalFlow.Version - 1,
            Cursor(10), Cursor(11), CancellationToken.None).AsTask());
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

    private static async Task<BarcodeLabel> AdvanceToRoutingAsync(
        IInspectionRepository repository,
        string barcode,
        long cursorBase = 940)
    {
        var current = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var identifiedVersion = current.Version;
        current.BeginWeighing(Now);
        await repository.TryCommitScaleRequestAsync(current, identifiedVersion, Cursor(cursorBase), CancellationToken.None);
        var weighing = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var weighingVersion = weighing.Version;
        weighing.ApplyWeightResult(
            WeightJudgment.Evaluate(weighing.Recipe!.NominalPackedUnitWeightKg, WeightPolicyV1.Create("WeightPolicy-V1", 5), Evidence(10.2m)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now,
            "WeightPolicy-V1", Now);
        await repository.CommitWeightResultAsync(weighing, weighingVersion, Cursor(cursorBase + 1), CancellationToken.None);
        var judged = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var judgedVersion = judged.Version;
        judged.CompleteFromEvidence(WeightVerdict.Continue, 1, Now);
        await repository.TryCommitCompletionEvidenceAsync(judged, judgedVersion, null, Cursor(cursorBase + 2), CancellationToken.None);
        var weighed = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var weighedVersion = weighed.Version;
        weighed.BeginRouting(Now);
        await repository.TryCommitRoutingRequestAsync(weighed, weighedVersion, Cursor(cursorBase + 3), CancellationToken.None);
        return (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
    }

    /// <summary>把已建身份流程推进到 Routed（称重合格 + 路由 Upper 提交 + 完成证据），供任务测试使用。</summary>
    private static async Task<BarcodeLabel> AdvanceToRoutedAsync(
        IInspectionRepository repository,
        string barcode,
        long cursorBase = 940)
    {
        var routing = await AdvanceToRoutingAsync(repository, barcode, cursorBase);
        var routingVersion = routing.Version;
        routing.ApplyRouteDecision(PalletRoute.Upper, "RoutingPolicy-V1", Now);
        await repository.CommitRouteDecisionAsync(routing, routingVersion, Cursor(cursorBase + 5), CancellationToken.None);
        var committed = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var committedVersion = committed.Version;
        committed.CompleteRouting(PalletRoute.Upper, 2, Now);
        await repository.TryCommitRoutingCompletionAsync(committed, committedVersion, null, Cursor(cursorBase + 4), CancellationToken.None);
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
        await repository.TryCommitPickRequestAsync(task, routed, routedVersion, Cursor(831), CancellationToken.None);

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
        await repository.TryCommitPickRequestAsync(task, routed, routedVer, Cursor(852), CancellationToken.None);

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

    /// <summary>
    /// 同一到位周期在首次取料请求撤销时已成功复位，随后重新取料、完成并再次撤销：
    /// 最终复位仍处于未派发时，重启对账必须按「本次取料完成之后」的记录判定，
    /// 不得被早期的成功复位记录掩盖。
    /// </summary>
    [Fact]
    public async Task ArrivalResetState_EarlierSuccessBeforePickCompletionDoesNotHideFinalNotDispatched()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var database = _provider.GetRequiredService<ISqlSugarClient>();
        var cycleId = Guid.NewGuid();
        var pickDoneAt = new DateTimeOffset(2026, 12, 16, 2, 0, 10, TimeSpan.Zero);

        // 第一次取料请求撤销：在取料完成事实之前已成功复位。
        InsertArrivalResetEffect(database, cycleId, pickDoneAt: null,
            createdAt: pickDoneAt.AddSeconds(-30), state: "Completed", outcome: "Succeeded",
            attempt: 1, journalOutcome: "Succeeded");
        // 最终复位：确定性预派发拒绝（未派发），outbox outcome 为空，仅派发日志记录 NotDispatched。
        InsertArrivalResetEffect(database, cycleId, pickDoneAt: pickDoneAt.ToString("O"),
            createdAt: pickDoneAt.AddSeconds(2), state: "Completed", outcome: null,
            attempt: 1, journalOutcome: "NotDispatched");

        var state = await repository.GetArrivalHandshakeResetStateAsync(
            cycleId, pickDoneAt, "PickRequest", CancellationToken.None);

        Assert.Equal(ArrivalHandshakeResetState.NotDispatched, state);
    }

    [Fact]
    public async Task ArrivalResetState_AnchorsByCreatedAtWhenHistoricalPayloadHasNoPickDoneAt()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var database = _provider.GetRequiredService<ISqlSugarClient>();
        var cycleId = Guid.NewGuid();
        var pickDoneAt = new DateTimeOffset(2026, 12, 16, 2, 0, 10, TimeSpan.Zero);

        InsertArrivalResetEffect(database, cycleId, pickDoneAt: null,
            createdAt: pickDoneAt.AddSeconds(-30), state: "Completed", outcome: "Succeeded",
            attempt: 1, journalOutcome: "Succeeded");
        // 历史记录没有 pickDoneAt 锚点：按 created_at 归属到本次取料完成之后。
        InsertArrivalResetEffect(database, cycleId, pickDoneAt: null,
            createdAt: pickDoneAt.AddSeconds(2), state: "Completed", outcome: null,
            attempt: 1, journalOutcome: "NotDispatched");

        var state = await repository.GetArrivalHandshakeResetStateAsync(
            cycleId, pickDoneAt, "PickRequest", CancellationToken.None);

        Assert.Equal(ArrivalHandshakeResetState.NotDispatched, state);
    }

    [Theory]
    [InlineData("ProtocolRejected", null, ArrivalHandshakeResetState.Failed)]
    [InlineData("RemoteRejected", null, ArrivalHandshakeResetState.Failed)]
    [InlineData("RemoteFailed", null, ArrivalHandshakeResetState.Failed)]
    [InlineData(null, "RemoteFailed", ArrivalHandshakeResetState.Failed)]
    [InlineData("DispatchedButUnknown", null, ArrivalHandshakeResetState.Unknown)]
    [InlineData(null, "DispatchedButUnknown", ArrivalHandshakeResetState.Unknown)]
    [InlineData("Succeeded", null, ArrivalHandshakeResetState.Succeeded)]
    public async Task ArrivalResetState_ClassifiesFinalPhysicalOutcome(
        string? outcome,
        string? journalOutcome,
        ArrivalHandshakeResetState expected)
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var database = _provider.GetRequiredService<ISqlSugarClient>();
        var cycleId = Guid.NewGuid();
        var pickDoneAt = new DateTimeOffset(2026, 12, 16, 3, 0, 0, TimeSpan.Zero);

        InsertArrivalResetEffect(database, cycleId, pickDoneAt: pickDoneAt.ToString("O"),
            createdAt: pickDoneAt.AddSeconds(2), state: "Completed", outcome: outcome,
            attempt: 1, journalOutcome: journalOutcome ?? outcome);

        var state = await repository.GetArrivalHandshakeResetStateAsync(
            cycleId, pickDoneAt, "PickRequest", CancellationToken.None);

        Assert.Equal(expected, state);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Dispatching")]
    public async Task ArrivalResetState_TreatsPendingOrDispatchingAsInFlight(string outboxState)
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var database = _provider.GetRequiredService<ISqlSugarClient>();
        var cycleId = Guid.NewGuid();
        var pickDoneAt = new DateTimeOffset(2026, 12, 16, 4, 0, 0, TimeSpan.Zero);

        InsertArrivalResetEffect(database, cycleId, pickDoneAt: pickDoneAt.ToString("O"),
            createdAt: pickDoneAt.AddSeconds(2), state: outboxState, outcome: null,
            attempt: outboxState == "Dispatching" ? 1 : 0, journalOutcome: null);

        var state = await repository.GetArrivalHandshakeResetStateAsync(
            cycleId, pickDoneAt, "PickRequest", CancellationToken.None);

        Assert.Equal(ArrivalHandshakeResetState.InFlight, state);
    }

    [Fact]
    public async Task ArrivalResetState_LatestRecordAfterPickCompletionWinsAndScopeIsIsolated()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var database = _provider.GetRequiredService<ISqlSugarClient>();
        var cycleId = Guid.NewGuid();
        var pickDoneAt = new DateTimeOffset(2026, 12, 16, 5, 0, 0, TimeSpan.Zero);

        // 取料完成之后的 DataReady 复位成功与本轮 PickRequest 复位无关。
        InsertArrivalResetEffect(database, cycleId, pickDoneAt: pickDoneAt.ToString("O"),
            createdAt: pickDoneAt.AddSeconds(1), state: "Completed", outcome: "Succeeded",
            attempt: 1, journalOutcome: "Succeeded", scope: "DataReady");
        // 第一次补偿失败，随后补偿成功：最近一条记录为成功，不得重复补偿。
        InsertArrivalResetEffect(database, cycleId, pickDoneAt: pickDoneAt.ToString("O"),
            createdAt: pickDoneAt.AddSeconds(2), state: "Completed", outcome: "RemoteFailed",
            attempt: 1, journalOutcome: "RemoteFailed");
        InsertArrivalResetEffect(database, cycleId, pickDoneAt: pickDoneAt.ToString("O"),
            createdAt: pickDoneAt.AddSeconds(7), state: "Completed", outcome: "Succeeded",
            attempt: 1, journalOutcome: "Succeeded");

        var state = await repository.GetArrivalHandshakeResetStateAsync(
            cycleId, pickDoneAt, "PickRequest", CancellationToken.None);

        Assert.Equal(ArrivalHandshakeResetState.Succeeded, state);
    }

    [Fact]
    public async Task ArrivalResetState_WithNoRecordAfterPickCompletionIsNotDispatched()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var database = _provider.GetRequiredService<ISqlSugarClient>();
        var cycleId = Guid.NewGuid();
        var pickDoneAt = new DateTimeOffset(2026, 12, 16, 6, 0, 0, TimeSpan.Zero);

        InsertArrivalResetEffect(database, cycleId, pickDoneAt: null,
            createdAt: pickDoneAt.AddSeconds(-5), state: "Completed", outcome: "Succeeded",
            attempt: 1, journalOutcome: "Succeeded");

        var state = await repository.GetArrivalHandshakeResetStateAsync(
            cycleId, pickDoneAt, "PickRequest", CancellationToken.None);

        Assert.Equal(ArrivalHandshakeResetState.NotDispatched, state);
    }

    [Fact]
    public async Task ArrivalResetState_PayloadPickDoneAtIsAuthoritativeOverNewerCreatedAt()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var database = _provider.GetRequiredService<ISqlSugarClient>();
        var cycleId = Guid.NewGuid();
        var pickDoneAt = new DateTimeOffset(2026, 12, 16, 7, 0, 0, TimeSpan.Zero);

        // payload 自带的取料完成时刻与本次不同：即使 created_at 更新，也不属于本次取料完成后的复位。
        InsertArrivalResetEffect(database, cycleId, pickDoneAt: pickDoneAt.AddSeconds(-30).ToString("O"),
            createdAt: pickDoneAt.AddSeconds(5), state: "Completed", outcome: "Succeeded",
            attempt: 1, journalOutcome: "Succeeded");

        var state = await repository.GetArrivalHandshakeResetStateAsync(
            cycleId, pickDoneAt, "PickRequest", CancellationToken.None);

        Assert.Equal(ArrivalHandshakeResetState.NotDispatched, state);
    }

    [Fact]
    public async Task ArrivalResetState_HistoricalRecordAtExactPickCompletionTickIsIncluded()
    {
        var repository = _provider.GetRequiredService<IInspectionRepository>();
        var database = _provider.GetRequiredService<ISqlSugarClient>();
        var cycleId = Guid.NewGuid();
        var pickDoneAt = new DateTimeOffset(2026, 12, 16, 8, 0, 0, TimeSpan.Zero);

        InsertArrivalResetEffect(database, cycleId, pickDoneAt: null,
            createdAt: pickDoneAt, state: "Completed", outcome: "Succeeded",
            attempt: 1, journalOutcome: "Succeeded");

        var state = await repository.GetArrivalHandshakeResetStateAsync(
            cycleId, pickDoneAt, "PickRequest", CancellationToken.None);

        Assert.Equal(ArrivalHandshakeResetState.Succeeded, state);
    }

    private static void InsertArrivalResetEffect(
        ISqlSugarClient database,
        Guid cycleId,
        string? pickDoneAt,
        DateTimeOffset createdAt,
        string state,
        string? outcome,
        int attempt,
        string? journalOutcome,
        string scope = "PickRequest")
    {
        var effectId = Guid.NewGuid().ToString("D");
        var payload = pickDoneAt is null
            ? JsonSerializer.Serialize(new { cycleId, scope })
            : JsonSerializer.Serialize(new { cycleId, scope, pickDoneAt });
        database.Ado.ExecuteCommand(
            """
            INSERT INTO device_outbox
                (effect_id, command_id, intent_id, device_id, operation_key, payload_json,
                 idempotency_key, state, attempt_count, current_dispatch_id, outcome,
                 created_at, updated_at, completed_at)
            VALUES
                (@effectId, @commandId, @intentId, 'CONVEYOR-01',
                 'Conveyor.V1:Operation.StationArrivalHandshakeReset', @payload,
                 @idempotencyKey, @state, @attempt, NULL, @outcome,
                 @createdAt, @createdAt, @completedAt);
            """,
            new SugarParameter("@effectId", effectId),
            new SugarParameter("@commandId", Guid.NewGuid().ToString("D")),
            new SugarParameter("@intentId", Guid.NewGuid().ToString("D")),
            new SugarParameter("@payload", payload),
            new SugarParameter("@idempotencyKey", Guid.NewGuid().ToString("D")),
            new SugarParameter("@state", state),
            new SugarParameter("@attempt", attempt),
            new SugarParameter("@outcome", (object?)outcome ?? DBNull.Value),
            new SugarParameter("@createdAt", createdAt.ToString("O")),
            new SugarParameter("@completedAt",
                state == "Completed" ? createdAt.AddSeconds(1).ToString("O") : DBNull.Value));
        if (attempt >= 1 && journalOutcome is not null)
        {
            database.Ado.ExecuteCommand(
                """
                INSERT INTO device_dispatch_journal
                    (dispatch_id, effect_id, command_id, attempt, server_epoch,
                     started_at, completed_at, outcome, protocol_code, detail)
                SELECT @dispatchId, effect_id, command_id, @attempt, 'test-epoch',
                       @startedAt, @completedAt, @outcome, NULL, NULL
                FROM device_outbox WHERE effect_id = @effectId;
                """,
                new SugarParameter("@dispatchId", Guid.NewGuid().ToString("D")),
                new SugarParameter("@effectId", effectId),
                new SugarParameter("@attempt", attempt),
                new SugarParameter("@startedAt", createdAt.ToString("O")),
                new SugarParameter("@completedAt", createdAt.AddSeconds(1).ToString("O")),
                new SugarParameter("@outcome", journalOutcome));
        }
    }
}
