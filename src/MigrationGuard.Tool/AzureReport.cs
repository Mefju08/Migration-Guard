using System.Text;
using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>Issues for Azure Pipelines
/// (https://learn.microsoft.com/en-us/azure/devops/pipelines/scripts/logging-commands).</summary>
internal static class AzureReport
{
    public static string Render(AnalysisResult result, IReadOnlyList<string> failures, Encoding encoding)
    {
        var commands = new StringBuilder();
        // There is no issue type for information. Such findings stay in the text and in the summary.
        foreach (Annotation annotation in Annotation.Of(result, failures).Where(a => a.Severity != Severity.Info))
        {
            commands.Append("##vso[task.logissue type=").Append(annotation.Severity == Severity.Error ? "error" : "warning");
            if (annotation.Location is { } location)
                commands.Append(";sourcepath=").Append(Encode(location.FilePath, encoding)).Append(";linenumber=").Append(location.Line);
            if (annotation.RuleId is not null)
                commands.Append(";code=").Append(Encode(annotation.RuleId, encoding));
            commands.Append(";]");
            // The agent puts the code into the text only when there is a file.
            if (annotation.Location is null && annotation.RuleId is not null)
                commands.Append(Encode(annotation.RuleId, encoding)).Append(": ");
            commands.Append(Encode(annotation.Message, encoding)).Append('\n');
        }

        return commands.ToString();
    }

    private static string Encode(string text, Encoding encoding) => LogWriter.Escape(text, encoding)
        .Replace("%", "%AZP25", StringComparison.Ordinal)
        .Replace(";", "%3B", StringComparison.Ordinal)
        .Replace("\r", "%0D", StringComparison.Ordinal)
        .Replace("\n", "%0A", StringComparison.Ordinal)
        .Replace("]", "%5D", StringComparison.Ordinal);
}
