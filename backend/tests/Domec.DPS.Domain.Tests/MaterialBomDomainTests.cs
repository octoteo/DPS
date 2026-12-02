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
        var header = MaterialBomHeader.Create(Guid.NewGuid(), null, pkg, true, "  标准纸箱BOM  ", "admin", Now);

        Assert.Equal("BOM-PKG-540", header.BomCode);
        Assert.Equal(pkg.Id, header.PackagingMaterialId);
        Assert.Equal("PKG-540", header.PackagingMaterialCode);
        Assert.True(header.IsEnabled);
        Assert.Equal("标准纸箱BOM", header.Notes);
        Assert.Equal(1, header.Version);
    }

    [Fact]
    public void CreateHeader_WithFinishedGoods_ThrowsDomainRuleException()
    {
        var fg = CreateFinished("FG-001", MaterialStatus.Active);
        var ex = Assert.Throws<DomainRuleException>(() =>
            MaterialBomHeader.Create(Guid.NewGuid(), null, fg, true, null, "admin", Now));

        Assert.Equal("PackagingMaterialRequiredForBomHeader", ex.Code);
    }

    [Fact]
    public void CreateHeader_InactivePackaging_CannotBeEnabled_ButAllowsDisabled()
    {
        var inactivePkg = CreatePackaging("PKG-OLD", MaterialStatus.Inactive);

        var ex = Assert.Throws<DomainRuleException>(() =>
            MaterialBomHeader.Create(Guid.NewGuid(), null, inactivePkg, isEnabled: true, null, "admin", Now));
        Assert.Equal("InactiveMaterialCannotEnableBom", ex.Code);

        var disabledHeader = MaterialBomHeader.Create(Guid.NewGuid(), null, inactivePkg, isEnabled: false, "历史停用", "admin", Now);
        Assert.False(disabledHeader.IsEnabled);
    }

    [Fact]
    public void AddItem_ValidatesFinishedGoodsKindWeightsAndInactiveConstraint()
    {
        var pkg = CreatePackaging("PKG-001", MaterialStatus.Active);
        var header = MaterialBomHeader.Create(Guid.NewGuid(), null, pkg, true, null, "admin", Now);

        var anotherPkg = CreatePackaging("PKG-002", MaterialStatus.Active);
        var exKind = Assert.Throws<DomainRuleException>(() =>
            header.AddItem(Guid.NewGuid(), anotherPkg, pkg.Status, 10, 12.5m, 11.2m, true, null, Now));
        Assert.Equal("FinishedGoodsRequiredForBomItem", exKind.Code);

        var fg = CreateFinished("FG-100", MaterialStatus.Active);
        var exWeight = Assert.Throws<DomainRuleException>(() =>
            header.AddItem(Guid.NewGuid(), fg, pkg.Status, 10, 10.0m, 12.0m, true, null, Now));
        Assert.Equal("GrossWeightLessThanNetWeight", exWeight.Code);

        var inactiveFg = CreateFinished("FG-OLD", MaterialStatus.Inactive);
        var exInactive = Assert.Throws<DomainRuleException>(() =>
            header.AddItem(Guid.NewGuid(), inactiveFg, pkg.Status, 10, 12.0m, 11.0m, isEnabled: true, null, Now));
        Assert.Equal("InactiveMaterialCannotEnableBom", exInactive.Code);

        var disabledItem = header.AddItem(Guid.NewGuid(), inactiveFg, pkg.Status, 10, 12.0m, 11.0m, isEnabled: false, "历史保留", Now);
        Assert.False(disabledItem.IsEnabled);

        var activeItem = header.AddItem(Guid.NewGuid(), fg, pkg.Status, 600, 18.5m, 17.3m, true, null, Now);
        Assert.Equal(600, activeItem.PackQuantity);
        Assert.Equal(18.5m, activeItem.NominalGrossWeightKg);
        Assert.Equal(17.3m, activeItem.NominalNetWeightKg);
    }

    private static Material CreatePackaging(string code, MaterialStatus status) =>
        Material.Create(Guid.NewGuid(), code, $"纸箱 {code}", MaterialKind.Packaging, status,
            540m, 360m, 465m, "piece", null, null, 1.2m, status == MaterialStatus.Active, null, Now, capabilityValidated: true);

    private static Material CreateFinished(string code, MaterialStatus status) =>
        Material.Create(Guid.NewGuid(), code, $"成品 {code}", MaterialKind.FinishedGoods, status,
            null, null, null, "set", null, null, null, false, null, Now);
}
