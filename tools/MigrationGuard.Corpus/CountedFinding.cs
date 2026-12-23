using System.Text.RegularExpressions;
using MigrationGuard.Core;

namespace MigrationGuard.Corpus;

/// <summary>A finding that counts for its rule, from the one run of its DbContext and edition that the rule is judged by.</summary>
internal sealed partial record CountedFinding(CorpusProject Project, string Engine, string? Edition, Finding Finding)
{
    /// <summary>Every run repeats the findings of the others. These two rules report nothing without large tables.</summary>
    private static readonly string[] JudgedWithLargeTables = [RuleIds.MC0008, RuleIds.MC0011];

    /// <summary>For a reader of the numbers.</summary>
    public static string WhichRun =>
        $"{string.Join(" and ", JudgedWithLargeTables)} are counted with every table configured as large, because they report " +
        $"nothing otherwise, and the other rules with the default configuration. {RuleIds.MC0019} is also counted on the day of each " +
        "migration, because the snapshot of today hides a column that was dropped since.";

    /// <summary>Findings with the same value here are one decision of one author: a migration that renames sixty columns
    /// says as much about the rule as one that renames a single column.</summary>
    public (string Project, string Migration, string Shape) Independent => (Project.Name, Finding.Migration, Finding.Shape);

    public static IReadOnlyList<CountedFinding> Of(IEnumerable<(CorpusProject Project, ContextResult Result)> contexts) =>
    [
        .. from context in contexts
           from run in context.Result.Runs
           from finding in run.Findings
           where run.LargeTables == JudgedWithLargeTables.Contains(finding.Rule) && finding.Rule != RuleIds.MC0019
           select new CountedFinding(context.Project, context.Result.Engine, run.Edition, finding),
        .. from context in contexts
           from finding in context.Result.Runs[0].Findings.Where(finding => finding.Rule == RuleIds.MC0019)
               .Concat(context.Result.Release.Deployments.SelectMany(deployment => deployment.LeftBehind))
               .DistinctBy(finding => (finding.Migration, finding.Shape))
           // It is about the model, which no edition changes.
           select new CountedFinding(context.Project, context.Result.Engine, null, finding),
    ];

    /// <summary>
    /// How many independent findings there are on all databases together. A project that supports several databases has
    /// the same change once for each of them, and an edition repeats it again; such a change counts once, with the
    /// database where it has the most findings.
    /// </summary>
    public static int IndependentOnAllDatabases(IEnumerable<CountedFinding> findings) => findings
        .GroupBy(f => (f.Project.Name, ChangeName(f.Finding.Migration)))
        .Sum(change => change
            .GroupBy(f => (f.Engine, f.Edition))
            .Max(database => database.Select(f => f.Independent).Distinct().Count()));

    /// <summary>The name given to <c>dotnet ef migrations add</c>. The time differs between the databases, and some
    /// projects add the name of the database at the end.</summary>
    private static string ChangeName(string migration) => DatabaseName().Replace(Timestamp().Replace(migration, ""), "");

    [GeneratedRegex(@"\A[0-9]{14}_", RegexOptions.CultureInvariant)]
    private static partial Regex Timestamp();

    [GeneratedRegex(@"(?<=.)_?(MySql|PostgreSql|Postgres|SqlServer|MsSql|Sql)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DatabaseName();
}

internal static class CountedFindings
{
    public static IEnumerable<IGrouping<(string Rule, string Engine, string? Edition, Severity Severity), CountedFinding>> GroupByRule(
        this IEnumerable<CountedFinding> findings) => findings
        .GroupBy(f => (f.Finding.Rule, f.Engine, f.Edition, f.Finding.Severity))
        .OrderBy(group => group.Key.Rule, StringComparer.Ordinal)
        .ThenBy(group => group.Key.Engine, StringComparer.Ordinal)
        .ThenBy(group => group.Key.Edition, StringComparer.Ordinal)
        .ThenByDescending(group => group.Key.Severity);

    /// <summary>All findings of a group have the same verdict.</summary>
    public static IEnumerable<IGrouping<(string Rule, string Engine, string? Edition, string Shape), CountedFinding>> GroupByShape(
        this IEnumerable<CountedFinding> findings) => findings
        .GroupBy(f => (f.Finding.Rule, f.Engine, f.Edition, f.Finding.Shape))
        .OrderBy(group => group.Key.Rule, StringComparer.Ordinal)
        .ThenBy(group => group.Key.Engine, StringComparer.Ordinal)
        .ThenBy(group => group.Key.Edition, StringComparer.Ordinal)
        .ThenBy(group => group.Key.Shape, StringComparer.Ordinal);
}
