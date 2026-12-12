using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Pallets;

namespace Domec.DPS.Domain.Tests;

public sealed class PalletTests
{
    [Fact]
    public void InactivePalletAllowsNullDimensionsAndMaxLoadButRejectsOutOfRangeValues()
    {
        var now = DateTimeOffset.UtcNow;

        var inactiveEmpty = Pallet.Create(
            Guid.NewGuid(),
            " a01 ",
            "A区01号托盘",
            " A ",
            PalletStatus.Inactive,
            null,
            null,
            null,
            null,
            null,
            null,
            now);

        Assert.Equal("A01", inactiveEmpty.Code);
        Assert.Equal("A", inactiveEmpty.Area);
        Assert.Null(inactiveEmpty.LengthMm);
        Assert.Null(inactiveEmpty.WidthMm);
        Assert.Null(inactiveEmpty.HeightMm);
        Assert.Null(inactiveEmpty.MaxLoadKg);
        Assert.Null(inactiveEmpty.MaxStackHeightMm);
        Assert.Equal(PalletStatus.Inactive, inactiveEmpty.Status);

        var invalidWidth = Assert.Throws<DomainRuleException>(() =>
            Pallet.Create(
                Guid.NewGuid(),
                "A03",
                "A区03号托盘",
                "A",
                PalletStatus.Inactive,
                1200m,
                -10m,
                150m,
                null,
                null,
                null,
                now));
        Assert.Equal("InvalidPalletWidthMm", invalidWidth.Code);

        var zeroLoad = Assert.Throws<DomainRuleException>(() =>
            Pallet.Create(
                Guid.NewGuid(),
                "A04",
                "A区04号托盘",
                "A",
                PalletStatus.Inactive,
                null,
                null,
                null,
                0m,
                null,
                null,
                now));
        Assert.Equal("InvalidPalletMaxLoadKg", zeroLoad.Code);

        var invalidStackHeight = Assert.Throws<DomainRuleException>(() =>
            Pallet.Create(
                Guid.NewGuid(),
                "A05",
                "A区05号托盘",
                "A",
                PalletStatus.Inactive,
                1400m,
                1200m,
                150m,
                3000m,
                100m,
                null,
                now));
        Assert.Equal("InvalidPalletMaxStackHeightMm", invalidStackHeight.Code);
    }

    [Fact]
    public void ActivePalletRequiresPositiveDimensionsAndMaxLoad()
    {
        var now = DateTimeOffset.UtcNow;

        var missingDims = Assert.Throws<DomainRuleException>(() =>
            Pallet.Create(
                Guid.NewGuid(),
                "B01",
                "B区01号托盘",
                "B",
                PalletStatus.Active,
                null,
                null,
                null,
                1000m,
                2000m,
                null,
                now));
        Assert.Equal("PalletSpecificationIncomplete", missingDims.Code);

        var missingLoad = Assert.Throws<DomainRuleException>(() =>
            Pallet.Create(
                Guid.NewGuid(),
                "B02",
                "B区02号托盘",
                "B",
                PalletStatus.Active,
                1200m,
                1000m,
                150m,
                null,
                2000m,
                null,
                now));
        Assert.Equal("PalletSpecificationIncomplete", missingLoad.Code);

        // 启用态缺少码垎限高同样必须被拒绝
        var missingStackHeight = Assert.Throws<DomainRuleException>(() =>
            Pallet.Create(
                Guid.NewGuid(),
                "B04",
                "B区04号托盘",
                "B",
                PalletStatus.Active,
                1400m,
                1200m,
                150m,
                3000m,
                null,
                null,
                now));
        Assert.Equal("PalletSpecificationIncomplete", missingStackHeight.Code);

        var activePallet = Pallet.Create(
            Guid.NewGuid(),
            "B03",
            "B区03号托盘",
            "B",
            PalletStatus.Active,
            1200m,
            1000m,
            150m,
            1500m,
            2000m,
            "标准木托盘",
            now);

        Assert.Equal(1200m, activePallet.LengthMm);
        Assert.Equal(1000m, activePallet.WidthMm);
        Assert.Equal(150m, activePallet.HeightMm);
        Assert.Equal(1500m, activePallet.MaxLoadKg);
        Assert.Equal(2000m, activePallet.MaxStackHeightMm);
        Assert.Equal(PalletStatus.Active, activePallet.Status);
    }

    [Fact]
    public void PalletCodeIsImmutableAndUpdateAdvancesVersion()
    {
        var now = DateTimeOffset.UtcNow;
        var pallet = Pallet.Create(
            Guid.NewGuid(),
            "A01",
            "A区01号托盘",
            "A",
            PalletStatus.Inactive,
            null,
            null,
            null,
            null,
            null,
            null,
            now);

        var codeMismatch = Assert.Throws<DomainRuleException>(() =>
            pallet.Update(
                "A02",
                "A区01号托盘",
                "A",
                PalletStatus.Active,
                1200m,
                1000m,
                150m,
                1000m,
                2000m,
                null,
                now.AddMinutes(1)));
        Assert.Equal("PalletCodeImmutable", codeMismatch.Code);

        pallet.Update(
            "a01",
            "A区01号标准托盘",
            "A",
            PalletStatus.Active,
            1200m,
            1000m,
            150m,
            1000m,
            2000m,
            "已补齐尺寸",
            now.AddMinutes(2));

        Assert.Equal("A01", pallet.Code);
        Assert.Equal("A区01号标准托盘", pallet.Name);
        Assert.Equal(PalletStatus.Active, pallet.Status);
        Assert.Equal(2, pallet.Version);
    }
}
