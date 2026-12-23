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
    public void Analyze_OnMySql_ReportsErrorWithTheCostOfNotEnforced()
    {
        // Measured on 8.4 and 9.7: ALGORITHM=COPY, LOCK=SHARED. The online-DDL page does not mention it.
        MigrationInfo migration = Build.Migration("005_Check", [Build.AddCheckConstraint("Orders", "CK_Orders_Qty")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.MySql()));

        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("copies the table", diagnostic.Message);
        Assert.Contains("error 3819", diagnostic.Message); // measured: MySQL refuses rows that break the condition
        Assert.Contains("NOT ENFORCED only moves the cost", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnMySql5_IsSilent()
    {
        // MySQL before 8.0.16 parses CHECK and ignores it.
        MigrationInfo migration = Build.Migration("006_Check", [Build.AddCheckConstraint("Orders", "CK_Orders_Qty")]);

        Assert.Empty(_rule.Analyze(migration, Build.MySql(5)));
    }

    [Fact]
    public void Analyze_AddColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_Add", [Build.AddColumn("Orders", "Note")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
