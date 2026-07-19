using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class DropIndexRuleTests
{
    private readonly DropIndexRule _rule = new();

    [Fact]
    public void Analyze_DropIndexOnPostgreSql_ReportsErrorWithConcurrentlyAdvice()
    {
        // "A normal DROP INDEX acquires an ACCESS EXCLUSIVE lock on the table" (PG docs).
        MigrationInfo migration = Build.Migration("001_Drop", [Build.DropIndex("Orders", "IX_Orders_CustomerId")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0018, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("ACCESS EXCLUSIVE", diagnostic.Message);
        Assert.Contains("DROP INDEX CONCURRENTLY", diagnostic.SafeAlternative);
        Assert.Contains("suppressTransaction", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_DropIndexInDownOnly_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "002_Create",
            [Build.CreateIndex("Orders", "IX_Orders_Total", "Total")],
            [Build.DropIndex("Orders", "IX_Orders_Total")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_OnSqlServer_IsSilent()
    {
        // The DROP INDEX docs describe ONLINE only for clustered drops and state no long-term locking
        // fact for the nonclustered drops EF generates — no verified fact, no rule (facts policy).
        MigrationInfo migration = Build.Migration("003_Drop", [Build.DropIndex("Orders", "IX_Orders_CustomerId")]);

        Assert.Empty(_rule.Analyze(migration, Build.SqlServer()));
    }

    [Fact]
    public void Analyze_OnMySql_IsSilent()
    {
        // Dropping an index is in-place, metadata-only and permits concurrent DML on MySQL 8.4.
        MigrationInfo migration = Build.Migration("005_Drop", [Build.DropIndex("Orders", "IX_Orders_CustomerId")]);

        Assert.Empty(_rule.Analyze(migration, Build.MySql()));
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_Drop", [Build.DropIndex("Orders", "IX_Orders_CustomerId")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }
}
