using System.Reflection;

namespace MigrationGuard.Core;

/// <summary>Builds links to the per-rule documentation pages (<c>docs/rules/MCxxxx.md</c>).</summary>
public static class RuleDocs
{
    /// <summary>
    /// The project repository. Single source for every user-facing link: the <c>docs:</c> line of each
    /// diagnostic and the SARIF tool <c>informationUri</c>.
    /// </summary>
    public static string RepositoryUrl => "https://github.com/Mefju08/Migration-Analyzer";

    /// <summary>
    /// Git ref the docs links point at: this build's own version tag (releases are tag-driven, so
    /// <c>v{version}</c> always exists for a published package), which keeps a shipped binary's links
    /// valid even after files move on master. Falls back to <c>master</c> when no version is stamped.
    /// </summary>
    internal static string DocsRef { get; } = ComputeDocsRef();

    public static string Link(string ruleId) => $"{RepositoryUrl}/blob/{DocsRef}/docs/rules/{ruleId}.md";

    private static string ComputeDocsRef()
    {
        string? version = typeof(RuleDocs).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (string.IsNullOrWhiteSpace(version))
            return "master";

        int metadataStart = version.IndexOf('+'); // SourceLink appends "+<commit>"
        if (metadataStart >= 0)
            version = version[..metadataStart];

        return version.Length == 0 || version == "0.0.0" ? "master" : $"v{version}";
    }
}
