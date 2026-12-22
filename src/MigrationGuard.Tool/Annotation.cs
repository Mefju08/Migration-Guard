using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>One message that a CI platform shows apart from the log, if it can next to the code.</summary>
/// <param name="RuleId">Null when it is not about a finding.</param>
/// <param name="Location">Null when the file is not in the repository: the platforms could not show it.</param>
internal sealed record Annotation(Severity Severity, string? RuleId, string Message, SourceLocation? Location = null)
{
    /// <summary>The most severe first, because a platform may not show all of them.</summary>
    public static IReadOnlyList<Annotation> Of(AnalysisResult result, IReadOnlyList<string> failures)
    {
        var annotations = new List<Annotation>();
        if (failures.Count > 0)
            annotations.Add(new Annotation(Severity.Error, null,
                $"{failures.Count} migration(s) could not be analyzed, so the result is incomplete. The first one: {failures[0]}"));
        annotations.AddRange(result.Diagnostics.OrderByDescending(d => d.Severity).Select(Of));
        return annotations;
    }

    private static Annotation Of(Diagnostic d)
    {
        SourceLocation? shown = d.Location is { } location && RepositoryPaths.IsRelative(location.FilePath) ? location : null;
        string message = $"{d.MigrationId}: {d.Message}";
        if (shown is null && d.Location is { } outside)
            message += $"\nat: {outside.FilePath}:{outside.Line}";
        if (d.SafeAlternative is not null)
            message += $"\nSafe alternative: {d.SafeAlternative}";
        if (d.DocsLink is not null)
            message += $"\n{d.DocsLink}";
        return new Annotation(d.Severity, d.RuleId, message, shown);
    }
}
