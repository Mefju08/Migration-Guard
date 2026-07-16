namespace MigrationGuard.Core;

/// <summary>Builds links to the per-rule documentation pages (<c>docs/rules/MCxxxx.md</c>).</summary>
public static class RuleDocs
{
    private const string BaseUrl = "https://github.com/Mefju08/MigrationGuard/blob/main/docs/rules/";

    public static string Link(string ruleId) => $"{BaseUrl}{ruleId}.md";
}
