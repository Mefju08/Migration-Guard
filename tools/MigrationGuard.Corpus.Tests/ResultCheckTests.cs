using System.Text.Json.Nodes;

namespace MigrationGuard.Corpus.Tests;

/// <summary>A result is data from code we do not trust, and it ends up in a public page.</summary>
public class ResultCheckTests
{
    private static readonly CorpusProject Project = NewProject("owner/name");

    [Fact]
    public void AResultOfTheRunner_IsAccepted()
    {
        ProjectResult result = ResultCheck.Read(Valid().ToJsonString(), Project);

        Assert.Equal("20260101000000_First", result.Contexts[0].Migrations[0].Id);
        Assert.Equal(7, result.Contexts[0].Runs[0].Findings[0].Line);
    }

    /// <summary><c>dotnet ef migrations add "Add two columns"</c> is allowed, and projects do it.</summary>
    [Theory]
    [InlineData("contexts.0.unreadable.0")]
    [InlineData("contexts.0.migrations.0.id")]
    public void AnIdWithSpaces_IsAccepted(string path)
    {
        JsonNode result = Valid();
        ClearMigrationsFrom(result);
        Set(result, path, "20260101000000_Add two columns");

        ResultCheck.Read(result.ToJsonString(), Project);
    }

    [Theory]
    [InlineData("contexts.0.context", "OtherDb")]
    [InlineData("contexts.0.engine", "mysql")]
    [InlineData("contexts.0.efCore", "8.0 `x`")]
    [InlineData("contexts.0.provider", "[x](https://example.com)")]
    [InlineData("contexts.0.errors.0", "::error::x")]
    [InlineData("contexts.0.errors.0", "<img src=x>")]
    [InlineData("contexts.0.unreadable.0", "a|b")]
    [InlineData("contexts.0.migrations.0.id", "a`b")]
    [InlineData("contexts.0.migrations.0.id", "a\nb")]
    [InlineData("contexts.0.migrations.0.id", "")]
    [InlineData("contexts.0.migrations.0.id", null)]
    [InlineData("contexts.0.migrations.0.file", "/etc/passwd")]
    [InlineData("contexts.0.migrations.0.file", "a/../../b.cs")]
    [InlineData("contexts.0.migrations.0.file", "https://example.com/a.cs")]
    [InlineData("contexts.0.migrations.0.operations.0", "Sql Operation")]
    [InlineData("contexts.0.migrations.0.operations.0", null)]
    [InlineData("contexts.0.runs.0.findings.0.rule", "MC9999")]
    [InlineData("contexts.0.runs.0.findings.0.severity", "Fatal")]
    [InlineData("contexts.0.runs.0.findings.0.migration", "20260101000000_Unknown")]
    [InlineData("contexts.0.runs.0.findings.0.file", "../x.cs")]
    [InlineData("contexts.0.runs.0.findings.0.shape", "SqlOperation; type=a|b")]
    [InlineData("contexts.0.runs.0.findings.0.shape", "SqlOperation; type=`x`")]
    [InlineData("contexts.0.runs.0.findings.0.shape", "SqlOperation; type=::error")]
    [InlineData("contexts.0.runs.0.edition", "standard")]
    [InlineData("contexts.0.release", null)]
    [InlineData("contexts.0.release.modelErrors.0", "a b")]
    [InlineData("contexts.0.release.deployments.0", null)]
    [InlineData("contexts.0.release.deployments.0.commit", "master")]
    [InlineData("contexts.0.release.deployments.0.migrations.0", "20260103000000_Unknown")]
    [InlineData("contexts.0.release.deployments.0.obstacle", "No reason")]
    [InlineData("contexts.0.release.deployments.0.drops.0", null)]
    [InlineData("contexts.0.release.deployments.0.drops.0.rule", "MC0004")]
    [InlineData("contexts.0.release.deployments.0.drops.0.migration", "20260102000000_Second")]
    [InlineData("contexts.0.release.deployments.0.drops.0.verdict", "Fatal")]
    [InlineData("contexts.0.release.deployments.0.drops.0.places.0", null)]
    [InlineData("contexts.0.release.deployments.0.drops.0.places.0.file", "../x.cs")]
    [InlineData("contexts.0.release.deployments.0.drops.0.places.0.file", "a](b)")]
    [InlineData("contexts.0.release.deployments.0.leftBehind.0.rule", "MC0001")]
    [InlineData("contexts.0.release.deployments.0.leftBehind.0.shape", "a|b")]
    public void AText_ThatTheRunnerWouldNotWrite_IsRefused(string path, string? value) =>
        AssertRefused(path, value);

    [Theory]
    [InlineData("version", 1)]
    [InlineData("contexts.0.migrations.0.unanalyzedSql", 2)]
    [InlineData("contexts.0.migrations.0.unanalyzedSql", -1)]
    [InlineData("contexts.0.migrations.0.foreignKeysOfNewTables", -1)]
    [InlineData("contexts.0.migrations.0.foreignKeysOfNewTables", 10001)]
    [InlineData("contexts.0.runs.0.findings.0.operation", 1)]
    [InlineData("contexts.0.runs.0.findings.0.operation", -1)]
    [InlineData("contexts.0.runs.0.findings.0.line", 0)]
    [InlineData("contexts.0.runs.0.findings.0.severity", 0)]
    [InlineData("contexts.0.extra", 1)]
    [InlineData("contexts.0.release.modelsRead", 3)]
    [InlineData("contexts.0.release.deployments.0.drops.0.operation", 1)]
    [InlineData("contexts.0.release.deployments.0.drops.0.mentions", 0)]
    [InlineData("contexts.0.release.deployments.0.drops.0.places.0.line", 0)]
    [InlineData("contexts.0.release.deployments.0.deferred.0.operation", -1)]
    [InlineData("contexts.0.release.deployments.0.notJudged", -1)]
    [InlineData("contexts.0.release.deployments.0.nullableInRelease", -1)]
    public void ANumber_ThatTheRunnerWouldNotWrite_IsRefused(string path, int value) =>
        AssertRefused(path, value);

    /// <summary>They are printed, and GitHub drops a summary of more than 1 MiB, also the parts of other projects.</summary>
    [Theory]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public void TheNumberOfErrors_IsLimited(int count, bool accepted)
    {
        JsonNode result = Valid();
        result["contexts"]![0]!["errors"] = new JsonArray([.. Enumerable.Range(0, count).Select(i => (JsonNode)$"missing assembly A{i}")]);

        Exception? refused = Record.Exception(() => ResultCheck.Read(result.ToJsonString(), Project));

        Assert.Equal(accepted, refused is null);
    }

    /// <summary>Without a run its findings would be missing, and with one twice they would count twice.</summary>
    [Fact]
    public void AMissingOrRepeatedRun_IsRefused()
    {
        JsonNode missing = Valid();
        missing["contexts"]![0]!["runs"]!.AsArray().RemoveAt(1);
        JsonNode repeated = Valid();
        Set(repeated, "contexts.0.runs.1.largeTables", false);

        Assert.Throws<FormatException>(() => ResultCheck.Read(missing.ToJsonString(), Project));
        Assert.Throws<FormatException>(() => ResultCheck.Read(repeated.ToJsonString(), Project));
    }

    /// <summary>Its comparisons would count twice.</summary>
    [Fact]
    public void AMigrationInTwoDeployments_IsRefused()
    {
        JsonNode result = Valid();
        JsonArray deployments = result["contexts"]![0]!["release"]!["deployments"]!.AsArray();
        deployments.Add(deployments[0]!.DeepClone());

        Assert.Throws<FormatException>(() => ResultCheck.Read(result.ToJsonString(), Project));
    }

    [Fact]
    public void AMissingOrRepeatedContext_IsRefused()
    {
        JsonNode missing = Valid();
        missing["contexts"]!.AsArray().Clear();
        JsonNode repeated = Valid();
        repeated["contexts"]!.AsArray().Add(repeated["contexts"]![0]!.DeepClone());

        Assert.Throws<FormatException>(() => ResultCheck.Read(missing.ToJsonString(), Project));
        Assert.Throws<FormatException>(() => ResultCheck.Read(repeated.ToJsonString(), Project));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"version\": 4, \"contexts\": null}")]
    [InlineData("{\"version\": 4, \"contexts\": [null]}")]
    [InlineData("not json")]
    public void SomethingElse_IsRefused(string json) =>
        Assert.Throws<FormatException>(() => ResultCheck.Read(json, Project));

    /// <summary>The message goes to the log of GitHub Actions, so it must not repeat what the code wrote.</summary>
    [Fact]
    public void TheMessage_DoesNotRepeatTheValue()
    {
        JsonNode result = Valid();
        Set(result, "contexts.0.runs.0.findings.0.severity", "\n::error::canary");
        var refused = Assert.Throws<FormatException>(() => ResultCheck.Read(result.ToJsonString(), Project));
        Assert.DoesNotContain("canary", refused.Message);

        Set(result, "contexts.0.runs.0.findings.0.severity", "Info");
        Set(result, "contexts.0.canary", 1);
        refused = Assert.Throws<FormatException>(() => ResultCheck.Read(result.ToJsonString(), Project));
        Assert.DoesNotContain("canary", refused.Message);
    }

    [Fact]
    public void AFileThatIsTooLarge_IsNotRead()
    {
        string path = Path.GetTempFileName();
        try
        {
            using (FileStream file = File.OpenWrite(path))
                file.SetLength(20_000_001);

            Assert.Throws<FormatException>(() => ResultCheck.ReadFile(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>One DbContext, <c>AppDb</c> on PostgreSQL, like in <see cref="Valid"/>.</summary>
    internal static CorpusProject NewProject(string name) => new(
        name, new string('a', 40), "MIT", "included", null, "10.0", new Dictionary<string, string>(),
        [new CorpusTarget("src/Data/Data.csproj", "net10.0", [new CorpusContext("AppDb", "postgresql")])]);

    /// <summary>Everything that names a migration of the list.</summary>
    internal static void ClearMigrationsFrom(JsonNode result)
    {
        result["contexts"]![0]!["runs"]![0]!["findings"]!.AsArray().Clear();
        result["contexts"]![0]!["release"]!["deployments"]!.AsArray().Clear();
    }

    private static void AssertRefused(string path, JsonNode? value)
    {
        JsonNode result = Valid();
        Set(result, path, value);
        Assert.Throws<FormatException>(() => ResultCheck.Read(result.ToJsonString(), Project));
    }

    private static void Set(JsonNode node, string path, JsonNode? value)
    {
        string[] steps = path.Split('.');
        foreach (string step in steps[..^1])
            node = int.TryParse(step, out int index) ? node[index]! : node[step]!;
        if (int.TryParse(steps[^1], out int last))
            node[last] = value;
        else
            node[steps[^1]] = value;
    }

    internal static JsonNode Valid() => JsonNode.Parse("""
        {
          "version": 4,
          "contexts": [{
            "context": "AppDb",
            "engine": "postgresql",
            "efCore": "10.0.16.0",
            "provider": null,
            "errors": ["could not analyze: FileNotFoundException, missing Some.Assembly"],
            "unreadable": ["20260102000000_Second"],
            "migrations": [
              { "id": "20260101000000_First", "file": "src/Data/Migrations/20260101000000_First.cs", "operations": ["SqlOperation"], "unanalyzedSql": 1, "foreignKeysOfNewTables": 0 }
            ],
            "runs": [
              { "edition": null, "largeTables": false, "findings": [
                { "rule": "MC0010", "severity": "Info", "migration": "20260101000000_First", "operation": 0, "shape": "SqlOperation; creates-index=no", "file": "src/Data/Migrations/20260101000000_First.cs", "line": 7 }
              ] },
              { "edition": null, "largeTables": true, "findings": [] }
            ],
            "release": {
              "modelsRead": 1, "modelErrors": ["FileNotFoundException"],
              "deployments": [{
                "commit": "0123456789012345678901234567890123456789", "migrations": ["20260101000000_First"],
                "obstacle": null, "obstacleAfter": "SnapshotDiffers",
                "drops": [{ "rule": "MC0001", "migration": "20260101000000_First", "operation": 0, "verdict": "Unconfirmed",
                  "mentions": 4, "places": [{ "file": "src/A.cs", "line": 3 }], "unread": false }],
                "deferred": [{ "rule": "MC0001", "migration": "20260101000000_First", "operation": 0, "verdict": "NotUsed",
                  "mentions": 0, "places": [], "unread": false }],
                "leftBehind": [{ "rule": "MC0019", "severity": "Error", "migration": "20260101000000_First", "operation": null,
                  "shape": "unknown; column=other-1", "file": null, "line": null }],
                "notJudged": 2, "nullableInRelease": 0
              }]
            }
          }]
        }
        """)!;
}
