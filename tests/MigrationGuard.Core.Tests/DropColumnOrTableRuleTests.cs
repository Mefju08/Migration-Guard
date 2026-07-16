using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class DropColumnOrTableRuleTests
{
    private readonly DropColumnOrTableRule _rule = new();

    [Fact]
    public void Analyze_DropColumn_ReportsError()
    {
        MigrationInfo migration = Build.Migration("001_DropEmail", [Build.DropColumn("Users", "Email")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0001, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Equal("001_DropEmail", diagnostic.MigrationId);
        Assert.Contains("Email", diagnostic.Message);
        Assert.Contains("Users", diagnostic.Message);
        Assert.NotNull(diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_DropTable_ReportsError()
    {
        MigrationInfo migration = Build.Migration("002_DropUsers", [Build.DropTable("Users")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0001, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("Users", diagnostic.Message);
    }

    [Fact]
    public void Analyze_IsProviderAgnostic_FiresOnUnknownProvider()
    {
        MigrationInfo migration = Build.Migration("003_Drop", [Build.DropColumn("Users", "Email")]);

        Assert.Single(_rule.Analyze(migration, Build.UnknownProvider()));
    }

    [Fact]
    public void Analyze_AddColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_AddAge", [Build.AddColumn("Users", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
