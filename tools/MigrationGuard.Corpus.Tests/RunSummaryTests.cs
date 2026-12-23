using System.Text.Json.Nodes;

namespace MigrationGuard.Corpus.Tests;

public sealed class RunSummaryTests : IDisposable
{
    private static readonly Manifest Manifest = new(
        new Dictionary<string, string>(),
        [.. new[] { "owner/first", "owner/second", "owner/not-run" }.Select(ResultCheckTests.NewProject)]);

    private readonly string _results = Directory.CreateTempSubdirectory("corpus-").FullName;

    [Fact]
    public void AnAnalyzedProject_ShowsItsCounts()
    {
        JsonNode result = ResultCheckTests.Valid();
        result["contexts"]![0]!["migrations"]!.AsArray().Add(JsonNode.Parse(
            """{ "id": "20260103000000_Third", "file": null, "operations": ["AddColumnOperation", "SqlOperation", "DropColumnOperation"], "unanalyzedSql": 0, "foreignKeysOfNewTables": 0 }"""));
        result["contexts"]![0]!["migrations"]!.AsArray().Add(JsonNode.Parse(
            """{ "id": "20260104000000_Fourth", "file": null, "operations": ["AddColumnOperation"], "unanalyzedSql": 0, "foreignKeysOfNewTables": 0 }"""));
        Write("owner_first", Run("owner/first", "done", "exited 0"), result);

        string summary = Render();

        // 3 migrations and 1 unreadable; 5 operations; 2 migrations and 2 operations are raw SQL, 1 of them analyzed.
        Assert.Contains("| `owner/first` | `AppDb` | postgresql | 10.0.16.0 | 3 | 1 | 5 | 66.7% | 40.0% | 20.0% | 1 | 0 |", summary);
        Assert.Contains("| MC0010 | postgresql | - | Info | 1 | 1 | 1 | 1 |", summary);
        Assert.DoesNotContain("not-run", summary);
    }

    [Fact]
    public void AnAnalyzedProject_ShowsWhatTheVersionBeforeChanges()
    {
        JsonNode result = ResultCheckTests.Valid();
        result["contexts"]![0]!["runs"]![0]!["findings"]!.AsArray().Add(JsonNode.Parse(
            """{ "rule": "MC0004", "severity": "Error", "migration": "20260101000000_First", "operation": 0, "shape": "AlterColumnOperation; check=no", "file": null, "line": null }"""));
        result["contexts"]![0]!["release"]!["deployments"]![0]!["nullableInRelease"] = 1;
        Write("owner_first", Run("owner/first", "done", "exited 0"), result);

        string summary = Render();

        // One drop: a warning against the commit before, and nothing one release later.
        Assert.Contains("| the commit before | MC0001 | postgresql | 1 | 1 | 0 | 0 | 1 | 0 | 0 |", summary);
        Assert.Contains("| one release later | MC0001 | postgresql | 1 | 1 | 0 | 0 | 0 | 1 | 0 |", summary);
        Assert.Contains("| one release later | its snapshot is not the model of its last migration | 1 | 1 |", summary);
        Assert.DoesNotContain("| the commit before | its snapshot", summary);
        Assert.Contains("| postgresql | 1 | 1 | 0 | 1 | 0 | 2 |", summary);
        Assert.Contains("| postgresql | 1 | 1 |\n", summary);
        // 1 of 2 migrations has a model, and 1 of 2 has a commit.
        Assert.Contains("| `owner/first` | `AppDb` | postgresql | 1 | 1 | `FileNotFoundException` | 1 | 1 |", summary);
        Assert.Contains("| MC0019 | postgresql | - | Error | 1 | 1 | 1 | 1 |", summary);
    }

    [Fact]
    public void AProjectThatDoesNotBuild_ShowsWhereItStopped()
    {
        JsonNode run = Run("owner/second", "restore", "exited 1");
        run["errorCodes"] = new JsonArray("NU1301");
        run["refusedHosts"] = new JsonArray("feed.example.com");
        Write("owner_second", run, result: null);

        string summary = Render();

        Assert.Contains("| `owner/second` | restore | exited 1 | `NU1301` | `feed.example.com` |", summary);
    }

    [Theory]
    [InlineData("stage", "`x`")]
    [InlineData("outcome", "<b>")]
    [InlineData("project", "owner/first")]
    [InlineData("commit", "main")]
    public void AStrangeRun_IsRefused(string property, string value)
    {
        JsonNode run = Run("owner/second", "restore", "exited 1");
        run[property] = value;
        Write("owner_second", run, result: null);

        Assert.Throws<FormatException>(() => Render());
    }

    [Theory]
    [InlineData("errorCodes")]
    [InlineData("refusedHosts")]
    public void AStrangeListInARun_IsRefused(string property)
    {
        JsonNode run = Run("owner/second", "restore", "exited 1");
        run[property] = new JsonArray("a|b");
        Write("owner_second", run, result: null);

        Assert.Throws<FormatException>(() => Render());
    }

    /// <summary>A finished run without a result would look like a project without findings.</summary>
    [Fact]
    public void AFinishedRunWithoutAResult_IsRefused()
    {
        Write("owner_first", Run("owner/first", "done", "exited 0"), result: null);

        Assert.Throws<FormatException>(() => Render());
    }

    /// <summary>The machine can disappear before it uploads anything.</summary>
    [Fact]
    public void ASelectedProjectWithoutAnyResult_IsShown()
    {
        Write("owner_first", Run("owner/first", "restore", "exited 1"), result: null);

        Assert.Contains("| `owner/second` | - | no result | - | - | - | - |", Render());
    }

    [Theory]
    [InlineData("done", "could not analyze: Exception", true)]
    [InlineData("analyze", null, false)]
    [InlineData("done", "analysis failed: ArgumentException", false)]
    public void AProjectIsAnalyzed_WhenEveryStageAndEveryRuleWorked(string stage, string? error, bool analyzed)
    {
        JsonNode result = ResultCheckTests.Valid();
        result["contexts"]![0]!["errors"] = new JsonArray(error);
        Write("owner_first", Run("owner/first", stage, "exited 0"), error is null ? null : result);

        Assert.Equal(analyzed, RunSummary.IsAnalyzed(Manifest, _results, "owner/first"));
    }

    /// <summary>It would look like a project without findings.</summary>
    [Fact]
    public void AContextWithoutMigrations_IsNotAnalyzed()
    {
        JsonNode result = ResultCheckTests.Valid();
        result["contexts"]![0]!["migrations"]!.AsArray().Clear();
        ResultCheckTests.ClearMigrationsFrom(result);
        Write("owner_first", Run("owner/first", "done", "exited 0"), result);

        Assert.False(RunSummary.IsAnalyzed(Manifest, _results, "owner/first"));
        Assert.False(RunSummary.IsAnalyzed(Manifest, _results, "owner/second"));
    }

    private string Render() => RunSummary.Render(Manifest, _results, ["owner/first", "owner/second"]);

    public void Dispose() => Directory.Delete(_results, recursive: true);

    private static JsonNode Run(string project, string stage, string outcome) => new JsonObject
    {
        ["project"] = project,
        ["commit"] = new string('a', 40),
        ["stage"] = stage,
        ["outcome"] = outcome,
        ["errorCodes"] = new JsonArray(),
        ["refusedHosts"] = new JsonArray(),
        ["seconds"] = 61,
        ["diskMegabytes"] = 1024,
    };

    private void Write(string directory, JsonNode run, JsonNode? result)
    {
        string path = Directory.CreateDirectory(Path.Combine(_results, directory)).FullName;
        File.WriteAllText(Path.Combine(path, "run.json"), run.ToJsonString());
        if (result is not null)
            File.WriteAllText(Path.Combine(path, "result.json"), result.ToJsonString());
    }
}
