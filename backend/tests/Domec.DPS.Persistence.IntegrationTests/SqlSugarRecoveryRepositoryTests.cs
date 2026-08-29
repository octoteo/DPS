using Domec.DPS.Application.Production;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

public sealed class SqlSugarRecoveryRepositoryTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "Domec.DPS.Tests.Recovery", Guid.NewGuid().ToString("N"));
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "production.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        _provider = services.BuildServiceProvider(validateScopes: true);
        await _provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task Create_case_persists_and_resolves_with_audit()
    {
        var repository = _provider.GetRequiredService<IRecoveryRepository>();
        var recoveryCase = NewCase();

        await repository.CreateCaseAsync(recoveryCase, Cursor(1), CancellationToken.None);
        var persisted = await repository.FindCaseAsync(recoveryCase.Id, CancellationToken.None);
        Assert.NotNull(persisted);
        Assert.Equal(RecoveryCaseStatus.Open, persisted!.Status);

        var expectedVersion = persisted.Version;
        persisted.Resolve(RecoveryVerdict.ConfirmedHeldByRobot, "operator", "physically held", DateTimeOffset.UtcNow);
        await repository.UpdateCaseAsync(persisted, expectedVersion, Cursor(2), CancellationToken.None);

        var resolved = await repository.FindCaseAsync(recoveryCase.Id, CancellationToken.None);
        Assert.NotNull(resolved);
        Assert.Equal(RecoveryCaseStatus.Resolved, resolved!.Status);
        Assert.Equal(RecoveryVerdict.ConfirmedHeldByRobot, resolved.Verdict);
        Assert.Equal("operator", resolved.ResolvedBy);
        Assert.NotNull(resolved.ResolvedAt);
    }

    [Fact]
    public async Task Open_case_lookup_is_idempotent_per_target_and_reason()
    {
        var repository = _provider.GetRequiredService<IRecoveryRepository>();
        var recoveryCase = NewCase();
        await repository.CreateCaseAsync(recoveryCase, Cursor(1), CancellationToken.None);

        var existing = await repository.FindOpenCaseForTargetAsync(
            RecoveryTargetKind.PickTask, recoveryCase.TargetId, RecoveryReason.RobotTaskUnknown,
            CancellationToken.None);
        Assert.NotNull(existing);
        Assert.Equal(recoveryCase.Id, existing!.Id);

        // 不同原因或已结案的目标可以再建新案例（语义不同）。
        var otherReason = await repository.FindOpenCaseForTargetAsync(
            RecoveryTargetKind.PickTask, recoveryCase.TargetId, RecoveryReason.HeldByRobotStalled,
            CancellationToken.None);
        Assert.Null(otherReason);

        var openCases = await repository.ReadOpenCasesAsync(CancellationToken.None);
        Assert.Single(openCases);
    }

    [Fact]
    public async Task Version_conflict_rejects_stale_updates()
    {
        var repository = _provider.GetRequiredService<IRecoveryRepository>();
        var recoveryCase = NewCase();
        await repository.CreateCaseAsync(recoveryCase, Cursor(1), CancellationToken.None);
        var persisted = (await repository.FindCaseAsync(recoveryCase.Id, CancellationToken.None))!;
        var staleVersion = persisted.Version;
        // 先持有 stale 内存快照（Open 状态），再提交结案。
        var staleCase = persisted.CloneSnapshot();
        persisted.Resolve(RecoveryVerdict.ConfirmedPlaced, "operator", "committed", DateTimeOffset.UtcNow);
        await repository.UpdateCaseAsync(persisted, staleVersion, Cursor(2), CancellationToken.None);

        // 用旧版本旧快照再提交一次结案 → 乐观锁拒绝（WI-RCV-007）。
        staleCase.Cancel(DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<DomainRuleException>(async () =>
            await repository.UpdateCaseAsync(staleCase, staleVersion, Cursor(3), CancellationToken.None));
    }

    private static RecoveryCase NewCase() =>
        RecoveryCase.Open(
            Guid.NewGuid(), RecoveryTargetKind.PickTask, Guid.NewGuid().ToString("D"), "BOX-RCV-1",
            RecoveryReason.RobotTaskUnknown, "pick dispatch outcome unknown", DateTimeOffset.UtcNow);

    private static RuntimeEventCursor Cursor(long sequence) =>
        new("recovery-test-epoch", sequence + 500, sequence);
}
