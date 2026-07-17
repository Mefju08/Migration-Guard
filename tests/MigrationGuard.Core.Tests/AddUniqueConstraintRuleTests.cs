using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class AddUniqueConstraintRuleTests
{
    private readonly AddUniqueConstraintRule _rule = new();

    [Fact]
    public void Analyze_AddUniqueConstraint_OnPostgreSql_ReportsError()
    {
        MigrationInfo migration = Build.Migration("001_Unique", [Build.AddUniqueConstraint("Orders", "AK_Orders_Code")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0015, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("AK_Orders_Code", diagnostic.Message);
        Assert.Contains("USING INDEX", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_UniqueIndex_IsSilent()
    {
        // A unique index created via CreateIndex is MC0003's territory, not MC0015's.
        MigrationInfo migration = Build.Migration(
            "002_Index",
            [Build.IndexOver("Orders", "IX_Orders_Code", unique: true, "Code")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration("003_Unique", [Build.AddUniqueConstraint("Orders", "AK_Orders_Code")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }
}
