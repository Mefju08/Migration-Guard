using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class RawSqlRuleTests
{
    private readonly RawSqlRule _rule = new();

    [Fact]
    public void Analyze_SqlOperation_ReportsInfo()
    {
        MigrationInfo migration = Build.Migration("001_Sql", [Build.Sql("ALTER TABLE foo SET (fillfactor = 70)")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0010, diagnostic.RuleId);
        Assert.Equal(Severity.Info, diagnostic.Severity);
    }

    [Fact]
    public void Analyze_SqlWithCreateIndexNoConcurrently_AddsHint()
    {
        MigrationInfo migration = Build.Migration("002_Sql", [Build.Sql("CREATE INDEX ix_foo ON foo (bar)")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Contains("CONCURRENTLY", diagnostic.Message);
    }

    [Fact]
    public void Analyze_SqlWithCreateUniqueIndexNoConcurrently_AddsHint()
    {
        // A plain CREATE UNIQUE INDEX blocks writes the same as CREATE INDEX — the hint must fire too.
        MigrationInfo migration = Build.Migration("005_Sql", [Build.Sql("CREATE UNIQUE INDEX ux_foo ON foo (bar)")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Contains("CONCURRENTLY", diagnostic.Message);
    }

    [Fact]
    public void Analyze_SqlWithConcurrentIndex_NoHint()
    {
        MigrationInfo migration = Build.Migration("003_Sql", [Build.Sql("CREATE INDEX CONCURRENTLY ix_foo ON foo (bar)")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.DoesNotContain("Hint:", diagnostic.Message);
    }

    [Fact]
    public void Analyze_NoSqlOperation_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_NoSql", [Build.AddColumn("Users", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
