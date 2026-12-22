using System.Text;
using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>Annotations for GitHub Actions
/// (https://docs.github.com/en/actions/reference/workflows-and-actions/workflow-commands).</summary>
internal static class GitHubReport
{
    /// <summary>GitHub drops everything above 10 annotations of one kind per step without saying so. The last one is
    /// for the number of the others.</summary>
    private const int MaxOfOneKind = 9;

    public static string Render(AnalysisResult result, IReadOnlyList<string> failures)
    {
        var commands = new StringBuilder();
        foreach (IGrouping<Severity, Annotation> kind in Annotation.Of(result, failures).GroupBy(a => a.Severity))
        {
            foreach (Annotation annotation in kind.Take(MaxOfOneKind))
                Append(commands, annotation);

            int more = kind.Count() - MaxOfOneKind;
            if (more > 0)
                Append(commands, new Annotation(kind.Key, null,
                    $"{more} more {(more == 1 ? "finding" : "findings")} of this kind: see the log of this step."));
        }

        return commands.ToString();
    }

    private static void Append(StringBuilder commands, Annotation annotation)
    {
        commands.Append("::").Append(KindOf(annotation.Severity)).Append(" title=").Append(Property(TitleOf(annotation.RuleId)));
        if (annotation.Location is { } location)
            commands.Append(",file=").Append(Property(location.FilePath)).Append(",line=").Append(location.Line);
        commands.Append("::").Append(Data(annotation.Message)).Append('\n');
    }

    private static string TitleOf(string? ruleId) =>
        ruleId is null ? "MigrationGuard"
        : RuleDocs.Title(ruleId) is { } title ? $"{ruleId}: {title}"
        : ruleId;

    private static string KindOf(Severity severity) => severity switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "notice",
    };

    private static string Data(string text) => LogWriter.Escape(text)
        .Replace("%", "%25", StringComparison.Ordinal)
        .Replace("\r", "%0D", StringComparison.Ordinal)
        .Replace("\n", "%0A", StringComparison.Ordinal);

    private static string Property(string text) => Data(text)
        .Replace(":", "%3A", StringComparison.Ordinal)
        .Replace(",", "%2C", StringComparison.Ordinal);
}
