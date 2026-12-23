using System.Reflection;

namespace MigrationGuard.Core;

/// <summary>Links to the per-rule documentation pages (<c>docs/rules/MCxxxx.md</c>) and the short texts that
/// describe a rule outside its page (SARIF).</summary>
public static class RuleDocs
{
    /// <summary>
    /// The project repository. Single source for every user-facing link: the <c>docs:</c> line of each
    /// diagnostic and the SARIF tool <c>informationUri</c>.
    /// </summary>
    public static string RepositoryUrl => "https://github.com/Mefju08/Migration-Guard";

    /// <summary>
    /// Git ref the docs links point at: this build's own version tag (releases are tag-driven, so
    /// <c>v{version}</c> always exists for a published package), which keeps a shipped binary's links
    /// valid even after files move on master. Falls back to <c>master</c> when no version is stamped.
    /// </summary>
    internal static string DocsRef { get; } = ComputeDocsRef();

    public static string Link(string ruleId) => $"{RepositoryUrl}/blob/{DocsRef}/docs/rules/{ruleId}.md";

    /// <summary>What the rule is about: the heading of its page, without the severity (which is configurable)
    /// and Markdown. Null for a rule that is not built in.</summary>
    public static string? Title(string ruleId) => Texts.GetValueOrDefault(ruleId).Title;

    /// <summary>One provider-independent sentence on the risk, or null for a rule that is not built in.</summary>
    public static string? Summary(string ruleId) => Texts.GetValueOrDefault(ruleId).Summary;

    private static readonly Dictionary<string, (string Title, string Summary)> Texts = new(StringComparer.Ordinal)
    {
        [RuleIds.MC0001] = (
            "Dropping a column or table",
            "During a rolling deploy, instances of the old version still use the dropped column or table."),
        [RuleIds.MC0002] = (
            "Renaming a column or table",
            "For the old version that is still running, a rename is the same as dropping the old name."),
        [RuleIds.MC0003] = (
            "Creating an index",
            "Building an index on an existing table can block writes until the build finishes."),
        [RuleIds.MC0004] = (
            "Making a column NOT NULL",
            "The database has to check every existing row while it holds a lock on the table."),
        [RuleIds.MC0005] = (
            "Changing a column's type",
            "Changing a column's type can rewrite the whole table under a lock."),
        [RuleIds.MC0006] = (
            "Adding a foreign key",
            "Checking the existing rows against a new foreign key can block writes until the check finishes."),
        [RuleIds.MC0007] = (
            "Data change inside a migration",
            "An UPDATE or DELETE in a migration keeps its locks until the whole migration commits."),
        [RuleIds.MC0008] = (
            "No lock_timeout on a large table",
            "Without a lock timeout, a migration that waits for a lock also blocks every query queued behind it."),
        [RuleIds.MC0009] = (
            "Down would destroy backfilled data",
            "Rolling the migration back would permanently delete the data that Up filled in."),
        [RuleIds.MC0010] = (
            "Raw SQL that cannot be analyzed",
            "MigrationGuard does not analyze raw SQL, so somebody has to review it for the same risks."),
        [RuleIds.MC0011] = (
            "Adding a NOT NULL column with a default to a large table",
            "Filling in the default for the existing rows can rewrite the whole table."),
        [RuleIds.MC0012] = (
            "Adding a check constraint",
            "Checking the existing rows against a new constraint scans the table while it is locked."),
        [RuleIds.MC0013] = (
            "Adding a stored generated column",
            "Computing a stored generated column for the existing rows rewrites the whole table."),
        [RuleIds.MC0014] = (
            "Adding an identity / auto-incrementing column",
            "Numbering the existing rows rewrites the whole table."),
        [RuleIds.MC0015] = (
            "Adding a unique constraint",
            "Building the index behind a unique constraint can block the table until it finishes."),
        [RuleIds.MC0016] = (
            "Adding a json column",
            "The json type cannot be indexed the way jsonb can, and most applications are better off with jsonb."),
        [RuleIds.MC0017] = (
            "Non-unique index over more than three columns",
            "A wide index costs more on every write, and its last columns rarely make queries faster."),
        [RuleIds.MC0018] = (
            "Dropping an index",
            "Dropping an index can block reads and writes on the table until it finishes."),
        [RuleIds.MC0019] = (
            "Required column left behind",
            "The new version no longer writes a required column that stays in the database, so its inserts fail or break the old version."),
    };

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
