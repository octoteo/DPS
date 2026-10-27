using System.Collections.Generic;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Domec.DPS.Persistence.SqlSugar.Alarms;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SqlSugar;
using SystemPath = System.IO.Path;

namespace Domec.DPS.Persistence.IntegrationTests;

/// <summary>
/// 报警存储持久化测试：Raise 幂等、Find、ListActive 过滤 Reset、乐观版本推进。
/// </summary>
public sealed class SqlSugarAlarmStoreTests : IAsyncLifetime
{
    private readonly string _directory = SystemPath.Combine(
        SystemPath.GetTempPath(),
        "Domec.DPS.Tests.Alarms",
        Guid.NewGuid().ToString("N"));

    private IServiceProvider _provider = default!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }

        await Task.CompletedTask;
    }

    private async Task<(IAlarmStore Store, ISqlSugarClient Client)> CreateAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = SystemPath.Combine(_directory, $"production-{Guid.NewGuid():N}.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        var provider = services.BuildServiceProvider(validateScopes: true);
        await provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);
        _provider = provider;
        return (provider.GetRequiredService<IAlarmStore>(), provider.GetRequiredService<ISqlSugarClient>());
    }

    private static DateTimeOffset Now => new(2026, 9, 5, 6, 0, 0, TimeSpan.Zero);

    private static readonly string[] ExpectedTwoAlarmIds = ["ALM-A", "ALM-B"];

    private static readonly string[] TestColumns =
    [
        "alarm_id", "code", "severity", "message", "source", "raised_at",
        "acknowledged_at", "acknowledged_by", "reset_at", "reset_by", "state", "version",
    ];

    private static AlarmRecord ActiveAlarm(string id, string code = "SideEffectUnknown") => new(
        id, code, "Critical", "Dispatch outcome unknown: no detail", "PLC-01",
        Now, null, null, null, null, AlarmStates.Active, 1);

    private static RuntimeEventCursor Cursor(long seq) => new("alarm-test", seq, seq);
    private static long Scalar(ISqlSugarClient client, string sql)
    {
        var result = client.Ado.GetString(sql);
        return long.Parse(result ?? "0", System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task RaiseThenFindReturnsTheActiveAlarm()
    {
        var (store, _) = await CreateAsync();
        await store.RaiseAsync(ActiveAlarm("ALM-1"), Cursor(1), CancellationToken.None);

        var found = await store.FindAsync("ALM-1", CancellationToken.None);

        Assert.NotNull(found);
        Assert.Equal(AlarmStates.Active, found!.State);
        Assert.Equal(1, found.Version);
        Assert.Equal("PLC-01", found.Source);
    }

    [Fact]
    public async Task RaiseIsIdempotentByAlarmId()
    {
        var (store, client) = await CreateAsync();
        await store.RaiseAsync(ActiveAlarm("ALM-DUP"), Cursor(1), CancellationToken.None);
        await store.RaiseAsync(ActiveAlarm("ALM-DUP"), Cursor(2), CancellationToken.None);

        Assert.Equal(1, Scalar(client, "SELECT COUNT(*) FROM alarms WHERE alarm_id = 'ALM-DUP';"));
    }

    [Fact]
    public async Task AcknowledgeThenResetAdvancesStateAndVersion()
    {
        var (store, _) = await CreateAsync();
        await store.RaiseAsync(ActiveAlarm("ALM-2"), Cursor(1), CancellationToken.None);
        var alarm = (await store.FindAsync("ALM-2", CancellationToken.None))!;

        var acknowledged = alarm with
        {
            State = AlarmStates.Acknowledged,
            AcknowledgedAt = Now.AddMinutes(1),
            AcknowledgedBy = "operator-1",
            Version = alarm.Version + 1,
        };
        await store.UpdateAsync(acknowledged, alarm.Version, Cursor(2), CancellationToken.None);

        var reset = acknowledged with
        {
            State = AlarmStates.Reset,
            ResetAt = Now.AddMinutes(2),
            ResetBy = "operator-1",
            Version = acknowledged.Version + 1,
        };
        await store.UpdateAsync(reset, acknowledged.Version, Cursor(3), CancellationToken.None);

        var final = (await store.FindAsync("ALM-2", CancellationToken.None))!;
        Assert.Equal(AlarmStates.Reset, final.State);
        Assert.Equal(3, final.Version);
        Assert.Equal("operator-1", final.ResetBy);
    }

    [Fact]
    public async Task UpdateWithStaleVersionThrows()
    {
        var (store, _) = await CreateAsync();
        await store.RaiseAsync(ActiveAlarm("ALM-3"), Cursor(1), CancellationToken.None);
        var alarm = (await store.FindAsync("ALM-3", CancellationToken.None))!;

        var acknowledged = alarm with { State = AlarmStates.Acknowledged, Version = alarm.Version + 1 };
        await store.UpdateAsync(acknowledged, alarm.Version, Cursor(2), CancellationToken.None);

        // 使用过期版本再次更新 → 无行受影响，抛出并发冲突。
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.UpdateAsync(acknowledged, alarm.Version, Cursor(3), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task ListActiveIncludesActiveAndAcknowledgedButExcludesReset()
    {
        var (store, _) = await CreateAsync();
        await store.RaiseAsync(ActiveAlarm("ALM-A"), Cursor(1), CancellationToken.None);
        await store.RaiseAsync(ActiveAlarm("ALM-B"), Cursor(2), CancellationToken.None);
        await store.RaiseAsync(ActiveAlarm("ALM-C"), Cursor(3), CancellationToken.None);

        var b = (await store.FindAsync("ALM-B", CancellationToken.None))!;
        await store.UpdateAsync(
            b with { State = AlarmStates.Acknowledged, Version = b.Version + 1 },
            b.Version, Cursor(4), CancellationToken.None);
        var c = (await store.FindAsync("ALM-C", CancellationToken.None))!;
        await store.UpdateAsync(
            c with { State = AlarmStates.Reset, ResetAt = Now, Version = c.Version + 1 },
            c.Version, Cursor(5), CancellationToken.None);

        var active = await store.ListActiveAsync(50, CancellationToken.None);

        Assert.Equal(
            ExpectedTwoAlarmIds.Order(StringComparer.Ordinal),
            active.Select(item => item.AlarmId).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task QueryHistoryAsyncReturnsFilteredResults()
    {
        var (store, _) = await CreateAsync();
        await store.RaiseAsync(ActiveAlarm("ALM-H1", "ERR-01") with { Severity = "Critical", Source = "ROBOT-A" }, Cursor(1), CancellationToken.None);
        await store.RaiseAsync(ActiveAlarm("ALM-H2", "WARN-02") with { Severity = "Warning", Source = "ROBOT-B" }, Cursor(2), CancellationToken.None);
        await store.RaiseAsync(ActiveAlarm("ALM-H3", "INFO-03") with { Severity = "Info", Source = "ROBOT-A" }, Cursor(3), CancellationToken.None);

        // 1. 过滤 Severity = Critical
        var res1 = await store.QueryHistoryAsync(new AlarmHistoryQuery(Severity: "Critical"), CancellationToken.None);
        Assert.Single(res1);
        Assert.Equal("ALM-H1", res1[0].AlarmId);

        // 2. 过滤 Source = ROBOT-A
        var res2 = await store.QueryHistoryAsync(new AlarmHistoryQuery(Source: "ROBOT-A"), CancellationToken.None);
        Assert.Equal(2, res2.Count);
        Assert.Contains(res2, x => x.AlarmId == "ALM-H1");
        Assert.Contains(res2, x => x.AlarmId == "ALM-H3");

        // 3. 关键词过滤 "WARN"
        var res3 = await store.QueryHistoryAsync(new AlarmHistoryQuery(Keyword: "WARN"), CancellationToken.None);
        Assert.Single(res3);
        Assert.Equal("ALM-H2", res3[0].AlarmId);

        // 4. Limit 测试
        var res4 = await store.QueryHistoryAsync(new AlarmHistoryQuery(Limit: 2), CancellationToken.None);
        Assert.Equal(2, res4.Count);

        // 5. 时间范围过滤测试（确保 SqlSugar 正确翻译 CompareTo）
        var res5 = await store.QueryHistoryAsync(new AlarmHistoryQuery(StartTime: Now.AddMinutes(-10), EndTime: Now.AddMinutes(10)), CancellationToken.None);
        Assert.Equal(3, res5.Count);
    }

    [Fact]
    public async Task RaiseAfterResetReactivatesTheAlarm()
    {
        var (store, _) = await CreateAsync();
        await store.RaiseAsync(ActiveAlarm("ALM-RE-1"), Cursor(1), CancellationToken.None);
        var alarm = (await store.FindAsync("ALM-RE-1", CancellationToken.None))!;
        Assert.Equal(AlarmStates.Active, alarm.State);
        Assert.Equal(1, alarm.Version);

        // 复位至 Reset
        var ack = alarm with { State = AlarmStates.Acknowledged, Version = alarm.Version + 1 };
        await store.UpdateAsync(ack, alarm.Version, Cursor(2), CancellationToken.None);
        var reset = ack with { State = AlarmStates.Reset, ResetAt = Now, ResetBy = "op", Version = ack.Version + 1 };
        await store.UpdateAsync(reset, ack.Version, Cursor(3), CancellationToken.None);

        var finalReset = (await store.FindAsync("ALM-RE-1", CancellationToken.None))!;
        Assert.Equal(AlarmStates.Reset, finalReset.State);
        Assert.Equal(3, finalReset.Version);

        // 同一点位再次发生报警 -> 必须重新激活为 Active，版本推进
        await store.RaiseAsync(ActiveAlarm("ALM-RE-1", "ERR-REOCCUR") with { Message = "故障二次复发" }, Cursor(4), CancellationToken.None);
        var reactivated = (await store.FindAsync("ALM-RE-1", CancellationToken.None))!;

        Assert.Equal(AlarmStates.Active, reactivated.State);
        Assert.Equal(4, reactivated.Version);
        Assert.Equal("故障二次复发", reactivated.Message);
        Assert.Null(reactivated.ResetAt);
        Assert.Null(reactivated.ResetBy);
    }
}
