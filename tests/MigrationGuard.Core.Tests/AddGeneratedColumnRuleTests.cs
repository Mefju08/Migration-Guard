using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class AddGeneratedColumnRuleTests
{
    private readonly AddGeneratedColumnRule _rule = new();

    [Fact]
    public void Analyze_StoredGeneratedColumn_OnPostgreSql_ReportsError()
    {
        MigrationInfo migration = Build.Migration(
            "001_Generated",
            [Build.GeneratedColumn("Orders", "TotalWithTax", stored: true)]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0013, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("TotalWithTax", diagnostic.Message);
    }

    [Fact]
    public void Analyze_VirtualGeneratedColumn_IsSilent()
    {
        // Per the PostgreSQL docs a virtual generated column never requires a rewrite.
        MigrationInfo migration = Build.Migration(
            "002_Generated",
            [Build.GeneratedColumn("Orders", "TotalWithTax", stored: false)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_StoredGeneratedColumn_OnMySql_ReportsError()
    {
        // "ADD COLUMN is not an in-place operation for stored columns ... the table is rebuilt" and
        // concurrent DML is not permitted (MySQL 8.4).
        MigrationInfo migration = Build.Migration(
            "007_Generated",
            [Build.GeneratedColumn("Orders", "TotalWithTax", stored: true)]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.MySql()));

        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("VIRTUAL", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_StoredGeneratedColumn_WithOraclesProvider_IsSilent()
    {
        // Measured: this provider leaves STORED out, so MySQL adds a virtual column, at once.
        MigrationInfo migration = Build.Migration(
            "007_Generated",
            [Build.GeneratedColumn("Orders", "TotalWithTax", stored: true)]);

        Assert.Empty(_rule.Analyze(migration, new AnalysisContext(new MySqlProfile(8, "MySql.EntityFrameworkCore"))));
    }

    [Fact]
    public void Analyze_VirtualGeneratedColumn_OnMySql_IsSilent()
    {
        // A VIRTUAL generated column is instant/in-place on MySQL — the rule only fires on IsStored.
        MigrationInfo migration = Build.Migration(
            "008_Generated",
            [Build.GeneratedColumn("Orders", "TotalWithTax", stored: false)]);

        Assert.Empty(_rule.Analyze(migration, Build.MySql()));
    }

    [Fact]
    public void Analyze_PlainColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("003_Add", [Build.AddColumn("Orders", "Note")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_OnPostgreSql16_DoesNotSuggestVirtualGeneratedColumns()
    {
        // Virtual generated columns only exist from PostgreSQL 18 — suggesting them on 16 is unactionable.
        MigrationInfo migration = Build.Migration(
            "005_Generated",
            [Build.GeneratedColumn("Orders", "TotalWithTax", stored: true)]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql(16)));

        Assert.DoesNotContain("Use a virtual generated column", diagnostic.SafeAlternative);
        Assert.Contains("backfill", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnPostgreSql18_SuggestsVirtualGeneratedColumns()
    {
        MigrationInfo migration = Build.Migration(
            "006_Generated",
            [Build.GeneratedColumn("Orders", "TotalWithTax", stored: true)]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql(18)));

        Assert.Contains("virtual generated column", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "004_Generated",
            [Build.GeneratedColumn("Orders", "TotalWithTax", stored: true)]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }
}
