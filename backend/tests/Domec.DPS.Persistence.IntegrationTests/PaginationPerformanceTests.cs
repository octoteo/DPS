using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Domec.DPS.Application.Auditing;
using Domec.DPS.Application.Materials;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Xunit.Abstractions;

namespace Domec.DPS.Persistence.IntegrationTests;

/// <summary>
///     Pagination performance benchmarks for the two read-heavy projections
///     exposed by the persistence layer (Material master data and Command
///     Audit).  Each scenario seeds 10 000 rows, then samples first / middle
///     / last page latency across multiple iterations and records P50 / P95 /
///     P99 to <see cref="ITestOutputHelper" />.
///     No hard latency assertions are made because results are hardware
///     dependent; the benchmarks instead assert that:
///       1. pagination is server-side (page size is enforced by the server,
///          not the client);
///       2. the query planner picks the expected covering index.
/// </summary>
public sealed class PaginationPerformanceTests : IAsyncLifetime
{
    private const int SeedRowCount = 10_000;
    private const int PageSize = 50;
    private const int WarmupIterations = 3;
    private const int SampleIterations = 20;

    private readonly ITestOutputHelper _output;
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Tests.Pagination",
        Guid.NewGuid().ToString("N"));

    public PaginationPerformanceTests(ITestOutputHelper output) => _output = output;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task MaterialPaginationOverTenThousandRecordsUsesIndexAndStaysServerPaged()
    {
        await using var provider = CreateProvider();
        await provider.GetRequiredService<IBusinessDatabaseMigrator>()
            .MigrateAsync(CancellationToken.None);
        var database = provider.GetRequiredService<ISqlSugarClient>();

        SeedMaterials(database);
        var repository = provider.GetRequiredService<IMaterialRepository>();

        var total = CountMaterials(database);
        Assert.Equal(SeedRowCount, total);

        var lastPage = (int)Math.Ceiling((double)SeedRowCount / PageSize);
        var middlePage = lastPage / 2;
        var pages = new[] { 1, middlePage, lastPage };

        foreach (var page in pages)
        {
            await WarmupAsync(() => repository.ReadPageAsync(
                new MaterialQuery(page, PageSize, null, null, null), CancellationToken.None));
        }

        var report = new StringBuilder();
        report.AppendLine();
        report.AppendLine(CultureInfo.InvariantCulture,
            $"=== Material pagination benchmark (10K rows, page size = {PageSize}) ===");

        foreach (var page in pages)
        {
            var latencies = new double[SampleIterations];
            MaterialPage? lastPageResult = null;
            for (var i = 0; i < SampleIterations; i++)
            {
                var sw = Stopwatch.StartNew();
                lastPageResult = await repository.ReadPageAsync(
                    new MaterialQuery(page, PageSize, null, null, null), CancellationToken.None);
                sw.Stop();
                latencies[i] = sw.Elapsed.TotalMilliseconds;
            }

            Assert.NotNull(lastPageResult);
            Assert.Equal(SeedRowCount, lastPageResult.Total);
            Assert.Equal(page, lastPageResult.Page);
            Assert.Equal(PageSize, lastPageResult.PageSize);
            Assert.True(lastPageResult.Items.Count <= PageSize,
                $"Page {page} returned {lastPageResult.Items.Count} items, exceeding page size {PageSize}.");

            var expectedCount = page == lastPage
                ? SeedRowCount - (PageSize * (lastPage - 1))
                : PageSize;
            Assert.Equal(expectedCount, lastPageResult.Items.Count);

            var (p50, p95, p99) = Percentiles(latencies);
            report.AppendLine(CultureInfo.InvariantCulture,
                $"  page {page,4}: items={lastPageResult.Items.Count,2} " +
                $"P50={p50:F3}ms P95={p95:F3}ms P99={p99:F3}ms " +
                $"min={latencies.Min():F3}ms max={latencies.Max():F3}ms");
        }

        var planText = ExplainQueryPlan(database,
            """
            SELECT material_id, code, code_normalized, name, kind, status,
                   length_mm, width_mm, height_mm, unit_of_measure, barcode, gtin,
                   tare_weight_kg, enabled_for_palletizing, notes, version, created_at, updated_at
            FROM materials
            ORDER BY code_normalized ASC
            LIMIT 50 OFFSET 0;
            """);
        Assert.Contains("ux_materials_code_normalized", planText, StringComparison.OrdinalIgnoreCase);

        report.AppendLine(CultureInfo.InvariantCulture, $"  EXPLAIN QUERY PLAN: {planText}");
        _output.WriteLine(report.ToString());
    }

    [Fact]
    public async Task CommandAuditPaginationOverTenThousandRecordsUsesIndexAndStaysServerPaged()
    {
        await using var provider = CreateProvider();
        await provider.GetRequiredService<IBusinessDatabaseMigrator>()
            .MigrateAsync(CancellationToken.None);
        var database = provider.GetRequiredService<ISqlSugarClient>();

        SeedCommandRecords(database);
        var reader = provider.GetRequiredService<ICommandAuditReader>();

        var total = CountCommandRecords(database);
        Assert.Equal(SeedRowCount, total);

        var lastPage = (int)Math.Ceiling((double)SeedRowCount / PageSize);
        var middlePage = lastPage / 2;
        var pages = new[] { 1, middlePage, lastPage };

        foreach (var page in pages)
        {
            await WarmupAsync(() => reader.ReadPageAsync(page, PageSize, CancellationToken.None));
        }

        var report = new StringBuilder();
        report.AppendLine();
        report.AppendLine(CultureInfo.InvariantCulture,
            $"=== Command Audit pagination benchmark (10K rows, page size = {PageSize}) ===");

        foreach (var page in pages)
        {
            var latencies = new double[SampleIterations];
            CommandAuditPage? lastPageResult = null;
            for (var i = 0; i < SampleIterations; i++)
            {
                var sw = Stopwatch.StartNew();
                lastPageResult = await reader.ReadPageAsync(page, PageSize, CancellationToken.None);
                sw.Stop();
                latencies[i] = sw.Elapsed.TotalMilliseconds;
            }

            Assert.NotNull(lastPageResult);
            Assert.Equal(SeedRowCount, lastPageResult.Total);
            Assert.Equal(page, lastPageResult.Page);
            Assert.Equal(PageSize, lastPageResult.PageSize);
            Assert.True(lastPageResult.Items.Count <= PageSize,
                $"Page {page} returned {lastPageResult.Items.Count} items, exceeding page size {PageSize}.");

            var expectedCount = page == lastPage
                ? SeedRowCount - (PageSize * (lastPage - 1))
                : PageSize;
            Assert.Equal(expectedCount, lastPageResult.Items.Count);

            var (p50, p95, p99) = Percentiles(latencies);
            report.AppendLine(CultureInfo.InvariantCulture,
                $"  page {page,4}: items={lastPageResult.Items.Count,2} " +
                $"P50={p50:F3}ms P95={p95:F3}ms P99={p99:F3}ms " +
                $"min={latencies.Min():F3}ms max={latencies.Max():F3}ms");
        }

        var planText = ExplainQueryPlan(database,
            """
            SELECT command_id, command_type, status, actor_user_id, reason, expected_version,
                   version, created_at, updated_at, correlation_id, failure_code
            FROM command_records
            ORDER BY updated_at DESC, command_id DESC
            LIMIT 50 OFFSET 0;
            """);
        Assert.Contains("ix_command_records_audit_updated", planText, StringComparison.OrdinalIgnoreCase);

        report.AppendLine(CultureInfo.InvariantCulture, $"  EXPLAIN QUERY PLAN: {planText}");
        _output.WriteLine(report.ToString());
    }

    // -----------------------------------------------------------------------
    // Seeding helpers - use a non-recursive digits CTE so SQLite does not
    // hit the default recursion limit and the insert stays a single round
    // trip.  Mirrors the seed strategy in SqlSugarCommandAuditReaderTests.
    // -----------------------------------------------------------------------

    private static void SeedMaterials(ISqlSugarClient database)
    {
        database.Ado.ExecuteCommand(
            """
            WITH digits(value) AS (
                VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9)
            ), sequence(value) AS (
                SELECT d3.value * 1000 + d2.value * 100 + d1.value * 10 + d0.value
                FROM digits d0
                CROSS JOIN digits d1
                CROSS JOIN digits d2
                CROSS JOIN digits d3
            )
            INSERT INTO materials(
                material_id, code, code_normalized, name, kind, status,
                length_mm, width_mm, height_mm, unit_of_measure, barcode, gtin,
                tare_weight_kg, enabled_for_palletizing, notes, version, created_at, updated_at)
            SELECT
                printf('00000000-0000-0000-0000-%012d', value),
                printf('MAT-%05d', value),
                printf('MAT-%05d', value),
                printf('Material %d', value),
                'FinishedGoods', 'Active',
                NULL, NULL, NULL, 'ea', NULL, NULL,
                NULL, 0, NULL, 1,
                '2026-01-01T00:00:00.0000000+00:00',
                '2026-01-01T00:00:00.0000000+00:00'
            FROM sequence;
            """);
    }

    private static void SeedCommandRecords(ISqlSugarClient database)
    {
        database.Ado.ExecuteCommand(
            """
            WITH digits(value) AS (
                VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9)
            ), sequence(value) AS (
                SELECT d3.value * 1000 + d2.value * 100 + d1.value * 10 + d0.value
                FROM digits d0
                CROSS JOIN digits d1
                CROSS JOIN digits d2
                CROSS JOIN digits d3
            )
            INSERT INTO command_records(
                command_id, command_type, payload_json, payload_hash, actor_user_id,
                correlation_id, reason, expected_version, status, version, created_at,
                updated_at, failure_code, failure_detail)
            SELECT
                printf('00000000-0000-0000-0000-%012d', value),
                'System.Ping', '{"ping":true}', 'HASH', 'pagination-bench-user',
                printf('correlation-%d', value), NULL, NULL, 'Completed', 3,
                '2026-01-01T00:00:00.0000000+00:00',
                strftime('%Y-%m-%dT%H:%M:%fZ', '2026-01-01T00:00:00Z', printf('+%d seconds', value)),
                NULL, NULL
            FROM sequence;
            """);
    }

    // -----------------------------------------------------------------------
    // Query helpers
    // -----------------------------------------------------------------------

    private static int CountMaterials(ISqlSugarClient database) =>
        database.Ado.GetInt("SELECT COUNT(*) FROM materials;");

    private static int CountCommandRecords(ISqlSugarClient database) =>
        database.Ado.GetInt("SELECT COUNT(*) FROM command_records;");

    private static string ExplainQueryPlan(ISqlSugarClient database, string sql)
    {
        var plan = database.Ado.GetDataTable("EXPLAIN QUERY PLAN " + sql);
        return string.Join(
            ' ',
            plan.Rows.Cast<DataRow>().Select(row => row["detail"]?.ToString()));
    }

    private static async Task WarmupAsync<T>(Func<ValueTask<T>> action)
    {
        for (var i = 0; i < WarmupIterations; i++)
        {
            await action();
        }
    }

    private static (double P50, double P95, double P99) Percentiles(double[] latencies)
    {
        var sorted = latencies.OrderBy(x => x).ToArray();
        return (Percentile(sorted, 0.50), Percentile(sorted, 0.95), Percentile(sorted, 0.99));
    }

    private static double Percentile(double[] sortedLatencies, double percentile)
    {
        if (sortedLatencies.Length == 0)
        {
            return 0;
        }

        var rank = percentile * (sortedLatencies.Length - 1);
        var lower = (int)Math.Floor(rank);
        var upper = (int)Math.Ceiling(rank);
        if (lower == upper)
        {
            return sortedLatencies[lower];
        }

        var weight = rank - lower;
        return (sortedLatencies[lower] * (1 - weight)) + (sortedLatencies[upper] * weight);
    }

    private ServiceProvider CreateProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = Path.Combine(_directory, "dps.db"),
                ["Persistence:Dps:BusyTimeoutSeconds"] = "5",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        return services.BuildServiceProvider(validateScopes: true);
    }
}
