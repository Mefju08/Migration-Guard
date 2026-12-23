using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>
/// Renders an analysis result as SARIF 2.1.0 (drives GitHub PR annotations). Beyond the findings, it
/// carries the same signals the text report shows so nothing goes silently missing in SARIF mode:
/// per-migration read failures become an unsuccessful invocation with error notifications, while the
/// coverage line, notes (e.g. "provider not configured"), <c>[SafeToRun]</c> acknowledgements and operations on
/// objects that the release does not use become note notifications. Acknowledgements are not results with
/// <c>suppressions</c>, because GitHub opens an alert for those too (ADR-005). stdout stays pure JSON.
/// </summary>
internal static class SarifReport
{
    private const string RepositoryRoot = "%SRCROOT%";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = EncoderWithoutHash() };

    private static string InformationUri => RuleDocs.RepositoryUrl;

    public static string Render(AnalysisResult result, IReadOnlyList<string> failures)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(failures);

        var rules = new JsonArray();
        foreach (string ruleId in result.Diagnostics.Select(d => d.RuleId).Distinct(StringComparer.Ordinal))
            rules.Add(RuleObject(ruleId));

        var results = new JsonArray();
        foreach (Diagnostic d in result.Diagnostics)
            results.Add(ResultObject(d));

        var notifications = new JsonArray();
        foreach ((string level, string text) in Messages(result, failures))
            notifications.Add(Notification(level, text));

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
                ["originalUriBaseIds"] = new JsonObject
                {
                    [RepositoryRoot] = new JsonObject { ["description"] = Text("The root of the repository.") },
                },
                ["invocations"] = new JsonArray(invocation),
                ["results"] = results,
            }),
        };

        return root.ToJsonString(Json);
    }

    /// <summary>The default one, except that <c>#</c> becomes <c>\u0023</c>: the report can go to a CI log, where <c>##[</c>
    /// starts a command (<see cref="LogWriter"/>).</summary>
    private static JavaScriptEncoder EncoderWithoutHash()
    {
        var allowed = new TextEncoderSettings(UnicodeRanges.BasicLatin);
        allowed.ForbidCharacter('#');
        return JavaScriptEncoder.Create(allowed);
    }

    /// <summary>Human-readable echo of the non-JSON signals to stderr, so a SARIF run still tells a
    /// person why it failed or that provider rules were off (stdout stays pure JSON).</summary>
    public static void WriteSideChannel(TextWriter error, AnalysisResult result, IReadOnlyList<string> failures)
    {
        foreach ((string level, string text) in Messages(result, failures))
            error.WriteLine(level == "error" ? text : $"{level}: {text}");
    }

    /// <summary>Everything besides the findings, with its SARIF notification level.</summary>
    private static IEnumerable<(string Level, string Text)> Messages(AnalysisResult result, IReadOnlyList<string> failures)
    {
        foreach (string failure in failures)
            yield return ("error", $"could not analyze: {failure}");
        if (MissingFilesWarning(result) is { } warning)
            yield return ("warning", warning);
        if (DiagnosticFormatter.FormatCoverage(result) is { } coverage)
            yield return ("note", coverage);
        foreach (SuppressedDiagnostic s in result.Suppressed)
            yield return ("note", $"acknowledged by [SafeToRun]: {s.Diagnostic.RuleId} {s.Diagnostic.MigrationId} — {s.Reason}");
        if (result.Release is { Unused.Count: > 0 } release)
        {
            foreach (Diagnostic d in release.Unused)
                yield return ("note", $"{release.Title}: {d.RuleId} {d.MigrationId}: {d.Message}");
            yield return ("note", $"{release.Title}. {ReleaseComparison.Limits}");
        }

        foreach (string note in result.Notes)
            yield return ("note", note);
    }

    /// <summary>
    /// Checked on GitHub (ADR-005): one result without a file makes it reject the whole upload. The results
    /// stay in the report anyway — leaving them out would turn a finding into a false "clean", and other
    /// consumers of SARIF accept them.
    /// </summary>
    public static string? MissingFilesWarning(AnalysisResult result)
    {
        int missing = result.Diagnostics.Count(d => d.Location is null);
        return missing == 0
            ? null
            : $"{missing} finding(s) have no source file and line, and GitHub code scanning rejects a SARIF file " +
              "with such results (\"expected a physical location\"). The assembly needs its portable debug " +
              "symbols: build with DebugType portable and keep the .pdb next to the .dll, or use DebugType embedded.";
    }

    private static JsonObject RuleObject(string ruleId) => new()
    {
        ["id"] = ruleId,
        ["name"] = ruleId,
        ["shortDescription"] = Text(RuleDocs.Title(ruleId) ?? ruleId),
        ["fullDescription"] = Text(RuleDocs.Summary(ruleId) ?? ruleId),
        ["help"] = Text($"How to fix it: {RuleDocs.Link(ruleId)}"),
        ["helpUri"] = RuleDocs.Link(ruleId),
    };

    private static JsonObject ResultObject(Diagnostic d)
    {
        var location = new JsonObject
        {
            ["logicalLocations"] = new JsonArray(new JsonObject
            {
                ["name"] = d.MigrationId,
                ["kind"] = "resource",
            }),
        };
        if (d.Location is { } source)
            location["physicalLocation"] = new JsonObject
            {
                ["artifactLocation"] = ArtifactLocation(source.FilePath),
                ["region"] = new JsonObject { ["startLine"] = source.Line },
            };

        return new JsonObject
        {
            ["ruleId"] = d.RuleId,
            ["level"] = Level(d.Severity),
            ["message"] = Text(MessageText(d)),
            ["locations"] = new JsonArray(location),
        };
    }

    /// <summary>A path in the repository is relative by now (<see cref="RepositoryPaths"/>); any other is the
    /// build machine's and only makes sense as an absolute address.</summary>
    private static JsonObject ArtifactLocation(string path)
    {
        string[] segments = path.Replace('\\', '/').Split('/');
        bool startsWithDrive = segments[0].Length == 2 && segments[0][1] == ':';
        string uri = string.Join('/', segments.Select((segment, index) =>
            index == 0 && startsWithDrive ? segment : Uri.EscapeDataString(segment)));

        if (startsWithDrive)
            return new JsonObject { ["uri"] = $"file:///{uri}" };
        return segments[0].Length == 0
            ? new JsonObject { ["uri"] = $"file://{uri}" }
            : new JsonObject { ["uri"] = uri, ["uriBaseId"] = RepositoryRoot };
    }

    private static JsonObject Notification(string level, string text) => new()
    {
        ["level"] = level,
        ["message"] = Text(text),
    };

    private static JsonObject Text(string text) => new() { ["text"] = text };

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
