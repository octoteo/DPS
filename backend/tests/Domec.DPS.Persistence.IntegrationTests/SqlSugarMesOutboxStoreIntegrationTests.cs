using Domec.DPS.Application.Production;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Domec.DPS.Persistence.SqlSugar.Production;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using SystemPath = System.IO.Path;

namespace Domec.DPS.Persistence.IntegrationTests;

/// <summary>
/// Challenger M2.2 实证检验：
/// 真实 SQLite 数据库（WAL 模式）环境下 SqlSugarMesOutboxStore 持久化与事务发件箱完整生命周期测试。
/// </summary>
public sealed class SqlSugarMesOutboxStoreIntegrationTests : IAsyncLifetime
{
    private readonly string _directory = SystemPath.Combine(
        SystemPath.GetTempPath(),
        "Domec.DPS.Tests.MesOutbox",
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

    private async Task<(IMesOutboxStore Store, ISqlSugarClient Client)> CreateStoreAsync()
    {
        var dbPath = SystemPath.Combine(_directory, $"production-mes-{Guid.NewGuid():N}.db");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = dbPath,
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        var provider = services.BuildServiceProvider(validateScopes: true);

        // 执行 0001 ~ 0033 数据库迁移
        var migrator = provider.GetRequiredService<IBusinessDatabaseMigrator>();
        await migrator.MigrateAsync(CancellationToken.None);

        _provider = provider;
        return (provider.GetRequiredService<IMesOutboxStore>(), provider.GetRequiredService<ISqlSugarClient>());
    }

    private static long Scalar(ISqlSugarClient client, string sql)
    {
        var result = client.Ado.GetString(sql);
        return long.Parse(result ?? "0", System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task SqlSugarMesOutboxStore_EnqueueAsync_PersistsRecordInRealSqliteTable()
    {
        // Arrange
        var (store, client) = await CreateStoreAsync();
        var now = DateTimeOffset.UtcNow;
        var evt = MesOutboxEvent.CreateWeightReport("BOX-TEST-001", "{\"gross\":12.5}", now);

        // Act: 插入发件箱
        await store.EnqueueAsync(evt, CancellationToken.None);

        // Assert 1: 通过原生 SQL 验证记录落盘在 mes_outbox_events 表中
        var count = Scalar(client, "SELECT COUNT(*) FROM mes_outbox_events WHERE id = '" + evt.Id + "';");
        Assert.Equal(1, count);

        // Assert 2: 验证表字段字段值与约束
        var dt = client.Ado.GetDataTable("SELECT event_type, aggregate_id, status, retry_count, last_error FROM mes_outbox_events WHERE id = '" + evt.Id + "';");
        Assert.Single(dt.Rows);
        Assert.Equal("WeightReport", dt.Rows[0]["event_type"]?.ToString());
        Assert.Equal("BOX-TEST-001", dt.Rows[0]["aggregate_id"]?.ToString());
        Assert.Equal("Pending", dt.Rows[0]["status"]?.ToString());
        Assert.Equal("0", dt.Rows[0]["retry_count"]?.ToString());
        Assert.True(dt.Rows[0].IsNull("last_error") || string.IsNullOrEmpty(dt.Rows[0]["last_error"]?.ToString()));
    }

    [Fact]
    public async Task SqlSugarMesOutboxStore_FetchPendingAsync_FiltersByNextRetryAtAndSortsCorrectly()
    {
        // Arrange
        var (store, _) = await CreateStoreAsync();
        var now = DateTimeOffset.UtcNow;

        var due1 = MesOutboxEvent.CreateWeightReport("BOX-DUE-1", "{}", now.AddSeconds(-10));
        var due2 = MesOutboxEvent.CreateWeightReport("BOX-DUE-2", "{}", now.AddSeconds(-5));
        var future = MesOutboxEvent.CreateWeightReport("BOX-FUTURE", "{}", now.AddMinutes(5));

        await store.EnqueueAsync(due2, CancellationToken.None);
        await store.EnqueueAsync(future, CancellationToken.None);
        await store.EnqueueAsync(due1, CancellationToken.None);

        // Act: 拉取截至当前时间 now 的未决事件
        var pending = await store.FetchPendingAsync(batchSize: 10, asOf: now, CancellationToken.None);

        // Assert: 只有 due1 与 due2 被检索到，且严格按 NextRetryAt 升序排列
        Assert.Equal(2, pending.Count);
        Assert.Equal("BOX-DUE-1", pending[0].AggregateId);
        Assert.Equal("BOX-DUE-2", pending[1].AggregateId);
    }

    [Fact]
    public async Task SqlSugarMesOutboxStore_MarkSucceededAsync_UpdatesStatusAndProcessedAtInSqlite()
    {
        // Arrange
        var (store, client) = await CreateStoreAsync();
        var now = DateTimeOffset.UtcNow;
        var evt = MesOutboxEvent.CreatePalletReport("PALLET-001", "{}", now);
        await store.EnqueueAsync(evt, CancellationToken.None);

        // Act: 标记成功
        var processedAt = now.AddSeconds(2);
        await store.MarkSucceededAsync(evt.Id, processedAt, CancellationToken.None);

        // Assert 1: 原生 SQL 查询 status = Succeeded 且 processed_at 有值
        var dt = client.Ado.GetDataTable("SELECT status, processed_at FROM mes_outbox_events WHERE id = '" + evt.Id + "';");
        Assert.Single(dt.Rows);
        Assert.Equal("Succeeded", dt.Rows[0]["status"]?.ToString());
        Assert.False(dt.Rows[0].IsNull("processed_at"));

        // Assert 2: FetchPendingAsync 不再返回已完成的事件
        var pending = await store.FetchPendingAsync(10, now.AddDays(1), CancellationToken.None);
        Assert.Empty(pending);
    }

    [Fact]
    public async Task SqlSugarMesOutboxStore_MarkFailedAsync_HandlesRetryAndDeadLetterTransitions()
    {
        // Arrange
        var (store, client) = await CreateStoreAsync();
        var now = DateTimeOffset.UtcNow;
        var evt = MesOutboxEvent.CreateWeightReport("BOX-FAIL-01", "{}", now);
        await store.EnqueueAsync(evt, CancellationToken.None);

        // Act 1: 标记普通失败（非死信，安排 10 秒后重试）
        var nextRetryAt = now.AddSeconds(10);
        await store.MarkFailedAsync(evt.Id, retryCount: 1, nextRetryAt, "HTTP 503 Service Unavailable", isDeadLetter: false, CancellationToken.None);

        // Assert 1: 状态仍为 Pending，重试计数为 1，记录了错误信息
        var dt1 = client.Ado.GetDataTable("SELECT status, retry_count, last_error, next_retry_at FROM mes_outbox_events WHERE id = '" + evt.Id + "';");
        Assert.Equal("Pending", dt1.Rows[0]["status"]?.ToString());
        Assert.Equal("1", dt1.Rows[0]["retry_count"]?.ToString());
        Assert.Contains("503", dt1.Rows[0]["last_error"]?.ToString());
        var storedNextRetryAt = dt1.Rows[0]["next_retry_at"]?.ToString();
        var queryAsOf = nextRetryAt.AddSeconds(1).ToString("O");
        Assert.True(string.Compare(storedNextRetryAt, queryAsOf, StringComparison.Ordinal) <= 0,
            $"stored: '{storedNextRetryAt}', queryAsOf: '{queryAsOf}'");

        // asOf 为 now 时不可拉取，asOf 超过 nextRetryAt 时可拉取
        var pendingBefore = await store.FetchPendingAsync(10, now, CancellationToken.None);
        Assert.Empty(pendingBefore);
        var pendingAfter = await store.FetchPendingAsync(10, nextRetryAt.AddSeconds(1), CancellationToken.None);
        Assert.Single(pendingAfter);

        // Act 2: 达到最大重试次数，转入死信 DeadLetter
        await store.MarkFailedAsync(evt.Id, retryCount: 10, nextRetryAt.AddSeconds(60), "Exceeded max retries", isDeadLetter: true, CancellationToken.None);

        // Assert 2: 状态变为 DeadLetter，且未来时间永远不再被 FetchPendingAsync 拉取
        var dt2 = client.Ado.GetDataTable("SELECT status, retry_count FROM mes_outbox_events WHERE id = '" + evt.Id + "';");
        Assert.Equal("DeadLetter", dt2.Rows[0]["status"]?.ToString());
        Assert.Equal("10", dt2.Rows[0]["retry_count"]?.ToString());

        var pendingDead = await store.FetchPendingAsync(10, DateTimeOffset.UtcNow.AddYears(1), CancellationToken.None);
        Assert.Empty(pendingDead);
    }

    [Fact]
    public async Task SqlSugarMesOutboxStore_ConcurrentOperations_SurvivesHighLoadWithoutSqliteLockErrors()
    {
        // Arrange: 并发压测 50 个事件的插入与状态更新
        var (store, client) = await CreateStoreAsync();
        var now = DateTimeOffset.UtcNow;
        const int totalCount = 50;

        // 并发入队
        var tasks = Enumerable.Range(1, totalCount).Select(i =>
        {
            var evt = MesOutboxEvent.CreateWeightReport($"BOX-CONC-{i:D3}", $"{{\"index\":{i}}}", now);
            return store.EnqueueAsync(evt, CancellationToken.None);
        });

        await Task.WhenAll(tasks);

        // 原生校验全部入盘
        var count = Scalar(client, "SELECT COUNT(*) FROM mes_outbox_events;");
        Assert.Equal(totalCount, count);

        // 批量拉取并部分标记成功、部分标记失败
        var pending = await store.FetchPendingAsync(totalCount, now.AddSeconds(1), CancellationToken.None);
        Assert.Equal(totalCount, pending.Count);

        var updateTasks = pending.Select((evt, idx) =>
        {
            if (idx % 2 == 0)
            {
                return store.MarkSucceededAsync(evt.Id, DateTimeOffset.UtcNow, CancellationToken.None);
            }
            else
            {
                return store.MarkFailedAsync(evt.Id, 1, DateTimeOffset.UtcNow.AddSeconds(30), "Transient Error", false, CancellationToken.None);
            }
        });

        await Task.WhenAll(updateTasks);

        var succeededCount = Scalar(client, "SELECT COUNT(*) FROM mes_outbox_events WHERE status = 'Succeeded';");
        Assert.Equal(25, succeededCount);
    }
}
