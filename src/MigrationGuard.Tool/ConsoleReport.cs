using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>
/// Console rendering of an analysis result: same shape as <see cref="DiagnosticFormatter"/> (findings
/// grouped per migration, acknowledgements, summary, coverage, notes) plus the per-migration read failures
/// and optional ANSI colors.
/// </summary>
internal static class ConsoleReport
{
    private static readonly string Esc = ((char)27).ToString();
    private static readonly string Reset = Esc + "[0m";
    private static readonly string Red = Esc + "[31m";
    private static readonly string Yellow = Esc + "[33m";
    private static readonly string Cyan = Esc + "[36m";

    public static void Write(
        TextWriter output,
        AnalysisResult result,
        IReadOnlyList<string> failures,
        bool useColor)
    {
        IReadOnlyList<Diagnostic> diagnostics = result.Diagnostics;

        if (diagnostics.Count == 0 && failures.Count == 0)
        {
            string clean = "MigrationGuard: no issues found.";
            // A fully-baselined run analyzed nothing — say so instead of a bare clean bill of health.
            if (result.BaselinedMigrationCount > 0)
                clean += $" ({result.AnalyzedMigrationCount} analyzed, {result.BaselinedMigrationCount} baselined)";
            output.WriteLine(clean);
            WriteCoverage(output, result);
            WriteSuppressed(output, result);
            WriteUnused(output, result);
            WriteNotes(output, result, includeSafeToRunHint: false);
            return;
        }

        if (diagnostics.Count > 0)
        {
            WriteHeader(output, result);

            foreach (IGrouping<string, Diagnostic> migration in diagnostics.GroupBy(d => d.MigrationId))
            {
                output.WriteLine();
                output.WriteLine(migration.Key);
                foreach (Diagnostic d in migration)
                {
                    string severity = d.Severity.ToString().ToLowerInvariant();
                    string label = useColor ? $"{ColorFor(d.Severity)}{severity}{Reset}" : severity;
                    output.WriteLine($"  {d.RuleId} {label}: {d.Message}");
                    if (d.Location is { } location)
                        output.WriteLine($"      at: {location.FilePath}:{location.Line}");
                    if (d.SafeAlternative is not null)
                        output.WriteLine($"      safe: {d.SafeAlternative}");
                    if (d.DocsLink is not null)
                        output.WriteLine($"      docs: {d.DocsLink}");
                }
            }
        }

        if (failures.Count > 0)
        {
            output.WriteLine();
            foreach (string failure in failures)
            {
                string label = useColor ? $"{Red}could not analyze{Reset}" : "could not analyze";
                output.WriteLine($"{label}: {failure}");
            }
        }

        WriteSuppressed(output, result);
        WriteUnused(output, result);

        output.WriteLine();
        output.WriteLine(Summary(result, failures));
        WriteCoverage(output, result);

        WriteNotes(output, result, includeSafeToRunHint: result.HasErrors);
    }

    public static string Summary(AnalysisResult result, IReadOnlyList<string> failures)
    {
        string summary = $"Summary: {result.Count(Severity.Error)} error(s), " +
                         $"{result.Count(Severity.Warning)} warning(s), " +
                         $"{result.Count(Severity.Info)} info, " +
                         $"{failures.Count} not analyzed";
        if (result.Suppressed.Count > 0)
            summary += $", {result.Suppressed.Count} acknowledged";
        if (result.BaselinedMigrationCount > 0)
            summary += $", {result.BaselinedMigrationCount} baselined";
        return summary + ".";
    }

    private static void WriteHeader(TextWriter output, AnalysisResult result)
    {
        int issues = result.Diagnostics.Count;
        string header = $"MigrationGuard found {issues} {(issues == 1 ? "issue" : "issues")}";

        if (result.AnalyzedMigrationCount > 0)
        {
            int migrationsWithIssues = result.Diagnostics.Select(d => d.MigrationId).Distinct().Count();
            header += $" in {migrationsWithIssues} of {result.AnalyzedMigrationCount} " +
                      (result.AnalyzedMigrationCount == 1 ? "migration" : "migrations");
        }

        output.WriteLine(header + ":");
    }

    private static void WriteCoverage(TextWriter output, AnalysisResult result)
    {
        if (DiagnosticFormatter.FormatCoverage(result) is { } coverage)
            output.WriteLine(coverage);
    }

    private static void WriteSuppressed(TextWriter output, AnalysisResult result)
    {
        if (result.Suppressed.Count == 0)
            return;

        output.WriteLine();
        output.WriteLine($"acknowledged by [SafeToRun] ({result.Suppressed.Count}):");
        foreach (SuppressedDiagnostic suppressed in result.Suppressed)
            output.WriteLine($"  {suppressed.Diagnostic.RuleId} {suppressed.Diagnostic.MigrationId} — {suppressed.Reason}");
    }

    private static void WriteUnused(TextWriter output, AnalysisResult result)
    {
        if (result.Release is not { Unused.Count: > 0 } release)
            return;

        output.WriteLine();
        foreach (string line in DiagnosticFormatter.ReleaseLines(release))
            output.WriteLine(line);
    }

    private static void WriteNotes(TextWriter output, AnalysisResult result, bool includeSafeToRunHint)
    {
        foreach (string note in result.Notes)
            output.WriteLine($"note: {note}");

        if (includeSafeToRunHint)
        {
            Diagnostic firstError = result.Diagnostics.First(d => d.Severity == Severity.Error);
            output.WriteLine("note: a reviewed-and-accepted operation can be acknowledged with " +
                             $"[SafeToRun(\"{firstError.RuleId}\", \"why it is safe here\")] on the migration class.");
        }
    }

    private static string ColorFor(Severity severity) => severity switch
    {
        Severity.Error => Red,
        Severity.Warning => Yellow,
        _ => Cyan,
    };
}
