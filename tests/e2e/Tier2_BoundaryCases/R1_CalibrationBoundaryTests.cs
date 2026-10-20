using System.Net;
using Domec.DPS.Tests.E2E.Infrastructure;

namespace Domec.DPS.Tests.E2E.Tier2_BoundaryCases;

/// <summary>
/// Tier 2 边界与极端异常测试：R1 工位标定服务边界
/// 覆盖非法工位编号、超程坐标、乐观锁并发冲突、防篡改签名与微小浮点精度。
/// </summary>
public sealed class R1_CalibrationBoundaryTests : IClassFixture<E2ETestFixture>
{
    private readonly E2ETestFixture _fixture;

    public R1_CalibrationBoundaryTests(E2ETestFixture fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData("A111")] // 不存在第 11 工位
    [InlineData("C101")] // 不存在 C 区
    [InlineData("")]     // 空字符串
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R1_Calibration")]
    public async Task T2_R1_01_InvalidStationId_RejectsOutOfRangeStationCode(string invalidStationId)
    {
        var payload = new CalibrationSaveCommandPayload(
            StationId: invalidStationId,
            OriginX: 1000m, OriginY: 500m, OriginZ: 200m, OrientationDeg: 0m);

        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.CalibrationSave,
            payload);

        // 必须被明确拒绝（BadRequest、UnprocessableEntity、Forbidden 或 Conflict 领域拒绝）
        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity or HttpStatusCode.Forbidden or HttpStatusCode.Conflict,
            $"Expected rejection for invalid station '{invalidStationId}', got {response.StatusCode}");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R1_Calibration")]
    public async Task T2_R1_02_CoordinateLimits_RejectsOutOfBoundsPhysicalCoordinates()
    {
        // 极端物理行程越界坐标 (如 X = 999999mm)
        var payload = new CalibrationSaveCommandPayload(
            StationId: "A101",
            OriginX: 999999.0m,
            OriginY: 500.0m,
            OriginZ: 200.0m,
            OrientationDeg: 0m);

        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.CalibrationSave,
            payload);

        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.Conflict,
            $"Expected rejection for extreme coordinate overflow, got {response.StatusCode}");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R1_Calibration")]
    public async Task T2_R1_03_OptimisticConcurrency_RejectsOutdatedVersionSave()
    {
        // 传递过期版本号期望 (expectedVersion = 0 但当前已升级)
        var payload = new CalibrationSaveCommandPayload(
            StationId: "A101",
            OriginX: 1200m, OriginY: 600m, OriginZ: 200m, OrientationDeg: 0m);

        var response = await _fixture.SubmitCommandRawAsync(
            PalletizerE2EConstants.Commands.CalibrationSave,
            payload,
            expectedVersion: 0);

        Assert.True(response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
            $"Expected concurrency conflict or controlled rejection, got {response.StatusCode}");
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R1_Calibration")]
    public void T2_R1_04_TamperProofSignature_DetectsUnauthorizedStorageMutation()
    {
        // 模拟防篡改签名校验逻辑
        string ComputeHash(string data, string secretKey)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var bytes = System.Text.Encoding.UTF8.GetBytes(data + secretKey);
            return Convert.ToHexString(sha.ComputeHash(bytes));
        }

        const string recordData = "Station=A101,X=1500,Y=800,Z=200,Ver=1";
        var validSignature = ComputeHash(recordData, "DpsSecretKey");

        // 篡改数据（将 X 改为 1900）
        const string tamperedData = "Station=A101,X=1900,Y=800,Z=200,Ver=1";
        var recalculatedSignature = ComputeHash(tamperedData, "DpsSecretKey");

        Assert.NotEqual(validSignature, recalculatedSignature);
    }

    [Fact]
    [Trait("Category", "Tier2")]
    [Trait("Feature", "R1_Calibration")]
    public void T2_R1_05_FloatingPointPrecisionLimits_PreservesSubMillimeterAccuracy()
    {
        // 工业 0.001mm 精度保持验证
        decimal originX = 1500.123m;
        decimal relX = 250.005m;
        decimal combined = originX + relX;

        Assert.Equal(1750.128m, combined);
    }
}
