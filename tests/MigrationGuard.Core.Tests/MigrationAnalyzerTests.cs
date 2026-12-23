using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class MigrationAnalyzerTests
{
    private readonly MigrationAnalyzer _analyzer = MigrationAnalyzer.CreateDefault();
    private readonly AnalysisContext _pg = Build.PostgreSql();

    [Fact]
    public void CreateDefault_WiresEveryRule()
    {
        Assert.Equal(19, MigrationAnalyzer.DefaultRules().Count);
    }

    [Fact]
    public void Analyze_ReportsDiagnosticsFromEveryRule()
    {
        var migrations = new[]
        {
            Build.Migration("001_Drop", [Build.DropColumn("Users", "Email")]),
            Build.Migration("002_Rename", [Build.RenameColumn("Users", "Name", "FullName")]),
            Build.Migration("003_Index", [Build.CreateIndex("Users", "IX_Users_Name", "Name")]),
        };

        AnalysisResult result = _analyzer.Analyze(migrations, _pg);

        Assert.Equal(3, result.Diagnostics.Count);
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0001);
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0002);
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0003);
        Assert.True(result.HasErrors);
    }

    [Theory]
    [InlineData(RuleIds.MC0001)]
    [InlineData(RuleIds.MC0002)]
    [InlineData(RuleIds.MC0003)]
    public void Analyze_SafeToRunSuppression_SilencesTheNamedRule(string ruleId)
    {
        MigrationInfo migration = Build.Migration(
            "001_All",
            [
                Build.DropColumn("Users", "Email"),
                Build.RenameColumn("Users", "Name", "FullName"),
                Build.CreateIndex("Users", "IX_Users_Name", "Name"),
            ],
            down: null,
            new SafeToRunSuppression(ruleId, "verified safe for this table"));

        AnalysisResult result = _analyzer.Analyze([migration], _pg);

        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId == ruleId);
        Assert.Equal(2, result.Diagnostics.Count);
    }

    [Fact]
    public void Analyze_BaselineMigration_IsSkippedEntirely()
    {
        MigrationInfo migration = Build.Migration("001_Legacy", [Build.DropColumn("Users", "Email")]);
        var options = new AnalysisOptions { Baseline = new HashSet<string> { "001_Legacy" } };

        AnalysisResult result = _analyzer.Analyze([migration], _pg, options);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Analyze_SuppressionsAndBaseline_StayVisibleOnTheResult()
    {
        // Silently vanishing suppressions are an audit hole: the result must say what was acknowledged
        // (with the recorded reason) and how many migrations the baseline skipped.
        var suppressedMigration = Build.Migration(
            "002_Drop",
            [Build.DropColumn("Users", "Email")],
            down: null,
            new SafeToRunSuppression(RuleIds.MC0001, "kolumna nieużywana od 2025"));
        var baselinedMigration = Build.Migration("001_Legacy", [Build.DropColumn("Users", "Name")]);
        var options = new AnalysisOptions { Baseline = new HashSet<string> { "001_Legacy" } };

        AnalysisResult result = _analyzer.Analyze([baselinedMigration, suppressedMigration], _pg, options);

        Assert.Empty(result.Diagnostics);
        SuppressedDiagnostic suppressed = Assert.Single(result.Suppressed);
        Assert.Equal(RuleIds.MC0001, suppressed.Diagnostic.RuleId);
        Assert.Equal("kolumna nieużywana od 2025", suppressed.Reason);
        Assert.Equal(1, result.BaselinedMigrationCount);
        Assert.Equal(1, result.AnalyzedMigrationCount);
    }

    [Fact]
    public void Analyze_UnknownProvider_AddsAConfigurationNote()
    {
        // The unknown-provider mode silently disables most rules — the result must say so instead of
        // looking like a full clean bill of health.
        MigrationInfo migration = Build.Migration("001_AddAge", [Build.AddColumn("Users", "Age")]);

        AnalysisResult result = _analyzer.Analyze([migration], Build.UnknownProvider());

        string note = Assert.Single(result.Notes);
        Assert.Contains("provider not configured", note);
    }

    [Fact]
    public void Analyze_ConfiguredProvider_HasNoNotes()
    {
        MigrationInfo migration = Build.Migration("001_AddAge", [Build.AddColumn("Users", "Age")]);

        AnalysisResult result = _analyzer.Analyze([migration], _pg);

        Assert.Empty(result.Notes);
    }

    [Fact]
    public void Analyze_OptionsNotes_FlowIntoResultNotesAheadOfEngineNotes()
    {
        // A caller-supplied note (e.g. auto-detection) is surfaced, and precedes any note the engine
        // adds itself. Here the provider is concrete, so the caller note is the only one.
        MigrationInfo migration = Build.Migration("001_AddAge", [Build.AddColumn("Users", "Age")]);
        var options = new AnalysisOptions { Notes = ["provider auto-detected as PostgreSQL"] };

        AnalysisResult result = _analyzer.Analyze([migration], _pg, options);

        string note = Assert.Single(result.Notes);
        Assert.Equal("provider auto-detected as PostgreSQL", note);
    }

    [Fact]
    public void Analyze_SeverityOverride_DowngradesRuleAndClearsErrors()
    {
        MigrationInfo migration = Build.Migration("001_Index", [Build.CreateIndex("Users", "IX_Users_Name", "Name")]);
        var options = new AnalysisOptions
        {
            SeverityOverrides = new Dictionary<string, Severity> { [RuleIds.MC0003] = Severity.Warning },
        };

        AnalysisResult result = _analyzer.Analyze([migration], _pg, options);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.False(result.HasErrors);
        Assert.Equal(1, result.Count(Severity.Warning));
    }

    [Fact]
    public void Analyze_RuleDisabledWithSeverityNone_ReportsNothingForThatRule()
    {
        MigrationInfo migration = Build.Migration(
            "001_All",
            [Build.CreateIndex("Users", "IX_Users_Name", "Name"), Build.DropColumn("Users", "Email")]);
        var options = new AnalysisOptions
        {
            SeverityOverrides = new Dictionary<string, Severity> { [RuleIds.MC0003] = Severity.None },
        };

        AnalysisResult result = _analyzer.Analyze([migration], _pg, options);

        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId == RuleIds.MC0003);
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0001);
    }

    [Fact]
    public void Analyze_EveryRuleDisabled_ProducesNoDiagnostics()
    {
        MigrationInfo migration = Build.Migration("001_Index", [Build.CreateIndex("Users", "IX_Users_Name", "Name")]);
        var options = new AnalysisOptions
        {
            SeverityOverrides = MigrationAnalyzer.DefaultRules()
                .ToDictionary(r => r.Id, _ => Severity.None, StringComparer.OrdinalIgnoreCase),
        };

        AnalysisResult result = _analyzer.Analyze([migration], _pg, options);

        Assert.Empty(result.Diagnostics);
        Assert.False(result.HasErrors);
    }

    [Fact]
    public void Analyze_CleanMigration_ProducesNoDiagnostics()
    {
        MigrationInfo migration = Build.Migration("001_AddAge", [Build.AddColumn("Users", "Age")]);

        AnalysisResult result = _analyzer.Analyze([migration], _pg);

        Assert.Empty(result.Diagnostics);
        Assert.False(result.HasErrors);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void Analyze_BlankSafeToRunReason_SilencesNothingAndSaysSo(string reason)
    {
        MigrationInfo migration = Build.Migration(
            "3_Blank",
            [Build.DropColumn("Users", "Email")],
            down: null,
            new SafeToRunSuppression(RuleIds.MC0001, reason));

        AnalysisResult result = _analyzer.Analyze([migration], _pg);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(RuleIds.MC0001, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Empty(result.Suppressed);
        string note = Assert.Single(result.Notes);
        Assert.Contains("3_Blank", note);
        Assert.Contains("MC0001", note);
        Assert.Contains("reason", note);
    }

    [Fact]
    public void Analyze_BlankReasonForARuleThatFoundNothing_IsStillReported()
    {
        MigrationInfo migration = Build.Migration(
            "3_Blank",
            [Build.AddColumn("Users", "Age")],
            down: null,
            new SafeToRunSuppression(RuleIds.MC0001, ""));

        AnalysisResult result = _analyzer.Analyze([migration], _pg);

        Assert.Empty(result.Diagnostics);
        Assert.Contains("3_Blank", Assert.Single(result.Notes));
    }

    [Fact]
    public void Analyze_BlankAndRealReasonForTheSameRule_UsesTheRealOneAndMentionsTheBlankOne()
    {
        MigrationInfo migration = Build.Migration(
            "3_Blank",
            [Build.DropColumn("Users", "Email")],
            down: null,
            new SafeToRunSuppression(RuleIds.MC0001, ""),
            new SafeToRunSuppression(RuleIds.MC0001, "column unused since 4.1"));

        AnalysisResult result = _analyzer.Analyze([migration], _pg);

        Assert.Empty(result.Diagnostics);
        Assert.Equal("column unused since 4.1", Assert.Single(result.Suppressed).Reason);
        Assert.Contains("3_Blank", Assert.Single(result.Notes));
    }

    [Fact]
    public void Analyze_BlankReasonOnABaselinedMigration_IsNotMentioned()
    {
        MigrationInfo migration = Build.Migration(
            "3_Blank",
            [Build.DropColumn("Users", "Email")],
            down: null,
            new SafeToRunSuppression(RuleIds.MC0001, ""));
        var options = new AnalysisOptions { Baseline = new HashSet<string> { "3_Blank" } };

        Assert.Empty(_analyzer.Analyze([migration], _pg, options).Notes);
    }

    [Fact]
    public void Analyze_CountsOperationsAndRawSqlTheRulesCannotSee()
    {
        var migrations = new[]
        {
            Build.Migration("001_Legacy", [Build.DropColumn("Users", "Name"), Build.Sql("VACUUM")]),
            Build.Migration(
                "002_Mixed",
                [Build.AddColumn("Users", "Age"),
                 Build.Sql("SET lock_timeout = '5s'"), // the tool's own advice is understood, so it is not "raw"
                 Build.Sql("UPDATE \"Users\" SET \"Age\" = 0")],
                down: [Build.DropColumn("Users", "Age")]),
            Build.Migration("003_Raw", [Build.Sql("REINDEX TABLE \"Users\"")]),
        };
        var options = new AnalysisOptions { Baseline = new HashSet<string> { "001_Legacy" } };

        AnalysisResult result = _analyzer.Analyze(migrations, _pg, options);

        Assert.Equal(4, result.OperationCount);
        Assert.Equal(2, result.UnanalyzedSqlCount);
    }

    [Fact]
    public void Analyze_DisabledOrAcknowledgedMC0010_DoesNotHideRawSqlFromTheCounts()
    {
        MigrationInfo migration = Build.Migration(
            "001_Raw",
            [Build.Sql("REINDEX TABLE \"Users\"")],
            down: null,
            new SafeToRunSuppression(RuleIds.MC0010, "reviewed"));
        var disabled = new AnalysisOptions
        {
            SeverityOverrides = new Dictionary<string, Severity> { [RuleIds.MC0010] = Severity.None },
        };

        Assert.Equal(1, _analyzer.Analyze([migration], _pg).UnanalyzedSqlCount);
        Assert.Equal(1, _analyzer.Analyze([migration], _pg, disabled).UnanalyzedSqlCount);
    }

    /// <summary>A project rule that points at the operation only when told to.</summary>
    private sealed class LocatedRule(bool pointsAtOperation) : IMigrationRule
    {
        public string Id => "ACME001";

        public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx) =>
        [
            new Diagnostic(
                Id, Severity.Warning, migration.Id, "found",
                Location: pointsAtOperation ? migration.LocationOf(migration.UpOperations[0]) : null),
        ];
    }

    [Theory]
    [InlineData(true, 13)]
    [InlineData(false, 11)] // the engine falls back to the first line of Up
    public void Analyze_FindingWithoutLocation_PointsAtTheMigration(bool pointsAtOperation, int expectedLine)
    {
        DropColumnOperation operation = Build.DropColumn("Users", "Name");
        var locations = new Dictionary<MigrationOperation, SourceLocation> { [operation] = new("m.cs", 13) };
        var open = new MigrationInfo("001_Open", [operation], [], location: new("m.cs", 11), operationLocations: locations);
        var acknowledged = new MigrationInfo(
            "002_Ack", [operation], [], [new SafeToRunSuppression("ACME001", "reviewed")],
            location: new("m.cs", 11), operationLocations: locations);

        AnalysisResult result = new MigrationAnalyzer([new LocatedRule(pointsAtOperation)]).Analyze([open, acknowledged], _pg);

        Assert.Equal(new SourceLocation("m.cs", expectedLine), Assert.Single(result.Diagnostics).Location);
        Assert.Equal(new SourceLocation("m.cs", expectedLine), Assert.Single(result.Suppressed).Diagnostic.Location);
    }
}
