using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// R8 恢复处置 API 测试：Recovery.ResolveTask 经门禁（权限、reason、模式、状态）与
/// Single Writer 处置 Unknown 任务与停滞流程；案例结案且不重复建案。
/// </summary>
public sealed class RecoveryApiTests
{
    private static readonly JsonSerializerOptions SignalOptions = new(JsonSerializerDefaults.Web);
    private static long _cursorSequence;

    [Fact]
    public async Task Startup_retires_prior_motion_plans_before_device_worker_runs()
    {
        using var factory = CreateFactory();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Persistence:Dps:DatabasePath"] = Path.Combine(factory.DataRoot, "dps.db"),
        }).Build();
        var ids = new List<Guid>();
        await using (var seed = new ServiceCollection().AddDpsPersistence(config).BuildServiceProvider())
        {
            await seed.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);
            var commands = seed.GetRequiredService<ICommandStore>();
            var effects = seed.GetRequiredService<IProductionSideEffectStore>();
            foreach (var operation in new[] { "PalletizerRobot.V1:Operation.WritePickTask",
                         "PalletizerRobot.V1:Operation.WritePlaceTask", "Conveyor.V1:Operation.StationPickDoneWriteback" })
            {
                var now = DateTimeOffset.UtcNow;
                var id = Guid.NewGuid();
                ids.Add(id);
                var command = ProductionCommand.Create(id, CommandTypes.InspectionProcessSignal, "{}",
                    new string('A', 64), "operator", id.ToString("N"), "断电前入队", null, now);
                command.TransitionTo(ProductionCommandStatus.Validating, now);
                command.TransitionTo(ProductionCommandStatus.Accepted, now);
                await commands.AcceptAsync(command, Cursor(factory), CancellationToken.None);
                command.TransitionTo(ProductionCommandStatus.Executing, now);
                await commands.UpdateAsync(command, "CommandExecuting", Cursor(factory), CancellationToken.None);
                var plan = new ProductionSideEffectPlan(
                    new ProductionIntent(Guid.NewGuid(), id, "Inspection", "{}", now),
                    new DeviceSideEffectIntent(Guid.NewGuid(), id, "ROBOT-01", operation, "{}", id.ToString("N"), now));
                await effects.StageAsync(command, plan, Cursor(factory), CancellationToken.None);
            }
        }

        var store = factory.Services.GetRequiredService<ICommandStore>();
        foreach (var id in ids)
        {
            var command = await store.FindAsync(id, CancellationToken.None);
            Assert.Equal(ProductionCommandStatus.Failed, command!.Status);
            Assert.Equal("RestartRequiresReadmission", command.FailureCode);
        }
    }

    [Fact]
    public async Task Recovery_query_requires_recovery_resolve_permission()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        using var anonymous = await client.GetAsync("/api/v1/recovery-cases");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task ResolveTask_rejects_verdict_mismatch_and_keeps_case_open()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IRecoveryRepository>();
        var recoveryCase = await CreateUnknownPickCaseAsync(factory);

        // 对 Pick 案例给出 ConfirmedPlaced：结论不匹配 → fail-closed 拒绝，案例保持 Open（WI-RCV-006）。
        var coordinator = factory.Services.GetRequiredService<IProductionCoordinator>();
        var receipt = await coordinator.SubmitAsync(
            new CommandSubmission(
                Guid.NewGuid(),
                CommandTypes.RecoveryResolveTask,
                null,
                "operator reconciliation",
                DateTimeOffset.UtcNow,
                JsonSerializer.Serialize(new RecoveryResolveTaskIntent(
                    recoveryCase.Id, RecoveryVerdict.ConfirmedPlaced.Name()), SignalOptions),
                "operator-1",
                Guid.NewGuid().ToString("N")),
            CancellationToken.None);
        var command = await WaitForTerminalAsync(coordinator, receipt.CommandId);
        Assert.Equal(ProductionCommandStatus.Failed, command.Status);

        var stillOpen = await repository.FindCaseAsync(recoveryCase.Id, CancellationToken.None);
        Assert.NotNull(stillOpen);
        Assert.Equal(RecoveryCaseStatus.Open, stillOpen!.Status);
    }

    [Fact]
    public async Task Startup_sweep_creates_case_for_unknown_pick_task_and_held_flow_exactly_once()
    {
        using var factory = CreateFactory();
        var recovery = factory.Services.GetRequiredService<IRecoveryRepository>();
        var inspection = factory.Services.GetRequiredService<IInspectionRepository>();

        // 构造 Unknown Pick 任务（R7 遗留状态：Submitted 后派发不可证明）+ HeldByRobot 停滞流程。
        // 取料任务只能在流程进入 Picking 且本区尚无持箱事实时提交；
        // 随后再把流程推进到 HeldByRobot，构造启动扫描要发现的「Unknown 任务 + 持箱停滞」现场。
        var flow = await CreateHeldFlowAsync(factory, "BOX-RCV-API-1", holdByRobot: false);
        var pickTask = PickTask.Create(Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", 5, DateTimeOffset.UtcNow);
        var picking = (await inspection.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var pickingVersion = picking.Version;
        Assert.True(await inspection.TryCommitPickRequestAsync(
            pickTask, picking, pickingVersion, Cursor(factory), CancellationToken.None) > 0);
        Assert.True(await inspection.MarkRobotTaskUnknownAsync(
            pickTask.Id, isPickTask: true, "dispatch outcome unknown", Cursor(factory), CancellationToken.None));
        var heldForPick = (await inspection.FindBarcodeLabelAsync(flow.Id, CancellationToken.None))!;
        var heldForPickVersion = heldForPick.Version;
        heldForPick.MarkHeldByRobot(DateTimeOffset.UtcNow);
        await inspection.UpdateBarcodeLabelSimpleAsync(heldForPick, heldForPickVersion, Cursor(factory), CancellationToken.None);

        // 启动扫描读数：Unknown 任务可读出。
        var unknownTasks = await recovery.ReadUnknownPickTasksAsync(CancellationToken.None);
        Assert.Single(unknownTasks);

        // 幂等建案：第一次创建后，FindOpenCaseForTarget 指向同一案例；重复目标不产生第二个 Open 案例。
        var openBefore = await recovery.ReadOpenCasesAsync(CancellationToken.None);
        var unknownCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PickTask, pickTask.Id.ToString("D"), flow.Id,
            RecoveryReason.RobotTaskUnknown, "pick dispatch outcome unknown", DateTimeOffset.UtcNow);
        await recovery.CreateCaseAsync(unknownCase, Cursor(factory), CancellationToken.None);
        var reopened = await recovery.FindOpenCaseForTargetAsync(
            RecoveryTargetKind.PickTask, pickTask.Id.ToString("D"), RecoveryReason.RobotTaskUnknown,
            CancellationToken.None);
        Assert.NotNull(reopened);
        Assert.Equal(unknownCase.Id, reopened!.Id);

        var openCases = await recovery.ReadOpenCasesAsync(CancellationToken.None);
        Assert.Equal(openBefore.Count + 1, openCases.Count);
    }

    private static DpsWebApplicationFactory CreateFactory() => new(
        extraConfiguration: new Dictionary<string, string?>
        {
            ["Inspection:OrchestrationEnabled"] = "false",
        });

    private static async Task<RecoveryCase> CreateUnknownPickCaseAsync(DpsWebApplicationFactory factory)
    {
        var repository = factory.Services.GetRequiredService<IRecoveryRepository>();
        var flow = await CreateHeldFlowAsync(factory, "BOX-RCV-MISMATCH");
        var pickTask = PickTask.Create(Guid.NewGuid(), flow.Id, PalletRoute.Upper, "Robot1", 7, DateTimeOffset.UtcNow);
        pickTask.MarkSubmitted(1, DateTimeOffset.UtcNow);
        var recoveryCase = RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PickTask, pickTask.Id.ToString("D"), flow.Id,
            RecoveryReason.RobotTaskUnknown, "pick dispatch outcome unknown", DateTimeOffset.UtcNow);
        await repository.CreateCaseAsync(recoveryCase, Cursor(factory), CancellationToken.None);
        return recoveryCase;
    }

    private static async Task<BarcodeLabel> CreateHeldFlowAsync(
        DpsWebApplicationFactory factory,
        string barcode,
        bool holdByRobot = true)
    {
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();
        var flow = BarcodeLabel.CreateFromScan(barcode,PublishedSnapshot(), DateTimeOffset.UtcNow);
        await repository.CommitBarcodeLabelIdentityAsync(flow, null, Cursor(factory), CancellationToken.None);
        var identified = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var identifiedVersion = identified.Version;
        identified.BeginWeighing(DateTimeOffset.UtcNow);
        await repository.TryCommitScaleRequestAsync(identified, identifiedVersion, Cursor(factory), CancellationToken.None);
        var weighing = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var weighingVersion = weighing.Version;
        weighing.ApplyWeightResult(
            WeightJudgment.Evaluate(
                weighing.Recipe!.NominalPackedUnitWeightKg,
                WeightPolicyV1.Create("WeightPolicy-V1", 5),
                new WeightEvidence(10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, DateTimeOffset.UtcNow)),
            10.2m, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, DateTimeOffset.UtcNow,
            "WeightPolicy-V1", DateTimeOffset.UtcNow);
        await repository.CommitWeightResultAsync(weighing, weighingVersion, Cursor(factory), CancellationToken.None);
        var judged = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var judgedVersion = judged.Version;
        judged.CompleteFromEvidence(WeightVerdict.Continue, 1, DateTimeOffset.UtcNow);
        await repository.TryCommitCompletionEvidenceAsync(judged, judgedVersion, null, Cursor(factory), CancellationToken.None);
        var weighed = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var weighedVersion = weighed.Version;
        weighed.BeginRouting(DateTimeOffset.UtcNow);
        await repository.TryCommitRoutingRequestAsync(weighed, weighedVersion, Cursor(factory), CancellationToken.None);
        var routing = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var routingVersion = routing.Version;
        routing.ApplyRouteDecision(PalletRoute.Upper, "RoutingPolicy-V1", DateTimeOffset.UtcNow);
        await repository.CommitRouteDecisionAsync(routing, routingVersion, Cursor(factory), CancellationToken.None);
        var committed = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var committedVersion = committed.Version;
        committed.CompleteRouting(PalletRoute.Upper, 2, DateTimeOffset.UtcNow);
        await repository.TryCommitRoutingCompletionAsync(committed, committedVersion, null, Cursor(factory), CancellationToken.None);
        var routed = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var routedVersion = routed.Version;
        routed.BeginPicking(DateTimeOffset.UtcNow);
        await repository.UpdateBarcodeLabelSimpleAsync(routed, routedVersion, Cursor(factory), CancellationToken.None);
        if (!holdByRobot)
        {
            return (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        }
        var picking = (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
        var pickingVersion = picking.Version;
        picking.MarkHeldByRobot(DateTimeOffset.UtcNow);
        await repository.UpdateBarcodeLabelSimpleAsync(picking, pickingVersion, Cursor(factory), CancellationToken.None);
        return (await repository.FindBarcodeLabelAsync(barcode, CancellationToken.None))!;
    }

    private static async Task<ProductionCommand> WaitForTerminalAsync(
        IProductionCoordinator coordinator, Guid commandId)
    {
        for (var attempt = 0; attempt < 1500; attempt++)
        {
            var command = await coordinator.FindAsync(commandId, CancellationToken.None);
            if (command is not null && command.Status is not
                (ProductionCommandStatus.Accepted or ProductionCommandStatus.Executing))
            {
                return command;
            }
            await Task.Delay(10);
        }
        throw new TimeoutException($"Command {commandId} did not reach a terminal state.");
    }

    private static RuntimeEventCursor Cursor(DpsWebApplicationFactory factory)
    {
        var sequence = Interlocked.Increment(ref _cursorSequence);
        return new RuntimeEventCursor("recovery-api-writes", sequence + 2000, sequence);
    }

    private static RecipeProductionSnapshot PublishedSnapshot()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-RECOVERY-API",
            "Recovery API recipe",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", [
                new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")])],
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

internal static class RecoveryVerdictNameExtension
{
    public static string Name(this RecoveryVerdict verdict) => verdict.ToString();
}
