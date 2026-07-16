using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class LockTimeoutRuleTests
{
    private readonly LockTimeoutRule _rule = new();

    [Fact]
    public void Analyze_LargeTableWithoutLockTimeout_OnPostgreSql_ReportsInfo()
    {
        MigrationInfo migration = Build.Migration("001_Large", [Build.AddColumn("users", "age")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql(16, "users")));

        Assert.Equal(RuleIds.MC0008, diagnostic.RuleId);
        Assert.Equal(Severity.Info, diagnostic.Severity);
    }

    [Fact]
    public void Analyze_LargeTableWithLockTimeoutSql_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "002_Large",
            [Build.Sql("SET lock_timeout = '5s'"), Build.AddColumn("users", "age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql(16, "users")));
    }

    [Fact]
    public void Analyze_NonLargeTable_IsSilent()
    {
        MigrationInfo migration = Build.Migration("003_Small", [Build.AddColumn("audit", "note")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql(16, "users")));
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_Large", [Build.AddColumn("users", "age")]);

        Assert.Empty(_rule.Analyze(migration, new AnalysisContext(DbProvider.Unknown(), ["users"])));
    }
}
