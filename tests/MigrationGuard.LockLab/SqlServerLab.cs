using System.Data.Common;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;

namespace MigrationGuard.LockLab;

/// <summary>
/// SQL Server keeps the locks of a schema change until the transaction ends, so a step runs in an open transaction and
/// other connections look at it, as on PostgreSQL. That says nothing about an index build or an online operation, which
/// takes its strongest lock only for a moment or lets others in while it works; those are watched while they run.
/// </summary>
internal sealed partial class SqlServerLab : Lab
{
    /// <summary>How the matrix explains the measurement.</summary>
    public const string Method = """
        The migration runs in an open transaction, where SQL Server keeps the locks of a schema change. A second connection reads
        `sys.dm_tran_locks`, a third one tries to read and to write. An index build and an operation with `ONLINE = ON` are also
        watched while they run on a larger table: *Reads* and *Writes* then say whether most attempts got through during the
        work. **Whatever they say, the lock in the table is held from the end of the operation until the transaction commits**, and
        it stops others, after an index build even reads. Only a statement outside of a transaction releases it when it is done.
        Work that grows shows as pages read from the table. A rewrite shows as log records for every row or as new storage for
        the table.

        Every version was measured in an edition with the features of Enterprise and in one without them, which the rows call
        *Enterprise* and *Standard*: Developer and Express for 2017 to 2022, Enterprise Developer and Standard Developer for 2025.
        The paid Standard edition before 2025 and Azure SQL were not measured. The operations run on one processor (`MAXDOP = 1`).
        """;

    public const string Enterprise = "enterprise";
    public const string Standard = "standard";
    public static readonly string[] Editions = [Enterprise, Standard];

    /// <summary>What an operation outside of a transaction leaves behind.</summary>
    private const string Released = "released when done";

    private const int WatchedTable = 200_000;
    private const int WatchedTableGrowth = 4;
    private const int WatchAttempts = 3;

    /// <summary>Connections that keep reading, and as many that keep writing, on every locked table.</summary>
    private const int Applications = 4;

    /// <summary>Limits for log bytes per additional row; see <see cref="Rewrites"/>.</summary>
    private const int NoRecordPerRowBelow = 10;
    private const int RecordPerRowAbove = 40;

    private const int LockRequestTimeout = 1222;
    private const int DeadlockVictim = 1205;
    private const int InvalidColumn = 207;
    private const int InvalidObject = 208;

    private static readonly string[] Tables = ["orders", "customers"];

    private readonly IContainer _container;
    private readonly string _connectionString;
    private readonly SqlConnection _observer;

    private SqlServerLab(IContainer container, string connectionString, SqlConnection observer, string edition)
    {
        (_container, _connectionString, _observer) = (container, connectionString, observer);
        ServerVersion = $"{observer.ServerVersion}, {edition}";
    }

    public override string ServerVersion { get; }

    public static async Task<SqlServerLab> StartAsync(LabServer server)
    {
        (IContainer container, string connectionString) = await StartServerAsync(server);
        var observer = new SqlConnection(connectionString);
        await observer.OpenAsync();
        return new SqlServerLab(container, connectionString, observer, await EditionAsync(observer));
    }

    public static async Task<(IContainer Container, string ConnectionString)> StartServerAsync(LabServer server)
    {
        IContainer container = await LabContainer.StartAsync(
            $"mcr.microsoft.com/mssql/server:{server.Version}-latest", 1433, inMemory: null,
            new Dictionary<string, string>
            {
                ["ACCEPT_EULA"] = "Y",
                ["MSSQL_PID"] = ProductOf(server),
                ["MSSQL_SA_PASSWORD"] = LabContainer.Password,
                ["MSSQL_MEMORY_LIMIT_MB"] = "2048",
            },
            command: []);

        // No pooling: the counters of a session include what it did before.
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = $"{container.Hostname},{container.GetMappedPublicPort(1433)}",
            UserID = "sa",
            Password = LabContainer.Password,
            TrustServerCertificate = true,
            Pooling = false,
            ConnectTimeout = 5,
        };
        await LabContainer.WaitForAsync(async () =>
        {
            await using var master = new SqlConnection(connection.ConnectionString);
            await master.OpenAsync();
            await ExecuteAsync(master, "IF DB_ID('lab') IS NULL CREATE DATABASE lab");
        });

        connection.InitialCatalog = "lab";
        connection.ConnectTimeout = 30;
        await using var lab = new SqlConnection(connection.ConnectionString);
        await lab.OpenAsync();
        // Statistics would be read from the table in the middle of a measurement.
        await ExecuteAsync(lab, """
            ALTER DATABASE lab SET RECOVERY SIMPLE;
            ALTER DATABASE lab SET AUTO_CREATE_STATISTICS OFF;
            ALTER DATABASE lab SET AUTO_UPDATE_STATISTICS OFF;
            ALTER DATABASE SCOPED CONFIGURATION SET MAXDOP = 1;
            """);

        const int EnterpriseEngine = 3;
        bool isEnterprise = await ScalarAsync<int>(lab, "SELECT CAST(SERVERPROPERTY('EngineEdition') AS int)") == EnterpriseEngine;
        if (isEnterprise != (server.Edition == Enterprise))
            throw new InvalidOperationException($"SQL Server {server} started as {await EditionAsync(lab)}.");
        return (container, connection.ConnectionString);
    }

    /// <summary>The free edition with the features of the paid one. Before 2025 there is none like Standard, and Express
    /// has no online operations either.</summary>
    private static string ProductOf(LabServer server) => (server.Edition, server.Major) switch
    {
        (Enterprise, >= 2025) => "EnterpriseDeveloper",
        (Standard, >= 2025) => "StandardDeveloper",
        (Enterprise, _) => "Developer",
        (Standard, _) => "Express",
        _ => throw new ArgumentException($"SQL Server {server} has no edition to measure."),
    };

    private static Task<string> EditionAsync(SqlConnection connection) =>
        ScalarAsync<string>(connection, "SELECT CAST(SERVERPROPERTY('Edition') AS nvarchar(128))");

    public override async ValueTask DisposeAsync()
    {
        await _observer.DisposeAsync();
        await _container.DisposeAsync();
    }

    protected override string? RejectionOf(DbException error) =>
        error is SqlException rejected && IsRejection(rejected.Number, rejected.Class) ? $"{rejected.Number}: {rejected.Errors[0].Message}" : null;

    /// <summary>A timeout and a lost connection are reported by the client, with a negative number or a higher class. A
    /// deadlock and an expired lock timeout come from the server, but they are about the other connections of the lab.</summary>
    internal static bool IsRejection(int number, byte errorClass) =>
        errorClass <= 16 && number is > 0 and not (LockRequestTimeout or DeadlockVictim);

    protected override async Task<StepResult> MeasureAsync(StepRun run)
    {
        if (run.Variant is not null)
            throw new NotSupportedException($"{run.Case.Id}: variants are applied only on PostgreSQL.");

        Sample small = await SampleAsync(run, SmallTable);
        Sample large = await SampleAsync(run, LargeTable);

        // One entry per statement with work that grows: the locks others met during that work.
        var during = new List<IReadOnlyList<TableLock>>();
        bool rewrites = false, reads = false;
        for (int i = 0; i < run.Step.Statements.Count; i++)
        {
            bool rewritesTable = Rewrites(run.Case.Id, small.Statements[i], large.Statements[i]);
            bool readsEveryRow = ReadsEveryRow(run.Case.Id, large.Statements[i].PagesRead, large.SmallestIndex);
            rewrites |= rewritesTable;
            reads |= readsEveryRow;
            if (!rewritesTable && !readsEveryRow)
                continue;

            if (!LetsOthersInMeanwhile().IsMatch(run.Step.Statements[i].Text))
                during.Add(large.Statements[i].Locks);
            else if (await WatchAsync(run, i, large.Statements[i].Locks) is { } watched)
                during.Add(watched);
            else
                return new StepResult { Sql = run.Step.Statements }; // not measured
        }

        IReadOnlyList<TableLock> atTheEnd = large.Statements[^1].Locks;
        return new StepResult
        {
            Sql = run.Step.Statements,
            Locks =
            [
                .. atTheEnd.Select(l => new TableLock(
                    l.Table,
                    run.Step.OutsideTransaction ? Released : l.Mode,
                    BlocksReads: Blocks(l, d => d.BlocksReads),
                    BlocksWrites: Blocks(l, d => d.BlocksWrites))),
            ],
            ReadsEveryRow = reads,
            RewritesTable = rewrites,
            WorkGrowsWithTable = reads || rewrites,
            BreaksPreviousVersion = large.BreaksPreviousVersion,
        };

        bool Blocks(TableLock held, Func<TableLock, bool> blocks) => during.Count == 0
            ? blocks(held)
            : during.Any(locks => locks.Any(l => l.Table == held.Table && blocks(l)));
    }

    /// <summary>An online operation copies the table to new storage. Any other rewrite changes the rows where they are,
    /// which writes a log record for each of them, while an index build in the simple recovery model logs only whole
    /// pages.</summary>
    internal static bool Rewrites(string caseId, StatementSample small, StatementSample large)
    {
        if (small.NewStorage != large.NewStorage)
            throw new InvalidOperationException($"{caseId}: the rewrite depends on the table size.");

        long perRow = (large.LogBytes - small.LogBytes) / (LargeTable - SmallTable);
        return large.NewStorage || perRow switch
        {
            < NoRecordPerRowBelow => false,
            > RecordPerRowAbove => true,
            _ => throw new InvalidOperationException($"{caseId}: cannot tell whether every row is written ({perRow} bytes of log per row)."),
        };
    }

    /// <summary>The least a statement can read to see every row are the data pages of the smallest index. One that changes
    /// only metadata reads nothing from the table.</summary>
    internal static bool ReadsEveryRow(string caseId, long pagesRead, long smallestIndex)
    {
        if (pagesRead > 0 && pagesRead < smallestIndex)
            throw new InvalidOperationException($"{caseId}: read {pagesRead} pages, a part of the smallest index with {smallestIndex}.");
        return pagesRead > 0;
    }

    private async Task<Sample> SampleAsync(StepRun run, int rows)
    {
        await PrepareAsync(run, rows);
        (string Table, int Id)[] tables = await TableIdsAsync();
        long smallestIndex = await ScalarAsync<long>(_observer,
            "SELECT MIN(in_row_data_page_count) FROM sys.dm_db_partition_stats WHERE object_id = OBJECT_ID('orders')");

        await using SqlConnection migration = await ConnectAsync();
        long pages = 0;
        migration.InfoMessage += (_, message) => pages += PagesReadFromOrders().Matches(message.Message).Sum(m => long.Parse(m.Groups[1].Value));
        await ExecuteAsync(migration, "SET STATISTICS IO ON");

        // Also for a statement that runs outside of one: what it does is the same, and here it can be seen.
        await ExecuteAsync(migration, "BEGIN TRANSACTION");
        var statements = new List<StatementSample>();
        long log = 0;
        string? storage = await StorageAsync(migration);
        foreach (LabStatement statement in run.Step.Statements)
        {
            pages = 0;
            await ExecuteStepAsync(migration, statement.Text);
            long pagesRead = pages;
            long logAfter = await LogBytesAsync(migration);
            string? storageAfter = await StorageAsync(migration);
            IReadOnlyList<TableLock> locks = rows == LargeTable ? await LocksAsync(migration, tables) : [];

            // No storage: the table is gone, so nothing was copied.
            statements.Add(new StatementSample(pagesRead, logAfter - log, storageAfter is not null && storageAfter != storage, locks));
            (log, storage) = (logAfter, storageAfter);
        }

        bool? breaks = run.Case.PreviousVersionQuery is { } query ? await FailsWithAsync(migration, query, InvalidColumn, InvalidObject) : null;
        await RollbackAsync(migration);
        return new Sample(statements, smallestIndex, breaks);
    }

    private async Task<IReadOnlyList<TableLock>> LocksAsync(SqlConnection migration, (string Table, int Id)[] tables)
    {
        var locks = new List<TableLock>();
        foreach ((string table, int id) in tables)
        {
            if (SqlServerLocks.Strongest(await ModesAsync(migration, id)) is { } strongest)
                locks.Add(new TableLock(table, strongest, await IsBlockedAsync(ReadOf(table, 1)), await IsBlockedAsync(WriteOf(table, 2))));
        }

        return locks;
    }

    /// <summary>Lets other connections read and write while the statement runs, on tables large enough to try often.
    /// Null when that gives no clear answer.</summary>
    /// <param name="run">The step.</param>
    /// <param name="index">The statement to watch; the ones before it are only executed.</param>
    /// <param name="locked">The tables it leaves locked.</param>
    private async Task<IReadOnlyList<TableLock>?> WatchAsync(StepRun run, int index, IReadOnlyList<TableLock> locked)
    {
        for (int attempt = 0, rows = WatchedTable; attempt < WatchAttempts; attempt++, rows *= WatchedTableGrowth)
        {
            await PrepareAsync(run, rows);
            (string Table, int Id)[] tables = await TableIdsAsync();
            await using SqlConnection migration = await ConnectAsync();
            if (!run.Step.OutsideTransaction)
                await ExecuteAsync(migration, "BEGIN TRANSACTION");
            foreach (LabStatement statement in run.Step.Statements.Take(index))
                await ExecuteStepAsync(migration, statement.Text);

            Task running = ExecuteStepAsync(migration, run.Step.Statements[index].Text);
            int orders = tables.Single(t => t.Table == "orders").Id;
            Task working = WaitUntilAsync("the operation to lock the table", async () =>
                running.IsCompleted || (await ModesAsync(migration, orders)).Count > 0);
            (string Table, Task<Attempts> Reads, Task<Attempts> Writes)[] applications =
            [
                .. locked.Select(l => (l.Table, TryWhileAsync(running, working, i => ReadOf(l.Table, i)), TryWhileAsync(running, working, i => WriteOf(l.Table, i)))),
            ];
            await running;
            await working;
            foreach ((_, Task<Attempts> reads, Task<Attempts> writes) in applications)
                await Task.WhenAll(reads, writes);

            if (run.Step.OutsideTransaction && (await ModesAsync(migration, orders)).Count > 0)
                throw new InvalidOperationException($"{run.Case.Id}: a lock outlived a statement outside of a transaction.");
            await RollbackAsync(migration);

            // The numbers depend on the machine, so they are not part of the evidence.
            Console.WriteLine($"{run.Case.Id}: {rows} rows; " + string.Join("; ", applications.Select(a =>
                $"{a.Table}: {a.Reads.Result} reads, {a.Writes.Result} writes")));
            if (applications.All(a => a.Reads.Result.Blocked is not null && a.Writes.Result.Blocked is not null))
                return [.. applications.Select(a => new TableLock(a.Table, "", a.Reads.Result.Blocked!.Value, a.Writes.Result.Blocked!.Value))];
        }

        return null;
    }

    /// <summary>Counts what several connections try between the first lock of the operation and its end.</summary>
    private async Task<Attempts> TryWhileAsync(Task running, Task working, Func<int, string> sql)
    {
        Attempts[] attempts = await Task.WhenAll(Enumerable.Range(1, Applications).Select(async number =>
        {
            await using SqlConnection application = await ConnectApplicationAsync();
            await working;
            int succeeded = 0, failed = 0;
            while (!running.IsCompleted)
            {
                bool blocked = await TimesOutAsync(application, sql(number));
                if (running.IsCompleted)
                    break;
                if (blocked)
                    failed++;
                else
                    succeeded++;
            }

            return new Attempts(succeeded, failed);
        }));
        return new Attempts(attempts.Sum(a => a.Succeeded), attempts.Sum(a => a.Failed));
    }

    private async Task<bool> IsBlockedAsync(string sql)
    {
        await using SqlConnection application = await ConnectApplicationAsync();
        return await TimesOutAsync(application, sql);
    }

    private async Task<SqlConnection> ConnectApplicationAsync()
    {
        SqlConnection application = await ConnectAsync();
        await ExecuteAsync(application, "SET LOCK_TIMEOUT 100");
        return application;
    }

    private static Task<bool> TimesOutAsync(SqlConnection application, string sql) => FailsWithAsync(application, sql, LockRequestTimeout);

    /// <summary>Every connection has rows of its own, so that it waits for the migration and for nobody else.</summary>
    private static string ReadOf(string table, int application) => $"SELECT id FROM {table} WHERE id = {2 * application - 1}";

    private static string WriteOf(string table, int application) => table == "orders"
        ? $"UPDATE orders SET code = code WHERE id = {2 * application}"
        : $"UPDATE {table} SET name = name WHERE id = {2 * application}";

    private static async Task<bool> FailsWithAsync(SqlConnection connection, string sql, params int[] errors)
    {
        try
        {
            await ExecuteAsync(connection, sql);
            return false;
        }
        catch (SqlException error) when (errors.Contains(error.Number))
        {
            return true;
        }
    }

    /// <summary>Asked before the step: a query for a table's name waits for its lock.</summary>
    private async Task<(string Table, int Id)[]> TableIdsAsync()
    {
        var ids = new List<(string, int)>();
        foreach (string table in Tables)
            ids.Add((table, await ScalarAsync<int>(_observer, $"SELECT OBJECT_ID('{table}')")));
        return [.. ids];
    }

    private Task<List<string>> ModesAsync(SqlConnection migration, int table) => ColumnAsync(_observer, $"""
        SELECT request_mode FROM sys.dm_tran_locks
        WHERE request_session_id = {migration.ServerProcessId} AND request_status = 'GRANT'
          AND resource_type = 'OBJECT' AND resource_database_id = DB_ID() AND resource_associated_entity_id = {table}
        """);

    private Task<long> LogBytesAsync(SqlConnection migration) => ScalarAsync<long>(_observer, $"""
        SELECT ISNULL(SUM(d.database_transaction_log_bytes_used), 0)
        FROM sys.dm_tran_database_transactions d
        JOIN sys.dm_tran_session_transactions s ON s.transaction_id = d.transaction_id
        WHERE s.session_id = {migration.ServerProcessId} AND d.database_id = DB_ID()
        """);

    private static Task<string?> StorageAsync(SqlConnection migration) => ScalarAsync<string?>(migration,
        "SELECT CAST(hobt_id AS varchar(20)) FROM sys.partitions WHERE object_id = OBJECT_ID('orders') AND index_id = 1");

    private async Task<SqlConnection> ConnectAsync()
    {
        var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static Task RollbackAsync(SqlConnection migration) => ExecuteAsync(migration, "IF @@TRANCOUNT > 0 ROLLBACK");

    private async Task PrepareAsync(StepRun run, int rows)
    {
        (string? definition, string? value) = run.Case.ExtraColumn is { } column
            ? ($", value {column.Type} NOT NULL", $", {column.Value}")
            : (null, null);
        // On its own: a batch is compiled as a whole, and the INSERT below would be checked against the old table.
        await ExecuteAsync(_observer, """
            DROP TABLE IF EXISTS purchases, order_notes, note_kinds, orders, customers;
            DROP SEQUENCE IF EXISTS order_numbers;
            """);
        await ExecuteAsync(_observer, $"""
            CREATE SEQUENCE order_numbers AS int START WITH 1;
            CREATE TABLE customers (id int NOT NULL PRIMARY KEY, name nvarchar(50) NOT NULL);
            INSERT INTO customers SELECT TOP (100) ROW_NUMBER() OVER (ORDER BY (SELECT 1)), N'name' FROM sys.all_columns;
            CREATE TABLE orders (
              id int NOT NULL CONSTRAINT pk_orders PRIMARY KEY, code int NOT NULL, note nvarchar(100) NULL,
              quantity int NOT NULL, customer_id int NOT NULL{definition});
            INSERT INTO orders WITH (TABLOCK)
              SELECT n, n, CONCAT(N'note ', n), n, n % 100 + 1{value}
              FROM (SELECT TOP ({rows}) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS n
                    FROM sys.all_columns a CROSS JOIN sys.all_columns b) numbers
              ORDER BY numbers.n;
            CREATE INDEX ix_orders_quantity ON orders (quantity);
            """);
        foreach (LabStatement statement in run.Before.SelectMany(step => step.Statements))
            await ExecuteAsync(_observer, statement.Text);
    }

    /// <summary>Statements whose lock after they finished is not the one others met during the work.</summary>
    [GeneratedRegex(@"\ACREATE (UNIQUE )?(NONCLUSTERED )?INDEX .* ON \[?orders\]? |\AALTER TABLE \[?orders\]? .*ONLINE = ON")]
    internal static partial Regex LetsOthersInMeanwhile();

    [GeneratedRegex("Table 'orders'\\. Scan count \\d+, logical reads (\\d+)")]
    private static partial Regex PagesReadFromOrders();

    private sealed record Sample(IReadOnlyList<StatementSample> Statements, long SmallestIndex, bool? BreaksPreviousVersion);
}

/// <param name="PagesRead">Pages of <c>orders</c> the statement read.</param>
/// <param name="LogBytes">What it wrote to the transaction log.</param>
/// <param name="NewStorage">It left the rows of <c>orders</c> in new storage.</param>
/// <param name="Locks">Held when it was done, with what they did to others then. Only in the larger table.</param>
internal sealed record StatementSample(long PagesRead, long LogBytes, bool NewStorage, IReadOnlyList<TableLock> Locks);

/// <summary>What other connections tried while an operation ran.</summary>
internal sealed record Attempts(int Succeeded, int Failed)
{
    private const int Enough = 20;

    /// <summary>Null when there were too few attempts or no clear majority.</summary>
    public bool? Blocked =>
        Total < Enough ? null
        : 2 * Succeeded >= Total ? false
        : 10 * Succeeded <= Total ? true
        : null;

    private int Total => Succeeded + Failed;

    public override string ToString() => $"{Succeeded} of {Total}";
}
