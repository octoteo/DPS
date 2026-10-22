using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Domain.Tests;

public sealed class PalletStationCalibrationChallengeTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 1. 非法工位编号 Fail-Closed 全边界测试 (Invalid Station IDs Fail-Closed)
    // =========================================================================

    [Theory]
    [InlineData("A100")] // 下边界越界
    [InlineData("A111")] // 上边界越界
    [InlineData("B100")]
    [InlineData("B111")]
    [InlineData("C101")] // 非法工区
    [InlineData("D101")]
    [InlineData("101")]  // 缺失工区前缀
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("A01")]
    [InlineData("A1")]
    [InlineData("A1010")]
    [InlineData("A101_EXTRA")]
    [InlineData("A101; DROP TABLE pallet_station_calibrations;--")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("\0A101")]
    [InlineData("null")]
    public void CreateStation_RejectsAllInvalidStationPatterns(string invalidStationId)
    {
        var origin = new StationOrigin(100m, 100m, 100m, 0m);
        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletStationCalibration.CreateStation(invalidStationId, origin, "engineer:alice", Now));
        Assert.Equal("UnknownStationId", ex.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("\r\n")]
    public void CreateStation_RejectsEmptyOrWhitespaceStationIds(string emptyStationId)
    {
        var origin = new StationOrigin(100m, 100m, 100m, 0m);
        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletStationCalibration.CreateStation(emptyStationId, origin, "engineer:alice", Now));
        Assert.Equal("InvalidStationId", ex.Code);
    }

    [Theory]
    [InlineData(" a101 ", "A101", PalletRoute.Upper)]
    [InlineData("A110\t", "A110", PalletRoute.Upper)]
    [InlineData("b101", "B101", PalletRoute.Lower)]
    [InlineData(" B110 ", "B110", PalletRoute.Lower)]
    public void CreateStation_NormalizesValidStationIdsWithCaseAndWhitespace(string raw, string expectedId, PalletRoute expectedArea)
    {
        var origin = new StationOrigin(100m, 100m, 100m, 0m);
        var calib = PalletStationCalibration.CreateStation(raw, origin, "engineer:alice", Now);
        Assert.Equal(expectedId, calib.StationId);
        Assert.Equal(expectedId, calib.TargetId);
        Assert.Equal(expectedArea, calib.Area);
    }

    // =========================================================================
    // 2. 坐标极值与边界测试 (Coordinate Boundary: Negative, Large, Precision)
    // =========================================================================

    [Theory]
    [InlineData(-0.000001)]
    [InlineData(-0.1)]
    [InlineData(-1)]
    [InlineData(-1000)]
    public void CreateStation_StrictlyRejectsNegativeZCoordinates(decimal negativeZ)
    {
        var origin = new StationOrigin(0m, 0m, negativeZ, 0m);
        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletStationCalibration.CreateStation("A101", origin, "engineer:alice", Now));
        Assert.Equal("InvalidCalibrationCoordinate", ex.Code);
    }

    [Theory]
    [InlineData(-0.000001)]
    [InlineData(-1)]
    public void CreatePickBaseline_StrictlyRejectsNegativeZCoordinates(decimal negativeZ)
    {
        var baseline = new PickBaseline(0m, 0m, negativeZ, 0m);
        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletStationCalibration.CreatePickBaseline(PalletRoute.Upper, baseline, "engineer:alice", Now));
        Assert.Equal("InvalidCalibrationCoordinate", ex.Code);
    }

    [Fact]
    public void CreateStation_PermitsNegativeXAndY_ForRelativeOffsets()
    {
        // 工业场景中，X/Y 原点偏置可能相对于参考系为负值
        var origin = new StationOrigin(-2500.5m, -1800.75m, 0m, -45m);
        var calib = PalletStationCalibration.CreateStation("A101", origin, "engineer:alice", Now);

        Assert.Equal(-2500.5m, calib.X);
        Assert.Equal(-1800.75m, calib.Y);
        Assert.Equal(0m, calib.Z); // Z = 0 是合法地面边界
        Assert.Equal(-45m, calib.R);
    }

    [Fact]
    public void TeachIn_PreservesHighPrecisionCoordinates()
    {
        var origin = new StationOrigin(0m, 0m, 0m, 0m);
        var calib = PalletStationCalibration.CreateStation("A101", origin, "engineer:alice", Now);

        // 包含微米级（0.001mm）甚至更高位精度的工业输入
        const decimal preciseX = 1234.56789012m;
        const decimal preciseY = 5678.12345678m;
        const decimal preciseZ = 890.123456m;
        const decimal preciseR = 45.123456m;

        calib.TeachIn(preciseX, preciseY, preciseZ, preciseR, "operator:precise", Now.AddMinutes(1));

        Assert.Equal(preciseX, calib.X);
        Assert.Equal(preciseY, calib.Y);
        Assert.Equal(preciseZ, calib.Z);
        Assert.Equal(preciseR, calib.R);
        Assert.Equal(2, calib.Version);
    }

    // =========================================================================
    // 3. 审计操作员与版本追溯约束 (Audit & Version Invariants)
    // =========================================================================

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateStation_RequiresValidOperator(string emptyUser)
    {
        var origin = new StationOrigin(0m, 0m, 0m, 0m);
        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletStationCalibration.CreateStation("A101", origin, emptyUser, Now));
        Assert.Equal("InvalidAuditUser", ex.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void TeachIn_RequiresValidOperator(string emptyUser)
    {
        var origin = new StationOrigin(0m, 0m, 0m, 0m);
        var calib = PalletStationCalibration.CreateStation("A101", origin, "engineer:alice", Now);
        var ex = Assert.Throws<DomainRuleException>(() =>
            calib.TeachIn(100m, 100m, 100m, 0m, emptyUser, Now));
        Assert.Equal("InvalidAuditUser", ex.Code);
    }
}
