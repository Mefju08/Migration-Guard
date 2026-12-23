using System.Data.Common;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Containers;
using MySqlConnector;

namespace MigrationGuard.LockLab;

/// <summary>
/// MySQL commits DDL by itself, so nothing can be read from an open transaction. Instead the server is asked for
/// the lightest <c>ALGORITHM</c> and <c>LOCK</c> it accepts for the statement; it rejects the ones it cannot
/// honor. Locks on another table than the altered one are observed while an open transaction holds the statement up.
/// </summary>
internal sealed partial class MySqlLab : Lab
{
    /// <summary>How the matrix explains the measurement.</summary>
    public const string Method = """
        MySQL commits a schema change by itself, so there is no open transaction to look into. The lab adds `ALGORITHM` and `LOCK`
        clauses to the statement, starting with the lightest; the server rejects what it cannot do, so the first pair it accepts is
        the result. `LOCK=NONE` and `ALGORITHM=INSTANT` let others read and write, `LOCK=SHARED` lets them only read. The lock on a
        parent table is read from `performance_schema`. A rewrite shows as a new table id or tablespace, growing work as bytes
        that InnoDB wrote or logged.

        Not in the table: any of these statements can also need an exclusive metadata lock for a moment, for which it waits until
        open transactions end while others wait behind it
        ([MySQL documentation](https://dev.mysql.com/doc/refman/8.4/en/innodb-online-ddl-performance.html)).

        The tables use the character set `utf8mb4`. Whether a longer `varchar` needs a copy depends on its length in bytes, so the
        limit is different for other character sets.
        """;

    /// <summary>Limits for the bytes written for 40 times the rows; see <see cref="Grows"/>.</summary>
    private const int ConstantBelow = 3;
    private const int GrowsAbove = 5;

    /// <summary>From the lightest. INSTANT takes no LOCK clause.</summary>
    private static readonly (string Algorithm, string? Lock)[] Variants =
    [
        ("INSTANT", null), ("INPLACE", "NONE"), ("INPLACE", "SHARED"), ("COPY", "SHARED"), ("INPLACE", "EXCLUSIVE"), ("COPY", "EXCLUSIVE"),
    ];

    private readonly IContainer _container;
    private readonly string _connectionString;
    private readonly MySqlConnection _observer;

    private MySqlLab(IContainer container, string connectionString, MySqlConnection observer) =>
        (_container, _connectionString, _observer) = (container, connectionString, observer);

    public override string ServerVersion => _observer.ServerVersion;

    public static async Task<MySqlLab> StartAsync(string version)
    {
        (IContainer container, string connectionString) = await StartServerAsync(version);
        connectionString += ";IgnoreCommandTransaction=true";
        var observer = new MySqlConnection(connectionString);
        await observer.OpenAsync();
        return new MySqlLab(container, connectionString, observer);
    }

    public static async Task<(IContainer Container, string ConnectionString)> StartServerAsync(string version)
    {
        IContainer container = await LabContainer.StartAsync(
            $"mysql:{version}", 3306, "/var/lib/mysql",
            new Dictionary<string, string> { ["MYSQL_ROOT_PASSWORD"] = LabContainer.Password, ["MYSQL_DATABASE"] = "lab" },
            // Dirty pages are written at once, so that writing them later does not count as work of the statement.
            ["--innodb-max-dirty-pages-pct=0", "--innodb-max-dirty-pages-pct-lwm=0", "--innodb-flush-log-at-trx-commit=0", "--sync-binlog=0"]);

        string connectionString =
            $"Server={container.Hostname};Port={container.GetMappedPublicPort(3306)};User ID=root;" +
            $"Password={LabContainer.Password};Database=lab;Pooling=false";
        await LabContainer.WaitForAsync(async () =>
        {
            await using var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync();
        });
        return (container, connectionString);
    }

    public override async ValueTask DisposeAsync()
    {
        await _observer.DisposeAsync();
        await _container.DisposeAsync();
    }

    protected override async Task<StepResult> MeasureAsync(StepRun run)
    {
        if (run.Variant is not null)
            throw new NotSupportedException($"{run.Case.Id}: variants are applied only on PostgreSQL.");

        string sql = run.Step.Statements.Single().Text;
        IReadOnlyList<TableLock> locks = await LocksAsync(run, sql);
        Sample small = await SampleAsync(run, sql, SmallTable);
        Sample large = await SampleAsync(run, sql, LargeTable);
        if (small.Rewritten != large.Rewritten)
            throw new InvalidOperationException($"{run.Case.Id}: the rewrite depends on the table size.");

        // The server also writes for reasons of its own. That only adds bytes, so growing work has to show in
        // the smallest of several samples.
        long bytesWritten = large.BytesWritten;
        for (int i = 0; i < 2 && bytesWritten >= ConstantBelow * small.BytesWritten; i++)
            bytesWritten = Math.Min(bytesWritten, (await SampleAsync(run, sql, LargeTable)).BytesWritten);

        return new StepResult
        {
            Sql = run.Step.Statements,
            Locks = locks,
            RewritesTable = large.Rewritten,
            WorkGrowsWithTable = Grows(run.Case.Id, small.BytesWritten, bytesWritten),
            BreaksPreviousVersion = large.BreaksPreviousVersion,
        };
    }

    // A client-side failure, such as a lost connection, has no SQLSTATE.
    protected override string? RejectionOf(DbException error) =>
        error is MySqlException { SqlState: not null } rejected ? $"{rejected.Number}: {rejected.Message}" : null;

    /// <summary>A change of metadata writes about as much for 40 times the rows; an index build or a copy of
    /// the table writes at least ten times as much. Anything in between is not a result.</summary>
    private static bool Grows(string caseId, long small, long large) =>
        ((double)large / small) switch
        {
            < ConstantBelow => false,
            > GrowsAbove => true,
            _ => throw new InvalidOperationException($"{caseId}: cannot tell whether the work grows ({small} and {large} bytes written)."),
        };

    private async Task<Sample> SampleAsync(StepRun run, string sql, int rows)
    {
        await PrepareAsync(run, rows);
        await WaitUntilAsync("dirty pages to be written", async () => await StatusAsync("Innodb_buffer_pool_pages_dirty") == 0);

        string? before = await TableIdAsync("orders");
        long written = await WrittenAsync();
        await using MySqlConnection migration = await ConnectAsync();
        await ExecuteStepAsync(migration, sql);
        written = await WrittenAsync() - written;

        // Without a table of that name it was dropped or renamed, and neither writes a new one.
        string? after = await TableIdAsync("orders");
        bool? breaks = run.Case.PreviousVersionQuery is { } query ? await FailsAsync(migration, query) : null;
        return new Sample(written, after is not null && after != before, breaks);
    }

    private async Task<IReadOnlyList<TableLock>> LocksAsync(StepRun run, string sql)
    {
        var locks = new List<TableLock>();
        if (ChangesOrders().IsMatch(sql))
        {
            (string algorithm, string? tableLock) = await LightestVariantAsync(run, sql);
            locks.Add(new TableLock(
                "orders",
                tableLock is null ? $"ALGORITHM={algorithm}" : $"ALGORITHM={algorithm}, LOCK={tableLock}",
                BlocksReads: tableLock is "EXCLUSIVE",
                BlocksWrites: tableLock is "SHARED" or "EXCLUSIVE"));
        }
        else if (sql.StartsWith("DROP TABLE `orders`", StringComparison.Ordinal))
        {
            locks.Add(await MomentaryLockAsync(run, sql, "orders"));
        }

        if (ReferencesCustomers().Match(sql) is { Success: true } key)
        {
            locks.Add(sql.StartsWith("CREATE TABLE", StringComparison.Ordinal)
                ? await MomentaryLockAsync(run, sql, "customers")
                : await LockWhileCopyingAsync(run, sql, child: key.Groups["child"].Value, "customers"));
        }

        return locks;
    }

    private async Task<(string Algorithm, string? Lock)> LightestVariantAsync(StepRun run, string sql)
    {
        // ALTER TABLE takes the clauses after a comma, CREATE INDEX and DROP INDEX without one.
        string separator = sql.StartsWith("ALTER", StringComparison.Ordinal) ? ", " : " ";
        await PrepareAsync(run, SmallTable); // once: a refused variant leaves the table as it was
        foreach ((string algorithm, string? tableLock) in Variants)
        {
            string withClauses = sql + $"{separator}ALGORITHM={algorithm}{(tableLock is null ? "" : $"{separator}LOCK={tableLock}")}";
            try
            {
                await ExecuteStepAsync(_observer, withClauses);
                return (algorithm, tableLock);
            }
            catch (StepRejectedException rejected) when (NotThisVariant().IsMatch(rejected.Message))
            {
                // Not this one; try the next heavier variant.
            }
        }

        throw new InvalidOperationException($"MySQL accepts no ALGORITHM and LOCK for: {sql}");
    }

    /// <summary>
    /// The lock a statement keeps on the parent while it copies the child. A read of the child that stays open
    /// stops the statement right after the copying, when it still holds every lock.
    /// </summary>
    private async Task<TableLock> LockWhileCopyingAsync(StepRun run, string sql, string child, string parent)
    {
        await PrepareAsync(run, SmallTable);
        return await WhileHeldUpAsync(sql, $"SELECT COUNT(*) FROM {child}", $"""
            object_name = '{child}' AND lock_type = 'EXCLUSIVE' AND lock_status = 'PENDING'
            """, async owner =>
            {
                List<string> modes = await ColumnAsync(_observer, $"""
                    SELECT lock_type FROM performance_schema.metadata_locks
                    WHERE object_schema = 'lab' AND object_name = '{parent}' AND lock_status = 'GRANTED' AND owner_thread_id = {owner}
                    """);
                // An upgradable lock lets others read and write; what counts is the one next to it, if any.
                string mode = modes.FirstOrDefault(m => m != "SHARED_UPGRADABLE") ?? modes.First();
                return new TableLock(
                    parent, $"{mode} metadata lock",
                    await IsBlockedAsync($"SELECT 1 FROM {parent} LIMIT 1"),
                    await IsBlockedAsync($"UPDATE {parent} SET id = id WHERE id = 1"));
            });
    }

    /// <summary>The lock of a statement that works on no rows of the table: it waits for open transactions, is
    /// granted, and is released at once, because the statement commits by itself.</summary>
    private async Task<TableLock> MomentaryLockAsync(StepRun run, string sql, string table)
    {
        await PrepareAsync(run, SmallTable);
        return await WhileHeldUpAsync(sql, $"UPDATE {table} SET id = id WHERE id = 1", $"""
            object_name = '{table}' AND lock_status = 'PENDING'
            """, async owner =>
            {
                string mode = await ScalarAsync<string>(_observer, $"""
                    SELECT lock_type FROM performance_schema.metadata_locks
                    WHERE object_schema = 'lab' AND object_name = '{table}' AND lock_status = 'PENDING' AND owner_thread_id = {owner}
                    """);
                return new TableLock(table, $"{mode} metadata lock, momentary", BlocksReads: false, BlocksWrites: false);
            });
    }

    /// <summary>Runs the statement against a transaction that stays open, looks at it once the metadata lock
    /// described by <paramref name="waitingFor"/> appears, and lets it finish.</summary>
    private async Task<TableLock> WhileHeldUpAsync(
        string sql, string openTransaction, string waitingFor, Func<long, Task<TableLock>> observe)
    {
        await using MySqlConnection holder = await ConnectAsync();
        await using MySqlTransaction open = await holder.BeginTransactionAsync();
        await ExecuteAsync(holder, openTransaction);

        await using MySqlConnection migration = await ConnectAsync();
        long owner = (long)await ScalarAsync<ulong>(migration, "SELECT PS_CURRENT_THREAD_ID()");
        Task running = ExecuteStepAsync(migration, sql);
        await WaitUntilAsync($"'{sql}' to wait for the open transaction", async () =>
            running.IsCompleted || await ScalarAsync<long>(_observer, $"""
                SELECT COUNT(*) FROM performance_schema.metadata_locks
                WHERE object_schema = 'lab' AND owner_thread_id = {owner} AND {waitingFor}
                """) > 0);
        if (running.IsCompleted)
        {
            await running;
            throw new InvalidOperationException($"'{sql}' did not wait for the open transaction, so it was not observed.");
        }

        TableLock observed = await observe(owner);
        await open.CommitAsync();
        await running;
        return observed;
    }

    private async Task<bool> IsBlockedAsync(string sql)
    {
        await using MySqlConnection application = await ConnectAsync();
        await ExecuteAsync(application, "SET lock_wait_timeout = 1");
        try
        {
            await ExecuteAsync(application, sql);
            return false;
        }
        catch (MySqlException error) when (error.ErrorCode == MySqlErrorCode.LockWaitTimeout)
        {
            return true;
        }
    }

    private static async Task<bool> FailsAsync(MySqlConnection connection, string query)
    {
        try
        {
            await ExecuteAsync(connection, query);
            return false;
        }
        catch (MySqlException error) when (error.ErrorCode is MySqlErrorCode.BadFieldError or MySqlErrorCode.NoSuchTable)
        {
            return true;
        }
    }

    private Task<string?> TableIdAsync(string table) => ScalarAsync<string?>(_observer,
        $"SELECT CONCAT(table_id, '/', space) FROM information_schema.innodb_tables WHERE name = 'lab/{table}'");

    /// <summary>A schema change writes its pages itself. Changed rows reach the disk later, but the redo log grows with
    /// them at once.</summary>
    private async Task<long> WrittenAsync() =>
        await StatusAsync("Innodb_data_written") + await StatusAsync("Innodb_redo_log_current_lsn");

    private async Task<long> StatusAsync(string name) => long.Parse(await ScalarAsync<string>(_observer,
        $"SELECT variable_value FROM performance_schema.global_status WHERE variable_name = '{name}'"));

    private async Task<MySqlConnection> ConnectAsync()
    {
        var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private async Task PrepareAsync(StepRun run, int rows)
    {
        await ExecuteAsync(_observer, $"""
            SET SESSION cte_max_recursion_depth = 100000, foreign_key_checks = 0;
            DROP TABLE IF EXISTS purchases, order_notes, note_kinds, orders, customers;
            SET SESSION foreign_key_checks = 1;
            CREATE TABLE customers (id int PRIMARY KEY);
            INSERT INTO customers WITH RECURSIVE r(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM r WHERE n < 100) SELECT n FROM r;
            CREATE TABLE orders (
              id int PRIMARY KEY, code int NOT NULL, note varchar(100), status varchar(50) NOT NULL, quantity int NOT NULL,
              customer_id int NOT NULL, total decimal(10,2) NOT NULL, KEY ix_orders_quantity (quantity)) CHARACTER SET utf8mb4;
            INSERT INTO orders
              WITH RECURSIVE r(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM r WHERE n < {rows})
              SELECT n, n, CONCAT('note ', n), 'new', n, n % 100 + 1, 1.5 FROM r;
            """);
        foreach (LabStatement statement in run.Before.SelectMany(step => step.Statements))
            await ExecuteAsync(_observer, statement.Text);
    }

    [GeneratedRegex(@"\A(ALTER TABLE `?orders`? |CREATE (UNIQUE )?INDEX .* ON `?orders`? |DROP INDEX .* ON `?orders`?\z)")]
    private static partial Regex ChangesOrders();

    /// <summary>"ALGORITHM or LOCK is not supported", without and with a reason.</summary>
    [GeneratedRegex(@"\A(1845|1846): ")]
    private static partial Regex NotThisVariant();

    [GeneratedRegex(@"\A(ALTER|CREATE) TABLE `(?<child>\w+)` .*REFERENCES `customers`")]
    private static partial Regex ReferencesCustomers();

    private sealed record Sample(long BytesWritten, bool Rewritten, bool? BreaksPreviousVersion);
}
