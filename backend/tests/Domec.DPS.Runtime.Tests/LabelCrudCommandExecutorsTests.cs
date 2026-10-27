using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Commands;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// 标签管理 CRUD 命令执行器（Create, Remove, Update）的单元与对抗性测试。
/// </summary>
public sealed class LabelCrudCommandExecutorsTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 27, 8, 30, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Create_WhenBarcodeIsEmpty_ReturnsFailed()
    {
        var (createExec, _, _, _, _) = CreateExecutors();
        var cmd = CreateCommand(CommandTypes.LabelCreate, new LabelCreateIntent(""));

        var result = await createExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("BarcodeRequired", result.FailureCode);
    }

    [Fact]
    public async Task Create_WhenBarcodeAlreadyInFlight_ReturnsFailed()
    {
        var (createExec, _, _, inspectionRepo, _) = CreateExecutors();
        var flow = BoxFlow.Create("BOX-IN-FLIGHT", null, null, 1, Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var cmd = CreateCommand(CommandTypes.LabelCreate, new LabelCreateIntent("BOX-IN-FLIGHT"));
        var result = await createExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("LabelAlreadyInFlight", result.FailureCode);
    }

    [Fact]
    public async Task Create_WithoutRecipe_CreatesPendingFlow()
    {
        var (createExec, _, _, inspectionRepo, _) = CreateExecutors();
        var cmd = CreateCommand(CommandTypes.LabelCreate, new LabelCreateIntent("BOX-NEW-01", null, 15.5m, 14.0m, 15.42m));

        var result = await createExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.True(inspectionRepo.Flows.ContainsKey("BOX-NEW-01"));
        var created = inspectionRepo.Flows["BOX-NEW-01"];
        Assert.Equal("Pending", created.MaterialBindingStatus);
        Assert.Equal(15.5m, created.GrossWeightKg);
        Assert.Equal(14.0m, created.NetWeightKg);
        Assert.Equal(15.42m, created.WeightKg);
        Assert.Equal(BoxFlowStage.Identified, created.Stage);
    }

    [Fact]
    public async Task Create_WithPublishedRecipe_CreatesBoundFlow()
    {
        var (createExec, _, _, inspectionRepo, recipeRepo) = CreateExecutors();
        var recipe = CreatePublishedRecipe();
        recipeRepo.Recipes[recipe.Id] = recipe;

        var cmd = CreateCommand(CommandTypes.LabelCreate, new LabelCreateIntent("BOX-NEW-02", recipe.Id, 20m, 18m));
        var result = await createExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        var created = inspectionRepo.Flows["BOX-NEW-02"];
        Assert.Equal("Bound", created.MaterialBindingStatus);
        Assert.NotNull(created.Recipe);
        Assert.Equal(recipe.Definition.Code, created.Recipe.RecipeCode);
    }

    [Fact]
    public async Task Remove_WhenFlowDoesNotExist_ReturnsFailed()
    {
        var (_, removeExec, _, _, _) = CreateExecutors();
        var cmd = CreateCommand(CommandTypes.LabelRemove, new LabelRemoveIntent("NON-EXISTENT", "Test remove"));

        var result = await removeExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("BoxFlowNotFound", result.FailureCode);
    }

    [Theory]
    [InlineData(BoxFlowStage.Picking)]
    [InlineData(BoxFlowStage.HeldByRobot)]
    [InlineData(BoxFlowStage.Placing)]
    public async Task Remove_InRoboticManipulationStage_StrictlyProhibited(BoxFlowStage manipulationStage)
    {
        var (_, removeExec, _, inspectionRepo, _) = CreateExecutors();
        var flow = BoxFlow.Rehydrate(
            "BOX-ROBOT", null, null, manipulationStage, 1, 1, null, null, null, null, null, null, null, null,
            null, null, Domain.Devices.DeviceQuality.Good, Domain.Devices.DeviceFreshness.Fresh, true, null,
            null, null, null, null, null, null, null, Now, Now, null);
        inspectionRepo.Flows[flow.Id] = flow;

        var cmd = CreateCommand(CommandTypes.LabelRemove, new LabelRemoveIntent("BOX-ROBOT", "Mistaken entry"));
        var result = await removeExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("IllegalStageForRemoval", result.FailureCode);
    }

    [Fact]
    public async Task Remove_InAllowedStage_SucceedsAndMarksRejectedNg()
    {
        var (_, removeExec, _, inspectionRepo, _) = CreateExecutors();
        var flow = BoxFlow.Create("BOX-REMOVABLE", null, null, 1, Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var cmd = CreateCommand(CommandTypes.LabelRemove, new LabelRemoveIntent("BOX-REMOVABLE", "Damaged box"));
        var result = await removeExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        var updated = inspectionRepo.Flows["BOX-REMOVABLE"];
        Assert.Equal(BoxFlowStage.RejectedNg, updated.Stage);
        Assert.NotNull(updated.EndedAt);
        Assert.Contains("Damaged box", updated.JudgmentReason);
    }

    [Fact]
    public async Task Update_WhenFlowNotFound_ReturnsFailed()
    {
        var (_, _, updateExec, _, _) = CreateExecutors();
        var cmd = CreateCommand(CommandTypes.LabelUpdate, new LabelUpdateIntent("NON-EXISTENT", null, 12m, 10m));

        var result = await updateExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("BoxFlowNotFound", result.FailureCode);
    }

    [Fact]
    public async Task Update_WithWeightsAndRecipe_UpdatesBoth()
    {
        var (_, _, updateExec, inspectionRepo, recipeRepo) = CreateExecutors();
        var flow = BoxFlow.Create("BOX-UPDATE", null, null, 1, Now, materialBindingStatus: "Pending");
        inspectionRepo.Flows[flow.Id] = flow;

        var recipe = CreatePublishedRecipe();
        recipeRepo.Recipes[recipe.Id] = recipe;

        var cmd = CreateCommand(CommandTypes.LabelUpdate, new LabelUpdateIntent("BOX-UPDATE", recipe.Id, 25.5m, 24.0m, 25.48m));
        var result = await updateExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        var updated = inspectionRepo.Flows["BOX-UPDATE"];
        Assert.Equal("Bound", updated.MaterialBindingStatus);
        Assert.Equal(25.5m, updated.GrossWeightKg);
        Assert.Equal(24.0m, updated.NetWeightKg);
        Assert.Equal(25.48m, updated.WeightKg);
        Assert.Equal(recipe.Definition.Code, updated.Recipe?.RecipeCode);
    }

    private static (
        LabelCreateCommandExecutor CreateExec,
        LabelRemoveCommandExecutor RemoveExec,
        LabelUpdateCommandExecutor UpdateExec,
        TestInspectionRepo InspectionRepo,
        TestRecipeRepo RecipeRepo) CreateExecutors()
    {
        var inspectionRepo = new TestInspectionRepo();
        var recipeRepo = new TestRecipeRepo();
        var versionClock = new TestVersionClock();
        var timeProvider = new TestTimeProvider(Now);

        var createExec = new LabelCreateCommandExecutor(inspectionRepo, recipeRepo, versionClock, timeProvider);
        var removeExec = new LabelRemoveCommandExecutor(inspectionRepo, versionClock, timeProvider);
        var updateExec = new LabelUpdateCommandExecutor(inspectionRepo, recipeRepo, versionClock, timeProvider);

        return (createExec, removeExec, updateExec, inspectionRepo, recipeRepo);
    }

    private static ProductionCommand CreateCommand<T>(string commandType, T payload) =>
        ProductionCommand.Create(
            Guid.NewGuid(),
            commandType,
            JsonSerializer.Serialize(payload, JsonOptions),
            "hash",
            "operator",
            "corr-1",
            null,
            null,
            Now);

    private static RecipeVersion CreatePublishedRecipe()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-PUB", "Published Recipe", finishedId, packagingId, 10m,
            [new LayerPattern("A", [
                new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-01", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(packagingId, 1, "PKG-01", "Carton", "Packaging", "Active", 400, 300, 250, true),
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

    private sealed class TestVersionClock : IRuntimeVersionClock
    {
        public string ServerEpoch => "epoch-1";
        public long SnapshotVersion => 1;
        public long LastStreamSequence => 1;
        public (long SnapshotVersion, long StreamSequence) Advance() => (2, 2);
    }

    private sealed class TestRecipeRepo : IRecipeRepository
    {
        public Dictionary<Guid, RecipeVersion> Recipes { get; } = new();

        public ValueTask<RecipeVersion?> FindAsync(Guid recipeVersionId, CancellationToken cancellationToken)
        {
            Recipes.TryGetValue(recipeVersionId, out var recipe);
            return ValueTask.FromResult(recipe);
        }

        public ValueTask<RecipeVersionPage> ReadPageAsync(RecipeVersionQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<RecipeVersion>> ReadPublishedByDependencyAsync(Guid? materialId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask SaveDraftAsync(RecipeVersion recipe, long? expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask CreateRevisionAsync(Guid sourceRecipeVersionId, long sourceExpectedVersion, RecipeVersion revision, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask PublishAsync(RecipeVersion recipe, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class TestInspectionRepo : IInspectionRepository
    {
        public Dictionary<string, BoxFlow> Flows { get; } = new();
        public bool UpdateCalled { get; private set; }

        public ValueTask<BoxFlow?> FindBoxFlowAsync(string barcode, CancellationToken cancellationToken)
        {
            Flows.TryGetValue(barcode, out var flow);
            return ValueTask.FromResult(flow);
        }

        public ValueTask<BoxFlow> UpdateBoxFlowSimpleAsync(BoxFlow flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            UpdateCalled = true;
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(flow);
        }

        public ValueTask<long> CommitBoxFlowIdentityAsync(BoxFlow flow, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public ValueTask<bool> IsSeqProcessedAsync(string cursorKey, long seq, CancellationToken cancellationToken) => ValueTask.FromResult(false);
        public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitQrTriggerAsync(long qrReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitScaleTriggerAsync(long scaleReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitScaleRequestAsync(BoxFlow flow, long expectedVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitWeightResultAsync(BoxFlow flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitCompletionEvidenceAsync(BoxFlow? flow, long? expectedVersion, InspectionEvent? inspectionEvent, long doneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingRequestAsync(BoxFlow flow, long expectedVersion, long routingReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitRouteDecisionAsync(BoxFlow flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingCompletionAsync(BoxFlow? flow, long? expectedVersion, InspectionEvent? inspectionEvent, long routingDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BoxFlow?> FindFirstBoxFlowInStageAsync(BoxFlowStage stage, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BoxFlowPage> ReadBoxFlowsAsync(BoxFlowQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<BoxFlow>> ReadInFlightBoxFlowsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<BoxFlow>>(
                Flows.Values.Where(f => f.Stage != BoxFlowStage.Placed && f.Stage != BoxFlowStage.RejectedNg).ToArray());
        public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPickRequestAsync(PickTask task, BoxFlow flow, long expectedFlowVersion, long pickReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BoxFlow flow, long expectedFlowVersion, long placeReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BoxFlow flow, long expectedFlowVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BoxFlow flow, long expectedFlowVersion, string failureReason, long pickDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BoxFlow flow, long expectedFlowVersion, string failureReason, long placeDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> MarkRobotTaskUnknownAsync(Guid taskId, bool isPickTask, string reason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> ReadMaxSeqAsync(string cursorKey, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
