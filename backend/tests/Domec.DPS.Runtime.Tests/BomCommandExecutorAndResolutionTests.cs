using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Communication.Abstractions.Mes;
using Domec.DPS.Domain.Capabilities;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Mes;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Tests;

public sealed class BomCommandExecutorAndResolutionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task BomCrud_BatchImport_And_BatchRemove_EnforceInvariants()
    {
        var matRepo = new MemoryMaterialRepo();
        var bomRepo = new MemoryBomRepo(matRepo);
        var clock = new FixedRuntimeClock();

        var pkg1 = CreatePkg("5100000545", MaterialStatus.Active);
        var pkg2 = CreatePkg("5100000546", MaterialStatus.Active);
        var fg1 = CreateFg("1100010985", MaterialStatus.Active);
        var fg2 = CreateFg("1100010986", MaterialStatus.Active);
        var fgInactive = CreateFg("1100010999", MaterialStatus.Inactive);
        var fgDel = CreateFg("FG-DEL-TEST", MaterialStatus.NeedsMapping);
        matRepo.Seed(pkg1, pkg2, fg1, fg2, fgInactive, fgDel);

        // 1. 批量导入：按纸箱自动建头、停用物料自动置停用
        var importExecutor = new BomBatchImportCommandExecutor(bomRepo, matRepo, clock, TimeProvider.System);
        var importResult = await importExecutor.ExecuteAsync(Cmd(CommandTypes.BomBatchImport, new
        {
            items = new object[]
            {
                new { packagingMaterialCode = "5100000545", finishedMaterialCode = "1100010985", packQuantity = 600, nominalGrossWeightKg = 18.5m, nominalNetWeightKg = 17.3m, isEnabled = true },
                new { packagingMaterialCode = "5100000545", finishedMaterialCode = "1100010986", packQuantity = 500, nominalGrossWeightKg = 16.2m, nominalNetWeightKg = 15.0m, isEnabled = true },
                new { packagingMaterialCode = "5100000545", finishedMaterialCode = "1100010999", packQuantity = 100, nominalGrossWeightKg = 5.0m, nominalNetWeightKg = 4.0m, isEnabled = true },
            },
            conflictStrategy = BomImportConflictStrategy.Fail,
        }), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, importResult.FinalState);

        var header1 = bomRepo.Headers.Values.Single();
        var header1Items = bomRepo.Items.Values.Where(i => i.BomId == header1.Id).ToArray();
        Assert.Equal(3, header1Items.Length);
        Assert.False(header1Items.Single(i => i.FinishedMaterialCode == "1100010999").IsEnabled);

        // 2. 删除被 BOM 引用的物料必须拦截
        var addItemExecutor = new BomAddItemCommandExecutor(bomRepo, matRepo, clock, TimeProvider.System);
        var addRes = await addItemExecutor.ExecuteAsync(Cmd(CommandTypes.BomAddItem, new
        {
            bomId = header1.Id,
            finishedMaterialId = fgDel.Id,
            packQuantity = 50,
            isEnabled = true,
        }), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, addRes.FinalState);

        var delMatExecutor = new MaterialDeleteCommandExecutor(matRepo);
        var delMatRes = await delMatExecutor.ExecuteAsync(Cmd(CommandTypes.MaterialDelete, new { materialId = fgDel.Id }, expectedVersion: 1), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, delMatRes.FinalState);
        Assert.Equal("MaterialReferencedByBom", delMatRes.FailureCode);

        // 3. 启用状态下禁止物理删除 BOM 头部
        var delHeaderExecutor = new BomDeleteHeaderCommandExecutor(bomRepo, matRepo, clock, TimeProvider.System);
        var delHeaderBlocked = await delHeaderExecutor.ExecuteAsync(Cmd(CommandTypes.BomDeleteHeader, new
        {
            bomId = header1.Id,
            physicalDelete = true,
        }, expectedVersion: 1), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Failed, delHeaderBlocked.FinalState);
        Assert.Equal("BomHeaderHasEnabledItems", delHeaderBlocked.FailureCode);

        // 4. 批量软停用所有启用明细，然后释放唯一占用
        var enabledEntries = bomRepo.Items.Values
            .Where(i => i.BomId == header1.Id && i.IsEnabled)
            .Select(i => new { itemId = i.Id, expectedVersion = i.Version })
            .ToArray();
        var batchRemoveExecutor = new BomBatchRemoveItemsCommandExecutor(bomRepo, matRepo, clock, TimeProvider.System);
        var batchDisableRes = await batchRemoveExecutor.ExecuteAsync(Cmd(CommandTypes.BomBatchRemoveItems, new
        {
            bomId = header1.Id,
            items = enabledEntries,
            physicalDelete = false,
        }), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, batchDisableRes.FinalState);

        // 释放后，允许将 1100010985 关联到第二个纸箱 BOM
        var createHeader2 = new BomCreateHeaderCommandExecutor(bomRepo, matRepo, clock, TimeProvider.System);
        await createHeader2.ExecuteAsync(Cmd(CommandTypes.BomCreateHeader, new { packagingMaterialId = pkg2.Id }), CancellationToken.None);
        var header2 = await bomRepo.FindHeaderByPackagingMaterialIdAsync(pkg2.Id, CancellationToken.None);
        Assert.NotNull(header2);

        var moveRes = await addItemExecutor.ExecuteAsync(Cmd(CommandTypes.BomAddItem, new
        {
            bomId = header2.Id,
            finishedMaterialId = fg1.Id,
            packQuantity = 400,
            nominalGrossWeightKg = 14.2m,
            isEnabled = true,
        }), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, moveRes.FinalState);
    }

    [Fact]
    public async Task LabelS1AndS2_ResolveBomWeightAndCurrentPackagingDimensions()
    {
        var matRepo = new MemoryMaterialRepo();
        var bomRepo = new MemoryBomRepo(matRepo);
        var recipeRepo = new MemoryRecipeRepo();
        var inspRepo = new MemoryInspectionRepo();
        var prodRepo = new MemoryProductionRepo();
        var clock = new FixedRuntimeClock();

        var pkg = CreatePkg("5100000545", MaterialStatus.Active);
        var fgAnchor = CreateFg("1100010001", MaterialStatus.Active);
        var fgTarget = CreateFg("1100010985", MaterialStatus.Active);
        var fgNoBom = CreateFg("1100099999", MaterialStatus.Active);
        matRepo.Seed(pkg, fgAnchor, fgTarget, fgNoBom);

        var recipe = CreatePublishedRecipe(fgAnchor, pkg);
        recipeRepo.Seed(recipe);

        var header = MaterialBomHeader.Create(Guid.NewGuid(), null, pkg, true, null, "tester", Now);
        await bomRepo.SaveHeaderAsync(header, null, "HeaderCreated", clock.Next(), CancellationToken.None);
        var bomItem = header.AddItem(Guid.NewGuid(), fgTarget, pkg.Status, 600, 18.5m, 17.3m, true, null, Now);
        await bomRepo.SaveItemAsync(bomItem, null, header, null, null, "ItemsChanged", clock.Next(), CancellationToken.None);

        // 1. 预建档导入（不填毛重），通过 BOM 自动绑定纸箱单配方
        var labelCreate = new LabelCreateCommandExecutor(inspRepo, matRepo, recipeRepo, clock, TimeProvider.System, bomRepo);
        var createRes = await labelCreate.ExecuteAsync(Cmd(CommandTypes.LabelCreate, new
        {
            barcode = "RF-BOM-001",
            finishedMaterialCode = "1100010985",
        }), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, createRes.FinalState);

        var label = await inspRepo.FindBarcodeLabelAsync("RF-BOM-001", CancellationToken.None);
        Assert.NotNull(label);
        Assert.NotNull(label.Recipe);
        Assert.Equal(recipe.Id, label.Recipe.RecipeVersionId);
        Assert.Null(label.GrossWeightKg);

        // 2. 扫码激活 -> 称重请求 -> 称重结果（未带标签毛重，应回落 BOM 标称毛重 18.5 kg 判定！）
        var inspectionExecutor = new InspectionProcessSignalCommandExecutor(
            inspRepo,
            prodRepo,
            new FixedWeightPolicyProvider(),
            new FixedRoutingPolicyProvider(),
            Options.Create(new InspectionRuntimeOptions()),
            clock,
            TimeProvider.System,
            recipeRepository: recipeRepo,
            materialRepository: matRepo,
            bomRepository: bomRepo);

        await inspectionExecutor.ExecuteAsync(Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
            Kind: InspectionSignalKinds.QrResult, Code: "RF-BOM-001", Quality: "Good", Freshness: "Fresh")), CancellationToken.None);
        await inspectionExecutor.ExecuteAsync(Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
            Kind: InspectionSignalKinds.ScaleRequest, Barcode: "RF-BOM-001")), CancellationToken.None);
        await inspectionExecutor.ExecuteAsync(Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
            Kind: InspectionSignalKinds.ScaleResult, Barcode: "RF-BOM-001", WeightKg: 18.6m, WeightUnit: "kg", Quality: "Good", Freshness: "Fresh", Stable: true)), CancellationToken.None);

        var afterScale = await inspRepo.FindBarcodeLabelAsync("RF-BOM-001", CancellationToken.None);
        Assert.NotNull(afterScale);
        Assert.Equal(WeightVerdict.Continue, afterScale.Verdict);
        Assert.Equal(0.1m, afterScale.DeviationKg);

        // 包装物料箱规已更新，标签仍保存旧配方尺寸。S2 回写当前 BOM 箱规并走人工。
        Assert.Equal(540m, afterScale.Recipe!.PackagingMaterialLengthMm);
        pkg.Update(pkg.Code, pkg.Name, pkg.Kind, pkg.Status, 550m, 370m, 470m,
            pkg.UnitOfMeasure, pkg.Barcode, pkg.Gtin, pkg.TareWeightKg,
            pkg.EnabledForPalletizing, pkg.Notes, Now.AddSeconds(1), capabilityValidated: true);

        var s2 = await inspectionExecutor.ExecuteAsync(Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
            Kind: InspectionSignalKinds.RoutingResult, Code: "RF-BOM-001", Quality: "Good", Freshness: "Fresh")), CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, s2.FinalState);
        using var payload = JsonDocument.Parse(s2.SideEffectPlan!.SideEffect.PayloadJson);
        Assert.Equal("RF-BOM-001", payload.RootElement.GetProperty("barcode").GetString());
        Assert.Equal("Manual", payload.RootElement.GetProperty("route").GetString());
        Assert.Equal(550m, payload.RootElement.GetProperty("boxLengthMm").GetDecimal());
        Assert.Equal(370m, payload.RootElement.GetProperty("boxWidthMm").GetDecimal());
        Assert.Equal(470m, payload.RootElement.GetProperty("boxHeightMm").GetDecimal());
        Assert.Equal(540m, afterScale.Recipe.PackagingMaterialLengthMm);

        // 3. 缺 BOM 的成品允许安全建档（Recipe=null），且不阻断流水
        var noBomRes = await labelCreate.ExecuteAsync(Cmd(CommandTypes.LabelCreate, new
        {
            barcode = "RF-NOBOM-001",
            finishedMaterialCode = "1100099999",
        }), CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Completed, noBomRes.FinalState);
        var noBomLabel = await inspRepo.FindBarcodeLabelAsync("RF-NOBOM-001", CancellationToken.None);
        Assert.NotNull(noBomLabel);
        Assert.Null(noBomLabel.Recipe);
    }

    [Fact]
    public async Task QrResult_WithProductionOrderAndMaterialCode_BindsLocalMaterialAndRecipeWithoutMes()
    {
        var matRepo = new MemoryMaterialRepo();
        var bomRepo = new MemoryBomRepo(matRepo);
        var recipeRepo = new MemoryRecipeRepo();
        var inspRepo = new MemoryInspectionRepo();
        var prodRepo = new MemoryProductionRepo();
        var clock = new FixedRuntimeClock();

        var pkg = CreatePkg("5100008715", MaterialStatus.Active);
        var fgAnchor = CreateFg("1100010999", MaterialStatus.Active);
        var fg = CreateFg("1100011099", MaterialStatus.Active);
        matRepo.Seed(pkg, fgAnchor, fg);

        var recipe = CreatePublishedRecipe(fgAnchor, pkg);
        recipeRepo.Seed(recipe);

        var header = MaterialBomHeader.Create(Guid.NewGuid(), null, pkg, true, null, "tester", Now);
        await bomRepo.SaveHeaderAsync(header, null, "HeaderCreated", clock.Next(), CancellationToken.None);
        var bomItem = header.AddItem(Guid.NewGuid(), fg, pkg.Status, 600, 18.5m, 17.3m, true, null, Now);
        await bomRepo.SaveItemAsync(bomItem, null, header, null, null, "ItemsChanged", clock.Next(), CancellationToken.None);

        var queue = new RecordingMesEnrichmentQueue();
        var executor = CreateInspectionExecutor(
            inspRepo, prodRepo, clock, recipeRepo, matRepo, bomRepo, new DisabledMesClient(), queue);

        var result = await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100894535;RF2660290395919;条码:RF2660290395919\n毛重:17.9\n净重:16.9\n物料编码:1100011099",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        var label = await inspRepo.FindBarcodeLabelAsync("RF2660290395919", CancellationToken.None);
        Assert.NotNull(label);
        Assert.Equal("1100894535", label.WorkOrderCode);
        Assert.Equal("1100011099", label.FinishedMaterialCode);
        Assert.Equal(fg.Name, label.FinishedMaterialName);
        Assert.Equal("Bound", label.MaterialBindingStatus);
        Assert.Equal(17.9m, label.GrossWeightKg);
        Assert.Equal(16.9m, label.NetWeightKg);
        Assert.NotNull(label.Recipe);
        Assert.Equal(recipe.Id, label.Recipe.RecipeVersionId);
        Assert.Empty(queue.Enqueued);
        Assert.Null(label.MesSyncedAt);
    }

    [Fact]
    public async Task QrResult_WithoutMaterialCode_KeepsPendingAndQueuesMesFallback()
    {
        var matRepo = new MemoryMaterialRepo();
        var recipeRepo = new MemoryRecipeRepo();
        var inspRepo = new MemoryInspectionRepo();
        var prodRepo = new MemoryProductionRepo();
        var clock = new FixedRuntimeClock();
        var queue = new RecordingMesEnrichmentQueue();
        var executor = CreateInspectionExecutor(
            inspRepo, prodRepo, clock, recipeRepo, matRepo, null, new DisabledMesClient(), queue);

        var result = await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100891640;条码:RF2660290484846\n毛重:15\n净重:14",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, result.FinalState);
        var label = await inspRepo.FindBarcodeLabelAsync("RF2660290484846", CancellationToken.None);
        Assert.NotNull(label);
        Assert.Equal("1100891640", label.WorkOrderCode);
        Assert.Equal(15m, label.GrossWeightKg);
        Assert.Equal(14m, label.NetWeightKg);
        Assert.Null(label.FinishedMaterialCode);
        Assert.Equal("Pending", label.MaterialBindingStatus);
        Assert.Null(label.Recipe);
        var queued = Assert.Single(queue.Enqueued);
        Assert.Equal("RF2660290484846", queued.Barcode);
    }

    [Fact]
    public async Task QrActivationAndRescan_FillMissingMasterDataWithoutOverwritingExistingValues()
    {
        var inspRepo = new MemoryInspectionRepo();
        var prodRepo = new MemoryProductionRepo();
        var clock = new FixedRuntimeClock();
        var executor = CreateInspectionExecutor(inspRepo, prodRepo, clock);

        var kept = BarcodeLabel.CreatePreRegistered("RF-KEEP", LabelSource.Manual, Now, workOrderCode: "WO-MANUAL");
        var fill = BarcodeLabel.CreateFromScan("RF-FILL", null, Now);
        await inspRepo.BatchUpsertBarcodeLabelsAsync([kept, fill], [], clock.Next(), CancellationToken.None);

        // 预建档首次扫码激活：只补写缺失的成品物料，不覆盖已有人工生产单号
        await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100894535;条码:RF-KEEP\n毛重:10\n净重:9\n物料编码:1100011099",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);
        var keptAfterActivate = await inspRepo.FindBarcodeLabelAsync("RF-KEEP", CancellationToken.None);
        Assert.NotNull(keptAfterActivate);
        Assert.Equal("WO-MANUAL", keptAfterActivate.WorkOrderCode);
        Assert.Equal("1100011099", keptAfterActivate.FinishedMaterialCode);
        Assert.Equal("Bound", keptAfterActivate.MaterialBindingStatus);

        // 未完成重扫：已有生产单号与成品物料不被覆盖，实物重量按重扫刷新
        await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100891640;条码:RF-KEEP\n毛重:11\n净重:10\n物料编码:1100010999",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);
        var keptAfterRescan = await inspRepo.FindBarcodeLabelAsync("RF-KEEP", CancellationToken.None);
        Assert.NotNull(keptAfterRescan);
        Assert.Equal("WO-MANUAL", keptAfterRescan.WorkOrderCode);
        Assert.Equal("1100011099", keptAfterRescan.FinishedMaterialCode);
        Assert.Equal(11m, keptAfterRescan.GrossWeightKg);
        Assert.Equal(10m, keptAfterRescan.NetWeightKg);

        // 在途标签重扫：此前为空的字段可由本次扫码表现值补写
        await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100894535;条码:RF-FILL\n毛重:10\n净重:9",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);
        var filled = await inspRepo.FindBarcodeLabelAsync("RF-FILL", CancellationToken.None);
        Assert.NotNull(filled);
        Assert.Equal("1100894535", filled.WorkOrderCode);
        Assert.Null(filled.FinishedMaterialCode);
        Assert.Equal("Pending", filled.MaterialBindingStatus);
    }

    [Fact]
    public async Task LateMesEnrichment_DoesNotOverwriteLocallyBoundMaterialOrRecipe()
    {
        var matRepo = new MemoryMaterialRepo();
        var recipeRepo = new MemoryRecipeRepo();
        var inspRepo = new MemoryInspectionRepo();
        var prodRepo = new MemoryProductionRepo();
        var clock = new FixedRuntimeClock();
        var queue = new RecordingMesEnrichmentQueue();

        var pkgA = CreatePkg("5100008715", MaterialStatus.Active);
        var fgA = CreateFg("1100011099", MaterialStatus.Active);
        matRepo.Seed(pkgA, fgA);
        var localRecipe = CreatePublishedRecipe(fgA, pkgA);
        recipeRepo.Seed(localRecipe);

        var pkgB = CreatePkg("5100008716", MaterialStatus.Active);
        var fgB = CreateFg("1100011199", MaterialStatus.Active);
        matRepo.Seed(pkgB, fgB);
        var mesRecipe = CreatePublishedRecipe(fgB, pkgB);
        recipeRepo.Seed(mesRecipe);

        var executor = CreateInspectionExecutor(
            inspRepo, prodRepo, clock, recipeRepo, matRepo, null, new DisabledMesClient(), queue);

        // 1. 首次扫码无物料编码：Pending 并进入 MES 富化队列
        await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100891640;条码:RF-LATE-MES\n毛重:17.9\n净重:16.9",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);
        var pending = await inspRepo.FindBarcodeLabelAsync("RF-LATE-MES", CancellationToken.None);
        Assert.NotNull(pending);
        Assert.Equal("Pending", pending.MaterialBindingStatus);
        Assert.Single(queue.Enqueued);

        // 2. 同箱重扫带物料编码：本地绑定物料 A 与配方 A
        await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100894569;条码:RF-LATE-MES\n毛重:17.9\n净重:16.9\n物料编码:1100011099",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);
        var bound = await inspRepo.FindBarcodeLabelAsync("RF-LATE-MES", CancellationToken.None);
        Assert.NotNull(bound);
        Assert.Equal("Bound", bound.MaterialBindingStatus);
        Assert.Equal("1100011099", bound.FinishedMaterialCode);
        Assert.Equal(localRecipe.Id, bound.Recipe!.RecipeVersionId);
        var versionBeforeLate = bound.Version;

        // 3. 迟到的 MES 富化结果返回物料 B / 配方 B：不得覆盖本地绑定
        var lateResult = await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.MesEnriched,
                Barcode: "RF-LATE-MES",
                RecipeVersionId: mesRecipe.Id,
                GrossWeightKg: 99m,
                NetWeightKg: 95m,
                MaterialCode: "1100011199")),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, lateResult.FinalState);
        var afterLate = await inspRepo.FindBarcodeLabelAsync("RF-LATE-MES", CancellationToken.None);
        Assert.NotNull(afterLate);
        Assert.Equal("1100011099", afterLate.FinishedMaterialCode);
        Assert.Equal(localRecipe.Id, afterLate.Recipe!.RecipeVersionId);
        Assert.Equal(17.9m, afterLate.GrossWeightKg);
        Assert.Equal(16.9m, afterLate.NetWeightKg);
        Assert.Equal(versionBeforeLate, afterLate.Version);
        Assert.Null(afterLate.MesSyncedAt);
    }

    [Fact]
    public async Task PreRegisteredActivation_PersistsQrWeightsAndScaleUsesQrGrossAsBaseline()
    {
        var matRepo = new MemoryMaterialRepo();
        var bomRepo = new MemoryBomRepo(matRepo);
        var recipeRepo = new MemoryRecipeRepo();
        var inspRepo = new MemoryInspectionRepo();
        var prodRepo = new MemoryProductionRepo();
        var clock = new FixedRuntimeClock();

        var pkg = CreatePkg("5100008715", MaterialStatus.Active);
        var fgAnchor = CreateFg("1100010999", MaterialStatus.Active);
        var fg = CreateFg("1100011099", MaterialStatus.Active);
        matRepo.Seed(pkg, fgAnchor, fg);

        var recipe = CreatePublishedRecipe(fgAnchor, pkg);
        recipeRepo.Seed(recipe);

        var header = MaterialBomHeader.Create(Guid.NewGuid(), null, pkg, true, null, "tester", Now);
        await bomRepo.SaveHeaderAsync(header, null, "HeaderCreated", clock.Next(), CancellationToken.None);
        var bomItem = header.AddItem(Guid.NewGuid(), fg, pkg.Status, 600, 18.5m, 17.3m, true, null, Now);
        await bomRepo.SaveItemAsync(bomItem, null, header, null, null, "ItemsChanged", clock.Next(), CancellationToken.None);

        var preRegistered = BarcodeLabel.CreatePreRegistered("RF-ACT-WEIGHT", LabelSource.Manual, Now);
        await inspRepo.BatchUpsertBarcodeLabelsAsync([preRegistered], [], clock.Next(), CancellationToken.None);
        var executor = CreateInspectionExecutor(inspRepo, prodRepo, clock, recipeRepo, matRepo, bomRepo);

        // 首次激活：二维码毛重 17.9 应落库，而不是沿用 BOM 的 18.5
        var qrResult = await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100894535;条码:RF-ACT-WEIGHT\n毛重:17.9\n净重:16.9\n物料编码:1100011099",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, qrResult.FinalState);

        var activated = await inspRepo.FindBarcodeLabelAsync("RF-ACT-WEIGHT", CancellationToken.None);
        Assert.NotNull(activated);
        Assert.Equal("1100894535", activated.WorkOrderCode);
        Assert.Equal("1100011099", activated.FinishedMaterialCode);
        Assert.Equal(17.9m, activated.GrossWeightKg);
        Assert.Equal(16.9m, activated.NetWeightKg);
        Assert.Equal("1100011099", activated.Metadata["物料编码"]);
        Assert.Equal(recipe.Id, activated.Recipe!.RecipeVersionId);

        // 3012 称重：17.5 相对二维码毛重 17.9 偏差 2.23% → 放行；若错误回退 BOM 18.5 则偏差 5.41% → NG
        await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.ScaleRequest,
                Barcode: "RF-ACT-WEIGHT")),
            CancellationToken.None);
        var scaleResult = await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.ScaleResult,
                Barcode: "RF-ACT-WEIGHT",
                WeightKg: 17.5m,
                WeightUnit: "kg",
                Quality: "Good",
                Freshness: "Fresh",
                Stable: true)),
            CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Executing, scaleResult.FinalState);
        var weighed = await inspRepo.FindBarcodeLabelAsync("RF-ACT-WEIGHT", CancellationToken.None);
        Assert.NotNull(weighed);
        Assert.Equal(WeightVerdict.Continue, weighed.Verdict);
        Assert.Equal(-0.4m, weighed.DeviationKg);
    }

    [Fact]
    public async Task QrActivation_BackfillsEmptyMaterialNameWithoutOverwritingExistingName()
    {
        var matRepo = new MemoryMaterialRepo();
        var recipeRepo = new MemoryRecipeRepo();
        var inspRepo = new MemoryInspectionRepo();
        var prodRepo = new MemoryProductionRepo();
        var clock = new FixedRuntimeClock();

        var fg = CreateFg("1100011099", MaterialStatus.Active);
        matRepo.Seed(fg);
        var executor = CreateInspectionExecutor(inspRepo, prodRepo, clock, recipeRepo, matRepo);

        var missingName = BarcodeLabel.CreatePreRegistered(
            "RF-NAME-FILL", LabelSource.Manual, Now, finishedMaterialCode: "1100011099");
        var keepName = BarcodeLabel.CreatePreRegistered(
            "RF-NAME-KEEP", LabelSource.Manual, Now, finishedMaterialName: "人工名称");
        await inspRepo.BatchUpsertBarcodeLabelsAsync([missingName, keepName], [], clock.Next(), CancellationToken.None);

        await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100894535;条码:RF-NAME-FILL\n毛重:17.9\n净重:16.9\n物料编码:1100011099",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);
        var filled = await inspRepo.FindBarcodeLabelAsync("RF-NAME-FILL", CancellationToken.None);
        Assert.NotNull(filled);
        Assert.Equal(fg.Name, filled.FinishedMaterialName);

        await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100894535;条码:RF-NAME-KEEP\n毛重:17.9\n净重:16.9\n物料编码:1100011099",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);
        var kept = await inspRepo.FindBarcodeLabelAsync("RF-NAME-KEEP", CancellationToken.None);
        Assert.NotNull(kept);
        Assert.Equal("1100011099", kept.FinishedMaterialCode);
        Assert.Equal("人工名称", kept.FinishedMaterialName);
    }

    [Fact]
    public async Task QrResult_WithMaterialCode_WhenLocalLookupDegrades_StoresCodeWithoutBlockingOrMes()
    {
        var matRepo = new MemoryMaterialRepo();
        var recipeRepo = new MemoryRecipeRepo();
        var inspRepo = new MemoryInspectionRepo();
        var prodRepo = new MemoryProductionRepo();
        var clock = new FixedRuntimeClock();
        var queue = new RecordingMesEnrichmentQueue();
        var executor = CreateInspectionExecutor(
            inspRepo, prodRepo, clock, recipeRepo, matRepo, null, new DisabledMesClient(), queue);

        // 1) 本地查不到物料：保留编码、Bound、名称/配方为空，扫描成功且不入 MES
        var unknownResult = await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100894535;条码:RF-DEGRADE-UNKNOWN\n毛重:17.9\n净重:16.9\n物料编码:9999999999",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, unknownResult.FinalState);
        var unknown = await inspRepo.FindBarcodeLabelAsync("RF-DEGRADE-UNKNOWN", CancellationToken.None);
        Assert.NotNull(unknown);
        Assert.Equal("9999999999", unknown.FinishedMaterialCode);
        Assert.Equal("Bound", unknown.MaterialBindingStatus);
        Assert.Null(unknown.FinishedMaterialName);
        Assert.Null(unknown.Recipe);
        Assert.Empty(queue.Enqueued);

        // 2) 物料存在但没有已发布配方：保留名称、配方为空，不入 MES
        var fg = CreateFg("1100011099", MaterialStatus.Active);
        matRepo.Seed(fg);
        var noRecipeResult = await executor.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100894535;条码:RF-DEGRADE-NORECIPE\n毛重:17.9\n净重:16.9\n物料编码:1100011099",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, noRecipeResult.FinalState);
        var noRecipe = await inspRepo.FindBarcodeLabelAsync("RF-DEGRADE-NORECIPE", CancellationToken.None);
        Assert.NotNull(noRecipe);
        Assert.Equal("1100011099", noRecipe.FinishedMaterialCode);
        Assert.Equal(fg.Name, noRecipe.FinishedMaterialName);
        Assert.Equal("Bound", noRecipe.MaterialBindingStatus);
        Assert.Null(noRecipe.Recipe);
        Assert.Empty(queue.Enqueued);

        // 3) 仓库未注入：仍建档成功，保留扫码物料编码并 Bound，不入 MES
        var executorWithoutRepos = CreateInspectionExecutor(
            inspRepo, prodRepo, clock, mesClient: new DisabledMesClient(), mesQueue: queue);
        var noRepoResult = await executorWithoutRepos.ExecuteAsync(
            Cmd(CommandTypes.InspectionProcessSignal, new InspectionSignalIntent(
                Kind: InspectionSignalKinds.QrResult,
                Code: "1100894535;条码:RF-DEGRADE-NOREPO\n毛重:17.9\n净重:16.9\n物料编码:1100011099",
                Quality: "Good",
                Freshness: "Fresh")),
            CancellationToken.None);
        Assert.Equal(ProductionCommandStatus.Executing, noRepoResult.FinalState);
        var noRepo = await inspRepo.FindBarcodeLabelAsync("RF-DEGRADE-NOREPO", CancellationToken.None);
        Assert.NotNull(noRepo);
        Assert.Equal("1100011099", noRepo.FinishedMaterialCode);
        Assert.Equal("Bound", noRepo.MaterialBindingStatus);
        Assert.Null(noRepo.FinishedMaterialName);
        Assert.Null(noRepo.Recipe);
        Assert.Empty(queue.Enqueued);
    }

    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    private static InspectionProcessSignalCommandExecutor CreateInspectionExecutor(
        MemoryInspectionRepo inspRepo,
        MemoryProductionRepo prodRepo,
        FixedRuntimeClock clock,
        IRecipeRepository? recipeRepo = null,
        IMaterialRepository? materialRepo = null,
        IMaterialBomRepository? bomRepo = null,
        IMesIntegrationClient? mesClient = null,
        IMesEnrichmentQueue? mesQueue = null) =>
        new(
            inspRepo,
            prodRepo,
            new FixedWeightPolicyProvider(),
            new FixedRoutingPolicyProvider(),
            Options.Create(new InspectionRuntimeOptions()),
            clock,
            TimeProvider.System,
            recipeRepository: recipeRepo,
            materialRepository: materialRepo,
            mesEnrichmentQueue: mesQueue,
            bomRepository: bomRepo,
            mesIntegrationClient: mesClient);

    private static Material CreatePkg(string code, MaterialStatus status) =>
        Material.Create(Guid.NewGuid(), code, $"纸箱 {code}", MaterialKind.Packaging, status,
            540m, 360m, 465m, "piece", null, null, 1.2m, status == MaterialStatus.Active, null, Now, capabilityValidated: true);

    private static Material CreateFg(string code, MaterialStatus status) =>
        Material.Create(Guid.NewGuid(), code, $"成品 {code}", MaterialKind.FinishedGoods, status,
            null, null, null, "set", null, null, null, false, null, Now);

    private static ProductionCommand Cmd(string type, object payload, long? expectedVersion = null) =>
        ProductionCommand.Create(
            Guid.NewGuid(),
            type,
            JsonSerializer.Serialize(payload, WebJsonOptions),
            "hash",
            "tester",
            "corr",
            "test",
            expectedVersion,
            Now);

    private static RecipeVersion CreatePublishedRecipe(Material finished, Material packaging)
    {
        var placement = new BoxPlacement(Guid.NewGuid(), 1, 500m, 600m, BoxRotation.Deg0, "Right");
        var def = new RecipeDefinition(
            "RCP-BOX-540",
            "540x360x465 标准配方",
            finished.Id,
            packaging.Id,
            10.0m,
            [new LayerPattern("P1", [placement])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "P1", null, 2));
        var deps = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finished.Id, finished.Version, finished.Code, finished.Name, finished.Kind.ToString(), finished.Status.ToString()),
            new PackagingMaterialRevisionSnapshot(packaging.Id, packaging.Version, packaging.Code, packaging.Name, packaging.Kind.ToString(), packaging.Status.ToString(), 540m, 360m, 465m, true, "Right"),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "NormalizedHorizontalSides", 200m, 1000m, 200m, 1000m, 100m, 1000m));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Right"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400m, 1200m, 3000m, 2000m), 0m);
        var compilation = RecipeCompiler.Compile(def, deps, constraints, RecipeGeometry.RuleSetVersion);
        var rv = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, def, "tester", Now);
        rv.SaveDraft(def, RecipeLifecycle.ReviewReady, Now);
        rv.SaveDraft(def, RecipeLifecycle.Approved, Now);
        rv.Publish(compilation, "tester", "publish", Now);
        return rv;
    }

    private sealed class FixedRuntimeClock : IRuntimeVersionClock
    {
        private long _seq = 10;
        public string ServerEpoch => "TEST-EPOCH";
        public long SnapshotVersion => _seq;
        public long LastStreamSequence => _seq;
        public (long SnapshotVersion, long StreamSequence) Advance()
        {
            var next = Interlocked.Increment(ref _seq);
            return (next, next);
        }
        public RuntimeEventCursor Next()
        {
            var (s, q) = Advance();
            return new RuntimeEventCursor(ServerEpoch, s, q);
        }
    }

    private sealed class FixedWeightPolicyProvider : IWeightJudgmentPolicyProvider
    {
        public ValueTask<WeightPolicyV1?> GetPolicyAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<WeightPolicyV1?>(WeightPolicyV1.Create("WP-V1", 5m));
    }

    private sealed class FixedRoutingPolicyProvider : IRoutingPolicyProvider
    {
        public ValueTask<RoutingPolicyV1?> GetPolicyAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<RoutingPolicyV1?>(RoutingPolicyV1.Create("RP-V1", PalletRoute.Upper));
    }

    private sealed class MemoryMaterialRepo : IMaterialRepository
    {
        public Dictionary<Guid, Material> ById { get; } = [];
        public Func<Guid, int>? BomRefCounter { get; set; }

        public void Seed(params Material[] items)
        {
            foreach (var item in items) ById[item.Id] = item;
        }

        public ValueTask<Material?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            ValueTask.FromResult(ById.GetValueOrDefault(id));
        public ValueTask<Material?> FindByCodeAsync(string code, CancellationToken cancellationToken) =>
            ValueTask.FromResult(ById.Values.FirstOrDefault(m => string.Equals(m.Code, code.Trim(), StringComparison.OrdinalIgnoreCase)));
        public ValueTask<MaterialPage> ReadPageAsync(MaterialQuery query, CancellationToken cancellationToken) =>
            throw new NotImplementedException();
        public ValueTask SaveAsync(Material material, long? expectedVersion, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask SaveAndInvalidateRecipesAsync(Material material, long? expectedVersion, IReadOnlyList<RecipeRevalidationWrite> recipeInvalidations, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<int> CountRecipeReferencesAsync(Guid materialId, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<int> CountBomReferencesAsync(Guid materialId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(BomRefCounter?.Invoke(materialId) ?? 0);
        public ValueTask<int> CountPalletCycleReferencesAsync(Guid materialId, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask DeleteAsync(Guid id, long expectedVersion, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<MaterialRecipeUsagePage> ReadRecipeUsagesPageAsync(Guid materialId, int page, int pageSize, CancellationToken cancellationToken) =>
            throw new NotImplementedException();
    }

    private sealed class MemoryBomRepo : IMaterialBomRepository
    {
        private readonly MemoryMaterialRepo _materials;
        public Dictionary<Guid, MaterialBomHeader> Headers { get; } = [];
        public Dictionary<Guid, MaterialBomItem> Items { get; } = [];

        public MemoryBomRepo(MemoryMaterialRepo materials)
        {
            _materials = materials;
            _materials.BomRefCounter = id =>
                Headers.Values.Count(h => h.PackagingMaterialId == id) +
                Items.Values.Count(i => i.FinishedMaterialId == id);
        }

        public ValueTask<MaterialBomHeader?> FindHeaderAsync(Guid bomId, CancellationToken cancellationToken)
        {
            if (!Headers.TryGetValue(bomId, out var h)) return ValueTask.FromResult<MaterialBomHeader?>(null);
            var children = Items.Values.Where(i => i.BomId == bomId).ToArray();
            return ValueTask.FromResult<MaterialBomHeader?>(
                MaterialBomHeader.Rehydrate(
                    h.Id, h.BomCode, h.PackagingMaterialId, h.PackagingMaterialCode,
                    h.IsEnabled, h.Notes, h.CreatedBy, h.Version, h.CreatedAt, h.UpdatedAt, children));
        }

        public ValueTask<MaterialBomHeader?> FindHeaderByPackagingMaterialIdAsync(Guid packagingMaterialId, CancellationToken cancellationToken)
        {
            var h = Headers.Values.FirstOrDefault(x => x.PackagingMaterialId == packagingMaterialId);
            return h is null ? ValueTask.FromResult<MaterialBomHeader?>(null) : FindHeaderAsync(h.Id, cancellationToken);
        }

        public ValueTask<MaterialBomItem?> FindItemAsync(Guid itemId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Items.GetValueOrDefault(itemId));

        public ValueTask<ResolvedMaterialBom?> FindActiveByFinishedMaterialCodeAsync(string finishedMaterialCode, CancellationToken cancellationToken)
        {
            var item = Items.Values.FirstOrDefault(i => i.IsEnabled && string.Equals(i.FinishedMaterialCode, finishedMaterialCode.Trim(), StringComparison.OrdinalIgnoreCase));
            if (item is null || !Headers.TryGetValue(item.BomId, out var h) || !h.IsEnabled) return ValueTask.FromResult<ResolvedMaterialBom?>(null);
            var pkg = _materials.ById[h.PackagingMaterialId];
            var fg = _materials.ById[item.FinishedMaterialId];
            return ValueTask.FromResult<ResolvedMaterialBom?>(new ResolvedMaterialBom(
                h.Id, h.BomCode, pkg.Id, pkg.Code, pkg.Name, pkg.LengthMm, pkg.WidthMm, pkg.HeightMm, pkg.TareWeightKg,
                fg.Id, fg.Code, fg.Name, item.PackQuantity, item.NominalGrossWeightKg, item.NominalNetWeightKg));
        }

        public ValueTask<OrderableFinishedMaterialPage> ReadOrderableFinishedMaterialsAsync(string? keyword, CancellationToken cancellationToken)
        {
            // 内存测试替身：仅按「生效 BOM 头 + 生效明细」组合可开单成品；
            // 已发布配方的交叉校验由 SqlSugar 实现与集成测试覆盖。
            var normalized = string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim();
            var items = Items.Values
                .Where(item => item.IsEnabled)
                .Where(item => Headers.TryGetValue(item.BomId, out var header) && header.IsEnabled)
                .Where(item => normalized is null ||
                    item.FinishedMaterialCode.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                    (_materials.ById.TryGetValue(item.FinishedMaterialId, out var material) &&
                        material.Name.Contains(normalized, StringComparison.OrdinalIgnoreCase)))
                .Select(item => new OrderableFinishedMaterialView(
                    item.FinishedMaterialId,
                    item.FinishedMaterialCode,
                    _materials.ById.TryGetValue(item.FinishedMaterialId, out var fg) ? fg.Name : string.Empty,
                    _materials.ById.TryGetValue(item.FinishedMaterialId, out var fgSpec) ? fgSpec.Spec : null,
                    Headers[item.BomId].PackagingMaterialCode,
                    string.Empty))
                .OrderBy(view => view.Code, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return ValueTask.FromResult(new OrderableFinishedMaterialPage(items, items.Length));
        }

        public ValueTask<BomActiveConflict?> FindActiveConflictAsync(Guid finishedMaterialId, Guid? excludeBomId, CancellationToken cancellationToken)
        {
            var item = Items.Values.FirstOrDefault(i => i.IsEnabled && i.FinishedMaterialId == finishedMaterialId && (excludeBomId == null || i.BomId != excludeBomId));
            if (item is null) return ValueTask.FromResult<BomActiveConflict?>(null);
            var h = Headers[item.BomId];
            return ValueTask.FromResult<BomActiveConflict?>(new BomActiveConflict(item.Id, h.Id, h.BomCode, h.PackagingMaterialCode, item.Version));
        }

        public ValueTask<int> CountEnabledItemsAsync(Guid bomId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Items.Values.Count(i => i.BomId == bomId && i.IsEnabled));

        public ValueTask SaveHeaderAsync(MaterialBomHeader header, long? expectedVersion, string changeKind, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            Headers[header.Id] = header;
            return ValueTask.CompletedTask;
        }

        public ValueTask DeleteHeaderAsync(MaterialBomHeader header, long expectedVersion, bool physicalDelete, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            if (physicalDelete) Headers.Remove(header.Id);
            else Headers[header.Id] = header;
            return ValueTask.CompletedTask;
        }

        public ValueTask<BomBatchRemoveResult> BatchDeleteHeadersAsync(IReadOnlyList<(MaterialBomHeader Header, long ExpectedVersion)> toDisable, IReadOnlyList<(MaterialBomHeader Header, long ExpectedVersion)> toPhysicalDelete, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            foreach (var (h, _) in toDisable) Headers[h.Id] = h;
            foreach (var (h, _) in toPhysicalDelete) Headers.Remove(h.Id);
            return ValueTask.FromResult(new BomBatchRemoveResult(toDisable.Count, toPhysicalDelete.Count));
        }

        public ValueTask SaveItemAsync(MaterialBomItem item, long? expectedVersion, MaterialBomHeader parentHeader, MaterialBomItem? conflictToDisable, long? conflictExpectedVersion, string changeKind, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            if (conflictToDisable is not null) Items[conflictToDisable.Id] = conflictToDisable;
            Items[item.Id] = item;
            return ValueTask.CompletedTask;
        }

        public ValueTask RemoveItemAsync(MaterialBomItem item, long expectedVersion, MaterialBomHeader parentHeader, bool physicalDelete, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            if (physicalDelete) Items.Remove(item.Id);
            else Items[item.Id] = item;
            return ValueTask.CompletedTask;
        }

        public ValueTask<BomBatchRemoveResult> BatchRemoveItemsAsync(MaterialBomHeader parentHeader, IReadOnlyList<(MaterialBomItem Item, long ExpectedVersion)> toDisable, IReadOnlyList<(MaterialBomItem Item, long ExpectedVersion)> toPhysicalDelete, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            foreach (var (i, _) in toDisable) Items[i.Id] = i;
            foreach (var (i, _) in toPhysicalDelete) Items.Remove(i.Id);
            return ValueTask.FromResult(new BomBatchRemoveResult(toDisable.Count, toPhysicalDelete.Count));
        }

        public ValueTask<BomBatchImportReport> BatchImportAsync(IReadOnlyList<MaterialBomHeader> newHeaders, IReadOnlyList<(MaterialBomItem Item, long? ExpectedVersion, bool IsNew)> itemWrites, IReadOnlyList<(MaterialBomItem ConflictItem, long ExpectedVersion)> conflictsToDisable, int skippedCount, int reassignedCount, int autoDisabledInactiveCount, IReadOnlyList<string> messages, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            foreach (var h in newHeaders) Headers[h.Id] = h;
            foreach (var (c, _) in conflictsToDisable) Items[c.Id] = c;
            foreach (var (i, _, _) in itemWrites) Items[i.Id] = i;
            return ValueTask.FromResult(new BomBatchImportReport(newHeaders.Count, itemWrites.Count(w => w.IsNew), itemWrites.Count(w => !w.IsNew), skippedCount, reassignedCount, autoDisabledInactiveCount, messages));
        }

        public ValueTask<BomHeaderPage> ReadHeaderPageAsync(BomHeaderQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<UnboundFinishedMaterialPage> ReadUnboundFinishedMaterialsAsync(int page, int pageSize, string? keyword, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<BomDetailView?> GetHeaderDetailAsync(Guid bomId, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class MemoryRecipeRepo : IRecipeRepository
    {
        private readonly Dictionary<Guid, RecipeVersion> _recipes = [];
        public void Seed(RecipeVersion r) => _recipes[r.Id] = r;
        public ValueTask<RecipeVersion?> FindAsync(Guid recipeVersionId, CancellationToken cancellationToken) => ValueTask.FromResult(_recipes.GetValueOrDefault(recipeVersionId));
        public ValueTask<IReadOnlyList<RecipeVersion>> ReadPublishedByDependencyAsync(Guid? materialId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<RecipeVersion>>(_recipes.Values.Where(r => r.Lifecycle == RecipeLifecycle.Published && (materialId == null || r.Definition.FinishedMaterialId == materialId || r.Definition.PackagingMaterialId == materialId)).ToArray());
        public ValueTask<IReadOnlyList<RecipeVersion>> ReadPublishedByPackagingMaterialAsync(Guid packagingMaterialId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<RecipeVersion>>(_recipes.Values.Where(r => r.Lifecycle == RecipeLifecycle.Published && r.Definition.PackagingMaterialId == packagingMaterialId).ToArray());
        public ValueTask<RecipeVersionPage> ReadPageAsync(RecipeVersionQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask SaveDraftAsync(RecipeVersion recipe, long? expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask CreateRevisionAsync(Guid sourceRecipeVersionId, long sourceExpectedVersion, RecipeVersion revision, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask PublishAsync(RecipeVersion recipe, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class MemoryInspectionRepo : IInspectionRepository
    {
        private readonly Dictionary<string, BarcodeLabel> _labels = new(StringComparer.OrdinalIgnoreCase);
        private long _resultSeq;

        public ValueTask<BarcodeLabel?> FindBarcodeLabelAsync(string barcode, CancellationToken cancellationToken) =>
            ValueTask.FromResult(_labels.GetValueOrDefault(barcode));
        public ValueTask<BarcodeLabel?> FindFirstBarcodeLabelInStageAsync(LinePassStage stage, CancellationToken cancellationToken) =>
            ValueTask.FromResult(_labels.Values.FirstOrDefault(l => l.LineStage == stage));
        public ValueTask<BarcodeLabelBatchUpsertResult> BatchUpsertBarcodeLabelsAsync(IReadOnlyList<BarcodeLabel> toInsert, IReadOnlyList<(BarcodeLabel Label, long ExpectedVersion)> toUpdate, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            foreach (var l in toInsert) _labels[l.Id] = l;
            foreach (var (l, _) in toUpdate) _labels[l.Id] = l;
            return ValueTask.FromResult(new BarcodeLabelBatchUpsertResult(toInsert.Count, toUpdate.Count, 0, []));
        }
        public ValueTask<long> CommitBarcodeLabelIdentityAsync(BarcodeLabel label, long? expectedExistingVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            _labels[label.Id] = label;
            return ValueTask.FromResult(++_resultSeq);
        }
        public ValueTask<bool> TryCommitScaleRequestAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            _labels[label.Id] = label;
            return ValueTask.FromResult(true);
        }
        public ValueTask<long> CommitWeightResultAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken)
        {
            _labels[label.Id] = label;
            return ValueTask.FromResult(++_resultSeq);
        }
        public ValueTask<InspectionRejectionCommit> TryCommitQrRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(new InspectionRejectionCommit(true, ++_resultSeq));
        public ValueTask<InspectionRejectionCommit> TryCommitScaleRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(new InspectionRejectionCommit(true, ++_resultSeq));
        public ValueTask<BarcodeLabelPage> ReadBarcodeLabelsAsync(BarcodeLabelQuery query, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<BarcodeLabel>> ReadInFlightBarcodeLabelsAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<BarcodeLabel>>([]);
        public ValueTask<bool> TryCommitCompletionEvidenceAsync(BarcodeLabel? label, long? expectedVersion, InspectionEvent? inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<bool> TryCommitRoutingRequestAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<long> CommitRouteDecisionAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken, PalletCycleStart? cycleStart = null) => ValueTask.FromResult(++_resultSeq);
        public ValueTask<InspectionRejectionCommit> TryCommitRoutingRejectionAsync(InspectionEvent inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(new InspectionRejectionCommit(true, ++_resultSeq));
        public ValueTask<bool> TryCommitRoutingCompletionAsync(BarcodeLabel? label, long? expectedVersion, InspectionEvent? inspectionEvent, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<bool> HasUnfinishedTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => ValueTask.FromResult(false);
        public ValueTask<long> TryCommitPickRequestAsync(PickTask task, BarcodeLabel label, long expectedFlowVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(++_resultSeq);
        public ValueTask<PickTask?> FindPickTaskAsync(Guid taskId, CancellationToken cancellationToken) => ValueTask.FromResult<PickTask?>(null);
        public ValueTask<PickTask?> FindActivePickTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => ValueTask.FromResult<PickTask?>(null);
        public ValueTask UpdatePickTaskAsync(PickTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<long> TryCommitPlaceTaskAsync(PlaceTask task, BarcodeLabel label, long expectedFlowVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken, PalletCycleStart? cycleStart = null) => ValueTask.FromResult(++_resultSeq);
        public ValueTask<PlaceTask?> FindPlaceTaskAsync(Guid taskId, CancellationToken cancellationToken) => ValueTask.FromResult<PlaceTask?>(null);
        public ValueTask<PlaceTask?> FindActivePlaceTaskForRobotAsync(string robotId, CancellationToken cancellationToken) => ValueTask.FromResult<PlaceTask?>(null);
        public ValueTask UpdatePlaceTaskAsync(PlaceTask task, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<bool> TryCommitPlaceDoneAsync(PlaceTask task, long expectedTaskVersion, PalletStation station, long expectedStationVersion, BarcodeLabel label, long expectedFlowVersion, RuntimeEventCursor cursor, RuntimeEventCursor stationCursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<bool> TryCommitPickFailureAsync(PickTask task, long expectedTaskVersion, BarcodeLabel label, long expectedFlowVersion, string reason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<bool> TryCommitPlaceFailureAsync(PlaceTask task, long expectedTaskVersion, BarcodeLabel label, long expectedFlowVersion, string reason, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<BarcodeLabel> UpdateBarcodeLabelSimpleAsync(BarcodeLabel label, long expectedVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(label);
        public ValueTask<bool> MarkRobotTaskUnknownAsync(Guid taskId, bool isPickTask, string detail, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<bool> DeleteBarcodeLabelPermanentlyAsync(string barcode, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(false);
        public ValueTask<BarcodeLabelBatchRemoveResult> BatchRemoveBarcodeLabelsAsync(IReadOnlyList<(BarcodeLabel Label, long ExpectedVersion)> toSoftVoid, IReadOnlyList<string> toPhysicalDelete, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.FromResult(new BarcodeLabelBatchRemoveResult(0, 0));
        public ValueTask<IReadOnlyList<PickTask>> ReadPickTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<PickTask>>([]);
        public ValueTask<IReadOnlyList<PlaceTask>> ReadPlaceTasksByBarcodeAsync(string barcode, CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<PlaceTask>>([]);
    }

    private sealed class MemoryProductionRepo : IProductionRepository
    {
        public ValueTask<PalletCyclePage> ReadCompletedPalletCyclesAsync(int page, int pageSize, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask RegisterPalletStationAsync(PalletStation station, RuntimeEventCursor cursor, CancellationToken cancellationToken) => throw new NotImplementedException();
        public ValueTask<IReadOnlyList<PalletStation>> ReadPalletStationsAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<PalletStation>>([]);
        public ValueTask<PalletStation?> FindPalletStationAsync(string palletStationId, CancellationToken cancellationToken) => ValueTask.FromResult<PalletStation?>(null);
        public ValueTask<PalletCycle?> FindPalletCycleAsync(Guid palletCycleId, CancellationToken cancellationToken) => ValueTask.FromResult<PalletCycle?>(null);
        public ValueTask StartPalletCycleAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask UpdatePalletStationAsync(PalletStation station, long expectedStateVersion, RuntimeEventCursor cursor, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    private sealed class RecordingMesEnrichmentQueue : IMesEnrichmentQueue
    {
        public List<MesEnrichmentItem> Enqueued { get; } = [];

        public bool TryEnqueue(MesEnrichmentItem item)
        {
            Enqueued.Add(item);
            return true;
        }

        public ValueTask<MesEnrichmentItem> DequeueAsync(CancellationToken cancellationToken) => throw new NotImplementedException();
    }

    private sealed class DisabledMesClient : IMesIntegrationClient
    {
        public ValueTask<MesBarcodeResolution?> ResolveBarcodeAsync(
            string barcode,
            decimal? grossWeightKg = null,
            decimal? netWeightKg = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<MesBarcodeResolution?>(null);

        public ValueTask<bool> PingAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }
}
