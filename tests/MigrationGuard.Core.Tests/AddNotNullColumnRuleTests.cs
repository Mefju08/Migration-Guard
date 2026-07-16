using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class AddNotNullColumnRuleTests
{
    private readonly AddNotNullColumnRule _rule = new();

    [Fact]
    public void Analyze_NotNullWithSqlDefault_OnLargeTable_ReportsWarning()
    {
        // A DefaultValueSql may be volatile -> conservatively treated as a rewrite even on PG 16.
        MigrationInfo migration = Build.Migration(
            "001_Add",
            [Build.AddNotNullColumnWithDefault("users", "created_at", sqlDefault: "now()")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql(16, "users")));

        Assert.Equal(RuleIds.MC0011, diagnostic.RuleId);
        Assert.Equal(Severity.Warning, diagnostic.Severity);
    }

    [Fact]
    public void Analyze_NotNullConstantDefault_OnPostgreSql16_IsSilent()
    {
        // Non-volatile default on PG 11+ is metadata-only -> safe.
        MigrationInfo migration = Build.Migration(
            "002_Add",
            [Build.AddNotNullColumnWithDefault("users", "score", constant: 0)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql(16, "users")));
    }

    [Fact]
    public void Analyze_NotNullConstantDefault_OnPostgreSql10_ReportsWarning()
    {
        // Before PG 11 even a constant default rewrites the table.
        MigrationInfo migration = Build.Migration(
            "003_Add",
            [Build.AddNotNullColumnWithDefault("users", "score", constant: 0)]);

        Assert.Single(_rule.Analyze(migration, Build.PostgreSql(10, "users")));
    }

    [Fact]
    public void Analyze_ConstantDefault_OnSqlServer_ReportsWarning()
    {
        // SQL Server metadata-only behavior is edition-dependent and unverified -> flagged conservatively.
        MigrationInfo migration = Build.Migration(
            "004_Add",
            [Build.AddNotNullColumnWithDefault("users", "score", constant: 0)]);

        Assert.Single(_rule.Analyze(migration, Build.SqlServer(2022, "users")));
    }

    [Fact]
    public void Analyze_OnSmallTable_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "005_Add",
            [Build.AddNotNullColumnWithDefault("audit", "score", constant: 0)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql(10, "users")));
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "006_Add",
            [Build.AddNotNullColumnWithDefault("users", "score", sqlDefault: "now()")]);

        Assert.Empty(_rule.Analyze(migration, new AnalysisContext(DbProvider.Unknown(), ["users"])));
    }
}
