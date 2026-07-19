using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class AddForeignKeyRuleTests
{
    private readonly AddForeignKeyRule _rule = new();

    [Fact]
    public void Analyze_AddForeignKey_OnPostgreSql_ReportsWarning()
    {
        MigrationInfo migration = Build.Migration("001_Fk", [Build.AddForeignKey("Orders", "FK_Orders_Customers")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0006, diagnostic.RuleId);
        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("FK_Orders_Customers", diagnostic.Message);
        Assert.Contains("SHARE ROW EXCLUSIVE", diagnostic.Message);  // provider-supplied risk, not a hardcoded generic
        Assert.NotNull(diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnSqlServer_ReportsWarningWithNocheckAdvice()
    {
        MigrationInfo migration = Build.Migration("003_Fk", [Build.AddForeignKey("Orders", "FK_Orders_Customers")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.SqlServer()));

        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("WITH NOCHECK", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnMySql_ReportsWarningWithCopyAdvice()
    {
        // With foreign_key_checks enabled (EF default) MySQL adds the FK with ALGORITHM=COPY.
        MigrationInfo migration = Build.Migration("004_Fk", [Build.AddForeignKey("Orders", "FK_Orders_Customers")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.MySql()));

        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("ALGORITHM=COPY", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration("002_Fk", [Build.AddForeignKey("Orders", "FK_Orders_Customers")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }
}
