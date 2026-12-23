using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;
using MigrationGuard.Fixtures;

namespace MigrationGuard.Testing.Tests;

/// <summary>
/// Executable proof of the "Writing your own rule" section of the README: a user-supplied
/// <see cref="IMigrationRule"/> added through <see cref="MigrationGuardOptions.AddRule"/>, or composed
/// with the built-in set through the public engine API. If this stops compiling, the documented
/// extension point has broken.
/// </summary>
public class CustomRuleTests
{
    private sealed class NoTruncateRule : IMigrationRule
    {
        public string Id => "APP0001";

        public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
        {
            foreach (MigrationOperation op in migration.UpOperations)
            {
                if (op is SqlOperation sql && sql.Sql.Contains("TRUNCATE", StringComparison.OrdinalIgnoreCase))
                    yield return new Diagnostic(
                        Id, Severity.Error, migration.Id,
                        "TRUNCATE in a migration empties the table with no way back.",
                        "Delete in batches from a maintenance job instead.");
            }
        }
    }

    /// <summary>Fires on the one raw UPDATE in the fixtures (AddOrderSummaryWithBackfill).</summary>
    private sealed class NoRawUpdateRule : IMigrationRule
    {
        public string Id => "APP0001";

        public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx) =>
            migration.UpOperations
                .OfType<SqlOperation>()
                .Where(sql => sql.Sql.Contains("UPDATE", StringComparison.OrdinalIgnoreCase))
                .Select(_ => new Diagnostic(Id, Severity.Error, migration.Id, "Raw UPDATE in a migration."));
    }

    private sealed class ThrowingRule : IMigrationRule
    {
        public string Id => "APP0002";

        public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx) =>
            throw new NotSupportedException("boom");
    }

    /// <summary>Only an added rule can fail the run: every built-in Error is a Warning here.</summary>
    private static void PostgresWithBuiltInErrorsDowngraded(MigrationGuardOptions o)
    {
        o.Provider = DbProvider.PostgreSql(16);
        foreach (string id in new[]
                 {
                     RuleIds.MC0001, RuleIds.MC0002, RuleIds.MC0003, RuleIds.MC0004, RuleIds.MC0005,
                     RuleIds.MC0006, RuleIds.MC0012, RuleIds.MC0013, RuleIds.MC0014, RuleIds.MC0015, RuleIds.MC0018,
                 })
            o.Severity(id, Severity.Warning);
    }

    [Fact]
    public void AddRule_ErrorFromTheAddedRule_FailsAssert()
    {
        MigrationGuardException ex = Assert.Throws<MigrationGuardException>(() =>
            MigrationCheck.Assert<FixturesContext>(o =>
            {
                PostgresWithBuiltInErrorsDowngraded(o);
                o.AddRule(new NoRawUpdateRule());
            }));

        Assert.Contains("APP0001 error", ex.Message);
        Diagnostic error = Assert.Single(ex.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal("20260717063332_AddOrderSummaryWithBackfill", error.MigrationId);
    }

    [Fact]
    public void AddRule_SeverityOverrideAppliesToTheAddedRule()
    {
        static void Configure(MigrationGuardOptions o)
        {
            PostgresWithBuiltInErrorsDowngraded(o);
            o.AddRule(new NoRawUpdateRule()).Severity("APP0001", Severity.Warning);
        }

        MigrationCheck.Assert<FixturesContext>(Configure);
        AnalysisResult result = MigrationCheck.Analyze<FixturesContext>(Configure);

        Assert.Equal(Severity.Warning, Assert.Single(result.Diagnostics, d => d.RuleId == "APP0001").Severity);
    }

    [Fact]
    public void AddRule_ExceptionFromTheAddedRule_IsNotWrapped()
    {
        NotSupportedException ex = Assert.Throws<NotSupportedException>(() =>
            MigrationCheck.Assert<FixturesContext>(o => o.AddRule(new ThrowingRule())));

        Assert.Equal("boom", ex.Message);
    }

    private static AnalysisResult AnalyzeWithCustomRule(AnalysisOptions? options = null)
    {
        ProviderProfile provider = DbProvider.PostgreSql(16);

        IReadOnlyList<MigrationInfo> migrations = MigrationLoader.Load(
            typeof(FixturesContext).Assembly, typeof(FixturesContext), provider.ActiveProvider);

        var analyzer = new MigrationAnalyzer([.. MigrationAnalyzer.DefaultRules(), new NoTruncateRule()]);

        return analyzer.Analyze(migrations, new AnalysisContext(provider), options);
    }

    [Fact]
    public void CustomRule_RunsAlongsideTheBuiltInRules()
    {
        AnalysisResult result = AnalyzeWithCustomRule();

        // The fixtures contain no TRUNCATE, so the custom rule is silent...
        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId == "APP0001");
        // ...while the built-in rules still report as usual.
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0001);
    }

    [Fact]
    public void CustomRule_FiresOnItsOwnCondition()
    {
        var migration = new MigrationInfo(
            "001_Truncate",
            [new SqlOperation { Sql = "TRUNCATE TABLE \"Orders\"" }],
            []);

        var analyzer = new MigrationAnalyzer([new NoTruncateRule()]);

        AnalysisResult result = analyzer.Analyze([migration], new AnalysisContext(DbProvider.PostgreSql(16)));

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("APP0001", diagnostic.RuleId);
        Assert.True(result.HasErrors);
    }

    [Fact]
    public void CustomRule_HonoursSeverityOverridesLikeABuiltInRule()
    {
        var migration = new MigrationInfo(
            "001_Truncate",
            [new SqlOperation { Sql = "TRUNCATE TABLE \"Orders\"" }],
            []);

        var analyzer = new MigrationAnalyzer([new NoTruncateRule()]);
        var options = new AnalysisOptions
        {
            SeverityOverrides = new Dictionary<string, Severity> { ["APP0001"] = Severity.None },
        };

        AnalysisResult result = analyzer.Analyze([migration], new AnalysisContext(DbProvider.PostgreSql(16)), options);

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void CustomRule_IsSuppressedBySafeToRunLikeABuiltInRule()
    {
        var migration = new MigrationInfo(
            "001_Truncate",
            [new SqlOperation { Sql = "TRUNCATE TABLE \"Orders\"" }],
            [],
            [new SafeToRunSuppression("APP0001", "one-off table, verified empty")]);

        var analyzer = new MigrationAnalyzer([new NoTruncateRule()]);

        AnalysisResult result = analyzer.Analyze([migration], new AnalysisContext(DbProvider.PostgreSql(16)));

        Assert.Empty(result.Diagnostics);
    }
}
