using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Domain.Tests;

public sealed class MaterialTests
{
    [Fact]
    public void PackagingDraftAllowsMissingOrPartialDimensions()
    {
        var now = DateTimeOffset.UtcNow;
        // 1. 全空尺寸的草稿包装物料
        var emptyDimensionsDraft = Material.Create(
            Guid.NewGuid(), "PKG-DRAFT-1", "Draft Box 1", MaterialKind.Packaging, MaterialStatus.NeedsMapping,
            null, null, null, "box", null, null, null, false, null, now);
        Assert.Null(emptyDimensionsDraft.LengthMm);
        Assert.Null(emptyDimensionsDraft.WidthMm);
        Assert.Null(emptyDimensionsDraft.HeightMm);
        Assert.Equal(MaterialStatus.NeedsMapping, emptyDimensionsDraft.Status);

        // 2. 仅填写长度的草稿包装物料
        var partialDimensionDraft = Material.Create(
            Guid.NewGuid(), "PKG-DRAFT-2", "Draft Box 2", MaterialKind.Packaging, MaterialStatus.NeedsMapping,
            250.5m, null, null, "box", null, null, null, false, null, now);
        Assert.Equal(250.5m, partialDimensionDraft.LengthMm);
        Assert.Null(partialDimensionDraft.WidthMm);
        Assert.Null(partialDimensionDraft.HeightMm);

        // 3. 草稿物料更新部分尺寸
        partialDimensionDraft.Update(
            "PKG-DRAFT-2", "Draft Box 2 Updated", MaterialKind.Packaging, MaterialStatus.NeedsMapping,
            null, 120m, null, "box", null, null, null, false, "updated note", now);
        Assert.Null(partialDimensionDraft.LengthMm);
        Assert.Equal(120m, partialDimensionDraft.WidthMm);
        Assert.Equal(2, partialDimensionDraft.Version);

        // 4. 草稿若填写非法非正数尺寸，依然拦截
        var negativeLen = Assert.Throws<DomainRuleException>(() =>
            Material.Create(Guid.NewGuid(), "PKG-DRAFT-3", "Draft Box 3", MaterialKind.Packaging, MaterialStatus.NeedsMapping,
                -10m, null, null, "box", null, null, null, false, null, now));
        Assert.Equal("InvalidLengthMm", negativeLen.Code);

        var zeroWidth = Assert.Throws<DomainRuleException>(() =>
            Material.Create(Guid.NewGuid(), "PKG-DRAFT-4", "Draft Box 4", MaterialKind.Packaging, MaterialStatus.NeedsMapping,
                null, 0m, null, "box", null, null, null, false, null, now));
        Assert.Equal("InvalidWidthMm", zeroWidth.Code);
    }

    [Fact]
    public void PackagingActiveOrInactiveRequiresFullPositiveDimensions()
    {
        var now = DateTimeOffset.UtcNow;
        // Active 缺失长度
        var exActive = Assert.Throws<DomainRuleException>(() =>
            Material.Create(Guid.NewGuid(), "PKG-ACT-1", "Box", MaterialKind.Packaging, MaterialStatus.Active,
                null, 20, 30, "box", null, null, null, false, null, now));
        Assert.Equal("InvalidLengthMm", exActive.Code);

        // Inactive 缺失高度
        var exInactive = Assert.Throws<DomainRuleException>(() =>
            Material.Create(Guid.NewGuid(), "PKG-INACT-1", "Box", MaterialKind.Packaging, MaterialStatus.Inactive,
                10, 20, null, "box", null, null, null, false, null, now));
        Assert.Equal("InvalidHeightMm", exInactive.Code);
    }

    [Fact]
    public void PackagingRequiresPositiveDimensionsAndCapabilityRemainsFailClosed()
    {
        var invalid = Assert.Throws<DomainRuleException>(() => Create(MaterialKind.Packaging, null, 20, 30));
        Assert.Equal("InvalidLengthMm", invalid.Code);

        var capability = Assert.Throws<DomainRuleException>(() =>
            Material.Create(Guid.NewGuid(), "PKG-01", "Carton", MaterialKind.Packaging, MaterialStatus.Active,
                10, 20, 30, "box", null, null, null, true, null, DateTimeOffset.UtcNow));
        Assert.Equal("PackagingCapabilityNotConfigured", capability.Code);
    }

    [Fact]
    public void FinishedGoodsRejectsPackagingFactsAndUpdateAdvancesVersion()
    {
        var invalid = Assert.Throws<DomainRuleException>(() => Create(MaterialKind.FinishedGoods, 10, 20, 30));
        Assert.Equal("FinishedGoodsPackagingFieldsNotAllowed", invalid.Code);

        var material = Create(MaterialKind.FinishedGoods, null, null, null);
        material.Update(" fg-01 ", "Finished v2", MaterialKind.FinishedGoods, MaterialStatus.Inactive,
            null, null, null, "piece", "BAR-1", null, null, false, "note", DateTimeOffset.UtcNow);
        Assert.Equal("FG-01", material.Code);
        Assert.Equal(2, material.Version);
        Assert.Equal(MaterialStatus.Inactive, material.Status);
    }

    [Fact]
    public void MaterialStatusCannotTransitionBackToNeedsMappingAndCodeIsImmutableWhenActiveOrInactive()
    {
        var now = DateTimeOffset.UtcNow;
        var mat = Material.Create(Guid.NewGuid(), "CODE-1", "Active Mat", MaterialKind.FinishedGoods, MaterialStatus.Active,
            null, null, null, "piece", null, null, null, false, null, now);

        // 尝试逆向退回 NeedsMapping
        var transEx = Assert.Throws<DomainRuleException>(() =>
            mat.Update("CODE-1", "Active Mat", MaterialKind.FinishedGoods, MaterialStatus.NeedsMapping,
                null, null, null, "piece", null, null, null, false, null, now));
        Assert.Equal("InvalidMaterialStatusTransition", transEx.Code);

        // 尝试修改编码
        var codeEx = Assert.Throws<DomainRuleException>(() =>
            mat.Update("NEW-CODE", "Active Mat", MaterialKind.FinishedGoods, MaterialStatus.Active,
                null, null, null, "piece", null, null, null, false, null, now));
        Assert.Equal("MaterialCodeImmutable", codeEx.Code);
    }

    private static Material Create(MaterialKind kind, decimal? length, decimal? width, decimal? height) =>
        Material.Create(Guid.NewGuid(), "FG-01", "Finished", kind, MaterialStatus.Active,
            length, width, height, "piece", null, null, null, false, null, DateTimeOffset.UtcNow);
}
