using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class AddCheckConstraintRuleTests
{
    private readonly AddCheckConstraintRule _rule = new();

    [Fact]
    public void Analyze_AddCheckConstraint_OnPostgreSql_ReportsError()
    {
        MigrationInfo migration = Build.Migration("001_Check", [Build.AddCheckConstraint("Orders", "CK_Orders_Qty")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0012, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("CK_Orders_Qty", diagnostic.Message);
        Assert.Contains("NOT VALID", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration("002_Check", [Build.AddCheckConstraint("Orders", "CK_Orders_Qty")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }

    [Fact]
    public void Analyze_OnSqlServer_ReportsErrorWithNocheckAdvice()
    {
        // Verified: WITH CHECK (the default for new constraints) validates existing data while ALTER
        // TABLE holds a Sch-M lock; WITH NOCHECK is the documented escape (constraint stays untrusted).
        MigrationInfo migration = Build.Migration("003_Check", [Build.AddCheckConstraint("Orders", "CK_Orders_Qty")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.SqlServer()));

        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("Sch-M", diagnostic.Message);
        Assert.Contains("WITH NOCHECK", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnMySql_IsSilent()
    {
        // CHECK constraints are not on the MySQL online-DDL page — no verified fact, so the rule stays
        // silent for MySQL rather than invent a lock claim.
        MigrationInfo migration = Build.Migration("005_Check", [Build.AddCheckConstraint("Orders", "CK_Orders_Qty")]);

        Assert.Empty(_rule.Analyze(migration, Build.MySql()));
    }

    [Fact]
    public void Analyze_AddColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_Add", [Build.AddColumn("Orders", "Note")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
