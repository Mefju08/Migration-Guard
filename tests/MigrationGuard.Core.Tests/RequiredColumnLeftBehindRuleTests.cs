using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Release;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class RequiredColumnLeftBehindRuleTests
{
    private static readonly AlterColumnOperation Alter = new() { Table = "Users", Name = "Bio", IsNullable = true };

    [Theory]
    [InlineData("PostgreSQL", Severity.Error, "Every INSERT of the new version into the table fails.")]
    [InlineData("SQL Server", Severity.Error, "Every INSERT of the new version into the table fails.")]
    [InlineData("MySQL", Severity.Warning, "Every INSERT of the new version into the table fails, unless the server runs without strict mode.")]
    [InlineData("Unknown", Severity.Warning, "Every INSERT of the new version into the table fails.")]
    public void NotNullWithoutADefault(string provider, Severity severity, string effect)
    {
        Diagnostic found = Assert.Single(Analyze(provider, madeNullableBy: null));

        Assert.Equal(("MC0019", severity, "2_StopUsingBio"), (found.RuleId, found.Severity, found.MigrationId));
        Assert.Equal(
            "The new version no longer maps column \"Bio\" of \"Users\", which stays in the database as NOT NULL without a default. " + effect,
            found.Message);
        Assert.Contains("AlterColumn", found.SafeAlternative);
        Assert.Contains("defaultValue", found.SafeAlternative);
    }

    [Theory]
    [InlineData("PostgreSQL", Severity.Error)]
    [InlineData("SQL Server", Severity.Error)]
    [InlineData("MySQL", Severity.Error)]
    [InlineData("Unknown", Severity.Warning)]
    public void MadeNullable(string provider, Severity severity)
    {
        Diagnostic found = Assert.Single(Analyze(provider, Alter));

        Assert.Equal(severity, found.Severity);
        Assert.Equal(
            "The new version no longer maps column \"Bio\" of \"Users\", which now allows NULL. The old version requires a value and " +
            "fails when it reads a row that the new version added.",
            found.Message);
        Assert.Contains("nullable: false", found.SafeAlternative);
        Assert.Equal(new SourceLocation("StopUsingBio.cs", 12), found.Location);
    }

    [Fact]
    public void OtherMigration_IsNotReported() => Assert.Empty(Analyze("PostgreSQL", null, migrationId: "3_Other"));

    [Fact]
    public void NobodyLookedForThem_ReportsNothing() =>
        Assert.Empty(new RequiredColumnLeftBehindRule().Analyze(Build.Migration("2_StopUsingBio", []), Build.PostgreSql()));

    [Fact]
    public void Notes_AreInTheResult()
    {
        AnalysisContext context = Build.PostgreSql().With(release: null, new ColumnsLeftBehind([], ["a note"]));

        AnalysisResult result = MigrationAnalyzer.CreateDefault().Analyze([Build.Migration("1_Initial", [])], context);

        Assert.Contains("a note", result.Notes);
    }

    private static IEnumerable<Diagnostic> Analyze(
        string provider, MigrationOperation? madeNullableBy, string migrationId = "2_StopUsingBio")
    {
        AnalysisContext context = provider switch
        {
            "PostgreSQL" => Build.PostgreSql(),
            "SQL Server" => Build.SqlServer(),
            "MySQL" => Build.MySql(),
            _ => Build.UnknownProvider(),
        };
        var leftBehind = new ColumnsLeftBehind([new ColumnLeftBehind("2_StopUsingBio", "Users", "Bio", madeNullableBy)], []);
        var migration = new MigrationInfo(
            migrationId, [Alter], [], operationLocations: new Dictionary<MigrationOperation, SourceLocation>
            {
                [Alter] = new("StopUsingBio.cs", 12),
            });
        return new RequiredColumnLeftBehindRule().Analyze(migration, context.With(release: null, leftBehind));
    }
}
