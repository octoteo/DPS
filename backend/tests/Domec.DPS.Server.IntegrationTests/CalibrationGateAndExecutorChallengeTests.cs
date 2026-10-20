using System.Text.Json;
using Domec.DPS.Application.Calibration;
using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Server.Security;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class CalibrationGateChallengeTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 10, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // 1. CalibrationSaveGateEvidenceProvider 边界与安全拦截挑战
    // =========================================================================

    [Theory]
    [InlineData(10000.001, 0, 0, 0)]   // X 超出 +10000mm
    [InlineData(-10000.001, 0, 0, 0)]  // X 低于 -10000mm
    [InlineData(0, 10000.001, 0, 0)]   // Y 超出 +10000mm
    [InlineData(0, -10000.001, 0, 0)]  // Y 低于 -10000mm
    [InlineData(0, 0, -0.001, 0)]      // Z 低于 0mm
    [InlineData(0, 0, 10000.001, 0)]   // Z 超出 10000mm
    public async Task GateEvaluator_RejectsOutOfRangeCoordinates(
        double x, double y, double z, double r)
    {
        var repo = new FakeCalibrationRepository();
        var provider = new CalibrationSaveGateEvidenceProvider(repo);

        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PalletStation,
            "A101",
            (decimal)x, (decimal)y, (decimal)z, (decimal)r,
            "Boundary Test");

        var request = CreateGateRequest(payload, expectedVersion: 1);
        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("CoordinateOutOfRange", evidence.Code);
    }

    [Theory]
    [InlineData(360.001)]
    [InlineData(-360.001)]
    [InlineData(720.0)]
    public async Task GateEvaluator_RejectsOutOfRangeRotationAngles(double r)
    {
        var repo = new FakeCalibrationRepository();
        var provider = new CalibrationSaveGateEvidenceProvider(repo);

        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PalletStation,
            "A101",
            100m, 200m, 300m, (decimal)r,
            "Angle Test");

        var request = CreateGateRequest(payload, expectedVersion: 1);
        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("RotationOutOfRange", evidence.Code);
    }

    [Theory]
    [InlineData("A100")] // 下越界
    [InlineData("A111")] // 上越界
    [InlineData("B100")]
    [InlineData("B111")]
    [InlineData("C101")] // 非法工区
    [InlineData("XYZ")]
    public async Task GateEvaluator_RejectsInvalidStationIds(string invalidStationId)
    {
        var repo = new FakeCalibrationRepository();
        var provider = new CalibrationSaveGateEvidenceProvider(repo);

        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PalletStation,
            invalidStationId,
            100m, 200m, 300m, 0m,
            "Invalid Station Test");

        var request = CreateGateRequest(payload, expectedVersion: 1);
        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("InvalidStationId", evidence.Code);
    }

    [Theory]
    [InlineData("C")]
    [InlineData("UPPER_EXTRA")]
    [InlineData("PICK_C")]
    public async Task GateEvaluator_RejectsInvalidPickAreas(string invalidArea)
    {
        var repo = new FakeCalibrationRepository();
        var provider = new CalibrationSaveGateEvidenceProvider(repo);

        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PickBaseline,
            invalidArea,
            100m, 200m, 300m, 0m,
            "Invalid Area Test");

        var request = CreateGateRequest(payload, expectedVersion: 1);
        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("InvalidPickArea", evidence.Code);
    }

    [Fact]
    public async Task GateEvaluator_RejectsWhenTargetNotFoundInRepository()
    {
        var repo = new FakeCalibrationRepository(); // 空仓库，不存在 A101
        var provider = new CalibrationSaveGateEvidenceProvider(repo);

        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PalletStation, "A101", 100m, 200m, 300m, 0m, "Test");

        var request = CreateGateRequest(payload, expectedVersion: 1);
        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("CalibrationTargetNotFound", evidence.Code);
    }

    [Fact]
    public async Task GateEvaluator_RejectsWhenExpectedVersionIsMissing()
    {
        var repo = new FakeCalibrationRepository();
        var a101 = PalletStationCalibration.CreateStation(
            "A101", new StationOrigin(0m, 0m, 0m, 0m), "system", Now);
        repo.Stations["A101"] = a101;

        var provider = new CalibrationSaveGateEvidenceProvider(repo);
        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PalletStation, "A101", 100m, 200m, 300m, 0m, "Test");

        // expectedVersion 传入 null
        var request = CreateGateRequest(payload, expectedVersion: null);
        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("ExpectedVersionRequired", evidence.Code);
    }

    [Fact]
    public async Task GateEvaluator_RejectsWhenExpectedVersionMismatchesCurrentVersion()
    {
        var repo = new FakeCalibrationRepository();
        var a101 = PalletStationCalibration.CreateStation(
            "A101", new StationOrigin(0m, 0m, 0m, 0m), "system", Now); // Version = 1
        a101.TeachIn(10m, 20m, 30m, 0m, "operator", Now);              // Version = 2
        repo.Stations["A101"] = a101;

        var provider = new CalibrationSaveGateEvidenceProvider(repo);
        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PalletStation, "A101", 100m, 200m, 300m, 0m, "Test");

        // 客户端持有的 expectedVersion 为 1，但数据库中当前已经是 2
        var request = CreateGateRequest(payload, expectedVersion: 1);
        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        Assert.False(evidence.TargetStateEvidence);
        Assert.Equal("CalibrationVersionConflict", evidence.Code);
    }

    [Fact]
    public async Task GateEvaluator_PermitsValidStationPayloadWithMatchingVersion()
    {
        var repo = new FakeCalibrationRepository();
        var a101 = PalletStationCalibration.CreateStation(
            "A101", new StationOrigin(0m, 0m, 0m, 0m), "system", Now); // Version = 1
        repo.Stations["A101"] = a101;

        var provider = new CalibrationSaveGateEvidenceProvider(repo);
        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PalletStation, "A101", 1234.5m, 2345.6m, 345.0m, 45m, "合法提交");

        var request = CreateGateRequest(payload, expectedVersion: 1);
        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        // 验证准入
        Assert.True(evidence.GoodFreshDeviceEvidence);
        Assert.True(evidence.TargetStateEvidence);
        Assert.Null(evidence.Code);
    }

    [Fact]
    public async Task GateEvaluator_PermitsValidPickBaselinePayloadWithMatchingVersion()
    {
        var repo = new FakeCalibrationRepository();
        var pickA = PalletStationCalibration.CreatePickBaseline(
            PalletRoute.Upper, new PickBaseline(0m, 0m, 0m, 0m), "system", Now);
        repo.PickBaselines["A"] = pickA;

        var provider = new CalibrationSaveGateEvidenceProvider(repo);
        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PickBaseline, "A", 500m, 600m, 1200m, 0m, "抓取点基准更新");

        var request = CreateGateRequest(payload, expectedVersion: 1);
        var evidence = await provider.EvaluateAsync(request, CancellationToken.None);

        // 验证准入
        Assert.True(evidence.GoodFreshDeviceEvidence);
        Assert.True(evidence.TargetStateEvidence);
        Assert.Null(evidence.Code);
    }

    private static CommandTargetGateRequest CreateGateRequest(
        CalibrationSaveIntent payload,
        long? expectedVersion) =>
        new(
            CommandType: CommandTypes.CalibrationSave,
            PayloadJson: JsonSerializer.Serialize(payload),
            ActorUserId: "engineer:alice",
            ExpectedVersion: expectedVersion);

    private sealed class FakeCalibrationRepository : IPalletStationCalibrationRepository
    {
        public Dictionary<string, PalletStationCalibration> Stations { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, PalletStationCalibration> PickBaselines { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<PalletStationCalibration?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Stations.Values.Concat(PickBaselines.Values).FirstOrDefault(x => x.Id == id));

        public ValueTask<PalletStationCalibration?> GetByStationAsync(string stationId, CancellationToken cancellationToken = default)
        {
            Stations.TryGetValue(stationId.Trim(), out var calib);
            return ValueTask.FromResult(calib);
        }

        public ValueTask<PalletStationCalibration?> GetPickBaselineAsync(PalletRoute area, CancellationToken cancellationToken = default)
        {
            var key = area == PalletRoute.Upper ? "A" : "B";
            return GetPickBaselineAsync(key, cancellationToken);
        }

        public ValueTask<PalletStationCalibration?> GetPickBaselineAsync(string area, CancellationToken cancellationToken = default)
        {
            var key = area.Trim();
            if (key.Equals("UPPER", StringComparison.OrdinalIgnoreCase) || key.Equals("PICK_A", StringComparison.OrdinalIgnoreCase)) key = "A";
            if (key.Equals("LOWER", StringComparison.OrdinalIgnoreCase) || key.Equals("PICK_B", StringComparison.OrdinalIgnoreCase)) key = "B";
            PickBaselines.TryGetValue(key, out var calib);
            return ValueTask.FromResult(calib);
        }

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PalletStationCalibration>>([.. Stations.Values, .. PickBaselines.Values]);

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(PalletRoute area, CancellationToken cancellationToken = default)
        {
            var list = Stations.Values.Where(x => x.Area == area).ToList();
            return ValueTask.FromResult<IReadOnlyList<PalletStationCalibration>>(list);
        }

        public ValueTask<IReadOnlyList<PalletStationCalibration>> ReadByAreaAsync(string area, CancellationToken cancellationToken = default)
        {
            var route = area.Equals("A", StringComparison.OrdinalIgnoreCase) ? PalletRoute.Upper : PalletRoute.Lower;
            return ReadByAreaAsync(route, cancellationToken);
        }

        public ValueTask SaveAsync(PalletStationCalibration calibration, long? expectedVersion, CancellationToken cancellationToken = default)
        {
            if (calibration.TargetType == CalibrationTargetType.PalletStation)
            {
                Stations[calibration.TargetId] = calibration;
            }
            else
            {
                PickBaselines[calibration.TargetId] = calibration;
            }
            return ValueTask.CompletedTask;
        }
    }
}
