using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class MigrationAnalyzerTests
{
    private readonly MigrationAnalyzer _analyzer = MigrationAnalyzer.CreateDefault();
    private readonly AnalysisContext _pg = Build.PostgreSql();

    [Fact]
    public void CreateDefault_WiresEveryRule()
    {
        Assert.Equal(17, MigrationAnalyzer.DefaultRules().Count);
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
