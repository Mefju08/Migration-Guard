using System.Text;
using System.Text.RegularExpressions;
using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>The report as a page, for the job summary of GitHub Actions and Azure Pipelines.</summary>
internal static partial class MarkdownReport
{
    /// <summary>GitHub does not show a summary above 1 MiB at all.</summary>
    private const int MaxBytes = 1_000_000;

    public static string Render(AnalysisResult result, IReadOnlyList<string> failures)
    {
        var page = new StringBuilder("## MigrationGuard\n\n");
        page.Append(ConsoleReport.Summary(result, failures)).Append("\n\n");
        if (result.Diagnostics.Count == 0 && failures.Count == 0)
            page.Append("No issues found.\n\n");

        IEnumerable<(string Section, string Item, bool IsFinding)> items =
        [
            .. failures.Select(failure => ("Not analyzed", Text(failure), false)),
            .. Notes(result).Select(note => ("Notes", Text(note), false)),
            .. result.Diagnostics.OrderByDescending(d => d.Severity).Select(d => (SectionOf(d.Severity), Finding(d), true)),
            .. result.Suppressed.Select(s => ("Acknowledged by \\[SafeToRun\\]", Acknowledged(s), false)),
        ];

        int bytes = Encoding.UTF8.GetByteCount(page.ToString());
        int shown = 0;
        string? current = null;
        foreach ((string section, string item, bool isFinding) in items)
        {
            string heading = section == current ? "" : $"{(current is null ? "" : "\n")}### {section}\n\n";
            string next = $"{heading}- {item}\n";
            bytes += Encoding.UTF8.GetByteCount(next);
            if (bytes > MaxBytes)
            {
                page.Append($"\nThe report was too large, so it ends here: {shown} of {result.Diagnostics.Count} findings are shown. ")
                    .Append("The text report has all of them.\n");
                break;
            }

            page.Append(next);
            current = section;
            shown += isFinding ? 1 : 0;
        }

        return page.ToString();
    }

    private static IEnumerable<string> Notes(AnalysisResult result) =>
        DiagnosticFormatter.FormatCoverage(result) is { } coverage ? [coverage, .. result.Notes] : result.Notes;

    private static string SectionOf(Severity severity) => severity switch
    {
        Severity.Error => "Errors",
        Severity.Warning => "Warnings",
        _ => "Info",
    };

    private static string Finding(Diagnostic d)
    {
        string rule = d.DocsLink is null ? d.RuleId : $"[{d.RuleId}]({d.DocsLink})";
        string text = $"{rule} **{Text(d.MigrationId)}**: {Text(d.Message)}";
        if (d.Location is { } location)
            text += $"<br>at: {Text($"{location.FilePath}:{location.Line}")}";
        if (d.SafeAlternative is not null)
            text += $"<br>safe: {Text(d.SafeAlternative)}";
        return text;
    }

    private static string Acknowledged(SuppressedDiagnostic s) =>
        $"{s.Diagnostic.RuleId} **{Text(s.Diagnostic.MigrationId)}**: {Text(s.Reason)}";

    /// <summary>Text that comes from the assembly, so that it cannot add HTML, a new paragraph, or a link or an image from
    /// another site. GitHub still links what looks like one of its own issues, commits or users.</summary>
    private static string Text(string text) =>
        // GitHub makes a link of an e-mail address even when the "@" is escaped.
        Special().Replace(Breaks().Replace(text, " "), @"\$0").Replace("@", "@<wbr>", StringComparison.Ordinal);

    [GeneratedRegex(@"[\p{Cc}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Breaks();

    [GeneratedRegex(@"[\\`*_\[\]<>&|~#$:]|(?<=www)\.", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Special();
}
