using System.Text.RegularExpressions;

namespace MigrationGuard.Tool.Tests;

/// <summary>Finds the commands in a log the way the agents of the two platforms do. Written after ActionCommand.cs in
/// actions/runner and Command.cs in microsoft/azure-pipelines-agent.</summary>
internal static partial class AgentLog
{
    public sealed record Command(string Name, IReadOnlyDictionary<string, string> Properties, string Data)
    {
        public string? this[string property] => Properties.GetValueOrDefault(property);
    }

    public static Command[] GitHub(string log) => [.. Lines(log).Select(GitHubCommand).OfType<Command>()];

    public static Command[] Azure(string log) => [.. Lines(log).Select(AzureCommand).OfType<Command>()];

    private static string[] Lines(string log) => LineBreak().Split(log);

    private static Command? GitHubCommand(string line)
    {
        string trimmed = line.TrimStart();
        if (trimmed.StartsWith("::", StringComparison.Ordinal))
        {
            int end = trimmed.IndexOf("::", 2, StringComparison.Ordinal);
            if (end >= 0)
                return Parse(trimmed[2..end], ',', trimmed[(end + 2)..], text => text
                    .Replace("%0D", "\r").Replace("%0A", "\n").Replace("%3A", ":").Replace("%2C", ",").Replace("%25", "%"));
        }

        return Bracketed(line, "##[");
    }

    private static Command? AzureCommand(string line) => Bracketed(line, "##vso[");

    private static Command? Bracketed(string line, string prefix)
    {
        int start = line.IndexOf(prefix, StringComparison.Ordinal);
        int end = start < 0 ? -1 : line.IndexOf(']', start);
        return end < 0
            ? null
            : Parse(line[(start + prefix.Length)..end], ';', line[(end + 1)..], text => text
                .Replace("%3B", ";").Replace("%0D", "\r").Replace("%0A", "\n").Replace("%5D", "]").Replace("%AZP25", "%"));
    }

    private static Command Parse(string info, char separator, string data, Func<string, string> decode)
    {
        string[] parts = info.Split(' ', 2);
        Dictionary<string, string> properties = (parts.Length == 1 ? "" : parts[1])
            .Split(separator, StringSplitOptions.RemoveEmptyEntries)
            .Select(property => property.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => decode(pair[1]));
        return new Command(parts[0], properties, decode(data));
    }

    [GeneratedRegex(@"\r\n|\r|\n")]
    private static partial Regex LineBreak();
}
