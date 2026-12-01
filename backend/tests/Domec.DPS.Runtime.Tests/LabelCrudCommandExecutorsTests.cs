using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;
using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Materials;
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
        var flow = BarcodeLabel.CreateFromScan("BOX-IN-FLIGHT", null, null, Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var cmd = CreateCommand(CommandTypes.LabelCreate, new LabelCreateIntent("BOX-IN-FLIGHT"));
        var result = await createExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("LabelAlreadyExists", result.FailureCode);
    }

    [Fact]
    public async Task Create_WithoutRecipe_CreatesPendingFlow()
    {
        var (createExec, _, _, inspectionRepo, _) = CreateExecutors();
        var cmd = CreateCommand(CommandTypes.LabelCreate, new LabelCreateIntent("BOX-NEW-01", RecipeVersionId: null, GrossWeightKg: 15.5m, NetWeightKg: 14.0m, MeasuredWeightKg: 15.42m));

        var result = await createExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.True(inspectionRepo.Flows.ContainsKey("BOX-NEW-01"));
        var created = inspectionRepo.Flows["BOX-NEW-01"];
        Assert.Equal("Pending", created.MaterialBindingStatus);
        Assert.Equal(15.5m, created.GrossWeightKg);
        Assert.Equal(14.0m, created.NetWeightKg);
        Assert.Equal(15.42m, created.WeightKg);
        Assert.Equal(LinePassStage.Idle, created.LineStage);
    }

    [Fact]
    public async Task Create_WithPublishedRecipe_CreatesBoundFlow()
    {
        var (createExec, _, _, inspectionRepo, recipeRepo) = CreateExecutors();
        var recipe = CreatePublishedRecipe();
        recipeRepo.Recipes[recipe.Id] = recipe;

        var cmd = CreateCommand(CommandTypes.LabelCreate, new LabelCreateIntent("BOX-NEW-02", RecipeVersionId: recipe.Id, GrossWeightKg: 20m, NetWeightKg: 18m));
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
        Assert.Equal("BarcodeLabelNotFound", result.FailureCode);
    }

    [Theory]
    [InlineData(LinePassStage.Picking)]
    [InlineData(LinePassStage.HeldByRobot)]
    [InlineData(LinePassStage.Placing)]
    public async Task Remove_InRoboticManipulationStage_StrictlyProhibited(LinePassStage manipulationStage)
    {
        var (_, removeExec, _, inspectionRepo, _) = CreateExecutors();
        var flow = BarcodeLabel.Rehydrate("BOX-ROBOT", null, null, null, null, null, null, null, null, LabelSource.LineScan, "Pending", LabelStatus.InProgress, manipulationStage, null, null, null, null, null, null, Domain.Devices.DeviceQuality.Good, Domain.Devices.DeviceFreshness.Fresh, true, null, null, null, null, null, null, null, null, null, null, null, null, Now, Now, Now, null, 1);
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
        var flow = BarcodeLabel.CreateFromScan("BOX-REMOVABLE", null, null, Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var cmd = CreateCommand(CommandTypes.LabelRemove, new LabelRemoveIntent("BOX-REMOVABLE", "Damaged box"));
        var result = await removeExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        var updated = inspectionRepo.Flows["BOX-REMOVABLE"];
        Assert.Equal(LinePassStage.RejectedNg, updated.LineStage);
        Assert.NotNull(updated.EndedAt);
        Assert.Contains("Damaged box", updated.JudgmentReason);
    }

    [Fact]
    public async Task Remove_WithPhysicalDelete_PermanentlyRemovesBarcodeLabel()
    {
        var (_, removeExec, _, inspectionRepo, _) = CreateExecutors();
        var flow = BarcodeLabel.CreateFromScan("BOX-DELETE-ME", null, null, Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var cmd = CreateCommand(CommandTypes.LabelRemove, new LabelRemoveIntent("BOX-DELETE-ME", "Test physical delete", PhysicalDelete: true));
        var result = await removeExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.True(inspectionRepo.DeleteCalled);
        Assert.False(inspectionRepo.Flows.ContainsKey("BOX-DELETE-ME"));
    }

    [Theory]
    [InlineData(LinePassStage.Picking)]
    [InlineData(LinePassStage.HeldByRobot)]
    [InlineData(LinePassStage.Placing)]
    public async Task Remove_WithPhysicalDelete_InRoboticManipulationStage_StrictlyProhibited(LinePassStage manipulationStage)
    {
        var (_, removeExec, _, inspectionRepo, _) = CreateExecutors();
        var flow = BarcodeLabel.Rehydrate("BOX-ROBOT-DELETE", null, null, null, null, null, null, null, null, LabelSource.LineScan, "Pending", LabelStatus.InProgress, manipulationStage, null, null, null, null, null, null, Domain.Devices.DeviceQuality.Good, Domain.Devices.DeviceFreshness.Fresh, true, null, null, null, null, null, null, null, null, null, null, null, null, Now, Now, Now, null, 1);
        inspectionRepo.Flows[flow.Id] = flow;

        var cmd = CreateCommand(CommandTypes.LabelRemove, new LabelRemoveIntent("BOX-ROBOT-DELETE", "Dangerous delete", PhysicalDelete: true));
        var result = await removeExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("IllegalStageForRemoval", result.FailureCode);
        Assert.True(inspectionRepo.Flows.ContainsKey("BOX-ROBOT-DELETE"));
    }

    [Fact]
    public async Task BatchRemove_SoftDelete_VoidsPendingAndSkipsAlreadyVoided()
    {
        var (_, _, _, inspectionRepo, _) = CreateExecutors();
        var batchExec = CreateBatchRemoveExecutor(inspectionRepo);

        var created = BarcodeLabel.CreatePreRegistered("BATCH-DEL-1", LabelSource.Manual, Now);
        var voided = BarcodeLabel.CreatePreRegistered("BATCH-DEL-2", LabelSource.Manual, Now);
        voided.Void("Already voided", Now);
        var created2 = BarcodeLabel.CreatePreRegistered("BATCH-DEL-3", LabelSource.Manual, Now);

        inspectionRepo.Flows[created.Id] = created;
        inspectionRepo.Flows[voided.Id] = voided;
        inspectionRepo.Flows[created2.Id] = created2;

        var cmd = CreateCommand(CommandTypes.LabelBatchRemove, new LabelBatchRemoveIntent(
            ["BATCH-DEL-1", "BATCH-DEL-2", "BATCH-DEL-3", "BATCH-DEL-1"],
            "Batch soft void"));

        var result = await batchExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Equal(LabelStatus.Voided, inspectionRepo.Flows["BATCH-DEL-1"].Status);
        Assert.Equal(LabelStatus.Voided, inspectionRepo.Flows["BATCH-DEL-2"].Status);
        Assert.Equal(LabelStatus.Voided, inspectionRepo.Flows["BATCH-DEL-3"].Status);
        Assert.False(inspectionRepo.DeleteCalled);
    }

    [Fact]
    public async Task BatchRemove_SoftDelete_WhenAllAlreadyVoided_ReturnsFailedWithHint()
    {
        var (_, _, _, inspectionRepo, _) = CreateExecutors();
        var batchExec = CreateBatchRemoveExecutor(inspectionRepo);

        var v1 = BarcodeLabel.CreatePreRegistered("VOIDED-1", LabelSource.Manual, Now);
        v1.Void("Old", Now);
        var v2 = BarcodeLabel.CreatePreRegistered("VOIDED-2", LabelSource.Manual, Now);
        v2.Void("Old", Now);
        inspectionRepo.Flows[v1.Id] = v1;
        inspectionRepo.Flows[v2.Id] = v2;

        var cmd = CreateCommand(CommandTypes.LabelBatchRemove, new LabelBatchRemoveIntent(["VOIDED-1", "VOIDED-2"]));
        var result = await batchExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("LabelAlreadyTerminal", result.FailureCode);
        Assert.Contains("物理删除", result.FailureDetail);
    }

    [Fact]
    public async Task BatchRemove_WithPhysicalDelete_PermanentlyDeletesAllBarcodes()
    {
        var (_, _, _, inspectionRepo, _) = CreateExecutors();
        var batchExec = CreateBatchRemoveExecutor(inspectionRepo);

        var v1 = BarcodeLabel.CreatePreRegistered("PHY-1", LabelSource.Manual, Now);
        v1.Void("Voided", Now);
        var c2 = BarcodeLabel.CreatePreRegistered("PHY-2", LabelSource.Manual, Now);
        inspectionRepo.Flows[v1.Id] = v1;
        inspectionRepo.Flows[c2.Id] = c2;

        var cmd = CreateCommand(CommandTypes.LabelBatchRemove, new LabelBatchRemoveIntent(
            ["PHY-1", "PHY-2"],
            "Batch cleanup",
            PhysicalDelete: true));
        var result = await batchExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.True(inspectionRepo.DeleteCalled);
        Assert.False(inspectionRepo.Flows.ContainsKey("PHY-1"));
        Assert.False(inspectionRepo.Flows.ContainsKey("PHY-2"));
    }

    [Fact]
    public async Task BatchRemove_WhenAnyBarcodeInRoboticStage_AbortsEntireBatch()
    {
        var (_, _, _, inspectionRepo, _) = CreateExecutors();
        var batchExec = CreateBatchRemoveExecutor(inspectionRepo);

        var safe = BarcodeLabel.CreatePreRegistered("BATCH-SAFE", LabelSource.Manual, Now);
        var active = BarcodeLabel.Rehydrate("BATCH-ACTIVE", null, null, null, null, null, null, null, null, LabelSource.LineScan, "Pending", LabelStatus.InProgress, LinePassStage.HeldByRobot, null, null, null, null, null, null, Domain.Devices.DeviceQuality.Good, Domain.Devices.DeviceFreshness.Fresh, true, null, null, null, null, null, null, null, null, null, null, null, null, Now, Now, Now, null, 1);
        inspectionRepo.Flows[safe.Id] = safe;
        inspectionRepo.Flows[active.Id] = active;

        var cmd = CreateCommand(CommandTypes.LabelBatchRemove, new LabelBatchRemoveIntent(
            ["BATCH-SAFE", "BATCH-ACTIVE"],
            "Unsafe batch delete",
            PhysicalDelete: true));
        var result = await batchExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("IllegalStageForRemoval", result.FailureCode);
        Assert.True(inspectionRepo.Flows.ContainsKey("BATCH-SAFE"));
        Assert.True(inspectionRepo.Flows.ContainsKey("BATCH-ACTIVE"));
    }

    [Fact]
    public async Task Update_WhenFlowNotFound_ReturnsFailed()
    {
        var (_, _, updateExec, _, _) = CreateExecutors();
        var cmd = CreateCommand(CommandTypes.LabelUpdate, new LabelUpdateIntent("NON-EXISTENT", RecipeVersionId: null, GrossWeightKg: 12m, NetWeightKg: 10m));

        var result = await updateExec.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("BarcodeLabelNotFound", result.FailureCode);
    }

    [Fact]
    public async Task Update_WithWeightsAndRecipe_UpdatesBoth()
    {
        var (_, _, updateExec, inspectionRepo, recipeRepo) = CreateExecutors();
        var flow = BarcodeLabel.CreateFromScan("BOX-UPDATE", null, null, Now);
        inspectionRepo.Flows[flow.Id] = flow;

        var recipe = CreatePublishedRecipe();
        recipeRepo.Recipes[recipe.Id] = recipe;

        var cmd = CreateCommand(CommandTypes.LabelUpdate, new LabelUpdateIntent("BOX-UPDATE", RecipeVersionId: recipe.Id, GrossWeightKg: 25.5m, NetWeightKg: 24.0m, MeasuredWeightKg: 25.48m));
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

        var createExec = new LabelCreateCommandExecutor(inspectionRepo, new StubMaterialRepo(), recipeRepo, versionClock, timeProvider);
        var removeExec = new LabelRemoveCommandExecutor(inspectionRepo, versionClock, timeProvider);
        var updateExec = new LabelUpdateCommandExecutor(inspectionRepo, new StubMaterialRepo(), recipeRepo, versionClock, timeProvider);

        return (createExec, removeExec, updateExec, inspectionRepo, recipeRepo);
    }

    private static LabelBatchRemoveCommandExecutor CreateBatchRemoveExecutor(TestInspectionRepo inspectionRepo) =>
        new(inspectionRepo, new TestVersionClock(), new TestTimeProvider(Now));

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

    private sealed class StubMaterialRepo : IMaterialRepository
    {
        public ValueTask<Material?> FindAsync(Guid id, CancellationToken cancellationToken) => ValueTask.FromResult<Material?>(null);
        public ValueTask<Material?> FindByCodeAsync(string code, CancellationToken cancellationToken) => ValueTask.FromResult<Material?>(null);
        public ValueTask<MaterialPage> ReadPageAsync(MaterialQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask SaveAsync(Material material, long? expectedVersion, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask SaveAndInvalidateRecipesAsync(Material material, long? expectedVersion, IReadOnlyList<RecipeRevalidationWrite> recipeInvalidations, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<int> CountRecipeReferencesAsync(Guid materialId, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<int> CountBatchReferencesAsync(Guid materialId, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<int> CountPalletCycleReferencesAsync(Guid materialId, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask DeleteAsync(Guid id, long expectedVersion, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<MaterialRecipeUsagePage> ReadRecipeUsagesPageAsync(Guid materialId, int page, int pageSize, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class TestInspectionRepo : IInspectionRepository
    {
        public Dictionary<string, BarcodeLabel> Flows { get; } = new();
        public bool UpdateCalled { get; private set; }
        public bool DeleteCalled { get; private set; }

        public ValueTask<bool> DeleteBarcodeLabelPermanentlyAsync(string barcode, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            DeleteCalled = true;
            return ValueTask.FromResult(Flows.Remove(barcode));
        }

        public ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken)
        {
            Flows.TryGetValue(barcode, out var flow);
            return ValueTask.FromResult(flow);
        }

        public ValueTask<BarcodeLabelBatchUpsertResult> BatchUpsertBarcodeLabelsAsync(IReadOnlyList<BarcodeLabel> toInsert, IReadOnlyList<(BarcodeLabel Label, long ExpectedVersion)> toUpdate, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            foreach (var l in toInsert) Flows[l.Id] = l;
            foreach (var (l, _) in toUpdate) Flows[l.Id] = l;
            return ValueTask.FromResult(new BarcodeLabelBatchUpsertResult(toInsert.Count, toUpdate.Count, 0, []));
        }

        public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            UpdateCalled = true;
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(flow);
        }

        public ValueTask<long> CommitBarcodeLabelIdentityAsync(BarcodeLabel flow, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(1L);
        }

        public ValueTask<bool> IsSeqProcessedAsync(string cursorKey, long seq, CancellationToken cancellationToken) => ValueTask.FromResult(false);
        public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitQrTriggerAsync(long qrReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitScaleTriggerAsync(long scaleReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitScaleRequestAsync(BarcodeLabel flow, long expectedVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitWeightResultAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitCompletionEvidenceAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, long doneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingRequestAsync(BarcodeLabel flow, long expectedVersion, long routingReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitRouteDecisionAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingCompletionAsync(BarcodeLabel? flow, long? expectedVersion, InspectionEvent? inspectionEvent, long routingDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<BarcodeLabel>>(
                Flows.Values.Where(f => f.LineStage != LinePassStage.Placed && f.LineStage != LinePassStage.RejectedNg).ToArray());
        public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPickRequestAsync(PickTask task, BarcodeLabel flow, long expectedFlowVersion, long pickReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BarcodeLabel flow, long expectedFlowVersion, long placeReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BarcodeLabel flow, long expectedFlowVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, long pickDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BarcodeLabel flow, long expectedFlowVersion, string failureReason, long placeDoneSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> MarkRobotTaskUnknownAsync(Guid taskId, bool isPickTask, string reason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> ReadMaxSeqAsync(string cursorKey, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
