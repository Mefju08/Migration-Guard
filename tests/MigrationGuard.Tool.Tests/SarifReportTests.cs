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

    [Fact]
    public void Render_SuppressedFindings_AppearAsSarifSuppressedResults()
    {
        var result = new AnalysisResult(
            Array.Empty<Diagnostic>(),
            [new SuppressedDiagnostic(Error("001_First", RuleIds.MC0003), "table has 20 rows")],
            analyzedMigrationCount: 1,
            baselinedMigrationCount: 0,
            Array.Empty<string>());

        using JsonDocument doc = JsonDocument.Parse(SarifReport.Render(result, Array.Empty<string>()));

        JsonElement onlyResult = Assert.Single(doc.RootElement.GetProperty("runs")[0].GetProperty("results").EnumerateArray());
        Assert.Equal(RuleIds.MC0003, onlyResult.GetProperty("ruleId").GetString());
        string suppressions = onlyResult.GetProperty("suppressions").ToString();
        Assert.Contains("table has 20 rows", suppressions);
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
