using System.Text.Json;
using MigrationGuard.Core;
using MigrationGuard.Tool;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// SARIF must carry the same non-clean signals the text report shows, so nothing goes silently missing
/// in SARIF mode: read failures, notes, and [SafeToRun] acknowledgements.
/// </summary>
public class SarifReportTests
{
    private static Diagnostic Error(string migrationId, string ruleId = RuleIds.MC0001) =>
        new(ruleId, Severity.Error, migrationId, $"Message for {ruleId}.", "Do the safe thing.", "https://docs/" + ruleId);

    [Fact]
    public void Render_ReadFailures_MarkTheInvocationUnsuccessfulWithNotifications()
    {
        var result = new AnalysisResult(
            [Error("002_Second")],
            Array.Empty<SuppressedDiagnostic>(),
            analyzedMigrationCount: 2,
            baselinedMigrationCount: 0,
            Array.Empty<string>());

        using JsonDocument doc = JsonDocument.Parse(SarifReport.Render(result, ["001_First: FileNotFoundException: boom"]));

        JsonElement invocation = doc.RootElement.GetProperty("runs")[0].GetProperty("invocations")[0];
        Assert.False(invocation.GetProperty("executionSuccessful").GetBoolean());
        string notifications = invocation.GetProperty("toolExecutionNotifications").ToString();
        Assert.Contains("could not analyze", notifications);
        Assert.Contains("001_First", notifications);
    }

    [Fact]
    public void Render_Notes_BecomeNoteNotifications()
    {
        var result = new AnalysisResult(
            Array.Empty<Diagnostic>(),
            Array.Empty<SuppressedDiagnostic>(),
            analyzedMigrationCount: 3,
            baselinedMigrationCount: 0,
            ["provider not configured — provider-specific rules did not run."]);

        using JsonDocument doc = JsonDocument.Parse(SarifReport.Render(result, Array.Empty<string>()));

        JsonElement invocation = doc.RootElement.GetProperty("runs")[0].GetProperty("invocations")[0];
        Assert.True(invocation.GetProperty("executionSuccessful").GetBoolean());
        Assert.Contains("provider not configured", invocation.GetProperty("toolExecutionNotifications").ToString());
    }

    private static readonly SourceLocation InRepository = new("src/App/Migrations/001_First.cs", 13);

    private static JsonElement Run(JsonDocument doc) => doc.RootElement.GetProperty("runs")[0];

    private static JsonDocument Render(params Diagnostic[] diagnostics) =>
        JsonDocument.Parse(SarifReport.Render(new AnalysisResult(diagnostics), Array.Empty<string>()));

    private static string[] Notifications(JsonDocument doc, string level) =>
        Run(doc).GetProperty("invocations")[0].TryGetProperty("toolExecutionNotifications", out JsonElement all)
            ? all.EnumerateArray()
                .Where(n => n.GetProperty("level").GetString() == level)
                .Select(n => n.GetProperty("message").GetProperty("text").GetString()!)
                .ToArray()
            : [];

    [Fact]
    public void Render_SuppressedFindings_AreNotificationsNotResults()
    {
        // GitHub ignores "suppressions" and opens an alert for every result (ADR-005), so an operation the
        // team has accepted must not be one.
        var result = new AnalysisResult(
            Array.Empty<Diagnostic>(),
            [new SuppressedDiagnostic(Error("001_First", RuleIds.MC0003), "table has 20 rows")],
            analyzedMigrationCount: 1,
            baselinedMigrationCount: 0,
            Array.Empty<string>());
        var error = new StringWriter();

        using JsonDocument doc = JsonDocument.Parse(SarifReport.Render(result, Array.Empty<string>()));
        SarifReport.WriteSideChannel(error, result, Array.Empty<string>());

        const string expected = "acknowledged by [SafeToRun]: MC0003 001_First — table has 20 rows";
        Assert.Empty(Run(doc).GetProperty("results").EnumerateArray());
        Assert.Equal(expected, Assert.Single(Notifications(doc, "note")));
        Assert.Equal($"note: {expected}", error.ToString().Trim());
    }

    [Fact]
    public void Render_LocatedFinding_HasAPhysicalLocationRelativeToTheRepository()
    {
        using JsonDocument doc = Render(Error("001_First") with { Location = InRepository });

        JsonElement location = Assert.Single(
            Assert.Single(Run(doc).GetProperty("results").EnumerateArray()).GetProperty("locations").EnumerateArray());
        Assert.True(location.TryGetProperty("physicalLocation", out JsonElement physical), "no physicalLocation");
        Assert.Equal("src/App/Migrations/001_First.cs", physical.GetProperty("artifactLocation").GetProperty("uri").GetString());
        Assert.Equal("%SRCROOT%", physical.GetProperty("artifactLocation").GetProperty("uriBaseId").GetString());
        Assert.Equal(13, physical.GetProperty("region").GetProperty("startLine").GetInt32());
        Assert.Equal("001_First", location.GetProperty("logicalLocations")[0].GetProperty("name").GetString());
        // Described in words: the machine's own path must not end up in an uploaded file.
        JsonElement root = Run(doc).GetProperty("originalUriBaseIds").GetProperty("%SRCROOT%");
        Assert.False(root.TryGetProperty("uri", out _));
        Assert.NotEmpty(root.GetProperty("description").GetProperty("text").GetString()!);
        Assert.Empty(Notifications(doc, "warning"));
    }

    [Theory]
    [InlineData("src/My App/Migrations/Zażółć#1.cs", "src/My%20App/Migrations/Za%C5%BC%C3%B3%C5%82%C4%87%231.cs", true)]
    [InlineData("/app/App/Migrations/X.cs", "file:///app/App/Migrations/X.cs", false)]
    [InlineData(@"C:\agent 1\App\X.cs", "file:///C:/agent%201/App/X.cs", false)]
    public void Render_FilePath_BecomesAUri(string path, string expected, bool relative)
    {
        using JsonDocument doc = Render(Error("001_First") with { Location = new SourceLocation(path, 1) });

        JsonElement location = Run(doc).GetProperty("results")[0].GetProperty("locations")[0];
        Assert.True(location.TryGetProperty("physicalLocation", out JsonElement physical), "no physicalLocation");
        JsonElement artifact = physical.GetProperty("artifactLocation");
        Assert.Equal(expected, artifact.GetProperty("uri").GetString());
        Assert.Equal(relative, artifact.TryGetProperty("uriBaseId", out _));
    }

    [Fact]
    public void Render_FindingWithoutLocation_StaysAndIsAnnouncedAsAProblem()
    {
        Diagnostic[] diagnostics = [Error("001_First") with { Location = InRepository }, Error("002_Second")];
        var error = new StringWriter();

        using JsonDocument doc = Render(diagnostics);
        SarifReport.WriteSideChannel(error, new AnalysisResult(diagnostics), Array.Empty<string>());

        JsonElement[] results = Run(doc).GetProperty("results").EnumerateArray().ToArray();
        Assert.Equal(2, results.Length);
        Assert.False(results[1].GetProperty("locations")[0].TryGetProperty("physicalLocation", out _));
        string warning = Assert.Single(Notifications(doc, "warning"));
        Assert.Contains("1 finding(s) have no source file", warning);
        Assert.Contains("GitHub code scanning rejects", warning);
        Assert.Contains("DebugType", warning);
        Assert.Equal($"warning: {warning}", error.ToString().Trim());
    }

    [Fact]
    public void Render_Rules_CarryTheTextsGitHubShows()
    {
        using JsonDocument doc = Render(Error("001_First", RuleIds.MC0003));

        JsonElement rule = Assert.Single(
            Run(doc).GetProperty("tool").GetProperty("driver").GetProperty("rules").EnumerateArray());
        Assert.True(rule.TryGetProperty("shortDescription", out JsonElement title), "no shortDescription");
        Assert.Equal("Creating an index", title.GetProperty("text").GetString());
        Assert.Equal(
            "Building an index on an existing table can block writes until the build finishes.",
            rule.GetProperty("fullDescription").GetProperty("text").GetString());
        Assert.Matches(
            @"^How to fix it: https://github\.com/Mefju08/Migration-Guard/blob/v\d+\.\d+\.\d+/docs/rules/MC0003\.md$",
            rule.GetProperty("help").GetProperty("text").GetString());
    }

    [Fact]
    public void Coverage_IsANoteNotificationAndIsRepeatedOnStderr()
    {
        const string expected = "Coverage: rules ran on 41 of 43 operations; 2 raw SQL operation(s) were not analyzed.";
        var result = new AnalysisResult(
            Array.Empty<Diagnostic>(),
            Array.Empty<SuppressedDiagnostic>(),
            analyzedMigrationCount: 3,
            baselinedMigrationCount: 0,
            Array.Empty<string>(),
            operationCount: 43,
            unanalyzedSqlCount: 2);
        var error = new StringWriter();

        using JsonDocument doc = JsonDocument.Parse(SarifReport.Render(result, Array.Empty<string>()));
        SarifReport.WriteSideChannel(error, result, Array.Empty<string>());

        JsonElement invocation = doc.RootElement.GetProperty("runs")[0].GetProperty("invocations")[0];
        Assert.True(
            invocation.TryGetProperty("toolExecutionNotifications", out JsonElement notifications),
            "the run has no notifications");
        JsonElement notification = Assert.Single(notifications.EnumerateArray());
        Assert.Equal("note", notification.GetProperty("level").GetString());
        Assert.Equal(expected, notification.GetProperty("message").GetProperty("text").GetString());
        Assert.Equal($"note: {expected}", error.ToString().Trim());
    }
}
