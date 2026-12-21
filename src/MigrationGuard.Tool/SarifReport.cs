using System.Text.Json;
using System.Text.Json.Nodes;
using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>
/// Renders an analysis result as SARIF 2.1.0 (drives GitHub PR annotations). Beyond the findings, it
/// carries the same signals the text report shows so nothing goes silently missing in SARIF mode:
/// per-migration read failures become an unsuccessful invocation with error notifications, the coverage
/// line and notes (e.g. "provider not configured") become note notifications, and <c>[SafeToRun]</c>
/// acknowledgements appear as SARIF-suppressed results. stdout stays pure JSON.
/// </summary>
internal static class SarifReport
{
    private static string InformationUri => RuleDocs.RepositoryUrl;

    public static string Render(AnalysisResult result, IReadOnlyList<string> failures)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(failures);

        IReadOnlyList<Diagnostic> suppressedDiagnostics = result.Suppressed.Select(s => s.Diagnostic).ToArray();

        var rules = new JsonArray();
        IEnumerable<string> ruleIds = result.Diagnostics.Concat(suppressedDiagnostics)
            .Select(d => d.RuleId).Distinct(StringComparer.Ordinal);
        foreach (string ruleId in ruleIds)
            rules.Add(new JsonObject { ["id"] = ruleId, ["name"] = ruleId, ["helpUri"] = RuleDocs.Link(ruleId) });

        var results = new JsonArray();
        foreach (Diagnostic d in result.Diagnostics)
            results.Add(ResultObject(d, suppressed: false, reason: null));
        foreach (SuppressedDiagnostic s in result.Suppressed)
            results.Add(ResultObject(s.Diagnostic, suppressed: true, reason: s.Reason));

        var notifications = new JsonArray();
        foreach (string failure in failures)
            notifications.Add(Notification("error", $"could not analyze: {failure}"));
        foreach (string note in Notes(result))
            notifications.Add(Notification("note", note));

        var invocation = new JsonObject { ["executionSuccessful"] = failures.Count == 0 };
        if (notifications.Count > 0)
            invocation["toolExecutionNotifications"] = notifications;

        var root = new JsonObject
        {
            ["$schema"] = "https://json.schemastore.org/sarif-2.1.0.json",
            ["version"] = "2.1.0",
            ["runs"] = new JsonArray(new JsonObject
            {
                ["tool"] = new JsonObject
                {
                    ["driver"] = new JsonObject
                    {
                        ["name"] = "MigrationGuard",
                        ["informationUri"] = InformationUri,
                        ["version"] = ToolVersion(),
                        ["rules"] = rules,
                    },
                },
                ["invocations"] = new JsonArray(invocation),
                ["results"] = results,
            }),
        };

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Human-readable echo of the non-JSON signals to stderr, so a SARIF run still tells a
    /// person why it failed or that provider rules were off (stdout stays pure JSON).</summary>
    public static void WriteSideChannel(TextWriter error, AnalysisResult result, IReadOnlyList<string> failures)
    {
        foreach (string failure in failures)
            error.WriteLine($"could not analyze: {failure}");
        foreach (string note in Notes(result))
            error.WriteLine($"note: {note}");
    }

    private static IEnumerable<string> Notes(AnalysisResult result) =>
        DiagnosticFormatter.FormatCoverage(result) is { } coverage ? [coverage, .. result.Notes] : result.Notes;

    private static JsonObject ResultObject(Diagnostic d, bool suppressed, string? reason)
    {
        var obj = new JsonObject
        {
            ["ruleId"] = d.RuleId,
            ["level"] = Level(d.Severity),
            ["message"] = new JsonObject { ["text"] = MessageText(d) },
            ["locations"] = new JsonArray(new JsonObject
            {
                ["logicalLocations"] = new JsonArray(new JsonObject
                {
                    ["name"] = d.MigrationId,
                    ["kind"] = "resource",
                }),
            }),
        };

        if (suppressed)
            obj["suppressions"] = new JsonArray(new JsonObject
            {
                ["kind"] = "external",
                ["justification"] = reason,
            });

        return obj;
    }

    private static JsonObject Notification(string level, string text) => new()
    {
        ["level"] = level,
        ["message"] = new JsonObject { ["text"] = text },
    };

    private static string Level(Severity severity) => severity switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "note",
    };

    private static string MessageText(Diagnostic d) =>
        d.SafeAlternative is null ? d.Message : $"{d.Message} Safe alternative: {d.SafeAlternative}";

    private static string ToolVersion() =>
        typeof(SarifReport).Assembly.GetName().Version?.ToString() ?? "1.0.0";
}
