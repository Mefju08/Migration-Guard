using System.Text;

namespace MigrationGuard.Core;

/// <summary>
/// Renders an analysis result as plain text: findings grouped per migration (the id is a header line,
/// not repeated on every finding), an audit trail of <c>[SafeToRun]</c> acknowledgements with their
/// recorded reasons, a summary, the coverage line and configuration notes. No colors here — the Tool adds
/// ANSI on top.
/// </summary>
public static class DiagnosticFormatter
{
    /// <summary>Full report from bare diagnostics (no migration counts or suppressions available).</summary>
    public static string FormatReport(IReadOnlyList<Diagnostic> diagnostics) =>
        FormatReport(new AnalysisResult(diagnostics));

    /// <summary>Full report: header with counts, findings grouped per migration, acknowledgements, summary, notes.</summary>
    public static string FormatReport(AnalysisResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var sb = new StringBuilder();

        if (result.Diagnostics.Count == 0)
        {
            sb.Append("MigrationGuard: no issues found.");
            // A run that skipped most of its history via the baseline must not read as a full clean bill
            // of health — surface the counts even on the clean path.
            if (result.BaselinedMigrationCount > 0)
                sb.Append(" (").Append(result.AnalyzedMigrationCount).Append(" analyzed, ")
                  .Append(result.BaselinedMigrationCount).Append(" baselined)");
            AppendCoverage(sb, result);
            AppendSuppressed(sb, result);
            AppendUnused(sb, result);
            AppendNotes(sb, result);
            return sb.ToString();
        }

        AppendHeader(sb, result);

        foreach (IGrouping<string, Diagnostic> migration in result.Diagnostics.GroupBy(d => d.MigrationId))
        {
            sb.Append('\n').Append(migration.Key).Append('\n');
            foreach (Diagnostic diagnostic in migration)
            {
                sb.Append("  ")
                  .Append(diagnostic.RuleId).Append(' ')
                  .Append(diagnostic.Severity.ToString().ToLowerInvariant()).Append(": ")
                  .Append(diagnostic.Message).Append('\n');
                if (diagnostic.Location is { } location)
                    sb.Append("      at: ").Append(location.FilePath).Append(':').Append(location.Line).Append('\n');
                if (diagnostic.SafeAlternative is not null)
                    sb.Append("      safe: ").Append(diagnostic.SafeAlternative).Append('\n');
                if (diagnostic.DocsLink is not null)
                    sb.Append("      docs: ").Append(diagnostic.DocsLink).Append('\n');
            }
        }

        AppendSuppressed(sb, result);
        AppendUnused(sb, result);
        AppendSummary(sb, result);
        AppendCoverage(sb, result);
        AppendNotes(sb, result);

        return sb.ToString();
    }

    /// <summary>
    /// The coverage line shared by every report, or null when the result carries no operation counts.
    /// "Rules ran on" is deliberate: it does not claim that a rule exists for every kind of operation.
    /// </summary>
    public static string? FormatCoverage(AnalysisResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.OperationCount == 0)
            return null;

        string coverage =
            $"Coverage: rules ran on {result.OperationCount - result.UnanalyzedSqlCount} of {result.OperationCount} operations";
        return result.UnanalyzedSqlCount == 0
            ? coverage + "."
            : $"{coverage}; {result.UnanalyzedSqlCount} raw SQL operation(s) were not analyzed.";
    }

    private static void AppendHeader(StringBuilder sb, AnalysisResult result)
    {
        int issues = result.Diagnostics.Count;
        sb.Append("MigrationGuard found ").Append(issues).Append(issues == 1 ? " issue" : " issues");

        if (result.AnalyzedMigrationCount > 0)
        {
            int migrationsWithIssues = result.Diagnostics.Select(d => d.MigrationId).Distinct().Count();
            sb.Append(" in ").Append(migrationsWithIssues)
              .Append(" of ").Append(result.AnalyzedMigrationCount)
              .Append(result.AnalyzedMigrationCount == 1 ? " migration" : " migrations");
        }

        sb.Append(':').Append('\n');
    }

    /// <summary>Separates the next block from whatever precedes it with exactly one blank line.</summary>
    private static void StartBlock(StringBuilder sb)
    {
        if (sb.Length == 0)
            return;
        if (sb[^1] != '\n')
            sb.Append('\n');
        if (sb.Length < 2 || sb[^2] != '\n')
            sb.Append('\n');
    }

    private static void AppendSuppressed(StringBuilder sb, AnalysisResult result)
    {
        if (result.Suppressed.Count == 0)
            return;

        StartBlock(sb);
        sb.Append("acknowledged by [SafeToRun] (").Append(result.Suppressed.Count).Append("):\n");
        foreach (SuppressedDiagnostic suppressed in result.Suppressed)
            sb.Append("  ")
              .Append(suppressed.Diagnostic.RuleId).Append(' ')
              .Append(suppressed.Diagnostic.MigrationId).Append(" — ")
              .Append(suppressed.Reason).Append('\n');
    }

    private static void AppendUnused(StringBuilder sb, AnalysisResult result)
    {
        if (result.Release is not { Unused.Count: > 0 } release)
            return;

        StartBlock(sb);
        foreach (string line in ReleaseLines(release))
            sb.Append(line).Append('\n');
    }

    /// <summary>The operations that are not findings because the release does not use their object, for the text
    /// reports.</summary>
    internal static IEnumerable<string> ReleaseLines(ReleaseComparison release) =>
    [
        $"{release.Title}:",
        .. release.Unused.Select(d => $"  {d.RuleId} {d.MigrationId}: {d.Message}"),
        $"  {ReleaseComparison.Limits}",
    ];

    private static void AppendSummary(StringBuilder sb, AnalysisResult result)
    {
        StartBlock(sb);
        sb.Append("Summary: ")
          .Append(result.Count(Severity.Error)).Append(" error(s), ")
          .Append(result.Count(Severity.Warning)).Append(" warning(s), ")
          .Append(result.Count(Severity.Info)).Append(" info");

        if (result.Suppressed.Count > 0)
            sb.Append(", ").Append(result.Suppressed.Count).Append(" acknowledged");
        if (result.BaselinedMigrationCount > 0)
            sb.Append(", ").Append(result.BaselinedMigrationCount).Append(" baselined");

        sb.Append('.');
    }

    private static void AppendCoverage(StringBuilder sb, AnalysisResult result)
    {
        if (FormatCoverage(result) is { } coverage)
            sb.Append('\n').Append(coverage);
    }

    private static void AppendNotes(StringBuilder sb, AnalysisResult result)
    {
        foreach (string note in result.Notes)
            sb.Append('\n').Append("note: ").Append(note);

        Diagnostic? firstError = result.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error);
        if (firstError is not null)
            sb.Append('\n')
              .Append("note: a reviewed-and-accepted operation can be acknowledged with ")
              .Append($"[SafeToRun(\"{firstError.RuleId}\", \"why it is safe here\")] on the migration class.");
    }
}
