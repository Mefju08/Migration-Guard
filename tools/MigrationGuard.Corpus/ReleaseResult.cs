using MigrationGuard.Core;

namespace MigrationGuard.Corpus;

/// <summary>What the models and the history of a project say, besides the findings of a normal run (ADR-007).</summary>
/// <param name="ModelsRead">How many migrations have a model that could be read.</param>
/// <param name="ModelErrors">Why the others have none: the kinds of the exceptions.</param>
/// <param name="Deployments">See <see cref="Deployment"/>.</param>
internal sealed record ReleaseResult(
    int ModelsRead, IReadOnlyList<string> ModelErrors, IReadOnlyList<DeploymentResult> Deployments)
{
    public static readonly ReleaseResult None = new(0, [], []);
}

/// <param name="Commit">The commit of the project that brought the migrations.</param>
/// <param name="Obstacle">Why the migrations could not be compared with the commit before.</param>
/// <param name="Drops">Every finding of MC0001 and MC0002, compared with the commit before.</param>
/// <param name="ObstacleAfter">The same for the commit itself, which <paramref name="Deferred"/> and
/// <paramref name="LeftBehind"/> need.</param>
/// <param name="Deferred">Every finding of MC0001, compared with a release that is the commit itself without the drops: what
/// the tool says to an author who follows the advice and drops one release later.</param>
/// <param name="LeftBehind">MC0019 at that commit. The snapshot of the project today hides a column that was dropped since.</param>
/// <param name="NotJudged">Columns that MC0019 could not judge there.</param>
/// <param name="NullableInRelease">Columns that MC0004 reports and into which the commit before may still write
/// <c>NULL</c>.</param>
internal sealed record DeploymentResult(
    string Commit,
    IReadOnlyList<string> Migrations,
    Obstacle? Obstacle,
    IReadOnlyList<UseResult> Drops,
    Obstacle? ObstacleAfter,
    IReadOnlyList<UseResult> Deferred,
    IReadOnlyList<Finding> LeftBehind,
    int NotJudged,
    int NullableInRelease);

/// <param name="Operation">The index in <see cref="MigrationResult.Operations"/>.</param>
/// <param name="Mentions">How many places of the release may still use the object.</param>
/// <param name="Places">The first of them, as path and line in the commit of the release.</param>
/// <param name="Unread">Something of the release could not be searched.</param>
internal sealed record UseResult(
    string Rule, string Migration, int Operation, ReleaseVerdict Verdict, int Mentions, IReadOnlyList<Place> Places, bool Unread);

internal sealed record Place(string File, int Line);

/// <summary>Why a commit cannot stand for a release.</summary>
internal enum Obstacle
{
    /// <summary>There is no commit before the migrations.</summary>
    FirstCommit,

    /// <summary>The commit has no migration of the DbContext.</summary>
    NoMigrations,

    /// <summary>It has no snapshot of the DbContext, or more than one.</summary>
    Snapshots,

    /// <summary>The snapshot is not the model of the last migration, as after a merge of two branches.</summary>
    SnapshotDiffers,

    /// <summary>The model of the last migration is in no file of the checkout, or in more than one.</summary>
    ModelFiles,

    /// <summary>The model of the last migration, or a migration, could not be read.</summary>
    Unreadable,

    /// <summary>Anything else.</summary>
    Other,
}
