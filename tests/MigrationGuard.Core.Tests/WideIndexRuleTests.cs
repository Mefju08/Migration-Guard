using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class WideIndexRuleTests
{
    private readonly WideIndexRule _rule = new();

    [Fact]
    public void Analyze_NonUniqueIndexOverFourColumns_ReportsInfo()
    {
        MigrationInfo migration = Build.Migration(
            "001_Wide",
            [Build.IndexOver("Orders", "IX_Wide", unique: false, "A", "B", "C", "D")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0017, diagnostic.RuleId);
        Assert.Equal(Severity.Info, diagnostic.Severity);
        Assert.Contains("4 columns", diagnostic.Message);
    }

    [Fact]
    public void Analyze_NonUniqueIndexAtTheLimit_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "002_AtLimit",
            [Build.IndexOver("Orders", "IX_Three", unique: false, "A", "B", "C")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_WideUniqueIndex_IsSilent()
    {
        // A unique index's width is dictated by the constraint, so it is exempt.
        MigrationInfo migration = Build.Migration(
            "003_WideUnique",
            [Build.IndexOver("Orders", "IX_WideUnique", unique: true, "A", "B", "C", "D")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_IndexWithoutColumns_IsSilentInsteadOfThrowing()
    {
        // EF declares CreateIndexOperation.Columns as `null!`; an operation built without it must not
        // take the whole analysis down.
        var index = new Microsoft.EntityFrameworkCore.Migrations.Operations.CreateIndexOperation
        {
            Name = "IX_NoColumns",
            Table = "Orders",
        };
        MigrationInfo migration = Build.Migration("005_NoColumns", [index]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_IsProviderAgnostic_FiresOnUnknownProvider()
    {
        MigrationInfo migration = Build.Migration(
            "004_Wide",
            [Build.IndexOver("Orders", "IX_Wide", unique: false, "A", "B", "C", "D")]);

        Assert.Single(_rule.Analyze(migration, Build.UnknownProvider()));
    }
}
