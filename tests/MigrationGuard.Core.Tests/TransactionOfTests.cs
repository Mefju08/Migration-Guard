using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>Which operations share a transaction. The lock lab measures the same on EF Core 8, 9, 10 and 11
/// (docs/evidence/lock-matrix.md).</summary>
public class TransactionOfTests
{
    private const string Concurrently = "Npgsql:CreatedConcurrently";

    [Fact]
    public void TransactionOf_OneMigration_IsAllOfIt()
    {
        MigrationInfo migration = Build.MigrationOnEfCore(8, "001_A", Column("a"), Column("b"));

        Assert.Equal(["001_A:a", "001_A:b"], TransactionOf(Build.PostgreSql(), migration, 1));
    }

    [Fact]
    public void TransactionOf_SuppressTransaction_SplitsTheMigration()
    {
        MigrationInfo migration = Build.MigrationOnEfCore(8, "001_A", Column("a"), Outside("x"), Column("b"), Column("c"));

        Assert.Equal(["001_A:a"], TransactionOf(Build.PostgreSql(), migration, 0));
        Assert.Equal(["001_A:x"], TransactionOf(Build.PostgreSql(), migration, 1));
        Assert.Equal(["001_A:b", "001_A:c"], TransactionOf(Build.PostgreSql(), migration, 2));
    }

    [Fact]
    public void TransactionOf_IndexBuiltConcurrently_SplitsTheMigrationOnPostgreSqlOnly()
    {
        CreateIndexOperation index = Build.Annotated(Build.CreateIndex("t", "x"), Concurrently, true);
        MigrationInfo migration = Build.MigrationOnEfCore(8, "001_A", Column("a"), index, Column("b"));

        Assert.Equal(["001_A:b"], TransactionOf(Build.PostgreSql(), migration, 2));
        Assert.Equal(["001_A:a", "001_A:x", "001_A:b"], TransactionOf(Build.SqlServer(), migration, 2));
    }

    [Theory]
    [InlineData(10, new[] { "001_A:a", "001_A:x", "001_A:b" })] // Npgsql 10 ignores the annotation and drops in the transaction
    [InlineData(11, new[] { "001_A:b" })]
    public void TransactionOf_IndexDroppedConcurrently_SplitsTheMigrationSinceNpgsql11(int npgsqlMajor, string[] expected)
    {
        DropIndexOperation drop = Build.Annotated(Build.DropIndex("t", "x"), Concurrently, true);
        var migration = new MigrationInfo(
            "001_A", [Column("a"), drop, Column("b")], [], providerPackageVersion: new Version(npgsqlMajor, 0, 0, 0));

        Assert.Equal(expected, TransactionOf(Build.PostgreSql(), migration, 2));
    }

    [Fact]
    public void TransactionOf_OnMySql_IsTheWholeMigration()
    {
        // Every DDL statement commits on its own there, so the transaction says nothing about locks.
        MigrationInfo migration = Build.MigrationOnEfCore(9, "001_A", Column("a"), Outside("x"), Column("b"));

        Assert.Equal(["001_A:a", "001_A:x", "001_A:b"], TransactionOf(Build.MySql(), migration, 2));
    }

    [Fact]
    public void TransactionOf_OperationOfAnotherMigration_Throws()
    {
        MigrationInfo migration = Build.MigrationOnEfCore(8, "001_A", Column("a"));

        Assert.Throws<ArgumentException>(() => Build.PostgreSql().TransactionOf(migration, Column("other")));
    }

    [Theory]
    [InlineData(8, true)]
    [InlineData(10, true)]
    [InlineData(null, true)]
    [InlineData(9, false)] // nobody said that they are deployed together
    public void Analyze_MigrationsThatDoNotShareATransaction_SeeOnlyTheirOwnOperations(int? efCoreMajor, bool deployedTogether)
    {
        MigrationInfo[] migrations = [Build.MigrationOnEfCore(efCoreMajor, "001_A", Column("a")), Build.MigrationOnEfCore(efCoreMajor, "002_B", Column("b"))];

        Assert.Equal(["001_A:a", "|", "002_B:b"], Groups(migrations, deployedTogether));
    }

    [Fact]
    public void Analyze_PendingMigrationsOnEfCore9_ShareATransactionUntilOneRunsOutside()
    {
        MigrationInfo[] migrations =
        [
            Build.MigrationOnEfCore(9, "001_A", Column("a")),
            Build.MigrationOnEfCore(9, "002_B", Column("b"), Outside("x"), Column("c")),
            Build.MigrationOnEfCore(9, "003_C", Column("d")),
            Build.MigrationOnEfCore(9, "004_D", Column("e")),
        ];

        Assert.Equal(
            ["001_A:a", "002_B:b", "|", "002_B:x", "|", "002_B:c", "|", "003_C:d", "004_D:e"],
            Groups(migrations, deployedTogether: true));
    }

    [Fact]
    public void Analyze_BaselinedMigrationsOnEfCore9_AreNotPartOfTheTransaction()
    {
        MigrationInfo[] migrations = [Build.MigrationOnEfCore(9, "001_A", Column("a")), Build.MigrationOnEfCore(9, "002_B", Column("b"))];

        Assert.Equal(["002_B:b"], Groups(migrations, deployedTogether: true, baseline: "001_A"));
    }

    private static AddColumnOperation Column(string name) => Build.AddColumn("t", name);

    private static SqlOperation Outside(string sql) => Build.Sql(sql, suppressTransaction: true);

    private static string[] TransactionOf(AnalysisContext context, MigrationInfo migration, int operation) =>
        [.. context.TransactionOf(migration, migration.UpOperations[operation]).Select(Name)];

    private static string Name(TransactionOperation operation) => operation.Migration.Id + ":" + operation.Operation switch
    {
        AddColumnOperation o => o.Name,
        CreateIndexOperation o => o.Name,
        DropIndexOperation o => o.Name,
        SqlOperation o => o.Sql,
        _ => "?",
    };

    /// <summary>The transactions as a rule sees them while the engine runs, separated by <c>|</c>.</summary>
    private static string[] Groups(MigrationInfo[] migrations, bool deployedTogether, string? baseline = null)
    {
        var rule = new RecordingRule();
        new MigrationAnalyzer([rule]).Analyze(migrations, Build.PostgreSql(), new AnalysisOptions
        {
            DeployedTogether = deployedTogether,
            Baseline = baseline is null ? new HashSet<string>() : new HashSet<string> { baseline },
        });
        return [.. rule.Transactions.Distinct().SelectMany((group, i) => i == 0 ? group.Split(' ') : ["|", .. group.Split(' ')])];
    }

    private sealed class RecordingRule : IMigrationRule
    {
        public string Id => "TEST";

        public List<string> Transactions { get; } = [];

        public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
        {
            Transactions.AddRange(migration.UpOperations.Select(op => string.Join(' ', ctx.TransactionOf(migration, op).Select(Name))));
            return [];
        }
    }
}
