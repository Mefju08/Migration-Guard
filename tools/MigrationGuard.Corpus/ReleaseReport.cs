using System.Text;
using MigrationGuard.Core;
using static MigrationGuard.Corpus.Markdown;

namespace MigrationGuard.Corpus;

/// <summary>The part of the summary and of the report about the version before a migration (ADR-007). It says what the
/// tool answers and not whether that is right.</summary>
internal static class ReleaseReport
{
    public static void Append(StringBuilder page, IReadOnlyList<(CorpusProject Project, ContextResult Result)> contexts)
    {
        (string Project, string Engine, DeploymentResult Deployment)[] deployments =
        [
            .. contexts.SelectMany(c => c.Result.Release.Deployments.Select(deployment => (c.Project.Name, c.Result.Engine, deployment))),
        ];

        page.Append("\n## The version before\n\n");
        page.Append("What `--release-ref` says when a commit of the main line stands for the release. \"The commit before\" is the one before the ");
        page.Append("commit that brought the migration, so the drop and the end of its use are deployed together. \"One release later\" follows the ");
        page.Append("advice of MC0001: the release is the commit itself, but its migrations do not have the drop yet. A rename cannot wait like that.\n\n");
        page.Append("| Release | Rule | Database | Projects | Findings | Error, still mapped | Error, never mapped | Warning | No finding | Not compared |\n");
        page.Append("|---|---|---|---|---|---|---|---|---|---|\n");
        Uses("the commit before", deployment => deployment.Drops);
        Uses("one release later", deployment => deployment.Deferred);

        page.Append("\nWhy a commit with a drop or a rename could not be compared:\n\n");
        page.Append("| Release | Reason | Commits | Findings |\n|---|---|---|---|\n");
        var withDrops = deployments.Select(d => d.Deployment).Where(deployment => deployment.Drops.Count > 0).ToArray();
        Obstacles("the commit before", withDrops, deployment => deployment.Obstacle, _ => true);
        Obstacles("one release later", withDrops, deployment => deployment.ObstacleAfter, use => use.Rule == RuleIds.MC0001);

        page.Append("\n## Columns left behind\n\nMC0019 on the day of each migration, with the snapshot of that commit. ");
        page.Append("\"Could not judge\" counts columns that get a note and no finding, because raw SQL mentions them or their history is not known.\n\n");
        page.Append("| Database | Projects | Commits | Judged | Error | Warning | Could not judge |\n|---|---|---|---|---|---|---|\n");
        foreach (var engine in deployments.GroupBy(d => d.Engine).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            Finding[] findings = [.. engine.SelectMany(d => d.Deployment.LeftBehind)];
            Row(page, engine.Key, Number(engine.Select(d => d.Project).Distinct().Count()), Number(engine.Count()),
                Number(engine.Count(d => d.Deployment.ObstacleAfter is null)),
                Number(findings.Count(finding => finding.Severity == Severity.Error)),
                Number(findings.Count(finding => finding.Severity == Severity.Warning)),
                Number(engine.Sum(d => d.Deployment.NotJudged)));
        }

        page.Append("\n## Columns that become required\n\nHow often the version before a migration may still write `NULL` into a column that the migration makes required (MC0004).\n\n");
        page.Append("| Database | Findings of MC0004 | The version before may write `NULL` |\n|---|---|---|\n");
        foreach (var engine in contexts.GroupBy(c => c.Result.Engine).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            Row(page, engine.Key,
                Number(engine.Sum(c => c.Result.Runs[0].Findings.Count(finding => finding.Rule == RuleIds.MC0004))),
                Number(engine.Sum(c => c.Result.Release.Deployments.Sum(deployment => deployment.NullableInRelease))));
        }

        page.Append("\n## Models\n\n\"Without a commit\" counts migrations that no commit of the main line has a file for.\n\n");
        page.Append("| Project | DbContext | Database | Models read | Not read | Why | Commits | Without a commit |\n|---|---|---|---|---|---|---|---|\n");
        foreach ((CorpusProject project, ContextResult context) in contexts)
        {
            ReleaseResult release = context.Release;
            int migrations = context.Migrations.Count + context.Unreadable.Count;
            Row(page, Code(project.Name), Code(context.Context), context.Engine, Number(release.ModelsRead),
                Number(migrations - release.ModelsRead), Codes(release.ModelErrors), Number(release.Deployments.Count),
                Number(migrations - release.Deployments.Sum(deployment => deployment.Migrations.Count)));
        }

        void Uses(string release, Func<DeploymentResult, IEnumerable<UseResult>> select)
        {
            var uses = deployments.SelectMany(d => select(d.Deployment).Select(use => (d.Project, d.Engine, Use: use)));
            foreach (var group in uses.GroupBy(use => (use.Use.Rule, use.Engine)).OrderBy(group => group.Key))
            {
                Row(page,
                [
                    release, group.Key.Rule, group.Key.Engine, Number(group.Select(use => use.Project).Distinct().Count()), Number(group.Count()),
                    .. new[]
                    {
                        ReleaseVerdict.StillMapped, ReleaseVerdict.NeverMapped, ReleaseVerdict.Unconfirmed, ReleaseVerdict.NotUsed,
                        ReleaseVerdict.NotCompared,
                    }.Select(verdict => Number(group.Count(use => use.Use.Verdict == verdict))),
                ]);
            }
        }

        void Obstacles(
            string release, IEnumerable<DeploymentResult> withDrops, Func<DeploymentResult, Obstacle?> select, Func<UseResult, bool> isJudged)
        {
            var compared = withDrops
                .Select(deployment => (Obstacle: select(deployment), Findings: deployment.Drops.Count(isJudged)))
                .Where(d => d is { Obstacle: not null, Findings: > 0 });
            foreach (var group in compared.GroupBy(d => d.Obstacle!.Value).OrderBy(group => group.Key))
                Row(page, release, Describe(group.Key), Number(group.Count()), Number(group.Sum(d => d.Findings)));
        }
    }

    private static string Describe(Obstacle obstacle) => obstacle switch
    {
        Obstacle.FirstCommit => "there is no commit before",
        Obstacle.NoMigrations => "it has no migration of the DbContext",
        Obstacle.Snapshots => "it has no snapshot of the DbContext, or more than one",
        Obstacle.SnapshotDiffers => "its snapshot is not the model of its last migration",
        Obstacle.ModelFiles => "the model of its last migration is not in one file of the checkout",
        Obstacle.Unreadable => "a model or a migration could not be read",
        Obstacle.Other => "another reason",
        _ => throw new ArgumentOutOfRangeException(nameof(obstacle)),
    };
}
