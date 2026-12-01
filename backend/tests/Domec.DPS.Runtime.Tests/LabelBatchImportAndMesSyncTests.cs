using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Mes;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Mes;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Runtime.Tests;

public sealed class LabelBatchImportAndMesSyncTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 10, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task BatchImport_InsertsNew_OverwritesCreated_AndSkipsInProgressOrCompleted()
    {
        var repo = new InMemoryInspectionRepo();
        var materialRepo = new InMemoryMaterialRepo();
        var recipeRepo = new InMemoryRecipeRepo();
        var clock = new FakeClock();
        var time = new FakeTimeProvider(Now);

        // 1. 已存在待上机标签（允许覆盖更新）
        var existingCreated = BarcodeLabel.CreatePreRegistered("BAR-CREATED", LabelSource.Manual, Now, finishedMaterialCode: "OLD-MAT");
        repo.Labels[existingCreated.Id] = existingCreated;

        // 2. 已存在已完工标签（一物一码严禁覆盖）
        var existingCompleted = BarcodeLabel.CreateFromScan("BAR-DONE", null, null, Now);
        existingCompleted.BeginWeighing(Now);
        existingCompleted.ApplyWeightResult(
            new WeightJudgmentOutcome.Judged(WeightVerdict.Continue, 0, 0, "OK"),
            10m, "kg", Domain.Devices.DeviceQuality.Good, Domain.Devices.DeviceFreshness.Fresh, true, Now, "P1", Now);
        existingCompleted.CompleteFromEvidence(WeightVerdict.Continue, 1, Now);
        existingCompleted.BeginRouting(Now);
        existingCompleted.ApplyRouteDecision(PalletRoute.Manual, "R1", Now);
        existingCompleted.CompleteRouting(PalletRoute.Manual, 1, Now);
        repo.Labels[existingCompleted.Id] = existingCompleted;

        var executor = new LabelBatchImportCommandExecutor(repo, materialRepo, recipeRepo, clock, time);
        var intent = new LabelBatchImportIntent(
        [
            new BarcodeLabelImportEntry("BAR-NEW", "WO-01", "MAT-FG-01", GrossWeightKg: 12.5m, NetWeightKg: 12.0m, MeasuredWeightKg: 12.48m),
            new BarcodeLabelImportEntry("BAR-CREATED", "WO-02", "MAT-FG-02"),
            new BarcodeLabelImportEntry("BAR-DONE", "WO-03", "MAT-FG-03"),
            new BarcodeLabelImportEntry("BAR-NEW", "WO-DUP", "MAT-DUP"), // Excel 内重复条码自动去重
        ]);

        var cmd = ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.LabelBatchImport,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash",
            "operator",
            "corr-1",
            null,
            null,
            Now);

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Equal(3, repo.Labels.Count);
        Assert.Equal("MAT-FG-01", repo.Labels["BAR-NEW"].FinishedMaterialCode);
        Assert.Equal(12.48m, repo.Labels["BAR-NEW"].WeightKg);
        Assert.Equal(LabelSource.ExcelImport, repo.Labels["BAR-NEW"].Source);
        Assert.Equal("MAT-FG-02", repo.Labels["BAR-CREATED"].FinishedMaterialCode);
        Assert.Equal("WO-02", repo.Labels["BAR-CREATED"].WorkOrderCode);
        Assert.Equal(LabelStatus.Completed, repo.Labels["BAR-DONE"].Status);
        Assert.Null(repo.Labels["BAR-DONE"].FinishedMaterialCode);
    }

    [Fact]
    public async Task BatchImport_WhenMaterialRecipeIsNotEvaluated_StillSucceedsWithoutThrowing()
    {
        var repo = new InMemoryInspectionRepo();
        var materialRepo = new InMemoryMaterialRepo();
        var recipeRepo = new InMemoryRecipeRepo();
        var clock = new FakeClock();
        var time = new FakeTimeProvider(Now);

        // 配置物料 1100010299
        var matId = Guid.NewGuid();
        var material = Material.Create(
            matId,
            "1100010299",
            "测试物料",
            MaterialKind.FinishedGoods,
            MaterialStatus.Active,
            lengthMm: null,
            widthMm: null,
            heightMm: null,
            unitOfMeasure: "箱",
            barcode: null,
            gtin: null,
            tareWeightKg: null,
            enabledForPalletizing: false,
            notes: null,
            now: Now);
        materialRepo.Materials[material.Code] = material;
        materialRepo.MaterialsById[material.Id] = material;

        // 配置依赖该物料的已发布配方，但处于 NotEvaluated 状态
        var publishedNotEvaluatedRecipe = CreateNotEvaluatedPublishedRecipe(matId, "1100010299");
        recipeRepo.PublishedRecipes.Add(publishedNotEvaluatedRecipe);

        var executor = new LabelBatchImportCommandExecutor(repo, materialRepo, recipeRepo, clock, time);
        var intent = new LabelBatchImportIntent(
        [
            new BarcodeLabelImportEntry(
                Barcode: "RF20261130092533",
                WorkOrderCode: "MO20261130092522",
                FinishedMaterialCode: "1100010299",
                GrossWeightKg: 18.6m,
                NetWeightKg: 15.0m,
                MeasuredWeightKg: 17.8m,
                Remark: "首批待码垛")
        ]);

        var cmd = ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.LabelBatchImport,
            JsonSerializer.Serialize(intent, JsonOptions),
            "hash",
            "operator",
            "corr-1",
            null,
            null,
            Now);

        var result = await executor.ExecuteAsync(cmd, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.True(repo.Labels.ContainsKey("RF20261130092533"));
        var imported = repo.Labels["RF20261130092533"];
        Assert.Equal("1100010299", imported.FinishedMaterialCode);
        Assert.Equal("测试物料", imported.FinishedMaterialName);
        Assert.Equal("MO20261130092522", imported.WorkOrderCode);
        Assert.Equal(18.6m, imported.GrossWeightKg);
        Assert.Equal(17.8m, imported.WeightKg);
        Assert.Equal("Bound", imported.MaterialBindingStatus);
    }

    [Fact]
    public async Task MesClient_QueryWorkOrderLabels_WhenDisabled_ReturnsControlledDegradedResult()
    {
        var config = new FakeConfigReader(new Dictionary<string, string?> { ["Mes.Integration.Enabled"] = "false" });
        var client = new MesIntegrationClient(config, NullLogger<MesIntegrationClient>.Instance);

        var res = await client.QueryWorkOrderLabelsAsync("WO-20261126-01", CancellationToken.None);

        Assert.False(res.Success);
        Assert.Equal(503, res.StatusCode);
        Assert.Empty(res.Items);
    }

    private static RecipeVersion CreateNotEvaluatedPublishedRecipe(Guid materialId, string materialCode)
    {
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-PUB-01", "Published Recipe", materialId, packagingId, 10m,
            [new LayerPattern("A", [
                new BoxPlacement(Guid.NewGuid(), 1, 475, 600, BoxRotation.Deg0, "Front"),
                new BoxPlacement(Guid.NewGuid(), 2, 925, 600, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 1));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(materialId, 1, materialCode, "Finished", "FinishedGoods", "Active"),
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

    private sealed class FakeConfigReader(IReadOnlyDictionary<string, string?> values) : ISystemConfigReader
    {
        public ValueTask<string?> GetValueAsync(string key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(values.GetValueOrDefault(key));

        public ValueTask<T?> GetValueAsync<T>(string key, CancellationToken cancellationToken = default) where T : struct =>
            ValueTask.FromResult(default(T?));
    }

    private sealed class FakeClock : IRuntimeVersionClock
    {
        private long _seq;
        public string ServerEpoch => "test-epoch";
        public long SnapshotVersion => _seq;
        public long LastStreamSequence => _seq;
        public (long SnapshotVersion, long StreamSequence) Advance() => (++_seq, _seq);
        public void Restore(long snapshotVersion, long streamSequence) { _seq = snapshotVersion; }
    }

    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class InMemoryMaterialRepo : IMaterialRepository
    {
        public Dictionary<string, Material> Materials { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<Guid, Material> MaterialsById { get; } = [];

        public ValueTask<Material?> FindAsync(Guid id, CancellationToken cancellationToken) => ValueTask.FromResult(MaterialsById.GetValueOrDefault(id));
        public ValueTask<Material?> FindByCodeAsync(string code, CancellationToken cancellationToken) => ValueTask.FromResult(Materials.GetValueOrDefault(code));
        public ValueTask<MaterialPage> ReadPageAsync(MaterialQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask SaveAsync(Material material, long? expectedVersion, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask SaveAndInvalidateRecipesAsync(Material material, long? expectedVersion, IReadOnlyList<RecipeRevalidationWrite> recipeInvalidations, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<int> CountRecipeReferencesAsync(Guid materialId, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<int> CountBatchReferencesAsync(Guid materialId, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<int> CountPalletCycleReferencesAsync(Guid materialId, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask DeleteAsync(Guid id, long expectedVersion, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<MaterialRecipeUsagePage> ReadRecipeUsagesPageAsync(Guid materialId, int page, int pageSize, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class InMemoryRecipeRepo : IRecipeRepository
    {
        public List<RecipeVersion> PublishedRecipes { get; } = [];

        public ValueTask<RecipeVersion?> FindAsync(Guid recipeVersionId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(PublishedRecipes.FirstOrDefault(r => r.Id == recipeVersionId));
        public ValueTask<RecipeVersionPage> ReadPageAsync(RecipeVersionQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<RecipeVersion>> ReadPublishedByDependencyAsync(Guid? materialId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<RecipeVersion>>(PublishedRecipes);
        public ValueTask SaveDraftAsync(RecipeVersion recipe, long? expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask CreateRevisionAsync(Guid recipeId, long expectedCurrentRevision, RecipeVersion revision, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask PublishAsync(RecipeVersion recipe, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    private sealed class InMemoryInspectionRepo : IInspectionRepository
    {
        public Dictionary<string, BarcodeLabel> Labels { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Labels.GetValueOrDefault(barcode));

        public ValueTask<BarcodeLabelBatchUpsertResult> BatchUpsertBarcodeLabelsAsync(
            IReadOnlyList<BarcodeLabel> toInsert,
            IReadOnlyList<(BarcodeLabel Label, long ExpectedVersion)> toUpdate,
            RuntimeEventCursor cursor,
            CancellationToken cancellationToken)
        {
            foreach (var l in toInsert) Labels[l.Id] = l;
            foreach (var (l, _) in toUpdate) Labels[l.Id] = l;
            return ValueTask.FromResult(new BarcodeLabelBatchUpsertResult(toInsert.Count, toUpdate.Count, 0, []));
        }

        public ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> IsSeqProcessedAsync(string cursorKey, long seq, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitQrTriggerAsync(long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitBarcodeLabelIdentityAsync(BarcodeLabel label, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitScaleRequestAsync(BarcodeLabel label, long expectedVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitWeightResultAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitCompletionEvidenceAsync(BarcodeLabel? label, long? expectedVersion, InspectionEvent? inspectionEvent, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingRequestAsync(BarcodeLabel label, long expectedVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> CommitRouteDecisionAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitRoutingCompletionAsync(BarcodeLabel? label, long? expectedVersion, InspectionEvent? inspectionEvent, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPickRequestAsync(PickTask task, BarcodeLabel label, long expectedLabelVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BarcodeLabel label, long expectedLabelVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BarcodeLabel label, long expectedLabelVersion, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BarcodeLabel label, long expectedLabelVersion, string blockDetail, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BarcodeLabel label, long expectedLabelVersion, string blockDetail, long seq, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<bool> MarkRobotTaskUnknownAsync(Guid taskId, bool isPickTask, string detail, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
    }
}
