using System.Diagnostics;
using System.Globalization;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Persistence.SqlSugar.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Persistence.IntegrationTests;

/// <summary>
/// 验证 SQLite WAL + BusyTimeout + Single Writer 假设下的锁竞争、WAL checkpoint 行为。
///
/// 锁竞争测试使用 Private cache（Microsoft.Data.Sqlite 默认）以验证 WAL 模式的固有并发特性
/// （读不阻塞写、写事务串行化、BusyTimeout 行为）。Shared cache 模式下 SQLite 使用表级锁，
/// 不体现 WAL 的并发优势。数据库文件由 SqlSugar（AddDpsPersistence）创建并迁移，
/// 保持与生产一致的 schema 和 PRAGMA 配置。
///
/// Microsoft.Data.Sqlite 9.0+ 的 BeginTransactionAsync() 默认执行 BEGIN IMMEDIATE（获取 RESERVED 锁），
/// 因此并发写事务会通过 busy_timeout 串行化。busy_timeout 通过连接字符串的 Default Timeout 控制
/// （与生产 SqlSugar 配置一致：Default Timeout={BusyTimeoutSeconds}）。
/// </summary>
public sealed class SqliteLockContentionTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Domec.DPS.Tests.LockContention",
        Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        // 测试失败时可能仍有连接被后台线程持有；先清空连接池，再尝试删除目录。
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
                // 后台线程可能仍持有文件句柄；忽略删除失败，由操作系统在 temp 目录清理时回收。
            }
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task WalMode_SlowWriteTransactionDoesNotBlockConcurrentRead()
    {
        var dbPath = await CreateMigratedDatabaseAsync(busyTimeoutSeconds: 5);
        var connectionString = BuildConnectionString(dbPath);

        // Seed a row that the reader can find.
        await using (var seed = new SqliteConnection(connectionString))
        {
            await seed.OpenAsync();
            await ExecuteNonQueryAsync(seed, InsertCommandRecordSql(
                "00000000-0000-0000-0000-000000000001", "reader-seed", "Unknown", 1));
        }

        // Open a long-running write transaction and keep it open (simulating a slow writer).
        // BeginTransactionAsync() executes BEGIN IMMEDIATE, acquiring a RESERVED lock.
        await using var writer = new SqliteConnection(connectionString);
        await writer.OpenAsync();
        await using var writeTx = await writer.BeginTransactionAsync();
        await using (var insertCmd = writer.CreateCommand())
        {
            insertCmd.Transaction = (SqliteTransaction)writeTx;
            insertCmd.CommandText = InsertCommandRecordSql(
                "00000000-0000-0000-0000-000000000099", "writer-pending", "Unknown", 1);
            await insertCmd.ExecuteNonQueryAsync();
        }

        // Reader must succeed immediately while the write transaction is still open (WAL snapshot isolation).
        // In WAL mode, readers read from a snapshot and do not conflict with the RESERVED lock held by the writer.
        var readStopwatch = Stopwatch.StartNew();
        await using var reader = new SqliteConnection(connectionString);
        await reader.OpenAsync();
        await using var readCmd = reader.CreateCommand();
        readCmd.CommandText =
            "SELECT COUNT(*) FROM command_records WHERE command_id = '00000000-0000-0000-0000-000000000001';";
        var count = Convert.ToInt32(await readCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
        readStopwatch.Stop();

        Assert.Equal(1, count);
        // Reader should return well below the configured BusyTimeout (5s); use a generous bound.
        Assert.True(readStopwatch.ElapsedMilliseconds < 1000,
            $"Reader took {readStopwatch.ElapsedMilliseconds}ms; expected non-blocking read under WAL.");

        await writeTx.RollbackAsync();
    }

    [Fact]
    public async Task ConcurrentWrites_SecondWriterWaitsWithinBusyTimeoutAndSucceeds()
    {
        var dbPath = await CreateMigratedDatabaseAsync(busyTimeoutSeconds: 5);
        var connectionString = BuildConnectionString(dbPath, defaultTimeoutSeconds: 5);

        var firstWriterStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstWriterRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var firstWriterTask = Task.Run(async () =>
        {
            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = (SqliteTransaction)transaction;
                cmd.CommandText = InsertCommandRecordSql(
                    "00000000-0000-0000-0000-0000000000a1", "first-writer", "Unknown", 1);
                await cmd.ExecuteNonQueryAsync();
            }

            firstWriterStarted.SetResult(true);
            await firstWriterRelease.Task;
            await transaction.CommitAsync();
        });

        await firstWriterStarted.Task;

        // Schedule the first writer's release after a short delay so the second writer observes contention.
        // The second writer's BeginTransactionAsync (BEGIN IMMEDIATE) will block on the RESERVED lock
        // held by the first writer, then succeed once the first writer commits.
        var releaseDelayMs = 300;
        var releaseTask = Task.Run(async () =>
        {
            await Task.Delay(releaseDelayMs);
            firstWriterRelease.SetResult(true);
        });

        var secondWriterStopwatch = Stopwatch.StartNew();
        await using var secondConnection = new SqliteConnection(connectionString);
        await secondConnection.OpenAsync();
        // BeginTransactionAsync executes BEGIN IMMEDIATE; this blocks until the first writer commits.
        await using var secondTransaction = await secondConnection.BeginTransactionAsync();
        await using (var cmd = secondConnection.CreateCommand())
        {
            cmd.Transaction = (SqliteTransaction)secondTransaction;
            cmd.CommandText = InsertCommandRecordSql(
                "00000000-0000-0000-0000-0000000000a2", "second-writer", "Unknown", 1);
            await cmd.ExecuteNonQueryAsync();
        }

        await secondTransaction.CommitAsync();
        secondWriterStopwatch.Stop();

        await releaseTask;
        await firstWriterTask;

        // The second writer must have waited for the first to commit but well under BusyTimeout (5s).
        Assert.True(secondWriterStopwatch.ElapsedMilliseconds >= releaseDelayMs / 2,
            $"Second writer finished in {secondWriterStopwatch.ElapsedMilliseconds}ms; expected to wait for the first writer.");
        Assert.True(secondWriterStopwatch.ElapsedMilliseconds < 5000,
            $"Second writer exceeded BusyTimeout: {secondWriterStopwatch.ElapsedMilliseconds}ms.");

        // Both rows persisted.
        Assert.Equal(2, await CountRowsAsync(connectionString, "command_records"));
    }

    [Fact]
    public async Task BusyTimeout_Exceeded_ThrowsSqliteBusyInsteadOfWaitingForever()
    {
        var dbPath = await CreateMigratedDatabaseAsync(busyTimeoutSeconds: 5);
        // Use a 1-second BusyTimeout for the second writer (Default Timeout is in seconds).
        var shortTimeoutConnectionString = BuildConnectionString(dbPath, defaultTimeoutSeconds: 1);

        var firstWriterStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstWriterRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var firstWriterTask = Task.Run(async () =>
        {
            await using var connection = new SqliteConnection(BuildConnectionString(dbPath, defaultTimeoutSeconds: 5));
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = (SqliteTransaction)transaction;
                cmd.CommandText = InsertCommandRecordSql(
                    "00000000-0000-0000-0000-0000000000b1", "blocking-writer", "Unknown", 1);
                await cmd.ExecuteNonQueryAsync();
            }

            firstWriterStarted.SetResult(true);
            await firstWriterRelease.Task;
            await transaction.CommitAsync();
        });

        await firstWriterStarted.Task;

        // Second writer uses a deliberately short BusyTimeout (1s); the first writer stays open.
        var secondStopwatch = Stopwatch.StartNew();
        var exception = await Assert.ThrowsAsync<SqliteException>(async () =>
        {
            await using var connection = new SqliteConnection(shortTimeoutConnectionString);
            await connection.OpenAsync();
            // BeginTransactionAsync executes BEGIN IMMEDIATE; this blocks on the RESERVED lock
            // and fails with SQLITE_BUSY after the configured BusyTimeout (1s).
            await using var transaction = await connection.BeginTransactionAsync();
            await using var cmd = connection.CreateCommand();
            cmd.Transaction = (SqliteTransaction)transaction;
            cmd.CommandText = InsertCommandRecordSql(
                "00000000-0000-0000-0000-0000000000b2", "blocked-writer", "Unknown", 1);
            await cmd.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
        });
        secondStopwatch.Stop();

        // SqliteErrorCode 5 == SQLITE_BUSY; 6 == SQLITE_LOCKED. Both are explicit lock-contention signals
        // returned by SQLite instead of blocking forever.
        Assert.True(
            exception.SqliteErrorCode == 5 || exception.SqliteErrorCode == 6,
            $"Expected SQLITE_BUSY (5) or SQLITE_LOCKED (6), got {exception.SqliteErrorCode}: {exception.Message}");

        // The wait should respect the configured 1-second BusyTimeout (with reasonable scheduler slack).
        Assert.True(secondStopwatch.ElapsedMilliseconds >= 800,
            $"Second writer failed after only {secondStopwatch.ElapsedMilliseconds}ms; expected to wait at least the BusyTimeout.");
        Assert.True(secondStopwatch.ElapsedMilliseconds < 5000,
            $"Second writer waited {secondStopwatch.ElapsedMilliseconds}ms; expected to fail near the configured BusyTimeout.");

        firstWriterRelease.SetResult(true);
        await firstWriterTask;

        // Only the first writer's row should be persisted.
        Assert.Equal(1, await CountRowsAsync(BuildConnectionString(dbPath), "command_records"));
    }

    [Fact]
    public async Task SingleWriter_SerializesConcurrentWritesWithoutConflict()
    {
        var dbPath = await CreateMigratedDatabaseAsync(busyTimeoutSeconds: 5);
        var connectionString = BuildConnectionString(dbPath);

        // Single Writer 是 Runtime 层的契约：所有写入必须经过单一所有者串行化。
        // 这里用 SemaphoreSlim(1,1) 模拟 Runtime 的 CommandExecutionQueue / ProductionCoordinator 串行化语义，
        // 验证 Persistence 层在串行写入下不会出现并发冲突或丢失更新。
        using var singleWriter = new SemaphoreSlim(1, 1);
        const int parallelWriters = 8;
        var writeIds = Enumerable.Range(1, parallelWriters)
            .Select(i => $"00000000-0000-0000-0000-{i:d12}")
            .ToArray();

        var results = await Task.WhenAll(writeIds.Select(async id =>
        {
            await singleWriter.WaitAsync();
            try
            {
                await using var connection = new SqliteConnection(connectionString);
                await connection.OpenAsync();
                await using var transaction = await connection.BeginTransactionAsync();
                await using var cmd = connection.CreateCommand();
                cmd.Transaction = (SqliteTransaction)transaction;
                cmd.CommandText = InsertCommandRecordSql(id, $"payload-{id}", "Unknown", 1);
                await cmd.ExecuteNonQueryAsync();
                await transaction.CommitAsync();
                return true;
            }
            finally
            {
                singleWriter.Release();
            }
        }));

        Assert.All(results, Assert.True);
        Assert.Equal(parallelWriters, await CountRowsAsync(connectionString, "command_records"));

        // Verify all rows are present exactly once.
        await using (var verify = new SqliteConnection(connectionString))
        {
            await verify.OpenAsync();
            foreach (var id in writeIds)
            {
                await using var cmd = verify.CreateCommand();
                cmd.CommandText =
                    "SELECT COUNT(*) FROM command_records WHERE command_id = $id;";
                cmd.Parameters.AddWithValue("$id", id);
                var count = Convert.ToInt32(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
                Assert.Equal(1, count);
            }
        }
    }

    [Fact]
    public async Task WalCheckpoint_HeavyWritesProduceWalFileWithNonZeroSize()
    {
        var dbPath = await CreateMigratedDatabaseAsync(busyTimeoutSeconds: 5);
        var connectionString = BuildConnectionString(dbPath);
        await DisableAutoCheckpointAsync(connectionString);

        const int rowCount = 500;
        await using (var connection = new SqliteConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            for (var i = 0; i < rowCount; i++)
            {
                await using var cmd = connection.CreateCommand();
                cmd.Transaction = (SqliteTransaction)transaction;
                cmd.CommandText = InsertCommandRecordSql(
                    $"00000000-0000-0000-0000-{i + 1:d12}", $"payload-{i}", "Unknown", 1);
                await cmd.ExecuteNonQueryAsync();
            }

            await transaction.CommitAsync();
        }

        var walPath = dbPath + "-wal";
        Assert.True(File.Exists(walPath), "WAL file should exist after heavy writes.");
        var walLength = new FileInfo(walPath).Length;
        Assert.True(walLength > 0, $"WAL file size should be > 0 after {rowCount} inserts, got {walLength} bytes.");
        Assert.Equal(rowCount, await CountRowsAsync(connectionString, "command_records"));
    }

    [Fact]
    public async Task WalCheckpoint_TruncateReclaimsWalFile()
    {
        var dbPath = await CreateMigratedDatabaseAsync(busyTimeoutSeconds: 5);
        var connectionString = BuildConnectionString(dbPath);
        await DisableAutoCheckpointAsync(connectionString);

        const int rowCount = 300;
        await using (var connection = new SqliteConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            for (var i = 0; i < rowCount; i++)
            {
                await using var cmd = connection.CreateCommand();
                cmd.Transaction = (SqliteTransaction)transaction;
                cmd.CommandText = InsertCommandRecordSql(
                    $"00000000-0000-0000-0000-{i + 1:d12}", $"payload-{i}", "Unknown", 1);
                await cmd.ExecuteNonQueryAsync();
            }

            await transaction.CommitAsync();
        }

        var walPath = dbPath + "-wal";
        Assert.True(File.Exists(walPath));
        var walLengthBefore = new FileInfo(walPath).Length;
        Assert.True(walLengthBefore > 0, "WAL must have content before checkpoint.");

        // PRAGMA wal_checkpoint(TRUNCATE) forces a complete checkpoint and truncates the WAL file to zero bytes.
        await using (var connection = new SqliteConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await cmd.ExecuteNonQueryAsync();
        }

        var walLengthAfter = new FileInfo(walPath).Length;
        Assert.True(walLengthAfter == 0,
            $"WAL file should be truncated to 0 bytes; before={walLengthBefore}, after={walLengthAfter}.");

        // Data integrity: rows must remain readable after the checkpoint.
        Assert.Equal(rowCount, await CountRowsAsync(connectionString, "command_records"));
    }

    [Fact]
    public async Task WalCheckpoint_ShortTransactionsDoNotGrowWalUnbounded()
    {
        var dbPath = await CreateMigratedDatabaseAsync(busyTimeoutSeconds: 5);
        var connectionString = BuildConnectionString(dbPath);
        await DisableAutoCheckpointAsync(connectionString);

        var walPath = dbPath + "-wal";
        const int batchCount = 10;
        const int rowsPerBatch = 50;
        long maxObservedWalSize = 0;

        for (var batch = 0; batch < batchCount; batch++)
        {
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var transaction = await connection.BeginTransactionAsync();
                for (var i = 0; i < rowsPerBatch; i++)
                {
                    var globalIndex = batch * rowsPerBatch + i + 1;
                    await using var cmd = connection.CreateCommand();
                    cmd.Transaction = (SqliteTransaction)transaction;
                    cmd.CommandText = InsertCommandRecordSql(
                        $"00000000-0000-0000-0000-{globalIndex:d12}", $"payload-{globalIndex}", "Unknown", 1);
                    await cmd.ExecuteNonQueryAsync();
                }

                await transaction.CommitAsync();
            }

            // Periodic TRUNCATE checkpoint simulates Runtime's checkpoint discipline.
            await using (var checkpointConnection = new SqliteConnection(connectionString))
            {
                await checkpointConnection.OpenAsync();
                await using var cmd = checkpointConnection.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await cmd.ExecuteNonQueryAsync();
            }

            if (File.Exists(walPath))
            {
                maxObservedWalSize = Math.Max(maxObservedWalSize, new FileInfo(walPath).Length);
            }
        }

        // With periodic TRUNCATE checkpoints, the WAL must remain bounded well under a few MB.
        Assert.True(maxObservedWalSize < 2 * 1024 * 1024,
            $"WAL grew to {maxObservedWalSize} bytes; expected bounded growth under periodic TRUNCATE checkpoint.");
        Assert.Equal(batchCount * rowsPerBatch, await CountRowsAsync(connectionString, "command_records"));
    }

    [Fact]
    public async Task WalCheckpoint_IntegrityCheckPassesAfterCheckpoint()
    {
        var dbPath = await CreateMigratedDatabaseAsync(busyTimeoutSeconds: 5);
        var connectionString = BuildConnectionString(dbPath);
        await DisableAutoCheckpointAsync(connectionString);

        const int rowCount = 200;
        await using (var connection = new SqliteConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            for (var i = 0; i < rowCount; i++)
            {
                await using var cmd = connection.CreateCommand();
                cmd.Transaction = (SqliteTransaction)transaction;
                cmd.CommandText = InsertCommandRecordSql(
                    $"00000000-0000-0000-0000-{i + 1:d12}", $"payload-{i}", "Unknown", 1);
                await cmd.ExecuteNonQueryAsync();
            }

            await transaction.CommitAsync();
        }

        // Force a TRUNCATE checkpoint, then verify integrity.
        await using (var connection = new SqliteConnection(connectionString))
        {
            await connection.OpenAsync();
            await using (var checkpointCmd = connection.CreateCommand())
            {
                checkpointCmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await checkpointCmd.ExecuteNonQueryAsync();
            }

            await using var integrityCmd = connection.CreateCommand();
            integrityCmd.CommandText = "PRAGMA integrity_check;";
            var integrity = Convert.ToString(
                await integrityCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            Assert.Equal("ok", integrity);

            await using var journalCmd = connection.CreateCommand();
            journalCmd.CommandText = "PRAGMA journal_mode;";
            var journalMode = Convert.ToString(
                await journalCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            Assert.Equal("wal", journalMode ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        }

        Assert.Equal(rowCount, await CountRowsAsync(connectionString, "command_records"));
    }

    private async Task<string> CreateMigratedDatabaseAsync(int busyTimeoutSeconds)
    {
        var dbPath = Path.Combine(_directory, $"dps-{Guid.NewGuid():N}.db");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Persistence:Dps:DatabasePath"] = dbPath,
                ["Persistence:Dps:BusyTimeoutSeconds"] = busyTimeoutSeconds.ToString(
                    CultureInfo.InvariantCulture),
            })
            .Build();
        var services = new ServiceCollection();
        services.AddDpsPersistence(configuration);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await provider.GetRequiredService<IBusinessDatabaseMigrator>().MigrateAsync(CancellationToken.None);

        // Drop the SqlSugar pooled connection so subsequent direct SqliteConnection usage sees a clean state.
        SqliteConnection.ClearAllPools();
        return dbPath;
    }

    private static string BuildConnectionString(string dbPath, int defaultTimeoutSeconds = 5) =>
        // Private cache (Microsoft.Data.Sqlite default) preserves WAL's concurrent-reader semantics.
        // Default Timeout (seconds) maps to SQLite busy_timeout (ms), matching the production SqlSugar
        // configuration: Default Timeout={BusyTimeoutSeconds}. Pooling=True matches production as well.
        $"Data Source={dbPath};Pooling=True;Default Timeout={defaultTimeoutSeconds}";

    private static async Task DisableAutoCheckpointAsync(string connectionString)
    {
        // PRAGMA wal_autocheckpoint=0 disables the automatic PASSIVE checkpoint that SQLite runs
        // when WAL reaches ~1000 frames or when the last connection closes. This lets the test
        // observe WAL growth deterministically and control checkpoint timing explicitly.
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await SetPragmaAsync(connection, "wal_autocheckpoint", 0);
    }

    private static async Task SetPragmaAsync(SqliteConnection connection, string name, int value)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA {name}={value};";
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task ExecuteNonQueryAsync(SqliteConnection connection, string sql)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<int> CountRowsAsync(string connectionString, string tableName)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {tableName};";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    private static string InsertCommandRecordSql(string commandId, string payload, string status, int version) =>
        $$"""
        INSERT INTO command_records(
            command_id, command_type, payload_json, payload_hash, actor_user_id,
            correlation_id, reason, expected_version, status, version, created_at,
            updated_at, failure_code, failure_detail)
        VALUES (
            '{{commandId}}', 'System.Ping', '{"payload":"{{payload}}"}', 'HASH', 'lock-test-user',
            'correlation-{{commandId}}', NULL, NULL, '{{status}}', {{version}},
            '2026-08-14T00:00:00.0000000+00:00', '2026-08-14T00:00:00.0000000+00:00', NULL, NULL);
        """;
}
