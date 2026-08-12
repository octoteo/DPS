using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;

namespace Domec.DPS.Domain.Tests;

public sealed class MaterialTests
{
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

    private static Material Create(MaterialKind kind, decimal? length, decimal? width, decimal? height) =>
        Material.Create(Guid.NewGuid(), "FG-01", "Finished", kind, MaterialStatus.Active,
            length, width, height, "piece", null, null, null, false, null, DateTimeOffset.UtcNow);
}
