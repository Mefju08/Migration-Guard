using Microsoft.EntityFrameworkCore.Migrations.Operations;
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

    [Theory]
    [InlineData("Sales", "Orders", "Archive", "Moves table \"Orders\" from schema \"Sales\" to schema \"Archive\".")]
    [InlineData("Sales", null, "Archive", "Moves table \"Orders\" from schema \"Sales\" to schema \"Archive\".")]
    [InlineData(null, "Orders", "Archive", "Moves table \"Orders\" from the default schema to schema \"Archive\".")]
    [InlineData("Sales", "Orders", null, "Moves table \"Orders\" from schema \"Sales\" to the default schema.")]
    [InlineData("Sales", "Invoices", "Archive", "Renames table \"Orders\" to \"Invoices\" and moves it from schema \"Sales\" to schema \"Archive\".")]
    // PostgreSQL leaves the table where it is, SQL Server moves it to the default schema.
    [InlineData("Sales", "Invoices", null, "Renames table \"Orders\" to \"Invoices\".")]
    [InlineData("Sales", "Invoices", "Sales", "Renames table \"Orders\" to \"Invoices\".")]
    public void Analyze_TableInAnotherSchema_NamesWhatChanges(string? schema, string? newName, string? newSchema, string message)
    {
        MigrationInfo migration = Build.Migration(
            "004_MoveOrders",
            [new RenameTableOperation { Name = "Orders", Schema = schema, NewName = newName, NewSchema = newSchema }]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.SqlServer()));

        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.StartsWith(message, diagnostic.Message);
    }

    [Fact]
    public void Analyze_AddColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("003_AddAge", [Build.AddColumn("Users", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
