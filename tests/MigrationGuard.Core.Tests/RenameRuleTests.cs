using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class RenameRuleTests
{
    private readonly RenameRule _rule = new();

    [Fact]
    public void Analyze_RenameColumn_ReportsError()
    {
        MigrationInfo migration = Build.Migration(
            "001_RenameEmail",
            [Build.RenameColumn("Users", "Email", "EmailAddress")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0002, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("Email", diagnostic.Message);
        Assert.Contains("EmailAddress", diagnostic.Message);
        Assert.NotNull(diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_RenameTable_ReportsError()
    {
        MigrationInfo migration = Build.Migration(
            "002_RenameUsers",
            [Build.RenameTable("Users", "Accounts")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0002, diagnostic.RuleId);
        Assert.Contains("Users", diagnostic.Message);
        Assert.Contains("Accounts", diagnostic.Message);
    }

    [Fact]
    public void Analyze_AddColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("003_AddAge", [Build.AddColumn("Users", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
