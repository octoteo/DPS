using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Domain.Tests;

public sealed class MaterialBomDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateHeader_ValidPackagingMaterial_NormalizesCodeAndDefaults()
    {
        var pkg = CreatePackaging("pkg-540", MaterialStatus.Active);
        var header = MaterialBomHeader.Create(Guid.NewGuid(), null, pkg, 24, 15.2m, 14.0m, true, "  标准纸箱BOM  ", "admin", Now);

        Assert.Equal("BOM-PKG-540", header.BomCode);
        Assert.Equal(pkg.Id, header.PackagingMaterialId);
        Assert.Equal("PKG-540", header.PackagingMaterialCode);
        Assert.Equal(24, header.PackQuantity);
        Assert.Equal(15.2m, header.NominalGrossWeightKg);
        Assert.Equal(14.0m, header.NominalNetWeightKg);
        Assert.True(header.IsEnabled);
        Assert.Equal("标准纸箱BOM", header.Notes);
        Assert.Equal(1, header.Version);
    }

    [Fact]
    public void CreateHeader_ValidatesPackParametersAndSupportsMultipleSchemesPerPackaging()
    {
        var pkg = CreatePackaging("PKG-540", MaterialStatus.Active);

        var exQty = Assert.Throws<DomainRuleException>(() =>
            MaterialBomHeader.Create(Guid.NewGuid(), "BOM-A", pkg, 0, 12.0m, 11.0m, true, null, "admin", Now));
        Assert.Equal("InvalidPackQuantity", exQty.Code);

        var exWeight = Assert.Throws<DomainRuleException>(() =>
            MaterialBomHeader.Create(Guid.NewGuid(), "BOM-A", pkg, 10, 10.0m, 12.0m, true, null, "admin", Now));
        Assert.Equal("GrossWeightLessThanNetWeight", exWeight.Code);

        var schemeA = MaterialBomHeader.Create(Guid.NewGuid(), "BOM-PKG-540-20", pkg, 20, 14.2m, 13.0m, true, "20支装", "admin", Now);
        var schemeB = MaterialBomHeader.Create(Guid.NewGuid(), "BOM-PKG-540-30", pkg, 30, 18.8m, 17.6m, true, "30支装", "admin", Now);
        Assert.NotEqual(schemeA.Id, schemeB.Id);
        Assert.Equal(schemeA.PackagingMaterialId, schemeB.PackagingMaterialId);
        Assert.Equal(20, schemeA.PackQuantity);
        Assert.Equal(30, schemeB.PackQuantity);
    }

    [Fact]
    public void CreateHeader_WithFinishedGoods_ThrowsDomainRuleException()
    {
        var fg = CreateFinished("FG-001", MaterialStatus.Active);
        var ex = Assert.Throws<DomainRuleException>(() =>
            MaterialBomHeader.Create(Guid.NewGuid(), null, fg, 10, 12.0m, 11.0m, true, null, "admin", Now));

        Assert.Equal("PackagingMaterialRequiredForBomHeader", ex.Code);
    }

    [Fact]
    public void CreateHeader_InactivePackaging_CannotBeEnabled_ButAllowsDisabled()
    {
        var inactivePkg = CreatePackaging("PKG-OLD", MaterialStatus.Inactive);

        var ex = Assert.Throws<DomainRuleException>(() =>
            MaterialBomHeader.Create(Guid.NewGuid(), null, inactivePkg, 10, null, null, isEnabled: true, null, "admin", Now));
        Assert.Equal("InactiveMaterialCannotEnableBom", ex.Code);

        var disabledHeader = MaterialBomHeader.Create(Guid.NewGuid(), null, inactivePkg, 10, null, null, isEnabled: false, "历史停用", "admin", Now);
        Assert.False(disabledHeader.IsEnabled);
    }

    [Fact]
    public void AddItem_ValidatesFinishedGoodsKindAndInactiveConstraint()
    {
        var pkg = CreatePackaging("PKG-001", MaterialStatus.Active);
        var header = MaterialBomHeader.Create(Guid.NewGuid(), "BOM-STD-600", pkg, 600, 18.5m, 17.3m, true, null, "admin", Now);

        var anotherPkg = CreatePackaging("PKG-002", MaterialStatus.Active);
        var exKind = Assert.Throws<DomainRuleException>(() =>
            header.AddItem(Guid.NewGuid(), anotherPkg, pkg.Status, true, null, Now));
        Assert.Equal("FinishedGoodsRequiredForBomItem", exKind.Code);

        var inactiveFg = CreateFinished("FG-OLD", MaterialStatus.Inactive);
        var exInactive = Assert.Throws<DomainRuleException>(() =>
            header.AddItem(Guid.NewGuid(), inactiveFg, pkg.Status, isEnabled: true, null, Now));
        Assert.Equal("InactiveMaterialCannotEnableBom", exInactive.Code);

        var disabledItem = header.AddItem(Guid.NewGuid(), inactiveFg, pkg.Status, isEnabled: false, "历史保留", Now);
        Assert.False(disabledItem.IsEnabled);

        var fg1 = CreateFinished("FG-100", MaterialStatus.Active);
        var fg2 = CreateFinished("FG-101", MaterialStatus.Active);
        var activeItem1 = header.AddItem(Guid.NewGuid(), fg1, pkg.Status, true, "白色", Now);
        var activeItem2 = header.AddItem(Guid.NewGuid(), fg2, pkg.Status, true, "灰色", Now);
        Assert.Equal("FG-100", activeItem1.FinishedMaterialCode);
        Assert.Equal("FG-101", activeItem2.FinishedMaterialCode);
        Assert.Equal(3, header.Items.Count);
    }

    private static Material CreatePackaging(string code, MaterialStatus status) =>
        Material.Create(Guid.NewGuid(), code, $"纸箱 {code}", MaterialKind.Packaging, status,
            540m, 360m, 465m, "piece", null, null, 1.2m, status == MaterialStatus.Active, null, Now, capabilityValidated: true);

    private static Material CreateFinished(string code, MaterialStatus status) =>
        Material.Create(Guid.NewGuid(), code, $"成品 {code}", MaterialKind.FinishedGoods, status,
            null, null, null, "set", null, null, null, false, null, Now);
}
