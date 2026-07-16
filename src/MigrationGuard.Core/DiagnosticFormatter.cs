using System.Text;

namespace MigrationGuard.Core;

/// <summary>
/// Renders diagnostics as plain text, modeled on compiler output:
/// <c>MC0003 error: &lt;migration id&gt;: &lt;message&gt;</c>. No colors here — the Tool adds ANSI on top.
/// </summary>
public static class DiagnosticFormatter
{
    /// <summary>Single compiler-style line for one diagnostic (no safe/docs detail).</summary>
    public static string FormatLine(Diagnostic diagnostic) =>
        $"{diagnostic.RuleId} {diagnostic.Severity.ToString().ToLowerInvariant()}: {diagnostic.MigrationId}: {diagnostic.Message}";

    /// <summary>Full report: one block per diagnostic (line + safe/docs) plus a summary footer.</summary>
    public static string FormatReport(IReadOnlyList<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);

        if (diagnostics.Count == 0)
            return "MigrationGuard: no issues found.";

        var sb = new StringBuilder();
        sb.Append("MigrationGuard found ").Append(diagnostics.Count).Append(diagnostics.Count == 1 ? " issue:" : " issues:").Append('\n');

        foreach (Diagnostic diagnostic in diagnostics)
        {
            sb.Append('\n').Append(FormatLine(diagnostic)).Append('\n');
            if (diagnostic.SafeAlternative is not null)
                sb.Append("    safe: ").Append(diagnostic.SafeAlternative).Append('\n');
            if (diagnostic.DocsLink is not null)
                sb.Append("    docs: ").Append(diagnostic.DocsLink).Append('\n');
        }

        sb.Append("\nSummary: ")
          .Append(Count(diagnostics, Severity.Error)).Append(" error(s), ")
          .Append(Count(diagnostics, Severity.Warning)).Append(" warning(s), ")
          .Append(Count(diagnostics, Severity.Info)).Append(" info.");

        return sb.ToString();
    }

    private static int Count(IReadOnlyList<Diagnostic> diagnostics, Severity severity)
    {
        int count = 0;
        foreach (Diagnostic diagnostic in diagnostics)
        {
            if (diagnostic.Severity == severity)
                count++;
        }

        return count;
    }
}
