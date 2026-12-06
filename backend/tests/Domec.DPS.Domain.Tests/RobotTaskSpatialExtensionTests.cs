using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Tests;

public sealed class RobotTaskSpatialExtensionTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PickTask_Create_FullParameters_PreservesSpatialCoordinatesAndSuctionCups()
    {
        var id = Guid.NewGuid();
        var coord = new SpatialPoint4D(500.5m, 600.25m, 1200m, -45m);
        var task = PickTask.Create(id, "BOX-100", PalletRoute.Upper, "Robot1", 101, coord, 2, Now);

        Assert.Equal(id, task.Id);
        Assert.Equal("BOX-100", task.Barcode);
        Assert.Equal(PalletRoute.Upper, task.Area);
        Assert.Equal("Robot1", task.RobotId);
        Assert.Equal(101, task.PickReqSeq);
        Assert.Equal(500.5m, task.PickCoordX);
        Assert.Equal(600.25m, task.PickCoordY);
        Assert.Equal(1200m, task.PickCoordZ);
        Assert.Equal(-45m, task.PickCoordR);
        Assert.Equal(2, task.SuctionCups);
        Assert.Equal(coord, task.PickCoord);
        Assert.Equal(RobotTaskStatus.Planned, task.Status);
        Assert.Equal(1, task.Version);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(4)]
    public void PickTask_Create_RejectsInvalidSuctionCups(int invalidCups)
    {
        var ex = Assert.Throws<DomainRuleException>(() =>
            PickTask.Create(Guid.NewGuid(), "BOX-100", PalletRoute.Upper, "Robot1", 101, SpatialPoint4D.Zero, invalidCups, Now));
        Assert.Equal("InvalidSuctionCups", ex.Code);
    }

    [Fact]
    public void PickTask_LegacyCreate_DefaultsToZeroCoordAndSingleSuctionCup()
    {
        var task = PickTask.Create(Guid.NewGuid(), "BOX-101", PalletRoute.Lower, "Robot2", 102, Now);

        Assert.Equal(SpatialPoint4D.Zero, task.PickCoord);
        Assert.Equal(1, task.SuctionCups);
        Assert.Equal(RobotTaskStatus.Planned, task.Status);
    }

    [Fact]
    public void PlaceTask_Create_FullParameters_PreservesAllCoordinatesAndMeta()
    {
        var id = Guid.NewGuid();
        var placementId = Guid.NewGuid();
        var position = new PalletPositionSnapshot(
            GlobalSequence: 1,
            LayerNumber: 2,
            PlacementId: placementId,
            LayerSequence: 1,
            XMm: 100m,
            YMm: 200m,
            ZMm: 300m,
            Rotation: BoxRotation.Deg90,
            LabelFace: "Front");

        var prePlace = new SpatialPoint4D(1100m, 2200m, 800m, 90m);
        var target = new SpatialPoint4D(1100m, 2200m, 500m, 90m);

        var task = PlaceTask.Create(
            id, "BOX-200", PalletRoute.Upper, "Robot1", "A101", PalletRouteDomain.Upper, position,
            prePlace, target, suctionCups: 3, Now,
            palletCode: "PALLET-A01", totalLayers: 5, totalBoxes: 50);

        Assert.Equal(id, task.Id);
        Assert.Equal("BOX-200", task.Barcode);
        Assert.Equal(PalletRoute.Upper, task.Area);
        Assert.Equal("Robot1", task.RobotId);
        Assert.Equal("A101", task.PalletStationId);
        Assert.Equal(prePlace, task.PrePlaceCoord);
        Assert.Equal(target, task.TargetCoord);
        Assert.Equal(3, task.SuctionCups);
        Assert.Equal("PALLET-A01", task.PalletCode);
        Assert.Equal(5, task.TotalLayers);
        Assert.Equal(50, task.TotalBoxes);
        Assert.Equal(RobotTaskStatus.Planned, task.Status);
    }

    [Fact]
    public void PlaceTask_LegacyCreate_DefaultsToZeroCoordsAndSingleSuctionCup()
    {
        var position = new PalletPositionSnapshot(
            GlobalSequence: 1,
            LayerNumber: 1,
            PlacementId: Guid.NewGuid(),
            LayerSequence: 1,
            XMm: 100m,
            YMm: 100m,
            ZMm: 0m,
            Rotation: BoxRotation.Deg0,
            LabelFace: "Front");

        var task = PlaceTask.Create(Guid.NewGuid(), "BOX-201", PalletRoute.Lower, "Robot2", "B101", PalletRouteDomain.Lower, position, Now);

        Assert.Equal(SpatialPoint4D.Zero, task.PrePlaceCoord);
        Assert.Equal(SpatialPoint4D.Zero, task.TargetCoord);
        Assert.Equal(1, task.SuctionCups);
    }

    [Fact]
    public void Rehydrate_PreservesAllExtendedProperties()
    {
        var pickId = Guid.NewGuid();
        var pick = PickTask.Rehydrate(
            pickId, "BOX-P", PalletRoute.Upper, "Robot1", 5, 10,
            RobotTaskStatus.Executing, 3, null, Now, Now.AddMinutes(1), null,
            100m, 200m, 300m, 45m, 2);

        Assert.Equal(pickId, pick.Id);
        Assert.Equal(100m, pick.PickCoordX);
        Assert.Equal(200m, pick.PickCoordY);
        Assert.Equal(300m, pick.PickCoordZ);
        Assert.Equal(45m, pick.PickCoordR);
        Assert.Equal(2, pick.SuctionCups);

        var placeId = Guid.NewGuid();
        var placementId = Guid.NewGuid();
        var place = PlaceTask.Rehydrate(
            placeId, "BOX-PL", PalletRoute.Lower, "Robot2", "B102",
            2, 1, placementId, 12, RobotTaskStatus.Executing, 4, null,
            Now, Now.AddMinutes(2), null,
            500m, 600m, 700m, 90m,
            500m, 600m, 500m, 90m,
            3, "PAL-01", 6, 60);

        Assert.Equal(placeId, place.Id);
        Assert.Equal(500m, place.PrePlaceCoordX);
        Assert.Equal(700m, place.PrePlaceCoordZ);
        Assert.Equal(500m, place.TargetCoordZ);
        Assert.Equal(3, place.SuctionCups);
        Assert.Equal("PAL-01", place.PalletCode);
        Assert.Equal(6, place.TotalLayers);
        Assert.Equal(60, place.TotalBoxes);
    }
}
