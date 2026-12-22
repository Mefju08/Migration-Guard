using System.Data.Common;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.LockLab;

/// <summary>What <c>Migrate()</c> of one EF Core version did.</summary>
public sealed record TransactionRun(string EfCore, string ProviderVersion, IReadOnlyList<ScenarioRun> Scenarios)
{
    public const string NextMigration = "NextMigration";
    public const string SuppressTransaction = "SuppressTransaction";
    public const string Boundaries = "Boundaries";

    /// <summary>Whether statements of different migrations ran in one transaction.</summary>
    [JsonIgnore]
    public bool SharesTransactions => Commands(NextMigration)
        .GroupBy(command => command.Transaction)
        .Any(transaction => transaction.Key is not null && transaction.Select(command => command.Migration).Distinct().Count() > 1);

    public IReadOnlyList<CommandRun> Commands(string scenario) => Scenarios.Single(s => s.Id == scenario).Commands;

    /// <summary>The lock the first migration left on the table for the second one.</summary>
    public string? LockHeldByNextMigration(string scenario)
    {
        IReadOnlyList<CommandRun> commands = Commands(scenario);
        return commands.First(command => command.Migration != commands[0].Migration).HeldBefore;
    }
}

/// <param name="Id">The <see cref="Scenario.Id"/>.</param>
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
    /// <summary>Where the lab passes the connection string to the other programs; everybody can read an argument.</summary>
    public const string ConnectionVariable = "LOCKLAB_CONNECTION";

    /// <summary>Handles the command <c>migrate &lt;engine&gt;</c>.</summary>
    public static TransactionRun RunFromCommandLine(string engine) => Run(
        TransactionEngine.Find(engine),
        Environment.GetEnvironmentVariable(ConnectionVariable)
            ?? throw new InvalidOperationException($"{ConnectionVariable} is not set. This command is started by 'transactions'."));

    public static TransactionRun Run(TransactionEngine engine, string connectionString) => new(
        PackageVersion.Of(typeof(Migration).Assembly),
        engine.ProviderVersion,
        [.. engine.Scenarios.Select(scenario => Run(engine, scenario, connectionString))]);

    private static ScenarioRun Run(TransactionEngine engine, Scenario scenario, string connectionString)
    {
        using DbConnection second = engine.Connect(connectionString);
        second.Open();
        using (DbCommand prepare = second.CreateCommand())
        {
            prepare.CommandText = engine.Schema;
            prepare.ExecuteNonQuery();
        }

        var observer = new Observer(engine, second);
        using ScenarioContext context = scenario.Create(engine.Options(connectionString).AddInterceptors(observer).Options);
        observer.Migrations = [.. context.Database.GetMigrations()];
        context.Database.Migrate();
        return new ScenarioRun(scenario.Id, observer.Commands);
    }

    /// <summary>Looks at the migrating session from a second one before and after every command.</summary>
    private sealed class Observer(TransactionEngine engine, DbConnection second) : DbCommandInterceptor
    {
        private readonly string _table = Column(second, engine.TableId).Single();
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
            // EF Core checks the connection first and, since version 9, takes a lock against other deployments.
            if (command.CommandText == "SELECT 1" || command.CommandText.Contains("applock", StringComparison.Ordinal))
                return result;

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

        private int? Transaction(DbCommand command)
        {
            string? id = Column(second, string.Format(engine.TransactionOf, engine.Session(command.Connection!))).SingleOrDefault();
            if (id is null)
                return null;

            if (!_transactions.Contains(id))
                _transactions.Add(id);
            return _transactions.IndexOf(id) + 1;
        }

        private string? StrongestLock(DbCommand command) =>
            engine.Strongest(Column(second, string.Format(engine.LocksOf, engine.Session(command.Connection!), _table)));

        private static List<string> Column(DbConnection connection, string sql)
        {
            using DbCommand query = connection.CreateCommand();
            query.CommandText = sql;
            using DbDataReader reader = query.ExecuteReader();
            var values = new List<string>();
            while (reader.Read())
                values.Add(reader.GetString(0));
            return values;
        }
    }
}
