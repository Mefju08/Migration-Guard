using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class IrreversibleDownRuleTests
{
    private readonly IrreversibleDownRule _rule = new();

    [Fact]
    public void Analyze_UpBackfillsAndDownDrops_ReportsWarning()
    {
        MigrationInfo migration = Build.Migration(
            "001_Backfill",
            up: [Build.AddColumn("Users", "FullName"), Build.UpdateData("Users")],
            down: [Build.DropColumn("Users", "FullName")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0009, diagnostic.RuleId);
        Assert.Equal(Severity.Warning, diagnostic.Severity);
    }

    [Fact]
    public void Analyze_PlainAddThenDrop_IsSilent()
    {
        // Up adds a column, Down drops it, but Up ran no data backfill — acceptable, not flagged.
        MigrationInfo migration = Build.Migration(
            "002_Plain",
            up: [Build.AddColumn("Users", "Age")],
            down: [Build.DropColumn("Users", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_UpBackfillButDownDoesNotDestroy_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "003_Reversible",
            up: [Build.UpdateData("Users")],
            down: [Build.UpdateData("Users")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
