using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class MigrationAnalyzerTests
{
    private readonly MigrationAnalyzer _analyzer = MigrationAnalyzer.CreateDefault();
    private readonly AnalysisContext _pg = Build.PostgreSql();

    [Fact]
    public void CreateDefault_WiresEveryRule()
    {
        Assert.Equal(18, MigrationAnalyzer.DefaultRules().Count);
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
}
