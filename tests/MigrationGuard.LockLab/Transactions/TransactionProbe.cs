using System.Data.Common;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace MigrationGuard.LockLab;

/// <summary>What <c>Migrate()</c> of one EF Core version did.</summary>
public sealed record TransactionRun(string EfCore, string ProviderVersion, IReadOnlyList<ScenarioRun> Scenarios)
{
    public const string NextMigration = "NextMigration";
    public const string SuppressTransaction = "SuppressTransaction";

    /// <summary>Whether statements of different migrations ran in one transaction.</summary>
    [JsonIgnore]
    public bool SharesTransactions => Commands(NextMigration)
        .GroupBy(command => command.Transaction)
        .Any(transaction => transaction.Key is not null && transaction.Select(command => command.Migration).Distinct().Count() > 1);

    public IReadOnlyList<CommandRun> Commands(string scenario) => Scenarios.Single(s => s.Id == scenario).Commands;

    /// <summary>The lock an earlier migration left on the table for the first validation.</summary>
    public string? LockHeldWhenValidating(string scenario) =>
        Commands(scenario).First(command => command.Sql.Contains("VALIDATE", StringComparison.Ordinal)).HeldBefore;
}

/// <param name="Id">Name of the <see cref="ScenarioContext"/>, without the suffix.</param>
/// <param name="Commands">In the order they ran, without what EF Core does for itself.</param>
public sealed record ScenarioRun(string Id, IReadOnlyList<CommandRun> Commands);

/// <param name="Migration">Id of the migration.</param>
/// <param name="Sql">On one line.</param>
/// <param name="Transaction">Commands with the same number share a transaction; null outside of one.</param>
/// <param name="HeldBefore">The strongest lock on <c>orders</c> the session still had when the command started.</param>
/// <param name="HeldAfter">The same when it was done.</param>
public sealed record CommandRun(string Migration, string Sql, int? Transaction, string? HeldBefore, string? HeldAfter);

/// <summary>Runs the scenarios with the EF Core this build references. The programs for EF Core 9 and 10 compile
/// this file, too.</summary>
public static class TransactionProbe
{
    public static TransactionRun Run(string connectionString) => new(
        PackageVersion.Of(typeof(Migration).Assembly),
        PackageVersion.Of(typeof(NpgsqlDbContextOptionsBuilderExtensions).Assembly),
        [
            Run(connectionString, options => new NextMigrationContext(options)),
            Run(connectionString, options => new SuppressTransactionContext(options)),
            Run(connectionString, options => new BoundariesContext(options)),
        ]);

    private static ScenarioRun Run(string connectionString, Func<DbContextOptions, ScenarioContext> create)
    {
        using var second = new NpgsqlConnection(connectionString);
        second.Open();
        using (var prepare = new NpgsqlCommand("""
            DROP SCHEMA public CASCADE;
            CREATE SCHEMA public;
            CREATE TABLE customers (id integer PRIMARY KEY);
            INSERT INTO customers SELECT generate_series(1, 100);
            CREATE TABLE orders (id integer PRIMARY KEY, note varchar(50), quantity integer NOT NULL, customer_id integer NOT NULL);
            INSERT INTO orders SELECT n, 'note', n, n FROM generate_series(1, 100) n;
            """, second))
        {
            prepare.ExecuteNonQuery();
        }

        var observer = new Observer(second);
        using ScenarioContext context = create(
            new DbContextOptionsBuilder().UseNpgsql(connectionString).AddInterceptors(observer).Options);
        observer.Migrations = [.. context.Database.GetMigrations()];
        context.Database.Migrate();
        return new ScenarioRun(context.GetType().Name[..^"Context".Length], observer.Commands);
    }

    /// <summary>Looks at the migrating session from a second one before and after every command.</summary>
    private sealed class Observer(NpgsqlConnection second) : DbCommandInterceptor
    {
        private readonly List<string> _transactions = [];
        private int _applied;
        private string? _heldBefore;

        public IReadOnlyList<string> Migrations { get; set; } = [];

        public List<CommandRun> Commands { get; } = [];

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            _heldBefore = StrongestLock(command);
            return result;
        }

        public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
        {
            if (command.CommandText == "SELECT 1")
                return result; // since version 10, EF Core checks the connection first

            if (!command.CommandText.Contains("__EFMigrationsHistory", StringComparison.Ordinal))
            {
                Commands.Add(new CommandRun(
                    Migrations[_applied],
                    SqlText.OneLine(command.CommandText),
                    Transaction(command),
                    _heldBefore,
                    StrongestLock(command)));
            }
            else if (command.CommandText.Contains("INSERT INTO", StringComparison.Ordinal))
            {
                _applied++;
            }

            return result;
        }

        /// <summary>An open transaction holds a lock on its virtual id until it ends.</summary>
        private int? Transaction(DbCommand command)
        {
            string? id = Column(command, "SELECT virtualxid FROM pg_locks WHERE pid = {0} AND locktype = 'virtualxid' AND granted").SingleOrDefault();
            if (id is null)
                return null;

            if (!_transactions.Contains(id))
                _transactions.Add(id);
            return _transactions.IndexOf(id) + 1;
        }

        private string? StrongestLock(DbCommand command) => PostgreSqlLocks.Strongest(Column(command,
            "SELECT mode FROM pg_locks WHERE pid = {0} AND locktype = 'relation' AND granted AND relation = 'orders'::regclass"));

        private List<string> Column(DbCommand command, string sql)
        {
            using var query = new NpgsqlCommand(string.Format(sql, ((NpgsqlConnection)command.Connection!).ProcessID), second);
            using NpgsqlDataReader reader = query.ExecuteReader();
            var values = new List<string>();
            while (reader.Read())
                values.Add(reader.GetString(0));
            return values;
        }
    }
}
