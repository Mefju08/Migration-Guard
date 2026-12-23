using System.Text;
using static MigrationGuard.Corpus.Markdown;

namespace MigrationGuard.Corpus;

/// <summary>
/// The report about the rules, docs/evidence/corpus-report.md. The same results and verdicts always give the same text.
/// It is written only when every included project was analyzed and every shape has a verdict.
/// </summary>
internal static class CorpusReport
{
    /// <summary>Below them two mistakes already are more than the 10% that a Warning may have (ADR-006).</summary>
    private const int SmallestSample = 20;
    private const int SmallestNumberOfProjects = 3;

    public static string Render(Manifest manifest, string resultsDirectory, Verdicts verdicts)
    {
        var (contexts, findings) = Read(manifest, resultsDirectory, verdicts);
        var page = new StringBuilder();
        Introduction(page, contexts.DistinctBy(c => c.Project).Count());
        Rules(page, findings, verdicts);
        AllDatabases(page, findings);
        Projects(page, contexts, findings, verdicts);
        RawSql(page, contexts);
        ForeignKeysOfNewTables(page, contexts);
        ReleaseReport.Append(page, contexts);
        Shapes(page, findings, verdicts);
        return page.ToString();
    }

    /// <summary>Verdicts drawn at random, for a person to check. The order is the one of the hashes and not of
    /// <see cref="Random"/>, whose numbers for a seed can change with the version of .NET.</summary>
    public static string RenderSample(Manifest manifest, string resultsDirectory, Verdicts verdicts, int size, int seed)
    {
        // The readers saw a shape once for all editions, so editions with the same verdict are one question.
        var rows = Read(manifest, resultsDirectory, verdicts).Findings.GroupByShape()
            .Select(shape => (Finding: shape.First(), Verdict: verdicts.Find(shape.First())!))
            .GroupBy(shape => shape.Verdict with { Edition = null })
            .Select(editions => (editions.First().Finding, Verdict: editions.Key, Editions: string.Join(", ", editions.Select(e => e.Verdict.Edition ?? "-"))))
            .ToList();
        var page = new StringBuilder();
        page.Append("# Sample of the verdicts\n\n");
        page.Append($"{Math.Min(size, rows.Count)} of the {rows.Count} verdicts of the [corpus report](corpus-report.md), drawn with the seed {seed}. A person checks them, ");
        page.Append("because both readings behind a verdict were made by a language model. ");
        page.Append("[corpus/README.md](../../corpus/README.md) says what a verdict means. Editions with the same verdict are one row.\n\n");
        page.Append("| No. | Rule | Database | Edition | Shape | Verdict | Reason | Example | Correct? |\n|---|---|---|---|---|---|---|---|---|\n");
        var sample = rows.OrderBy(row => OperationShape.Digest(
            $"{seed} {row.Verdict.Rule} {row.Verdict.Engine} {row.Editions} {row.Verdict.Shape}", 64), StringComparer.Ordinal);
        foreach (var (index, (finding, verdict, editions)) in sample.Take(size).Index())
        {
            Row(page, Number(index + 1), verdict.Rule, verdict.Engine, editions, Code(verdict.Shape),
                verdict.Result.ToString(), Text(verdict.Reason), $"[source]({Address(finding)})", "");
        }

        return page.ToString();
    }

    private static (IReadOnlyList<(CorpusProject Project, ContextResult Result)> Contexts, IReadOnlyList<CountedFinding> Findings) Read(
        Manifest manifest, string resultsDirectory, Verdicts verdicts)
    {
        (CorpusProject Project, IReadOnlyList<ContextResult> Contexts)[] projects =
        [
            .. manifest.Projects.Where(project => project.Status == "included")
                .Select(project => (project, RunSummary.Read(project, resultsDirectory).Contexts)),
        ];
        string[] notAnalyzed = [.. projects.Where(p => !RunSummary.IsAnalyzed(p.Contexts)).Select(p => p.Project.Name)];
        if (notAnalyzed.Length > 0)
            throw new FormatException($"not analyzed: {string.Join(", ", notAnalyzed)}");

        (CorpusProject Project, ContextResult Result)[] contexts =
            [.. projects.SelectMany(p => p.Contexts.Select(context => (p.Project, context)))];
        IReadOnlyList<CountedFinding> findings = CountedFinding.Of(contexts);
        RequireVerdicts(findings, verdicts);
        return (contexts, findings);
    }

    private static void RequireVerdicts(IReadOnlyList<CountedFinding> findings, Verdicts verdicts)
    {
        string[] missing =
        [
            .. findings.Where(f => verdicts.Find(f) is null)
                .GroupByShape()
                .Select(group => $"{group.Key.Rule} | {group.Key.Engine} | {group.Key.Edition ?? "-"} | {group.Key.Shape} | {group.Count()} | {Address(group.First())}"),
        ];
        if (missing.Length > 0)
        {
            throw new FormatException(
                $"{missing.Length} shape(s) without a verdict\nrule | database | edition | shape | findings | example\n{string.Join('\n', missing)}");
        }
    }

    private static void Introduction(StringBuilder page, int projects)
    {
        page.Append("# Corpus report\n\n");
        page.Append($"How often the rules are wrong on the migrations of {projects} public projects. The projects were chosen on purpose, not at ");
        page.Append("random, so the numbers describe them and not all EF Core projects. Both readings behind every verdict were made by a ");
        page.Append("language model; no person has checked them.\n\n");
        page.Append("Generated from the results of `corpus.yml` and from `corpus/verdicts/`; do not edit it. ");
        page.Append("[corpus/README.md](../../corpus/README.md) says what a verdict means and how to run the corpus.\n\n");
        page.Append("Some shapes were split after the first readings, because both readers said that one shape covered true and false findings. ");
        page.Append("The new shapes were read again by others. The split alone, with the same rules and findings, changed the share of findings that are not true: ");
        page.Append("MC0004 on PostgreSQL 0% to 100%; MC0005 on SQL Server 41.7% to 38.9%; ");
        page.Append("MC0007 on PostgreSQL 43.1% to 9.5% and on SQL Server 46.6% to 6.8% (MySQL stayed at 36.2%); ");
        page.Append("MC0008 on MySQL 14.2% to 3.5%, on PostgreSQL 27.2% to 18.4% and on SQL Server 22.7% to 18.1%; ");
        page.Append("MC0009 on MySQL 43.8% to 31.3%, on PostgreSQL 53.7% to 51.2% and on SQL Server 42.9% to 38.1%. ");
        page.Append("After that the rules themselves were corrected and no shape was split again, so the numbers below show both.\n");
    }

    private static void Rules(StringBuilder page, IReadOnlyList<CountedFinding> findings, Verdicts verdicts)
    {
        page.Append("\n## Rules\n\nAn uncertain finding counts as not true. \"Independent\" counts findings of one shape in one migration once. ");
        page.Append("\"Median\" is the median of the shares of the projects. ");
        page.Append($"A sample is small below {SmallestSample} independent findings or {SmallestNumberOfProjects} projects. ");
        page.Append($"{CountedFinding.WhichRun} ");
        page.Append("The editions of a database repeat each other's findings.\n\n");
        page.Append("| Rule | Database | Edition | Severity | Projects | Findings | True | False | Uncertain | Not true | Independent | Not true | Median | Sample |\n");
        page.Append("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var group in findings.GroupByRule())
        {
            CountedFinding[] independent = [.. group.DistinctBy(f => f.Independent)];
            int projects = group.Select(f => f.Project).Distinct().Count();
            bool small = independent.Length < SmallestSample || projects < SmallestNumberOfProjects;
            Row(page,
            [
                group.Key.Rule, group.Key.Engine, group.Key.Edition ?? "-", group.Key.Severity.ToString(), Number(projects),
                .. Counts(group, verdicts),
                Number(independent.Length), Share(independent.Count(f => IsNotTrue(f, verdicts)), independent.Length),
                Percent(Median(group.GroupBy(f => f.Project).Select(p => (double)p.Count(f => IsNotTrue(f, verdicts)) / p.Count()))),
                small ? "small" : "enough",
            ]);
        }
    }

    private static void AllDatabases(StringBuilder page, IReadOnlyList<CountedFinding> findings)
    {
        page.Append("\n## Independent findings on all databases\n\nA project that supports several databases has the same change for each of them. Here it counts once.\n\n");
        page.Append("| Rule | Projects | Independent |\n|---|---|---|\n");
        foreach (var group in findings.GroupBy(f => f.Finding.Rule).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            Row(page, group.Key, Number(group.Select(f => f.Project).Distinct().Count()),
                Number(CountedFinding.IndependentOnAllDatabases(group)));
        }
    }

    private static void Projects(
        StringBuilder page, IReadOnlyList<(CorpusProject Project, ContextResult Result)> contexts,
        IReadOnlyList<CountedFinding> findings, Verdicts verdicts)
    {
        page.Append("\n## Projects\n\n| Project | License | Database | Edition | Migrations | Unreadable | Findings | True | False | Uncertain | Not true |\n|---|---|---|---|---|---|---|---|---|---|---|\n");
        ILookup<(CorpusProject, string, string?), CountedFinding> byProject = findings.ToLookup(f => (f.Project, f.Engine, f.Edition));
        foreach (var group in contexts.GroupBy(c => (c.Project, c.Result.Engine)))
        {
            foreach (string? edition in group.SelectMany(c => c.Result.Runs).Select(run => run.Edition).Distinct())
            {
                CorpusProject project = group.Key.Project;
                Row(page,
                [
                    $"[{Code(project.Name)}](https://github.com/{project.Name}/tree/{project.Commit})", project.License, group.Key.Engine, edition ?? "-",
                    Number(group.Sum(c => c.Result.Migrations.Count)), Number(group.Sum(c => c.Result.Unreadable.Count)),
                    .. Counts(byProject[(project, group.Key.Engine, edition)], verdicts),
                ]);
            }
        }
    }

    private static void RawSql(StringBuilder page, IReadOnlyList<(CorpusProject Project, ContextResult Result)> contexts)
    {
        page.Append("\n## Raw SQL\n\nThe rules look for a few statements in raw SQL and do not understand it. \"Not analyzed\" is what MC0010 reports; the rest consists of statements that the tool itself recommends. An online statement for SQL Server is recognized only for an edition that has it; the numbers are for Enterprise.\n\n");
        page.Append("| Project | DbContext | Database | Migrations | With raw SQL | Operations | Raw SQL | Recognized | Not analyzed |\n|---|---|---|---|---|---|---|---|---|\n");
        foreach ((CorpusProject project, ContextResult context) in contexts)
            Add([Code(project.Name), Code(context.Context), context.Engine], context.Migrations);
        Add(["All", "", ""], [.. contexts.SelectMany(c => c.Result.Migrations)]);

        void Add(string[] names, IReadOnlyList<MigrationResult> migrations)
        {
            int operations = migrations.Sum(migration => migration.Operations.Count);
            int sql = migrations.Sum(migration => migration.Operations.Count(IsSql));
            int unanalyzed = migrations.Sum(migration => migration.UnanalyzedSql);
            Row(page,
            [
                .. names, Number(migrations.Count), Share(migrations.Count(migration => migration.Operations.Any(IsSql)), migrations.Count),
                Number(operations), Share(sql, operations), Share(sql - unanalyzed, operations), Share(unanalyzed, operations),
            ]);
        }
    }

    private static void ForeignKeysOfNewTables(StringBuilder page, IReadOnlyList<(CorpusProject Project, ContextResult Result)> contexts)
    {
        page.Append("\n## Foreign keys of new tables\n\nA foreign key from a table of the same migration locks the existing table it points to, but only for a moment, and no database has a lighter way. MC0006 does not report it; this is how often that happens.\n\n");
        page.Append("| Database | Projects | Migrations | With such a key | Keys |\n|---|---|---|---|---|\n");
        foreach (var engine in contexts.GroupBy(c => c.Result.Engine).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var migrations = engine.SelectMany(c => c.Result.Migrations.Select(migration => (c.Project, Migration: migration))).ToArray();
            var withKey = migrations.Where(m => m.Migration.ForeignKeysOfNewTables > 0).ToArray();
            Row(page, engine.Key, Number(withKey.Select(m => m.Project).Distinct().Count()), Number(migrations.Length),
                Share(withKey.Length, migrations.Length), Number(withKey.Sum(m => m.Migration.ForeignKeysOfNewTables)));
        }
    }

    private static void Shapes(StringBuilder page, IReadOnlyList<CountedFinding> findings, Verdicts verdicts)
    {
        page.Append("\n## Verdicts\n\n| Rule | Database | Edition | Shape | Findings | Verdict | Reason | Example |\n|---|---|---|---|---|---|---|---|\n");
        foreach (var shape in findings.GroupByShape())
        {
            Verdict verdict = verdicts.Find(shape.First())!;
            Row(page, shape.Key.Rule, shape.Key.Engine, shape.Key.Edition ?? "-", Code(shape.Key.Shape), Number(shape.Count()),
                verdict.Result.ToString(), Text(verdict.Reason), $"[source]({Address(shape.First())})");
        }
    }

    /// <summary>Findings, true, false, uncertain, and the share that is not true.</summary>
    private static string[] Counts(IEnumerable<CountedFinding> findings, Verdicts verdicts)
    {
        Reading[] results = [.. findings.Select(verdicts.ResultOf)];
        int isTrue = results.Count(result => result == Reading.True);
        return
        [
            Number(results.Length), Number(isTrue), Number(results.Count(result => result == Reading.False)),
            Number(results.Count(result => result == Reading.Uncertain)), Share(results.Length - isTrue, results.Length),
        ];
    }

    private static bool IsNotTrue(CountedFinding finding, Verdicts verdicts) => verdicts.ResultOf(finding) != Reading.True;

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }

    /// <summary>The project chose the path, and it can have spaces.</summary>
    private static string Address(CountedFinding finding)
    {
        string repository = $"https://github.com/{finding.Project.Name}";
        return finding.Finding.File is not { } file
            ? $"{repository}/tree/{finding.Project.Commit}"
            : $"{repository}/blob/{finding.Project.Commit}/{string.Join('/', file.Split('/').Select(Uri.EscapeDataString))}#L{finding.Finding.Line}";
    }
}
