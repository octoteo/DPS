using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;

namespace Domec.DPS.Domain.Tests;

/// <summary>
/// 运动学求解器与工位拓扑提供者领域接口及直角四轴专机实现单元测试。
/// 验证多机型与拓扑扩展能力，杜绝专机硬编码。
/// </summary>
public sealed class KinematicsAndTopologyProviderTests
{
    [Fact]
    public void Cartesian4DSolver_NormalizeShortestAngle_NormalizesToHalfTurn()
    {
        // Arrange
        var solver = new Cartesian4DKinematicsSolver();
        Assert.IsAssignableFrom<IKinematicsSolver>(solver);

        // Act & Assert
        Assert.Equal(90.0m, solver.NormalizeShortestAngle(90.0m));
        Assert.Equal(-90.0m, solver.NormalizeShortestAngle(270.0m));
        Assert.Equal(0.0m, solver.NormalizeShortestAngle(360.0m));
        Assert.Equal(45.0m, solver.NormalizeShortestAngle(405.0m));
        Assert.Equal(-45.0m, solver.NormalizeShortestAngle(-405.0m));
    }

    [Fact]
    public void Cartesian4DSolver_Transform_CalculatesCartesianPrePlaceAndTarget()
    {
        // Arrange
        var solver = new Cartesian4DKinematicsSolver();

        // Act
        var (prePlace, target) = solver.Transform(
            x0: 1000m, y0: 2000m, z0: 300m, r0: 0m,
            xRel: 500m, yRel: 400m, zRel: 200m, rRel: 90m,
            safeDeltaZ: 200m);

        // Assert
        Assert.Equal(1500m, target.X);
        Assert.Equal(2400m, target.Y);
        Assert.Equal(500m, target.Z);
        Assert.Equal(90m, target.R);

        Assert.Equal(1500m, prePlace.X);
        Assert.Equal(2400m, prePlace.Y);
        Assert.Equal(700m, prePlace.Z);
        Assert.Equal(90m, prePlace.R);
    }

    [Fact]
    public void Cartesian4DSolver_CalculatePlacement_WithStationOriginAndPalletPosition_MatchesPalletKinematics()
    {
        // Arrange
        var solver = new Cartesian4DKinematicsSolver();
        var origin = new StationOrigin(1000m, 2000m, 300m, 0m);
        var position = new PalletPositionSnapshot(
            GlobalSequence: 1,
            LayerNumber: 1,
            PlacementId: Guid.NewGuid(),
            LayerSequence: 1,
            XMm: 500m,
            YMm: 400m,
            ZMm: 200m,
            Rotation: BoxRotation.Deg90,
            LabelFace: "Front");

        // Act
        var result = solver.CalculatePlacement(origin, position, boxHeightMm: 200m, safeDeltaZ: 200m);

        // Assert
        Assert.Equal(1500m, result.TargetCoord.X);
        Assert.Equal(2400m, result.TargetCoord.Y);
        Assert.Equal(700m, result.TargetCoord.Z);
        Assert.Equal(90m, result.TargetCoord.R);
        Assert.Equal(900m, result.PrePlaceCoord.Z);
    }

    [Theory]
    [InlineData(200, 150, 5, 1)]   // 小件轻箱 => 1 个吸盘
    [InlineData(400, 250, 15, 2)]  // 中等箱体 => 2 个吸盘
    [InlineData(700, 500, 28, 3)]  // 大件重箱 => 3 个吸盘全开
    public void Cartesian4DSolver_DecideSuctionCups_ReturnsCorrectBitmask(decimal l, decimal w, decimal wt, int expectedCups)
    {
        // Arrange
        var solver = new Cartesian4DKinematicsSolver();

        // Act
        var cups = solver.DecideSuctionCups(l, w, wt);

        // Assert
        Assert.Equal(expectedCups, cups);
    }

    [Fact]
    public void Standard20TopologyProvider_GetAllStationIds_Returns20Ids()
    {
        // Arrange
        var provider = new Standard20PalletStationTopologyProvider();
        Assert.IsAssignableFrom<IPalletStationTopologyProvider>(provider);

        // Act
        var ids = provider.GetAllStationIds();

        // Assert
        Assert.Equal(20, ids.Count);
        Assert.Equal("A101", ids[0]);
        Assert.Equal("A110", ids[9]);
        Assert.Equal("B101", ids[10]);
        Assert.Equal("B110", ids[19]);
    }

    [Fact]
    public void Standard20TopologyProvider_Mapping_TranslatesBothWaysCaseInsensitively()
    {
        // Arrange
        var provider = new Standard20PalletStationTopologyProvider();

        // Act & Assert
        Assert.True(provider.TryGetIndex("A101", out var idx1));
        Assert.Equal(1, idx1);

        Assert.True(provider.TryGetIndex("a101", out var idxLower));
        Assert.Equal(1, idxLower);

        Assert.True(provider.TryGetIndex("B110", out var idx20));
        Assert.Equal(20, idx20);

        Assert.Equal("A101", provider.GetStationId(1));
        Assert.Equal("B110", provider.GetStationId(20));
        Assert.True(provider.IsValidIndex(1));
        Assert.True(provider.IsValidIndex(20));
        Assert.False(provider.IsValidIndex(0));
        Assert.False(provider.IsValidIndex(21));
    }
}
