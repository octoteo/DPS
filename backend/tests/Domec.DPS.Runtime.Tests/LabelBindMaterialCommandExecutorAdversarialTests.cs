using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Domain.Production;
using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Commands;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// 对抗性实证测试：LabelBindMaterialCommandExecutor 防 500 崩溃与全阶段防篡改防混料实证
/// </summary>
public sealed class LabelBindMaterialCommandExecutorAdversarialTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    #region 恶魔输入 Payload 防爆防 500 测试

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{")]
    [InlineData("{ invalid json }")]
    [InlineData("{\"Barcode\": \"BOX-001\", \"RecipeVersionId\": \"not-a-guid\"}")]
    [InlineData("12345")]
    [InlineData("\"string\"")]
    [InlineData("null")]
    public async Task ExecuteAsync_WithMalformedPayload_ReturnsFailedWithoutUnhandledException(string payload)
    {
        var (executor, _, _) = CreateExecutor();
        var cmd = CreateRawCommand(payload);

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("InvalidLabelBindPayload", result.FailureCode);
        Assert.NotNull(result.FailureDetail);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ExecuteAsync_WithBlankBarcode_ReturnsFailedBarcodeRequired(string? barcode)
    {
        var (executor, _, _) = CreateExecutor();
        var intent = new LabelBindMaterialIntent(barcode!, RecipeVersionId: Guid.NewGuid());
        var cmd = CreateCommand(intent);

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("BarcodeRequired", result.FailureCode);
    }

    #endregion

    #region 全 13 个阶段生命周期防篡改与受控失败实证

    [Theory]
    [InlineData(LinePassStage.Picking)]
    [InlineData(LinePassStage.HeldByRobot)]
    [InlineData(LinePassStage.Placing)]
    public async Task ExecuteAsync_AcrossActiveManipulationStages_AlwaysReturnsControlledFailed(LinePassStage stage)
    {
        var (executor, inspectionRepo, recipeRepo) = CreateExecutor();
        var flow = CreateFlowInStage("BOX-ACTIVE-01", stage);
        inspectionRepo.Flows[flow.Id] = flow;

        var recipe = CreatePublishedRecipe();
        recipeRepo.Recipes[recipe.Id] = recipe;

        var cmd = CreateCommand(new LabelBindMaterialIntent(flow.Id, RecipeVersionId: recipe.Id));
        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("IllegalStageForLabelMutation", result.FailureCode);
        Assert.False(inspectionRepo.UpdateCalled); // 存储库绝不被提交
    }

    [Theory]
    [InlineData(LinePassStage.Placed)]
    [InlineData(LinePassStage.RejectedNg)]
    [InlineData(LinePassStage.Blocked)]
    public async Task ExecuteAsync_AcrossTerminalStages_AlwaysReturnsControlledFailed(LinePassStage stage)
    {
        var (executor, inspectionRepo, recipeRepo) = CreateExecutor();
        var flow = CreateFlowInStage("BOX-TERM-01", stage);
        inspectionRepo.Flows[flow.Id] = flow;

        var recipe = CreatePublishedRecipe();
        recipeRepo.Recipes[recipe.Id] = recipe;

        var cmd = CreateCommand(new LabelBindMaterialIntent(flow.Id, RecipeVersionId: recipe.Id));
        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("LabelAlreadyTerminal", result.FailureCode);
        Assert.False(inspectionRepo.UpdateCalled);
    }

    [Theory]
    [InlineData(LinePassStage.Identified)]
    [InlineData(LinePassStage.Weighing)]
    [InlineData(LinePassStage.Judged)]
    [InlineData(LinePassStage.Weighed)]
    [InlineData(LinePassStage.Routing)]
    [InlineData(LinePassStage.RouteCommitted)]
    [InlineData(LinePassStage.Routed)]
    public async Task ExecuteAsync_AcrossPermittedStages_SucceedsWithCompleted(LinePassStage stage)
    {
        var (executor, inspectionRepo, recipeRepo) = CreateExecutor();
        var flow = CreateFlowInStage($"BOX-PERM-{stage}", stage);
        inspectionRepo.Flows[flow.Id] = flow;

        var recipe = CreatePublishedRecipe();
        recipeRepo.Recipes[recipe.Id] = recipe;

        var cmd = CreateCommand(new LabelBindMaterialIntent(flow.Id, RecipeVersionId: recipe.Id));
        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Null(result.FailureCode);
        Assert.True(inspectionRepo.UpdateCalled);
        Assert.Equal("Bound", flow.MaterialBindingStatus);
        Assert.Equal(recipe.Id, flow.Recipe!.RecipeVersionId);
    }

    #endregion

    #region 配方状态与不存在实体对抗测试

    [Fact]
    public async Task ExecuteAsync_WhenBoxFlowNotFound_ReturnsBoxFlowNotFoundControlled()
    {
        var (executor, _, _) = CreateExecutor();
        var cmd = CreateCommand(new LabelBindMaterialIntent("NON-EXISTENT-BOX", RecipeVersionId: Guid.NewGuid()));

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("BarcodeLabelNotFound", result.FailureCode);
    }

    [Fact]
    public async Task ExecuteAsync_WhenRecipeNotFound_ReturnsRecipeNotFoundControlled()
    {
        var (executor, inspectionRepo, _) = CreateExecutor();
        var flow = CreateFlowInStage("BOX-VALID-01", LinePassStage.Identified);
        inspectionRepo.Flows[flow.Id] = flow;

        var cmd = CreateCommand(new LabelBindMaterialIntent(flow.Id, RecipeVersionId: Guid.NewGuid()));

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("RecipeNotFound", result.FailureCode);
    }

    [Theory]
    [InlineData(RecipeLifecycle.Draft)]
    [InlineData(RecipeLifecycle.ReviewReady)]
    [InlineData(RecipeLifecycle.Approved)]
    [InlineData(RecipeLifecycle.NeedsRevalidation)]
    [InlineData(RecipeLifecycle.Disabled)]
    public async Task ExecuteAsync_WhenRecipeNotInPublishedLifecycle_ReturnsRecipeNotPublished(RecipeLifecycle lifecycle)
    {
        var (executor, inspectionRepo, recipeRepo) = CreateExecutor();
        var flow = CreateFlowInStage("BOX-VALID-02", LinePassStage.Identified);
        inspectionRepo.Flows[flow.Id] = flow;

        var recipe = CreateRecipeInLifecycle(lifecycle);
        recipeRepo.Recipes[recipe.Id] = recipe;

        var cmd = CreateCommand(new LabelBindMaterialIntent(flow.Id, RecipeVersionId: recipe.Id));

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("RecipeNotPublished", result.FailureCode);
    }

    #endregion

    private static (LabelBindMaterialCommandExecutor Executor, TestInspectionRepo InspectionRepo, TestRecipeRepo RecipeRepo) CreateExecutor()
    {
        var inspectionRepo = new TestInspectionRepo();
        var recipeRepo = new TestRecipeRepo();
        var versionClock = new TestVersionClock();
        var timeProvider = TimeProvider.System;
        var executor = new LabelBindMaterialCommandExecutor(inspectionRepo, new StubMaterialRepo(), recipeRepo, versionClock, timeProvider);
        return (executor, inspectionRepo, recipeRepo);
    }

    private static ProductionCommand CreateCommand(LabelBindMaterialIntent intent) =>
        CreateRawCommand(JsonSerializer.Serialize(intent, JsonOptions));

    private static ProductionCommand CreateRawCommand(string payloadJson) =>
        ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.LabelBindMaterial,
            payloadJson,
            "hash",
            "operator",
            "corr-adversarial",
            null,
            null,
            Now);

    private static BarcodeLabel CreateFlowInStage(string id, LinePassStage stage)
    {
        var publishedRecipe = CreatePublishedRecipe();
        var snapshot = RecipeProductionSnapshot.Capture(publishedRecipe);
        return BarcodeLabel.Rehydrate(id, null, snapshot.FinishedMaterialCode, snapshot.RecipeName, null, 10.0m, 9.0m, 10.0m, null, LabelSource.LineScan, "Bound", stage == LinePassStage.Placed ? LabelStatus.Completed : stage == LinePassStage.RejectedNg ? LabelStatus.Ng : LabelStatus.InProgress, stage, null, null, null, null, snapshot, "kg", DeviceQuality.Good, DeviceFreshness.Fresh, true, Now, "WeightPolicy-V1", 0.0m, 0.0m, WeightVerdict.Continue, "Normal", null, null, null, null, null, null, Now, Now, Now, stage is LinePassStage.Placed or LinePassStage.RejectedNg or LinePassStage.Blocked ? Now : null, 1);
    }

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

    private static RecipeVersion CreateRecipeInLifecycle(RecipeLifecycle lifecycle)
    {
        var published = CreatePublishedRecipe();
        if (lifecycle == RecipeLifecycle.Published) return published;

        return RecipeVersion.Rehydrate(
            Guid.NewGuid(),
            published.RecipeId,
            published.Revision,
            published.Definition,
            lifecycle,
            published.Publication,
            published.CreatedBy,
            published.PublishedBy,
            published.PublishReason,
            published.Version,
            published.CreatedAt,
            published.UpdatedAt,
            published.PublishedAt);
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

        public ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken)
        {
            Flows.TryGetValue(barcode, out var flow);
            return ValueTask.FromResult(flow);
        }

        public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel flow, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            UpdateCalled = true;
            Flows[flow.Id] = flow;
            return ValueTask.FromResult(flow);
        }

        public ValueTask<bool> IsSeqProcessedAsync(string cursorKey, long seq, CancellationToken cancellationToken) => ValueTask.FromResult(false);
        public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitQrTriggerAsync(long qrReqSeq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitBarcodeLabelIdentityAsync(BarcodeLabel flow, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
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
        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken) => throw new NotImplementedException();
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
}
