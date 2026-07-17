namespace MigrationGuard.Core;

/// <summary>Builds links to the per-rule documentation pages (<c>docs/rules/MCxxxx.md</c>).</summary>
public static class RuleDocs
{
    /// <summary>
    /// The project repository. Single source for every user-facing link: the <c>docs:</c> line of each
    /// diagnostic and the SARIF tool <c>informationUri</c>.
    /// </summary>
    public static string RepositoryUrl => "https://github.com/Mefju08/Migration-Analyzer";

    public static string Link(string ruleId) => $"{RepositoryUrl}/blob/master/docs/rules/{ruleId}.md";
}
