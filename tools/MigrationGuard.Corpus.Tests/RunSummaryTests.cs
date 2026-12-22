using System.Text.Json.Nodes;

namespace MigrationGuard.Corpus.Tests;

public sealed class RunSummaryTests : IDisposable
{
    private static readonly Manifest Manifest = new(
        new Dictionary<string, string>(),
        [Project("owner/first", "AppDb"), Project("owner/second", "AppDb"), Project("owner/not-run", "AppDb")]);

    private readonly string _results = Directory.CreateTempSubdirectory("corpus-").FullName;

    [Fact]
    public void AnAnalyzedProject_ShowsItsCounts()
    {
        JsonNode result = ResultCheckTests.Valid();
        result["contexts"]![0]!["migrations"]!.AsArray().Add(JsonNode.Parse(
            """{ "id": "20260103000000_Third", "file": null, "operations": ["AddColumnOperation", "SqlOperation", "DropColumnOperation"], "unanalyzedSql": 0 }"""));
        result["contexts"]![0]!["migrations"]!.AsArray().Add(JsonNode.Parse(
            """{ "id": "20260104000000_Fourth", "file": null, "operations": ["AddColumnOperation"], "unanalyzedSql": 0 }"""));
        Write("owner_first", Run("owner/first", "done", "exited 0"), result);

        string summary = RunSummary.Render(Manifest, _results);

        // 3 migrations and 1 unreadable; 5 operations; 2 migrations and 2 operations are raw SQL, 1 of them analyzed.
        Assert.Contains("| `owner/first` | `AppDb` | postgresql | 10.0.16.0 | 3 | 1 | 5 | 66.7% | 40.0% | 20.0% | 1 | 0 |", summary);
        Assert.DoesNotContain("not-run", summary);
    }

    [Fact]
    public void AProjectThatDoesNotBuild_ShowsWhereItStopped()
    {
        JsonNode run = Run("owner/second", "restore", "exited 1");
        run["errorCodes"] = new JsonArray("NU1301");
        run["refusedHosts"] = new JsonArray("feed.example.com");
        Write("owner_second", run, result: null);

        string summary = RunSummary.Render(Manifest, _results);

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

        Assert.Throws<FormatException>(() => RunSummary.Render(Manifest, _results));
    }

    [Theory]
    [InlineData("errorCodes")]
    [InlineData("refusedHosts")]
    public void AStrangeListInARun_IsRefused(string property)
    {
        JsonNode run = Run("owner/second", "restore", "exited 1");
        run[property] = new JsonArray("a|b");
        Write("owner_second", run, result: null);

        Assert.Throws<FormatException>(() => RunSummary.Render(Manifest, _results));
    }

    /// <summary>A finished run without a result would look like a project without findings.</summary>
    [Fact]
    public void AFinishedRunWithoutAResult_IsRefused()
    {
        Write("owner_first", Run("owner/first", "done", "exited 0"), result: null);

        Assert.Throws<FormatException>(() => RunSummary.Render(Manifest, _results));
    }

    public void Dispose() => Directory.Delete(_results, recursive: true);

    private static CorpusProject Project(string name, string context) => new(
        name, new string('a', 40), "MIT", "included", null, "10.0", new Dictionary<string, string>(),
        [new CorpusTarget("src/Data.csproj", "net10.0", [new CorpusContext(context, "postgresql")])]);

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
