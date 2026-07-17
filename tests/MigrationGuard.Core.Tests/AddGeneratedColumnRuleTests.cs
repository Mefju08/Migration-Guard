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
    public void Analyze_PlainColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("003_Add", [Build.AddColumn("Orders", "Note")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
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
