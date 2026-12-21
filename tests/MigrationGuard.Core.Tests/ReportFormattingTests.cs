using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>
/// Pins the report shape end users read in a failed test / CI log: findings grouped per migration,
/// header with counts, the [SafeToRun] audit trail with reasons, summary extras and notes.
/// </summary>
public class ReportFormattingTests
{
    private static Diagnostic Error(string migrationId, string ruleId = RuleIds.MC0001) =>
        new(ruleId, Severity.Error, migrationId, $"Message for {ruleId}.", "Do the safe thing.", "https://docs.example/" + ruleId);

    [Fact]
    public void FormatReport_GroupsFindingsUnderOneMigrationHeader()
    {
        var result = new AnalysisResult(
            [Error("001_First"), Error("001_First", RuleIds.MC0003), Error("002_Second")],
            Array.Empty<SuppressedDiagnostic>(),
            analyzedMigrationCount: 10,
            baselinedMigrationCount: 0,
            Array.Empty<string>());

        string report = DiagnosticFormatter.FormatReport(result);

        Assert.Contains("MigrationGuard found 3 issues in 2 of 10 migrations:", report);
        // The migration id appears once as a header, not on every finding line.
        Assert.Single(report.Split('\n'), line => line == "001_First");
        Assert.Contains("  MC0001 error: Message for MC0001.", report);
        Assert.Contains("  MC0003 error: Message for MC0003.", report);
    }

    [Fact]
    public void FormatReport_ListsSuppressionsWithTheirReasons()
    {
        var result = new AnalysisResult(
            [Error("001_First")],
            [new SuppressedDiagnostic(Error("002_Second", RuleIds.MC0003), "tabela ma 20 wierszy")],
            analyzedMigrationCount: 5,
            baselinedMigrationCount: 3,
            Array.Empty<string>());

        string report = DiagnosticFormatter.FormatReport(result);

        Assert.Contains("acknowledged by [SafeToRun] (1):", report);
        Assert.Contains("MC0003 002_Second — tabela ma 20 wierszy", report);
        Assert.Contains("1 acknowledged", report);
        Assert.Contains("3 baselined", report);
    }

    [Fact]
    public void FormatReport_WithErrors_SuggestsSafeToRunWithTheFirstErrorsRuleId()
    {
        var result = new AnalysisResult([Error("001_First", RuleIds.MC0002)]);

        string report = DiagnosticFormatter.FormatReport(result);

        Assert.Contains("[SafeToRun(\"MC0002\", \"why it is safe here\")]", report);
    }

    [Fact]
    public void FormatReport_CleanRun_StillShowsSuppressionsAndNotes()
    {
        // A clean run must not hide the audit trail: what was acknowledged, and configuration gaps.
        var result = new AnalysisResult(
            Array.Empty<Diagnostic>(),
            [new SuppressedDiagnostic(Error("001_First"), "zweryfikowano ręcznie")],
            analyzedMigrationCount: 4,
            baselinedMigrationCount: 0,
            ["provider not configured — provider-specific rules did not run."]);

        string report = DiagnosticFormatter.FormatReport(result);

        Assert.StartsWith("MigrationGuard: no issues found.", report);
        Assert.Contains("acknowledged by [SafeToRun] (1):", report);
        Assert.Contains("note: provider not configured", report);
        Assert.DoesNotContain("[SafeToRun(\"", report.Replace("acknowledged by [SafeToRun]", ""));
    }

    [Fact]
    public void FormatReport_CleanButFullyBaselined_ShowsTheBaselinedCount()
    {
        // A run that skipped its whole history via the baseline must not read as a full clean bill of
        // health — the counts must surface even on the clean path.
        var result = new AnalysisResult(
            Array.Empty<Diagnostic>(),
            Array.Empty<SuppressedDiagnostic>(),
            analyzedMigrationCount: 0,
            baselinedMigrationCount: 42,
            Array.Empty<string>());

        string report = DiagnosticFormatter.FormatReport(result);

        Assert.Contains("no issues found. (0 analyzed, 42 baselined)", report);
    }

    [Fact]
    public void FormatReport_BareDiagnosticsOverload_OmitsTheMigrationCountPhrase()
    {
        string report = DiagnosticFormatter.FormatReport(new[] { Error("001_First") });

        Assert.Contains("MigrationGuard found 1 issue:", report);
        Assert.DoesNotContain(" of ", report.Split('\n')[0]);
    }

    private static AnalysisResult Covered(int operations, int rawSql, params Diagnostic[] diagnostics) =>
        new(
            diagnostics,
            Array.Empty<SuppressedDiagnostic>(),
            analyzedMigrationCount: 1,
            baselinedMigrationCount: 0,
            Array.Empty<string>(),
            operations,
            rawSql);

    [Fact]
    public void FormatReport_WithRawSql_SaysHowManyOperationsTheRulesDidNotSee()
    {
        string report = DiagnosticFormatter.FormatReport(Covered(43, 2, Error("001_First")));

        Assert.Single(
            report.Split('\n'),
            "Coverage: rules ran on 41 of 43 operations; 2 raw SQL operation(s) were not analyzed.");
    }

    [Fact]
    public void FormatReport_CleanRun_StillShowsCoverage()
    {
        string report = DiagnosticFormatter.FormatReport(Covered(5, 0));

        Assert.Equal("MigrationGuard: no issues found.\nCoverage: rules ran on 5 of 5 operations.", report);
    }

    [Fact]
    public void FormatReport_NoOperationsOrHandBuiltResult_HasNoCoverageLine()
    {
        Assert.DoesNotContain("Coverage:", DiagnosticFormatter.FormatReport(Covered(0, 0)));
        Assert.DoesNotContain("Coverage:", DiagnosticFormatter.FormatReport([Error("001_First")]));
    }

    [Fact]
    public void FormatReport_ShowsTheSourceLocationUnderTheFinding()
    {
        Diagnostic located = Error("001_First") with { Location = new SourceLocation(@"C:\src\App\Migrations\001_First.cs", 13) };

        string report = DiagnosticFormatter.FormatReport(new AnalysisResult([located]));

        Assert.Contains(
            "  MC0001 error: Message for MC0001.\n      at: C:\\src\\App\\Migrations\\001_First.cs:13\n      safe: Do the safe thing.\n",
            report);
    }

    [Fact]
    public void FormatReport_WithoutSourceLocation_HasNoAtLine()
    {
        string report = DiagnosticFormatter.FormatReport(new AnalysisResult([Error("001_First")]));

        Assert.DoesNotContain("at: ", report);
    }
}
