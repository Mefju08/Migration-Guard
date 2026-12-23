using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;
using MigrationGuard.Core.Release;
using MigrationGuard.Tool.Tests;

namespace MigrationGuard.Corpus.Tests;

/// <summary>Migrations that <c>dotnet ef</c> generated, in a repository with one commit for each of them.</summary>
public sealed class ReleaseAnalysisTests : IDisposable
{
    private const string Shop = "Shop";
    private const string Expand = "Expand";

    private static readonly string[] ShopMigrations =
        ["InitialCreate", "StopUsingBio", "DropBio", "DropNotes", "RenameTotal", "DropLegacyAudits"];

    private readonly TempGitRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    [Fact]
    public void EveryDrop_IsComparedWithTheCommitBefore()
    {
        _repository.Write("readme.md", "nothing yet");
        _repository.Commit();
        CommitEach(Shop, ShopMigrations);

        ReleaseResult release = Analyze(Shop);

        Assert.Equal(ShopMigrations.Select(name => new[] { Id(Shop, name) }), release.Deployments.Select(d => d.Migrations));
        Assert.Equal([Obstacle.NoMigrations, null, null, null, null, null], release.Deployments.Select(d => d.Obstacle));
        Assert.Equal(
            [
                ("MC0001", "DropBio", ReleaseVerdict.NotUsed),
                ("MC0001", "DropNotes", ReleaseVerdict.StillMapped),
                ("MC0002", "RenameTotal", ReleaseVerdict.StillMapped),
                ("MC0001", "DropLegacyAudits", ReleaseVerdict.StillMapped),
            ],
            Uses(release, deployment => deployment.Drops));
        Assert.Equal(6, release.ModelsRead);
        Assert.Empty(release.ModelErrors);
    }

    /// <summary>A rename cannot wait: the model already has the new name.</summary>
    [Fact]
    public void EveryDrop_IsAlsoJudgedAsIfItCameOneReleaseLater()
    {
        CommitEach(Shop, ShopMigrations);

        ReleaseResult release = Analyze(Shop);

        Assert.Equal(
            [
                ("MC0001", "DropBio", ReleaseVerdict.NotUsed),
                ("MC0001", "DropNotes", ReleaseVerdict.NotUsed),
                ("MC0001", "DropLegacyAudits", ReleaseVerdict.NotUsed),
            ],
            Uses(release, deployment => deployment.Deferred));
        Assert.Equal(Obstacle.FirstCommit, release.Deployments[0].Obstacle);
        Assert.All(release.Deployments, deployment => Assert.Null(deployment.ObstacleAfter));
    }

    [Fact]
    public void APlaceThatStillMentionsTheColumn_IsInTheResult()
    {
        _repository.Write("src/Report.cs", "class Report\n{\n    string Notes;\n    string notes;\n}");
        CommitEach(Shop, ShopMigrations);

        ReleaseResult release = Analyze(Shop);

        UseResult notes = Assert.Single(release.Deployments[3].Deferred);
        Assert.Equal((ReleaseVerdict.Unconfirmed, 2, false), (notes.Verdict, notes.Mentions, notes.Unread));
        Assert.Equal([new Place("src/Report.cs", 3), new Place("src/Report.cs", 4)], notes.Places);
    }

    /// <summary>The branch is what was deployed, not each of its commits.</summary>
    [Fact]
    public void AMerge_IsOneDeployment_AndTheCommitBeforeIsTheOneOfTheMainLine()
    {
        CommitEach(Shop, ShopMigrations[..1]);
        _repository.Git("switch", "--quiet", "--create", "feature");
        CommitEach(Shop, ShopMigrations[1..3]);
        // The checkout has all migrations, committed or not.
        _repository.Git("switch", "--quiet", "--discard-changes", "main");
        _repository.Git("clean", "--quiet", "--force", "-d");
        _repository.Git("merge", "--quiet", "--no-ff", "--message", "merge", "feature");
        string merge = _repository.HeadSha();
        ReleaseFixture.WriteMigrations(_repository, ReleaseFixture.Ef8, Shop);

        ReleaseResult release = Analyze(Shop);

        Assert.Equal(2, release.Deployments.Count);
        Assert.Equal((merge, 2), (release.Deployments[1].Commit, release.Deployments[1].Migrations.Count));
        Assert.Equal(ReleaseVerdict.StillMapped, Assert.Single(release.Deployments[1].Drops).Verdict);
    }

    [Fact]
    public void ASnapshotThatDiffers_IsAnObstacle_AndNothingIsCompared()
    {
        ReleaseFixture.Release(_repository, ReleaseFixture.Ef8, Shop, last: "DropBio", snapshotOf: "StopUsingBio",
            arrange: () => _repository.Write("src/A.cs", ""));
        ReleaseFixture.Release(_repository, ReleaseFixture.Ef8, Shop, last: "InitialCreate");
        CommitEach(Shop, ["DropNotes"], snapshotOf: "InitialCreate");
        CommitEach(Shop, ["RenameTotal"]);

        ReleaseResult release = Analyze(Shop);

        DeploymentResult rename = release.Deployments[^1];
        Assert.Equal([Id(Shop, "RenameTotal")], rename.Migrations);
        Assert.Equal((Obstacle.SnapshotDiffers, null), (rename.Obstacle, rename.ObstacleAfter));
        Assert.Equal(ReleaseVerdict.NotCompared, Assert.Single(rename.Drops).Verdict);
        Assert.Equal(Obstacle.SnapshotDiffers, release.Deployments[^2].ObstacleAfter);
        Assert.Empty(release.Deployments[^2].Deferred);
    }

    [Fact]
    public void AColumnLeftBehind_IsFoundOnTheDayOfItsMigration()
    {
        CommitEach(Expand, ["InitialCreate", "AddPhone", "StopUsingBio", "StopUsingMotto", "StopUsingPhone"]);

        ReleaseResult release = Analyze(Expand);

        Assert.Equal(
            [("StopUsingBio", null, Severity.Error), ("StopUsingMotto", 0, Severity.Error)],
            release.Deployments.SelectMany(d => d.LeftBehind).Select(f => (Name(f.Migration), f.Operation, f.Severity)));
        Assert.All(release.Deployments, deployment => Assert.Equal(0, deployment.NotJudged));
        Assert.All(
            release.Deployments.SelectMany(d => d.LeftBehind),
            finding => Assert.Matches("^(unknown|AlterColumnOperation); column=other-[0-9a-f]{12}; message=[0-9a-f]{8}", finding.Shape));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ARelease_MayWriteNull_WhenItsModelLetsIt(bool isRequired, bool expected)
    {
        var alter = new AlterColumnOperation { Table = "Orders", Name = "note" };

        Assert.Equal(expected, ReleaseAnalysis.MayWriteNull(alter, [new ModelTable("dbo", "orders", [], [new ModelColumn("Note", [], isRequired)])]));
        Assert.False(ReleaseAnalysis.MayWriteNull(alter, [new ModelTable(null, "orders", [], [new ModelColumn("other", [], isRequired)])]));
    }

    [Fact]
    public void AnExplanation_GivesPlacesAndNumbers_WithoutNames()
    {
        UseResult many = Describe("The model of release a (b) does not map it, but the release still mentions it: a/b c.cs:12, "
            + "x`y.cs:3, the raw SQL of 2026_A and 9 more places; not everything could be searched for it: big.bin.");
        UseResult unread = Describe("The model of release a (b) does not map it, but not everything could be searched for it: big.bin.");
        UseResult one = Describe("The model of release a (b) does not map it, but the release still mentions it: a.cs:1.");

        Assert.Equal((12, true), (many.Mentions, many.Unread));
        Assert.Equal([new Place("a/b c.cs", 12)], many.Places);
        Assert.Equal((0, true), (unread.Mentions, unread.Unread));
        Assert.Equal((1, false), (one.Mentions, one.Unread));
        Assert.Equal([new Place("a.cs", 1)], one.Places);

        static UseResult Describe(string explanation) =>
            ReleaseAnalysis.Describe("MC0001", "M", 0, new ReleaseUse(ReleaseVerdict.Unconfirmed, explanation));
    }

    private static string Id(string context, string name) => ReleaseFixture.Id(ReleaseFixture.Ef8, context, name);

    private static string Name(string id) => id[(id.IndexOf('_') + 1)..];

    private static IEnumerable<(string, string, ReleaseVerdict)> Uses(
        ReleaseResult release, Func<DeploymentResult, IEnumerable<UseResult>> select) =>
        release.Deployments.SelectMany(select).Select(use => (use.Rule, Name(use.Migration), use.Verdict));

    /// <summary>One commit for each migration, with the snapshot of that day, and then the migrations of today, so that the
    /// checkout is the one the assembly was built from.</summary>
    private void CommitEach(string context, IEnumerable<string> migrations, string? snapshotOf = null)
    {
        foreach (string name in migrations)
            ReleaseFixture.Release(_repository, ReleaseFixture.Ef8, context, last: name, snapshotOf);
    }

    private ReleaseResult Analyze(string context)
    {
        ContextResult result = Assert.Single(AnalysisTests.Analyze(
            _repository.Root, ReleaseFixture.AssemblyPath(ReleaseFixture.Ef8), ($"{context}Context", "postgresql")).Contexts);

        Assert.Empty(result.Errors);
        return result.Release;
    }
}
