using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Release;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>What each verdict about the release does to MC0001 and MC0002 in the engine and in the report (ADR-007).</summary>
public class ReleaseVerdictTests
{
    private const string Id = "2_New";

    private static readonly MigrationOperation Drop = Build.DropColumn("Customers", "Bio");
    private static readonly MigrationOperation Rename = Build.RenameTable("Orders", "Sales");

    [Theory]
    [InlineData(ReleaseVerdict.NotCompared, Severity.Error)]
    [InlineData(ReleaseVerdict.StillMapped, Severity.Error)]
    [InlineData(ReleaseVerdict.NeverMapped, Severity.Error)]
    [InlineData(ReleaseVerdict.Unconfirmed, Severity.Warning)]
    public void Verdict_DecidesTheSeverityOfBothRules(ReleaseVerdict verdict, Severity expected)
    {
        AnalysisResult result = Analyze(verdict);

        Assert.Equal([(RuleIds.MC0001, expected), (RuleIds.MC0002, expected)], result.Diagnostics.Select(d => (d.RuleId, d.Severity)));
        Assert.All(result.Diagnostics, d => Assert.Equal(verdict, d.Release));
        Assert.Empty(result.Release!.Unused);
    }

    [Fact]
    public void NotUsed_IsNoFindingButStaysInTheResult()
    {
        AnalysisResult result = Analyze(ReleaseVerdict.NotUsed);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(("v1", "abc1234"), (result.Release!.Ref, result.Release.Commit));
        Assert.Equal([RuleIds.MC0001, RuleIds.MC0002], result.Release.Unused.Select(d => d.RuleId));
        Assert.All(result.Release.Unused, d => Assert.Equal(Severity.None, d.Severity));
    }

    [Theory]
    [InlineData(Severity.Error, ReleaseVerdict.Unconfirmed, Severity.Warning)]
    [InlineData(Severity.Info, ReleaseVerdict.Unconfirmed, Severity.Info)]
    [InlineData(Severity.Warning, ReleaseVerdict.StillMapped, Severity.Warning)]
    public void ConfiguredSeverity_CannotRaiseADoubt(Severity configured, ReleaseVerdict verdict, Severity expected) =>
        Assert.Equal(expected, Analyze(verdict, configured).Diagnostics.First(d => d.RuleId == RuleIds.MC0001).Severity);

    [Theory]
    [InlineData(ReleaseVerdict.NotUsed)]
    [InlineData(ReleaseVerdict.Unconfirmed)]
    public void DisabledRule_SaysNothing(ReleaseVerdict verdict)
    {
        AnalysisResult result = Analyze(verdict, Severity.None);

        Assert.DoesNotContain(result.Diagnostics.Concat(result.Release!.Unused), d => d.RuleId == RuleIds.MC0001);
    }

    [Fact]
    public void NotUsed_NeedsNoSafeToRun()
    {
        var acknowledged = new SafeToRunSuppression(RuleIds.MC0001, "reviewed");

        Assert.Empty(Analyze(ReleaseVerdict.NotUsed, suppressions: acknowledged).Suppressed);
        Assert.Single(Analyze(ReleaseVerdict.Unconfirmed, suppressions: acknowledged).Suppressed);
    }

    [Fact]
    public void WithoutARelease_TheVerdictIsNull()
    {
        AnalysisResult result = MigrationAnalyzer.CreateDefault().Analyze([Build.Migration(Id, [Build.DropTable("Old")])], Build.PostgreSql());

        Assert.Null(result.Release);
        Assert.Null(result.Diagnostics.Single(d => d.RuleId == RuleIds.MC0001).Release);
    }

    [Fact]
    public void MigrationsOfTheRelease_AreNotAnalyzed()
    {
        MigrationInfo[] migrations = [Build.Migration("1_Released", [Build.DropTable("Old")]), Build.Migration(Id, [Drop])];

        AnalysisResult result = new MigrationAnalyzer([new DropColumnOrTableRule()]).Analyze(migrations, Context(ReleaseVerdict.StillMapped));

        Assert.Equal((1, 1), (result.AnalyzedMigrationCount, result.BaselinedMigrationCount));
        Assert.Equal(Id, Assert.Single(result.Diagnostics).MigrationId);
        Assert.Contains("a note of the release", result.Notes);
    }

    [Fact]
    public void TextReport_ListsWhatTheReleaseDoesNotUseAndWhatWasNotChecked()
    {
        string report = DiagnosticFormatter.FormatReport(Analyze(ReleaseVerdict.NotUsed));

        Assert.StartsWith("MigrationGuard: no issues found.", report);
        Assert.Contains(
            "\n\nChecked against release v1 (abc1234):\n" +
            "  MC0001 2_New: Drops column \"Bio\" from \"Customers\". Because.\n" +
            "  MC0002 2_New: Renames table \"Orders\" to \"Sales\". Because.\n" +
            "  Not checked: other versions",
            report);
    }

    private static AnalysisResult Analyze(
        ReleaseVerdict verdict, Severity? configured = null, params SafeToRunSuppression[] suppressions) =>
        new MigrationAnalyzer([new DropColumnOrTableRule(), new RenameRule()]).Analyze(
            [Build.Migration(Id, [Drop, Rename], suppressions: suppressions)],
            Context(verdict),
            new AnalysisOptions
            {
                SeverityOverrides = configured is { } severity
                    ? new Dictionary<string, Severity> { [RuleIds.MC0001] = severity }
                    : new Dictionary<string, Severity>(),
            });

    private static AnalysisContext Context(ReleaseVerdict verdict) => Build.PostgreSql().With(new ReleaseContext(
        "v1",
        "abc1234",
        new HashSet<string> { "1_Released" },
        ["a note of the release"],
        new Dictionary<MigrationOperation, ReleaseUse>
        {
            [Drop] = new(verdict, "Because."),
            [Rename] = new(verdict, "Because."),
        }), leftBehind: null);
}
