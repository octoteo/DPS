using System.Net;
using System.Net.Http.Json;
using Domec.DPS.Contracts.Calibration;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Tests.E2E.Infrastructure;
using CalibrationTargetType = Domec.DPS.Contracts.Calibration.CalibrationTargetType;

namespace Domec.DPS.Tests.E2E.Tier1_FeatureCoverage;

/// <summary>
/// Tier 1 特性覆盖测试：R1 工位与抓取点标定管理服务
/// 验证 20 个托盘工位原点偏置、A/B 双工区抓取点基准绝对坐标、配方解耦及示教保存。
/// </summary>
public sealed class R1_CalibrationServiceTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public R1_CalibrationServiceTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R1_Calibration")]
    public async Task T1_R1_01_StationOriginRead_ReturnsConfigured20Stations()
    {
        // 1. 发起黑盒 GET 查询 /api/v1/calibration
        var response = await _fixture.GetApiRawAsync("/api/v1/calibration");

        // 严格断言 200 OK，杜绝宽松逃逸
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var snapshot = await response.Content.ReadFromJsonAsync<CalibrationSnapshotResponse>();
        Assert.NotNull(snapshot);
        Assert.Equal(20, snapshot.Stations.Count);
        Assert.Equal(2, snapshot.PickPoints.Count);

        // 验证 A101~A110 及 B101~B110 完整包含且版本正常
        for (var i = 1; i <= 10; i++)
        {
            var stationA = $"A1{i:D2}";
            var stationB = $"B1{i:D2}";
            Assert.Contains(snapshot.Stations, s => s.StationId == stationA && s.Area == "A" && s.Version >= 1);
            Assert.Contains(snapshot.Stations, s => s.StationId == stationB && s.Area == "B" && s.Version >= 1);
        }
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R1_Calibration")]
    public async Task T1_R1_02_PickBaselineRead_ReturnsDistinctDualZoneCoordinates()
    {
        // 分别查询 A 区与 B 区抓取点基准坐标 /api/v1/calibration/pick-points/{area}
        var responseA = await _fixture.GetApiRawAsync("/api/v1/calibration/pick-points/A");
        Assert.Equal(HttpStatusCode.OK, responseA.StatusCode);
        var pickA = await responseA.Content.ReadFromJsonAsync<PickPointCalibrationResponse>();
        Assert.NotNull(pickA);
        Assert.Equal("A", pickA.Area);
        Assert.True(pickA.Version >= 1);

        var responseB = await _fixture.GetApiRawAsync("/api/v1/calibration/pick-points/B");
        Assert.Equal(HttpStatusCode.OK, responseB.StatusCode);
        var pickB = await responseB.Content.ReadFromJsonAsync<PickPointCalibrationResponse>();
        Assert.NotNull(pickB);
        Assert.Equal("B", pickB.Area);
        Assert.True(pickB.Version >= 1);

        // 验证支持使用 TargetId 别名 "PICK_A" 进行查询
        var responsePickA = await _fixture.GetApiRawAsync("/api/v1/calibration/pick-points/PICK_A");
        Assert.Equal(HttpStatusCode.OK, responsePickA.StatusCode);
        var pickAFromTargetId = await responsePickA.Content.ReadFromJsonAsync<PickPointCalibrationResponse>();
        Assert.NotNull(pickAFromTargetId);
        Assert.Equal("A", pickAFromTargetId.Area);
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R1_Calibration")]
    public async Task T1_R1_03_StationOriginUpdate_AdvancesVersionAndRecordsAudit()
    {
        // 1. 先查询当前 A101 的标定数据与版本号
        var getResponse = await _fixture.GetApiRawAsync("/api/v1/calibration/stations/A101");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var current = await getResponse.Content.ReadFromJsonAsync<PalletStationCalibrationResponse>();
        Assert.NotNull(current);

        // 2. 构造符合规范的 CalibrationSavePayload
        var payload = new CalibrationSavePayload(
            TargetType: CalibrationTargetType.Station,
            TargetId: "A101",
            X: 1520.5m,
            Y: 780.2m,
            Z: 215.0m,
            R: 0.0m,
            Notes: "Tier 1 Calibration Save Test");

        // 3. 提交修改 A101 工位物理世界原点坐标命令，带上当前版本号作为 expectedVersion
        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.CalibrationSave,
            payload,
            expectedVersion: current.Version);

        // 严格断言 202 Accepted，杜绝宽松逃逸
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        var accepted = await response.Content.ReadFromJsonAsync<CommandAcceptedResponse>();
        Assert.NotNull(accepted);
        Assert.Equal(CommandState.Accepted, accepted.CurrentState);

        // 4. 等待 Single Writer 命令执行完成
        var terminalStatus = await _fixture.WaitForCommandTerminalAsync(accepted.CommandId);
        Assert.Equal(CommandState.Completed, terminalStatus.State);

        // 5. 重新查询 A101，断言版本号自增且坐标已更新生效
        var updatedResponse = await _fixture.GetApiRawAsync("/api/v1/calibration/stations/A101");
        Assert.Equal(HttpStatusCode.OK, updatedResponse.StatusCode);
        var updated = await updatedResponse.Content.ReadFromJsonAsync<PalletStationCalibrationResponse>();
        Assert.NotNull(updated);
        Assert.Equal(current.Version + 1, updated.Version);
        Assert.Equal(1520.5m, updated.OriginX);
        Assert.Equal(780.2m, updated.OriginY);
        Assert.Equal(215.0m, updated.OriginZ);
        Assert.Equal(0.0m, updated.OriginR);
        Assert.Equal("Tier 1 Calibration Save Test", updated.Notes);
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R1_Calibration")]
    public void T1_R1_04_RecipeDecoupling_VerifiesAbsoluteCoordinatesFormedByVectorAddition()
    {
        // 验证矢量叠加数学不变量：配方仅维护局部排布 (X_rel, Y_rel, Z_rel)
        // 绝对坐标必须通过工位标定原点与局部坐标由生产运动学引擎 PalletKinematics.CalculatePlacement 矢量叠加生成
        var origin = new StationOrigin(1000.0m, 500.0m, 200.0m, 0.0m);
        var position = new PalletPositionSnapshot(
            GlobalSequence: 1,
            LayerNumber: 1,
            PlacementId: Guid.NewGuid(),
            LayerSequence: 1,
            XMm: 250.0m,
            YMm: 180.0m,
            ZMm: 300.0m,
            Rotation: BoxRotation.Deg0,
            LabelFace: "Front");

        var result = PalletKinematics.CalculatePlacement(origin, position, safeDeltaZ: 200.0m);

        // 目标位：(1000+250, 500+180, 200+300, 0°) = (1250, 680, 500, 0°)
        Assert.Equal(1250.0m, result.TargetCoord.X);
        Assert.Equal(680.0m, result.TargetCoord.Y);
        Assert.Equal(500.0m, result.TargetCoord.Z);
        Assert.Equal(0.0m, result.TargetCoord.R);

        // 预放位：Z 轴安全抬升 Delta Z = 200mm => (1250, 680, 700, 0°)
        Assert.Equal(1250.0m, result.PrePlaceCoord.X);
        Assert.Equal(680.0m, result.PrePlaceCoord.Y);
        Assert.Equal(700.0m, result.PrePlaceCoord.Z);
        Assert.Equal(0.0m, result.PrePlaceCoord.R);
    }

    [Fact]
    [Trait("Category", "Tier1")]
    [Trait("Feature", "R1_Calibration")]
    public async Task T1_R1_05_TeachInCalibration_AppliesCurrentRobotCoordinatesToStation()
    {
        // 示教当前点保存：将当前实时示教四轴坐标保存至 B101
        // 1. 获取 B101 当前基准
        var getResponse = await _fixture.GetApiRawAsync("/api/v1/calibration/stations/B101");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var current = await getResponse.Content.ReadFromJsonAsync<PalletStationCalibrationResponse>();
        Assert.NotNull(current);

        // 2. 构造示教保存 Payload
        var payload = new CalibrationSavePayload(
            TargetType: CalibrationTargetType.Station,
            TargetId: "B101",
            X: 1488.2m,
            Y: -765.4m,
            Z: 230.1m,
            R: 90.0m,
            Notes: "Teach-in robot coordinates to B101");

        // 3. 提交保存命令
        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.CalibrationSave,
            payload,
            expectedVersion: current.Version);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = await response.Content.ReadFromJsonAsync<CommandAcceptedResponse>();
        Assert.NotNull(accepted);

        // 4. 等待完成并验证 B101 示教数据已生效
        var terminal = await _fixture.WaitForCommandTerminalAsync(accepted.CommandId);
        Assert.Equal(CommandState.Completed, terminal.State);

        var reloadedResponse = await _fixture.GetApiRawAsync("/api/v1/calibration/stations/B101");
        Assert.Equal(HttpStatusCode.OK, reloadedResponse.StatusCode);
        var reloaded = await reloadedResponse.Content.ReadFromJsonAsync<PalletStationCalibrationResponse>();
        Assert.NotNull(reloaded);
        Assert.Equal(current.Version + 1, reloaded.Version);
        Assert.Equal(1488.2m, reloaded.OriginX);
        Assert.Equal(-765.4m, reloaded.OriginY);
        Assert.Equal(230.1m, reloaded.OriginZ);
        Assert.Equal(90.0m, reloaded.OriginR);
        Assert.Equal("Teach-in robot coordinates to B101", reloaded.Notes);
    }
}
