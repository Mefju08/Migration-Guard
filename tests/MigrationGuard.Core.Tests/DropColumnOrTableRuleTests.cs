using Microsoft.EntityFrameworkCore.Migrations.Operations;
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

    /// <summary>Tried on PostgreSQL, MySQL and SQL Server: without a default in the database every INSERT of the version that
    /// no longer maps a required column fails.</summary>
    [Fact]
    public void Advice_ForAColumn_CoversTheRequiredColumnThatStaysBehind()
    {
        string advice = Assert.Single(_rule.Analyze(Build.Migration("001", [Build.DropColumn("Users", "Email")]), Build.UnknownProvider())).SafeAlternative!;

        Assert.Contains("remove the property, delete only DropColumn from the generated migration", advice);
        Assert.Contains("NOT NULL without a default in the database", advice);
        Assert.Contains("every INSERT of the new version fails", advice);
        Assert.DoesNotContain("nullable", advice); // the old version cannot read NULL
    }

    [Fact]
    public void Advice_ForATable_DoesNotSpeakOfAColumn()
    {
        string advice = Assert.Single(_rule.Analyze(Build.Migration("001", [Build.DropTable("Users")]), Build.UnknownProvider())).SafeAlternative!;

        Assert.Contains("stop using the table and deploy first", advice);
        Assert.DoesNotContain("INSERT", advice);
    }

    [Fact]
    public void TheAdvisedStep_ADefaultForTheColumnThatStaysBehind_IsNotReportedByAnyRule()
    {
        ProviderProfile[] providers =
            [DbProvider.PostgreSql(16), DbProvider.MySql(8), DbProvider.SqlServer(2022), DbProvider.SqlServer(2022, SqlServerEdition.Standard), DbProvider.Unknown()];

        Assert.All(providers, provider =>
        {
            var addDefault = new AlterColumnOperation
            {
                Table = "Users",
                Name = "Email",
                ClrType = typeof(string),
                ColumnType = "varchar(100)",
                IsNullable = false,
                DefaultValue = "",
                OldColumn = new AddColumnOperation { ClrType = typeof(string), ColumnType = "varchar(100)", IsNullable = false },
            };
            Assert.Empty(MigrationAnalyzer.CreateDefault()
                .Analyze([Build.Migration("001_StopUsingEmail", [addDefault])], new AnalysisContext(provider)).Diagnostics);
        });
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
