using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>The formats of <c>--format</c> and <c>--report</c>.</summary>
internal static class ReportFormat
{
    private static readonly string[] All = ["text", "sarif", "github", "azure", "markdown"];

    public static string Names => string.Join('|', All);

    /// <summary>The name as the tool writes it, or null for an unknown one.</summary>
    public static string? Find(string name) => All.FirstOrDefault(format => format.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static void Write(
        string format, TextWriter output, AnalysisResult result, IReadOnlyList<string> failures, bool useColor)
    {
        string report = format switch
        {
            "sarif" => SarifReport.Render(result, failures) + Environment.NewLine,
            "markdown" => MarkdownReport.Render(result, failures, output.Encoding),
            _ => Text(result, failures, useColor),
        };
        output.Write(LogWriter.Escape(report, output.Encoding));
        output.Write(format switch
        {
            "github" => GitHubReport.Render(result, failures, output.Encoding),
            "azure" => AzureReport.Render(result, failures, output.Encoding),
            _ => "",
        });
    }

    private static string Text(AnalysisResult result, IReadOnlyList<string> failures, bool useColor)
    {
        var text = new StringWriter();
        ConsoleReport.Write(text, result, failures, useColor);
        return text.ToString();
    }
}
