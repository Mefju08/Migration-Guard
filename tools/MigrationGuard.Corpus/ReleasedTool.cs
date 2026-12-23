using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MigrationGuard.Core;

namespace MigrationGuard.Corpus;

/// <summary>What the tool said when it was started the way a user starts it.</summary>
/// <param name="Findings">In the order of the report, or empty when there is no report.</param>
/// <param name="Error">What it wrote to the error output.</param>
internal sealed partial record ReleasedTool(
    int ExitCode,
    IReadOnlyList<(string Rule, Severity Severity, string Migration, string? File, int? Line)> Findings,
    string Error)
{
    /// <param name="releaseRef">The value of <c>--release-ref</c>, or null to leave it out.</param>
    public static ReleasedTool Run(string assembly, string context, string configPath, string repository, string? releaseRef = null)
    {
        // The build of the tool next to the runner. On its own it decides whether it needs ASP.NET Core.
        string tool = Path.Combine(AppContext.BaseDirectory, "MigrationGuard.Tool.dll");
        var start = new ProcessStartInfo(
            Environment.ProcessPath!,
            [
                tool, "--assembly", assembly, "--context", context, "--config", configPath, "--format", "sarif",
                .. releaseRef is null ? [] : new[] { "--release-ref", releaseRef },
            ])
        {
            WorkingDirectory = repository,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(start)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return new ReleasedTool(process.ExitCode, Read(output), error.Result);
    }

    private static (string, Severity, string, string?, int?)[] Read(string output)
    {
        // A migration can print, so the report starts at the last line that is only a brace.
        int report = ReportStart().Matches(output).LastOrDefault()?.Index ?? -1;
        JsonNode? sarif;
        try
        {
            sarif = report < 0 ? null : JsonNode.Parse(output[report..]);
        }
        catch (JsonException)
        {
            sarif = null;
        }

        return [.. (sarif?["runs"]?[0]?["results"]?.AsArray() ?? []).Select(result =>
        {
            JsonNode location = result!["locations"]![0]!;
            JsonNode? physical = location["physicalLocation"];
            JsonNode? file = physical?["artifactLocation"];
            bool inRepository = file?["uriBaseId"] is not null;
            return (
                (string)result["ruleId"]!,
                (string)result["level"]! switch
                {
                    "error" => Severity.Error,
                    "warning" => Severity.Warning,
                    _ => Severity.Info,
                },
                (string)location["logicalLocations"]![0]!["name"]!,
                inRepository ? Uri.UnescapeDataString((string)file!["uri"]!) : null,
                inRepository ? (int?)physical!["region"]!["startLine"] : null);
        })];
    }

    [GeneratedRegex(@"^\{\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ReportStart();
}
