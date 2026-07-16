using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class SetNotNullRuleTests
{
    private readonly SetNotNullRule _rule = new();

    [Fact]
    public void Analyze_MakeColumnNotNull_OnPostgreSql_ReportsError()
    {
        MigrationInfo migration = Build.Migration("001_NotNull", [Build.SetNotNull("Users", "Email")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0004, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("Email", diagnostic.Message);
        Assert.NotNull(diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration("002_NotNull", [Build.SetNotNull("Users", "Email")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }

    [Fact]
    public void Analyze_OnSqlServer_IsSilent()
    {
        // MC0004's safe path is PostgreSQL-specific; SQL Server behavior is intentionally not modeled.
        MigrationInfo migration = Build.Migration("003_NotNull", [Build.SetNotNull("Users", "Email")]);

        Assert.Empty(_rule.Analyze(migration, Build.SqlServer()));
    }

    [Fact]
    public void Analyze_AddColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_Add", [Build.AddColumn("Users", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
