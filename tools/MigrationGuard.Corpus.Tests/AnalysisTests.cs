using System.Text.Json;
using System.Text.Json.Nodes;
using MigrationGuard.Core;

namespace MigrationGuard.Corpus.Tests;

/// <summary>The runner, started as a process like in the sandbox, on our own migrations.</summary>
public class AnalysisTests
{
    private static readonly Lazy<ProjectResult> WebApplication = new(() => Analyze(Built.WebFixture, ("WebContext", "postgresql")));

    [Theory]
    [InlineData("FixturesContext", "postgresql")]
    [InlineData("SqlServerFixturesContext", "sqlserver")]
    [InlineData("MySqlFixturesContext", "mysql")]
    public void Findings_AreThoseOfTheReleasedTool(string context, string engine)
    {
        ContextResult result = Assert.Single(Analyze(Built.Fixtures, (context, engine)).Contexts);

        Assert.Equal(FindingsOfTheTool(context, engine), result.Runs[0].Findings.Select(f => (f.Rule, f.Migration, f.File, f.Line)));
        Assert.Empty(result.Errors);
        Assert.Empty(result.Unreadable);
        Assert.StartsWith("8.0.", result.EfCore);
    }

    [Fact]
    public void AFinding_NamesItsOperation()
    {
        ContextResult result = Assert.Single(Analyze(Built.Fixtures, ("FixturesContext", "postgresql")).Contexts);

        Finding rawSql = Assert.Single(result.Runs[0].Findings, f => f.Rule == "MC0010");
        MigrationResult migration = Assert.Single(result.Migrations, m => m.Id == rawSql.Migration);

        Assert.Equal("20260717063332_AddOrderSummaryWithBackfill", migration.Id);
        Assert.Equal(["AddColumnOperation", "SqlOperation"], migration.Operations);
        Assert.Equal(1, rawSql.Operation);
        Assert.Equal(1, migration.UnanalyzedSql);
        Assert.Equal(Severity.Info, rawSql.Severity);
        Assert.Equal("tests/MigrationGuard.Fixtures/Migrations/20260717063332_AddOrderSummaryWithBackfill.cs", migration.File);
        Assert.Equal(21, rawSql.Line);
        Assert.Matches("^SqlOperation; creates-index=no; message=[0-9a-f]{8}$", rawSql.Shape);
    }

    [Fact]
    public void WithLargeTables_TheRulesThatNeedThemReportToo()
    {
        ContextResult result = Assert.Single(Analyze(Built.Fixtures, ("SqlServerFixturesContext", "sqlserver")).Contexts);

        Assert.Equal(
            [("enterprise", false), ("enterprise", true), ("standard", false), ("standard", true)],
            result.Runs.Select(run => (run.Edition, run.LargeTables)));
        // Enterprise adds a column with a constant default without a rewrite.
        Assert.Equal(["MC0008"], OnlyWithLargeTables(result.Runs[0], result.Runs[1]));
        Assert.Equal(["MC0008", "MC0011"], OnlyWithLargeTables(result.Runs[2], result.Runs[3]));

        static IEnumerable<string> OnlyWithLargeTables(RunResult small, RunResult large)
        {
            Assert.Empty(small.Findings.Except(large.Findings));
            return large.Findings.Except(small.Findings).Select(f => f.Rule).Distinct().Order();
        }
    }

    [Fact]
    public void AWebApplication_IsRead_AsTheReleasedToolReadsIt()
    {
        ContextResult result = Assert.Single(WebApplication.Value.Contexts);

        Assert.DoesNotContain(result.Errors, error => error.StartsWith(ContextAnalysis.AnalysisFailed));
        Assert.Contains(result.Runs[0].Findings, f => f is { Rule: "MC0001", Migration: "20261222120000_DropLegacy" });
        Assert.Equal(["20261222120000_DropLegacy", "20261222120200_Prints"], result.Migrations.Select(m => m.Id));
        Assert.Equal(["AddColumnOperation", "SqlOperation", "SqlOperation"], result.Migrations[1].Operations);
        Assert.Equal(1, result.Migrations[1].UnanalyzedSql);
    }

    [Fact]
    public void AMigrationThatFails_IsListed_WithoutItsText()
    {
        ContextResult result = Assert.Single(WebApplication.Value.Contexts);

        Assert.Equal(["20261222120100_Fails", "20261222120150_FailsOddly"], result.Unreadable);
        // The second one is a generic type with letters that ResultCheck does not accept.
        Assert.Equal(["could not analyze: InvalidOperationException", "could not analyze: B__d_1"], result.Errors);
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(result, CorpusJson.Options));
    }

    /// <summary>The numbers of the corpus must be the ones a user would see.</summary>
    [Fact]
    public void AContextThatTheReleasedToolReadsInAnotherWay_IsAnError()
    {
        ContextResult result = Assert.Single(Analyze(Built.WebFixture, ("SplitContext", "postgresql")).Contexts);

        Assert.Equal(["analysis failed: the released tool reports something else"], result.Errors);
    }

    [Fact]
    public void AMigrationThatEndsTheProcess_IsAnError_AndTheOthersAreAnalyzed()
    {
        ProjectResult project = Analyze(Built.WebFixture, ("ExitContext", "postgresql"), ("WebContext", "postgresql"));

        Assert.Empty(project.Contexts[0].Migrations);
        Assert.Contains("the analysis ended with exit code 0", project.Contexts[0].Errors);
        Assert.NotEmpty(project.Contexts[1].Migrations);
    }

    [Fact]
    public void AContextThatIsNotThere_IsAnError_AndTheOthersAreAnalyzed()
    {
        ProjectResult project = Analyze(Built.Fixtures, ("NoSuchContext", "postgresql"), ("FixturesContext", "postgresql"));

        Assert.Equal(["NoSuchContext", "FixturesContext"], project.Contexts.Select(c => c.Context));
        Assert.Empty(project.Contexts[0].Migrations);
        Assert.Equal(["DbContext not found"], project.Contexts[0].Errors);
        Assert.NotEmpty(project.Contexts[1].Migrations);
    }

    private static ProjectResult Analyze(string assembly, params (string Context, string Engine)[] contexts) =>
        Analyze(Built.Repository, assembly, contexts);

    internal static ProjectResult Analyze(string repository, string assembly, params (string Context, string Engine)[] contexts)
    {
        string output = Path.Combine(Path.GetTempPath(), $"corpus-{Guid.NewGuid():N}.json");
        try
        {
            string[] arguments = [.. contexts.SelectMany(c => new[] { assembly, c.Context, c.Engine })];
            (int exit, string text, string error) = Built.Run(
                "MigrationGuard.Corpus.dll", ["analyze", repository, output, .. arguments]);

            Assert.True(exit == 0, $"exit {exit}\n{text}\n{error}");
            return JsonSerializer.Deserialize<ProjectResult>(File.ReadAllText(output), CorpusJson.Options)!;
        }
        finally
        {
            File.Delete(output);
        }
    }

    private static IEnumerable<(string, string, string?, int?)> FindingsOfTheTool(string context, string engine)
    {
        string config = Path.Combine(Path.GetTempPath(), $"corpus-{Guid.NewGuid():N}.json");
        File.WriteAllText(config, $$"""{ "provider": "{{engine}}" }""");
        try
        {
            (_, string sarif, _) = Built.Run(
                "MigrationGuard.Tool.dll",
                "--assembly", Built.Fixtures, "--context", context, "--config", config, "--format", "sarif");
            return
            [
                .. JsonNode.Parse(sarif)!["runs"]![0]!["results"]!.AsArray().Select(found =>
                {
                    JsonNode location = found!["locations"]![0]!;
                    return (
                        (string)found["ruleId"]!,
                        (string)location["logicalLocations"]![0]!["name"]!,
                        (string?)location["physicalLocation"]!["artifactLocation"]!["uri"],
                        (int?)location["physicalLocation"]!["region"]!["startLine"]);
                }),
            ];
        }
        finally
        {
            File.Delete(config);
        }
    }
}
