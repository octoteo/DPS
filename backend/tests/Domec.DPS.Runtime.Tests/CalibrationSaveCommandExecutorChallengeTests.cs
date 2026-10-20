using System.Text.Json;
using Domec.DPS.Application.Calibration;
using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Commands;

namespace Domec.DPS.Runtime.Tests;

public sealed class CalibrationSaveCommandExecutorChallengeTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ExecuteAsync_RejectsMalformedJsonPayload()
    {
        var repo = new FakeCalibrationRepository();
        var time = new FixedTimeProvider(Now);
        var executor = new CalibrationSaveCommandExecutor(repo, time);

        var command = CreateCommand("{ invalid-json", expectedVersion: 1);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("InvalidCalibrationPayload", result.FailureCode);
    }

    [Fact]
    public async Task ExecuteAsync_RejectsNonExistentTarget()
    {
        var repo = new FakeCalibrationRepository();
        var time = new FixedTimeProvider(Now);
        var executor = new CalibrationSaveCommandExecutor(repo, time);

        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PalletStation, "A101", 100m, 200m, 300m, 0m, "测试");
        var command = CreateCommand(JsonSerializer.Serialize(payload), expectedVersion: 1);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("CalibrationTargetNotFound", result.FailureCode);
    }

    [Fact]
    public async Task ExecuteAsync_RejectsVersionMismatch_EnforcesCas()
    {
        var repo = new FakeCalibrationRepository();
        var a101 = PalletStationCalibration.CreateStation(
            "A101", new StationOrigin(0m, 0m, 0m, 0m), "system", Now); // Version = 1
        repo.Stations["A101"] = a101;

        var time = new FixedTimeProvider(Now);
        var executor = new CalibrationSaveCommandExecutor(repo, time);

        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PalletStation, "A101", 100m, 200m, 300m, 0m, "测试");
        // 当前 Version 为 1，但命令要求 ExpectedVersion = 2
        var command = CreateCommand(JsonSerializer.Serialize(payload), expectedVersion: 2);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("CalibrationVersionConflict", result.FailureCode);
    }

    [Fact]
    public async Task ExecuteAsync_RejectsNegativeZCoordinate()
    {
        var repo = new FakeCalibrationRepository();
        var a101 = PalletStationCalibration.CreateStation(
            "A101", new StationOrigin(0m, 0m, 0m, 0m), "system", Now); // Version = 1
        repo.Stations["A101"] = a101;

        var time = new FixedTimeProvider(Now);
        var executor = new CalibrationSaveCommandExecutor(repo, time);

        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PalletStation, "A101", 100m, 200m, -1m, 0m, "测试负Z");
        var command = CreateCommand(JsonSerializer.Serialize(payload), expectedVersion: 1);

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("InvalidCalibrationCoordinate", result.FailureCode);
    }

    [Fact]
    public async Task ExecuteAsync_Succeeds_UpdatesCoordinatesAndVersion()
    {
        var repo = new FakeCalibrationRepository();
        var a101 = PalletStationCalibration.CreateStation(
            "A101", new StationOrigin(0m, 0m, 0m, 0m), "system", Now); // Version = 1
        repo.Stations["A101"] = a101;

        var updateTime = Now.AddMinutes(5);
        var time = new FixedTimeProvider(updateTime);
        var executor = new CalibrationSaveCommandExecutor(repo, time);

        var payload = new CalibrationSaveIntent(
            CalibrationTargetType.PalletStation, "A101", 1250.5m, 2350.5m, 350.0m, 270m, "示教校准成功");
        var command = CreateCommand(JsonSerializer.Serialize(payload), expectedVersion: 1, actorUser: "operator:charlie");

        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        Assert.Equal(1250.5m, a101.X);
        Assert.Equal(2350.5m, a101.Y);
        Assert.Equal(350.0m, a101.Z);
        Assert.Equal(-90m, a101.R); // 270° 最短就近归一化为 -90°
        Assert.Equal(2, a101.Version);
        Assert.Equal("operator:charlie", a101.UpdatedBy);
        Assert.Equal(updateTime, a101.UpdatedAt);
        Assert.Equal("示教校准成功", a101.Notes);

        Assert.Single(repo.SavedCalls);
        Assert.Equal(1, repo.SavedCalls[0].ExpectedVersion);
    }

    private static ProductionCommand CreateCommand(
        string payloadJson,
        long? expectedVersion,
        string actorUser = "engineer:alice") =>
        ProductionCommand.Create(
            Guid.NewGuid(),
            CommandTypes.CalibrationSave,
            payloadJson,
            payloadHash: "dummy-hash",
            actorUserId: actorUser,
            correlationId: Guid.NewGuid().ToString("N"),
            reason: "标定保存测试",
            expectedVersion: expectedVersion,
            now: Now);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class FakeCalibrationRepository : IPalletStationCalibrationRepository
    {
        public Dictionary<string, PalletStationCalibration> Stations { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, PalletStationCalibration> PickBaselines { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(PalletStationCalibration Entity, long? ExpectedVersion)> SavedCalls { get; } = [];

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
            SavedCalls.Add((calibration, expectedVersion));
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
