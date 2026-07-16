using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>Plain-text, compiler-style console output with optional ANSI colors.</summary>
internal static class ConsoleReport
{
    private static readonly string Esc = ((char)27).ToString();
    private static readonly string Reset = Esc + "[0m";
    private static readonly string Red = Esc + "[31m";
    private static readonly string Yellow = Esc + "[33m";
    private static readonly string Cyan = Esc + "[36m";

    public static void Write(
        TextWriter output,
        IReadOnlyList<Diagnostic> diagnostics,
        IReadOnlyList<string> failures,
        bool useColor)
    {
        foreach (Diagnostic d in diagnostics)
        {
            string severity = d.Severity.ToString().ToLowerInvariant();
            string label = useColor ? $"{ColorFor(d.Severity)}{severity}{Reset}" : severity;
            output.WriteLine($"{d.RuleId} {label}: {d.MigrationId}: {d.Message}");
            if (d.SafeAlternative is not null)
                output.WriteLine($"    safe: {d.SafeAlternative}");
            if (d.DocsLink is not null)
                output.WriteLine($"    docs: {d.DocsLink}");
        }

        foreach (string failure in failures)
        {
            string label = useColor ? $"{Red}could not analyze{Reset}" : "could not analyze";
            output.WriteLine($"{label}: {failure}");
        }

        if (diagnostics.Count == 0 && failures.Count == 0)
        {
            output.WriteLine("MigrationGuard: no issues found.");
            return;
        }

        int errors = diagnostics.Count(d => d.Severity == Severity.Error);
        int warnings = diagnostics.Count(d => d.Severity == Severity.Warning);
        int infos = diagnostics.Count(d => d.Severity == Severity.Info);

        output.WriteLine();
        output.WriteLine($"Summary: {errors} error(s), {warnings} warning(s), {infos} info, {failures.Count} not analyzed.");
    }

    private static string ColorFor(Severity severity) => severity switch
    {
        Severity.Error => Red,
        Severity.Warning => Yellow,
        _ => Cyan,
    };
}
