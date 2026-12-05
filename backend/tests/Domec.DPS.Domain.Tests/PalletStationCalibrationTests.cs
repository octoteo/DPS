using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Domain.Tests;

public sealed class PalletStationCalibrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateStation_Success_ForTwentyStationsWithCorrectAreaMapping()
    {
        // 验证 A 区 10 个工位 (A101~A110) 自动映射为 PalletRoute.Upper
        foreach (var stationId in PalletStationCalibration.ValidStationIdsAreaA)
        {
            var origin = new StationOrigin(1000m, 2000m, 300m, 0m);
            var calibration = PalletStationCalibration.CreateStation(stationId, origin, "engineer:alice", Now);

            Assert.Equal(stationId, calibration.TargetId);
            Assert.Equal(CalibrationTargetType.PalletStation, calibration.TargetType);
            Assert.Equal(PalletRoute.Upper, calibration.Area);
            Assert.Equal(stationId, calibration.StationId);
            Assert.Equal(1000m, calibration.X);
            Assert.Equal(2000m, calibration.Y);
            Assert.Equal(300m, calibration.Z);
            Assert.Equal(0m, calibration.R);
            Assert.Equal(1, calibration.Version);
            Assert.Equal("engineer:alice", calibration.UpdatedBy);
        }

        // 验证 B 区 10 个工位 (B101~B110) 自动映射为 PalletRoute.Lower
        foreach (var stationId in PalletStationCalibration.ValidStationIdsAreaB)
        {
            var origin = new StationOrigin(1500m, 2500m, 350m, 90m);
            var calibration = PalletStationCalibration.CreateStation(stationId, origin, "engineer:bob", Now);

            Assert.Equal(stationId, calibration.TargetId);
            Assert.Equal(CalibrationTargetType.PalletStation, calibration.TargetType);
            Assert.Equal(PalletRoute.Lower, calibration.Area);
            Assert.Equal(stationId, calibration.StationId);
            Assert.Equal(1500m, calibration.X);
            Assert.Equal(2500m, calibration.Y);
            Assert.Equal(350m, calibration.Z);
            Assert.Equal(90m, calibration.R);
            Assert.Equal(1, calibration.Version);
            Assert.Equal("engineer:bob", calibration.UpdatedBy);
        }
    }

    [Theory]
    [InlineData("C101")]
    [InlineData("P01")]
    [InlineData("A111")]
    [InlineData("B100")]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateStation_RejectsInvalidStationIds(string invalidStationId)
    {
        var origin = new StationOrigin(100m, 100m, 100m, 0m);
        var ex = Assert.Throws<DomainRuleException>(() =>
            PalletStationCalibration.CreateStation(invalidStationId, origin, "engineer:alice", Now));
        Assert.True(ex.Code is "InvalidStationId" or "UnknownStationId");
    }

    [Fact]
    public void CreatePickBaseline_Success_ForUpperAndLowerAreas()
    {
        var baselineA = new PickBaseline(500m, 600m, 1200m, 0m);
        var calibA = PalletStationCalibration.CreatePickBaseline(PalletRoute.Upper, baselineA, "engineer:alice", Now, "A区抓取点基准");
        Assert.Equal(PalletStationCalibration.PickBaselineAreaA, calibA.TargetId);
        Assert.Equal(CalibrationTargetType.PickBaseline, calibA.TargetType);
        Assert.Equal(PalletRoute.Upper, calibA.Area);
        Assert.Null(calibA.StationId);
        Assert.Equal(500m, calibA.X);
        Assert.Equal(600m, calibA.Y);
        Assert.Equal(1200m, calibA.Z);
        Assert.Equal(0m, calibA.R);
        Assert.Equal(1, calibA.Version);
        Assert.Equal("A区抓取点基准", calibA.Notes);

        var baselineB = new PickBaseline(550m, 650m, 1250m, 180m);
        var calibB = PalletStationCalibration.CreatePickBaseline(PalletRoute.Lower, baselineB, "engineer:bob", Now, "B区抓取点基准");
        Assert.Equal(PalletStationCalibration.PickBaselineAreaB, calibB.TargetId);
        Assert.Equal(CalibrationTargetType.PickBaseline, calibB.TargetType);
        Assert.Equal(PalletRoute.Lower, calibB.Area);
        Assert.Null(calibB.StationId);
        Assert.Equal(550m, calibB.X);
        Assert.Equal(650m, calibB.Y);
        Assert.Equal(1250m, calibB.Z);
        Assert.Equal(180m, calibB.R);
    }

    [Fact]
    public void TeachIn_UpdatesCoordinates_IncrementsVersion_AndRecordsAudit()
    {
        var origin = new StationOrigin(1000m, 2000m, 300m, 0m);
        var calibration = PalletStationCalibration.CreateStation("A101", origin, "engineer:alice", Now);

        var teachTime = Now.AddMinutes(10);
        calibration.TeachIn(1005.5m, 2002.3m, 301.2m, 270m, "operator:charlie", teachTime);

        Assert.Equal(1005.5m, calibration.X);
        Assert.Equal(2002.3m, calibration.Y);
        Assert.Equal(301.2m, calibration.Z);
        Assert.Equal(-90m, calibration.R); // 270° 归一化为 -90°
        Assert.Equal(2, calibration.Version);
        Assert.Equal("operator:charlie", calibration.UpdatedBy);
        Assert.Equal(teachTime, calibration.UpdatedAt);
        Assert.Contains("示教", calibration.Notes);
    }

    [Fact]
    public void UpdateCoordinates_ValidatesNegativeZAndEmptyUser()
    {
        var origin = new StationOrigin(1000m, 2000m, 300m, 0m);
        var calibration = PalletStationCalibration.CreateStation("A101", origin, "engineer:alice", Now);

        // Z 轴不能为负数
        var exZ = Assert.Throws<DomainRuleException>(() =>
            calibration.UpdateCoordinates(1000m, 2000m, -1m, 0m, "engineer:alice", Now));
        Assert.Equal("InvalidCalibrationCoordinate", exZ.Code);
        Assert.Contains("物理安全包络", exZ.Message);

        // X/Y 超出 [-10000, 10000] 安全包络
        var exXY = Assert.Throws<DomainRuleException>(() =>
            calibration.UpdateCoordinates(10001m, 2000m, 300m, 0m, "engineer:alice", Now));
        Assert.Equal("InvalidCalibrationCoordinate", exXY.Code);
        Assert.Contains("10000", exXY.Message);

        // R 超出 [-360, 360] 安全范围
        var exR = Assert.Throws<DomainRuleException>(() =>
            calibration.UpdateCoordinates(1000m, 2000m, 300m, 361m, "engineer:alice", Now));
        Assert.Equal("InvalidCalibrationRotation", exR.Code);
        Assert.Contains("旋转角", exR.Message);

        // 操作人不能为空
        var exUser = Assert.Throws<DomainRuleException>(() =>
            calibration.UpdateCoordinates(1000m, 2000m, 300m, 0m, "  ", Now));
        Assert.Equal("InvalidAuditUser", exUser.Code);
        Assert.Contains("操作员", exUser.Message);
    }
}
