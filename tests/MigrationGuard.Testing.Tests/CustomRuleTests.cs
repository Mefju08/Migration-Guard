using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;
using MigrationGuard.Fixtures;

namespace MigrationGuard.Testing.Tests;

/// <summary>
/// Executable proof of the "Writing your own rule" section of the README: a user-supplied
/// <see cref="IMigrationRule"/> composed with the built-in set through the public engine API. If this
/// stops compiling, the documented extension point has broken.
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
