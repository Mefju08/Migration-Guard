using System.Data.Common;
using DotNet.Testcontainers.Containers;
using Npgsql;

namespace MigrationGuard.LockLab;

/// <summary>
/// PostgreSQL holds the locks of a transaction until it ends, so a step runs in an open transaction and another
/// connection reads <c>pg_locks</c> and tries to read and write. A statement that cannot run in a transaction is
/// held up by an open write and observed while it waits.
/// </summary>
internal sealed class PostgreSqlLab : Lab
{
    /// <summary>How the matrix explains the measurement.</summary>
    public const string Method = """
        The migration runs in an open transaction, where PostgreSQL keeps every lock. A second connection reads `pg_locks`, a third
        one tries to read and to write. A statement that cannot run in a transaction is held up by an open write and looked at
        while it waits. A rewrite shows as a new file of the table and as a `table_rewrite` event; both have to agree.
        """;

    private static readonly string[] ModesByStrength =
    [
        "AccessShareLock", "RowShareLock", "RowExclusiveLock", "ShareUpdateExclusiveLock",
        "ShareLock", "ShareRowExclusiveLock", "ExclusiveLock", "AccessExclusiveLock",
    ];

    private const int ProbedRowsBelow = 100;

    private static readonly string[] Tables = ["orders", "customers"];

    private readonly IContainer _container;
    private readonly string _connectionString;
    private readonly NpgsqlConnection _observer;

    private PostgreSqlLab(IContainer container, string connectionString, NpgsqlConnection observer) =>
        (_container, _connectionString, _observer) = (container, connectionString, observer);

    public override string ServerVersion => _observer.PostgreSqlVersion.ToString();

    public static async Task<PostgreSqlLab> StartAsync(string version)
    {
        IContainer container = await LabContainer.StartAsync(
            $"postgres:{version}", 5432, "/labdata",
            new Dictionary<string, string> { ["POSTGRES_PASSWORD"] = LabContainer.Password, ["PGDATA"] = "/labdata/pg" },
            // A background vacuum would add its own scans and locks.
            ["-c", "autovacuum=off", "-c", "fsync=off"]);

        // No pooling: the counters of a session include what it did before.
        string connectionString =
            $"Host={container.Hostname};Port={container.GetMappedPublicPort(5432)};Username=postgres;" +
            $"Password={LabContainer.Password};Database=postgres;Pooling=false";
        var observer = new NpgsqlConnection(connectionString);
        await LabContainer.WaitForAsync(() => observer.OpenAsync());
        await ExecuteAsync(observer, """
            CREATE SCHEMA lab;
            CREATE FUNCTION lab.note_rewrite() RETURNS event_trigger LANGUAGE plpgsql AS $$
            BEGIN
              PERFORM set_config('lab.rewritten', pg_event_trigger_table_rewrite_oid()::text, true);
            END $$;
            CREATE EVENT TRIGGER note_rewrite ON table_rewrite EXECUTE FUNCTION lab.note_rewrite();
            """);
        return new PostgreSqlLab(container, connectionString, observer);
    }

    public override async ValueTask DisposeAsync()
    {
        await _observer.DisposeAsync();
        await _container.DisposeAsync();
    }

    protected override async Task<StepResult> MeasureAsync(StepRun run)
    {
        Sample small = await SampleAsync(run, SmallTable);
        Sample large = await SampleAsync(run, LargeTable);
        if (small.Rewritten != large.Rewritten)
            throw new InvalidOperationException($"{run.Case.Id}: the rewrite depends on the table size.");

        return new StepResult
        {
            Sql = run.Step.Statements,
            Locks = large.Locks,
            ReadsEveryRow = small.RowsRead >= SmallTable && large.RowsRead >= LargeTable,
            RewritesTable = large.Rewritten,
            WorkGrowsWithTable = Grows(run.Case.Id, large.RowsRead - small.RowsRead),
            BreaksPreviousVersion = large.BreaksPreviousVersion,
        };
    }

    /// <summary>The lab's own sessions read single rows of the table, and the server counts them when they exit, so
    /// a few more rows are no growth. A scan reads at least every row the larger table has more.</summary>
    internal static bool Grows(string caseId, long additionalRowsRead) =>
        additionalRowsRead switch
        {
            < ProbedRowsBelow => false,
            >= LargeTable - SmallTable => true,
            _ => throw new InvalidOperationException($"{caseId}: cannot tell whether the work grows ({additionalRowsRead} more rows read)."),
        };

    protected override string? RejectionOf(DbException error) =>
        error is PostgresException rejected ? $"{rejected.SqlState}: {rejected.MessageText}" : null;

    private async Task<Sample> SampleAsync(StepRun run, int rows)
    {
        await CreateTablesAsync(rows);
        await PrepareAsync(run);

        long orders = await OidAsync("orders");
        long customers = await OidAsync("customers");
        long file = await FileAsync(_observer, orders);

        await using NpgsqlConnection migration = await ConnectAsync();
        if (run.Variant is not null)
            await ExecuteAsync(migration, run.Variant.Sql);

        return run.Step.OutsideTransaction
            ? await ObserveRunningAsync(run.Step.Statements[0].Text, migration, orders, customers, file)
            : await ObserveOpenTransactionAsync(run, migration, orders, customers, file);
    }

    private async Task<Sample> ObserveOpenTransactionAsync(
        StepRun run, NpgsqlConnection migration, long orders, long customers, long file)
    {
        await using NpgsqlTransaction transaction = await migration.BeginTransactionAsync();
        foreach (LabStatement statement in run.Step.Statements)
            await ExecuteStepAsync(migration, statement.Text);

        long rowsRead = await ScalarAsync<long>(migration,
            $"SELECT coalesce(sum(seq_tup_read), 0)::bigint FROM pg_stat_xact_user_tables WHERE relid = {orders}");
        bool rewriteEvent = await ScalarAsync<string?>(migration, "SELECT current_setting('lab.rewritten', true)") == orders.ToString();

        // Zero: the table is gone, so there is no file to compare.
        long fileAfter = await FileAsync(migration, orders);
        if (fileAfter != 0 && rewriteEvent != (fileAfter != file))
            throw new InvalidOperationException($"{run.Case.Id}: the table_rewrite event and the table's file disagree.");

        IReadOnlyList<TableLock> locks = await LocksAsync(migration.ProcessID, orders, customers);
        bool? breaks = run.Case.PreviousVersionQuery is { } query ? await FailsAsync(migration, query) : null;
        await transaction.RollbackAsync();
        return new Sample(locks, rowsRead, rewriteEvent, breaks);
    }

    private async Task<Sample> ObserveRunningAsync(
        string sql, NpgsqlConnection migration, long orders, long customers, long file)
    {
        long readBefore = await TotalRowsReadAsync(orders);

        await using NpgsqlConnection writer = await ConnectAsync();
        await using NpgsqlTransaction open = await writer.BeginTransactionAsync();
        await ExecuteAsync(writer, "UPDATE orders SET code = code WHERE id = 2");

        Task running = ExecuteStepAsync(migration, sql);
        await WaitUntilAsync($"'{sql}' to wait for the open write", async () =>
            running.IsCompleted || await ScalarAsync<bool>(_observer,
                $"SELECT coalesce(bool_or(wait_event_type = 'Lock'), false) FROM pg_stat_activity WHERE pid = {migration.ProcessID}"));
        if (running.IsCompleted)
        {
            await running;
            throw new InvalidOperationException($"'{sql}' did not wait for the open write, so it was not observed.");
        }

        IReadOnlyList<TableLock> locks = await LocksAsync(migration.ProcessID, orders, customers);
        await open.CommitAsync();
        await running;

        await ReportStatisticsAsync(migration);
        await migration.CloseAsync();
        long rowsRead = await TotalRowsReadAsync(orders) - readBefore;
        return new Sample(locks, rowsRead, await FileAsync(_observer, orders) != file, null);
    }

    private async Task<IReadOnlyList<TableLock>> LocksAsync(int processId, long orders, long customers)
    {
        var locks = new List<TableLock>();
        foreach ((string table, long oid) in Tables.Zip([orders, customers]))
        {
            List<string> modes = await ColumnAsync(_observer,
                $"SELECT mode FROM pg_locks WHERE pid = {processId} AND granted AND locktype = 'relation' AND relation = {oid}");
            if (modes.Count == 0)
                continue;

            string strongest = modes.MaxBy(mode => Array.IndexOf(ModesByStrength, mode))!;
            locks.Add(new TableLock(
                table,
                DisplayName(strongest),
                await IsBlockedAsync($"SELECT 1 FROM {table} LIMIT 1"),
                await IsBlockedAsync($"UPDATE {table} SET id = id WHERE id = 1")));
        }

        return locks;
    }

    /// <summary><c>ShareRowExclusiveLock</c> → <c>SHARE ROW EXCLUSIVE</c>, as in the documentation.</summary>
    private static string DisplayName(string mode) =>
        string.Concat(mode[..^"Lock".Length].Select((c, i) => i > 0 && char.IsUpper(c) ? $" {c}" : $"{c}")).ToUpperInvariant();

    private async Task<bool> IsBlockedAsync(string sql)
    {
        await using NpgsqlConnection application = await ConnectAsync();
        await ExecuteAsync(application, "SET lock_timeout = '100ms'");
        await using NpgsqlTransaction transaction = await application.BeginTransactionAsync();
        try
        {
            await ExecuteAsync(application, sql);
            return false;
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return true;
        }
    }

    private static async Task<bool> FailsAsync(NpgsqlConnection migration, string query)
    {
        try
        {
            await ExecuteAsync(migration, query);
            return false;
        }
        catch (PostgresException error) when (error.SqlState is PostgresErrorCodes.UndefinedColumn or PostgresErrorCodes.UndefinedTable)
        {
            return true;
        }
    }

    private async Task<long> TotalRowsReadAsync(long table)
    {
        await ExecuteAsync(_observer, "SELECT pg_stat_clear_snapshot()");
        return await ScalarAsync<long>(_observer, $"SELECT coalesce(pg_stat_get_tuples_returned({table}), 0)");
    }

    private Task<long> OidAsync(string table) => ScalarAsync<long>(_observer, $"SELECT '{table}'::regclass::oid::bigint");

    private static Task<long> FileAsync(NpgsqlConnection connection, long table) =>
        ScalarAsync<long>(connection, $"SELECT relfilenode::bigint FROM pg_class WHERE oid = {table}");

    private async Task<NpgsqlConnection> ConnectAsync()
    {
        var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private async Task PrepareAsync(StepRun run)
    {
        await using NpgsqlConnection connection = await ConnectAsync();
        foreach (LabStatement statement in run.Before.SelectMany(step => step.Statements))
            await ExecuteAsync(connection, statement.Text);
        await ReportStatisticsAsync(connection);
    }

    /// <summary>A session reports what it read up to a second later. What was read to prepare the tables must not
    /// arrive while a step is measured.</summary>
    private static Task ReportStatisticsAsync(NpgsqlConnection connection) =>
        ExecuteAsync(connection, "SELECT pg_stat_force_next_flush()");

    private async Task CreateTablesAsync(int rows)
    {
        await ExecuteAsync(_observer, $"""
            DROP SCHEMA public CASCADE;
            CREATE SCHEMA public;
            CREATE SEQUENCE order_numbers;
            CREATE TABLE customers (id integer PRIMARY KEY);
            INSERT INTO customers SELECT generate_series(1, 100);
            CREATE TABLE orders (
              id integer PRIMARY KEY, code integer NOT NULL, note text, description text NOT NULL, status varchar(50) NOT NULL,
              quantity integer NOT NULL, customer_id integer NOT NULL, created_at timestamptz NOT NULL, local_at timestamp NOT NULL,
              total numeric(10,2) NOT NULL);
            INSERT INTO orders SELECT n, n, 'note ' || n, 'text ' || n, 'new', n, n % 100 + 1, now(), now(), 1.5 FROM generate_series(1, {rows}) n;
            CREATE INDEX ix_orders_quantity ON orders (quantity);
            """);
        await ReportStatisticsAsync(_observer);
    }

    private sealed record Sample(IReadOnlyList<TableLock> Locks, long RowsRead, bool Rewritten, bool? BreaksPreviousVersion);
}
