using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace MigrationGuard.LockLab;

/// <summary>What the transaction scenarios have to know about an engine that keeps the locks of a schema change until the
/// transaction ends. MySQL is not here: it commits every schema change by itself.</summary>
/// <param name="ProviderVersion">Of the package this build references.</param>
/// <param name="Schema">Drops what the last scenario left, then creates <c>orders</c> and its parent.</param>
/// <param name="TableId">Asked before the scenario, because on SQL Server a query for a name waits for the table's lock.</param>
/// <param name="Session">The number of the session behind a connection.</param>
/// <param name="TransactionOf">Finds the open transaction of session <c>{0}</c>.</param>
/// <param name="LocksOf">Finds the locks of session <c>{0}</c> on table <c>{1}</c>.</param>
public sealed record TransactionEngine(
    string Name,
    IReadOnlyList<Scenario> Scenarios,
    Func<string, DbContextOptionsBuilder> Options,
    string ProviderVersion,
    Func<string, DbConnection> Connect,
    string Schema,
    string TableId,
    Func<DbConnection, int> Session,
    string TransactionOf,
    string LocksOf,
    Func<IEnumerable<string>, string?> Strongest)
{
    public static TransactionEngine PostgreSql { get; } = new(
        "postgresql",
        PostgreSqlScenarios.All,
        connectionString => new DbContextOptionsBuilder().UseNpgsql(connectionString),
        PackageVersion.Of(typeof(NpgsqlDbContextOptionsBuilderExtensions).Assembly),
        connectionString => new NpgsqlConnection(connectionString),
        """
        DROP SCHEMA public CASCADE;
        CREATE SCHEMA public;
        CREATE TABLE customers (id integer PRIMARY KEY);
        INSERT INTO customers SELECT generate_series(1, 100);
        CREATE TABLE orders (id integer PRIMARY KEY, note varchar(50), quantity integer NOT NULL, customer_id integer NOT NULL);
        INSERT INTO orders SELECT n, 'note', n, n FROM generate_series(1, 100) n;
        """,
        "SELECT CAST('orders'::regclass::oid AS text)",
        connection => ((NpgsqlConnection)connection).ProcessID,
        // An open transaction holds a lock on its virtual id until it ends.
        "SELECT virtualxid FROM pg_locks WHERE pid = {0} AND locktype = 'virtualxid' AND granted",
        "SELECT mode FROM pg_locks WHERE pid = {0} AND locktype = 'relation' AND granted AND relation = {1}",
        PostgreSqlLocks.Strongest);

    public static TransactionEngine SqlServer { get; } = new(
        "sqlserver",
        SqlServerScenarios.All,
        connectionString => new DbContextOptionsBuilder().UseSqlServer(connectionString),
        PackageVersion.Of(typeof(SqlServerDbContextOptionsBuilder).Assembly),
        connectionString => new SqlConnection(connectionString),
        """
        DROP TABLE IF EXISTS __EFMigrationsHistory, order_notes, orders, customers;
        CREATE TABLE customers (id int NOT NULL PRIMARY KEY);
        CREATE TABLE orders (id int NOT NULL PRIMARY KEY, note nvarchar(50) NULL, quantity int NOT NULL, customer_id int NOT NULL);
        INSERT INTO orders VALUES (1, N'note', 1, 1);
        """,
        "SELECT CAST(OBJECT_ID('orders') AS varchar(20))",
        connection => ((SqlConnection)connection).ServerProcessId,
        "SELECT CAST(transaction_id AS varchar(20)) FROM sys.dm_tran_session_transactions WHERE session_id = {0}",
        """
        SELECT CAST(request_mode AS varchar(60)) FROM sys.dm_tran_locks
        WHERE request_session_id = {0} AND request_status = 'GRANT'
          AND resource_type = 'OBJECT' AND resource_database_id = DB_ID() AND resource_associated_entity_id = {1}
        """,
        SqlServerLocks.Strongest);

    public static IReadOnlyList<TransactionEngine> All { get; } = [PostgreSql, SqlServer];

    public static TransactionEngine Find(string name) =>
        All.FirstOrDefault(engine => engine.Name == name)
        ?? throw new ArgumentException($"No transactions are measured on '{name}'; known: {string.Join(", ", All.Select(e => e.Name))}.");
}

/// <param name="Id">What the scenario is about; the same on every engine.</param>
/// <param name="Context">The <see cref="ScenarioContext"/> with its migrations.</param>
public sealed record Scenario(string Id, Type Context)
{
    public ScenarioContext Create(DbContextOptions options) => (ScenarioContext)Activator.CreateInstance(Context, options)!;
}

/// <summary>A deployment the lab runs with <c>Migrate()</c>. Every operation becomes one statement.</summary>
public abstract class ScenarioContext(DbContextOptions options) : DbContext(options);
