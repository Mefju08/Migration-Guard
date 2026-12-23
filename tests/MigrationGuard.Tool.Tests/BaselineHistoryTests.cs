using System.Text.Json;
using MigrationGuard.Core;

namespace MigrationGuard.Tool.Tests;

/// <summary>A baselined migration is not judged, but it says what a later one starts from (ADR-002 § Skipped migrations as
/// history).</summary>
public sealed class BaselineHistoryTests : BaselineRefTestBase
{
    private const string History = "MigrationGuard.FixturesHistory";
    private const string FirstRequired = "20260102000000_MergedRequireEmail";

    [Theory]
    [InlineData("postgresql", 16)]
    [InlineData("sqlserver", 2022)]
    [InlineData("mysql", 8)]
    public void BaselineFile_ColumnIsAlreadyRequired_TheRepeatedChangeIsNotReported(string provider, int version)
    {
        string[] history = MigrationIds("MergedBranchContext");

        Finding[] full = Analyze(History, "MergedBranchContext", provider, version, []);
        Finding[] last = Analyze(History, "MergedBranchContext", provider, version, history[..^1]);

        Assert.Equal([FirstRequired], full.Where(f => f.RuleId == "MC0004").Select(f => f.MigrationId));
        Assert.DoesNotContain(last, f => f.RuleId == "MC0004");
    }

    [Fact]
    public void BaselineRef_ColumnIsAlreadyRequired_TheRepeatedChangeIsNotReported()
    {
        CommitIds(MigrationIds("MergedBranchContext")[..^1]);

        (int exit, string output, string error) = Run("HEAD", assemblyPath: Net8AssemblyPath(History), contextName: "MergedBranchContext");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("1 analyzed, 3 baselined", output);
        Assert.Contains("3 migration(s) present on HEAD", output);
    }

    [Fact]
    public void ReleaseRef_ColumnIsAlreadyRequired_TheRepeatedChangeIsNotReported()
    {
        CommitIds(MigrationIds("MergedBranchContext")[..^1]);

        (int exit, string output, string error) = Run(
            null, assemblyPath: Net8AssemblyPath(History), contextName: "MergedBranchContext", releaseRef: "HEAD");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("1 analyzed, 3 baselined", output);
    }

    [Fact]
    public void BaselineRef_SkippedMigrationCannotBeRead_TheHistoryIsUnknownAndTheRunSucceeds()
    {
        CommitIds(MigrationIds("UnreadableHistoryContext")[..^1]);

        (int exit, string output, string error) = Run("HEAD", assemblyPath: Net8AssemblyPath(History), contextName: "UnreadableHistoryContext");

        Assert.Equal((1, ""), (exit, error));
        Assert.Contains("MC0004", output);
        Assert.Contains("found 1 issue in 1 of 1 migration", output);
        Assert.Contains("0 not analyzed", output);
        Assert.Contains("3 baselined", output);
    }

    /// <summary>
    /// No exception is needed here: a run without <c>--baseline-ref</c> takes every migration as its own deployment, and
    /// nothing else depends on which of the earlier ones are judged.
    /// </summary>
    [Theory]
    [InlineData("MigrationGuard.Fixtures", "FixturesContext", "postgresql", 16)]
    [InlineData("MigrationGuard.Fixtures", "SqlServerFixturesContext", "sqlserver", 2022)]
    [InlineData("MigrationGuard.Fixtures", "MySqlFixturesContext", "mysql", 8)]
    [InlineData("MigrationGuard.Fixtures", "UntypedFixturesContext", "sqlserver", 2022)]
    [InlineData(History, "MergedBranchContext", "postgresql", 16)]
    [InlineData(History, "MergedBranchContext", "postgresql", 17)]
    [InlineData(History, "MergedBranchContext", "sqlserver", 2022)]
    [InlineData(History, "MergedBranchContext", "mysql", 8)]
    [InlineData("MigrationGuard.FixturesPomelo", "GadgetContext", "mysql", 8)]
    [InlineData("MigrationGuard.FixturesOracle", "GadgetContext", "mysql", 8)]
    [InlineData("MigrationGuard.SplitFixtures.Migrations", "SplitContext", "postgresql", 16)]
    [InlineData("MigrationGuard.LockLab.Ef9", "BoundariesContext", "postgresql", 16)]
    [InlineData("MigrationGuard.LockLab.Ef9", "SqlServerBoundariesContext", "sqlserver", 2022)]
    [InlineData("MigrationGuard.ReleaseFixtures/Ef8", "ShopContext", "postgresql", 16)]
    [InlineData("MigrationGuard.ReleaseFixtures/Ef9", "ShopContext", "postgresql", 16)]
    [InlineData("MigrationGuard.ReleaseFixtures/Ef9", "ParallelContext", "postgresql", 16)]
    public void BaselineFile_WithTheEarlierMigrations_FindsTheSameInTheOthers(
        string project, string context, string provider, int version)
    {
        string[] ids = MigrationIds(context, project);
        Finding[] full = Analyze(project, context, provider, version, []);

        Assert.True(ids.Length > 1, "one migration has no history");
        for (int skipped = 1; skipped < ids.Length; skipped++)
        {
            string[] judged = ids[skipped..];
            Assert.Equal(
                full.Where(f => judged.Contains(f.MigrationId)),
                Analyze(project, context, provider, version, ids[..skipped]));
        }
    }

    /// <summary>
    /// A release has its migrations in the database like a baseline does. The commit has no model, so MC0001 and MC0002 are
    /// not compared and report what they report without a release.
    /// </summary>
    [Theory]
    [InlineData("MigrationGuard.Fixtures", "FixturesContext", "postgresql", 16)]
    [InlineData("MigrationGuard.Fixtures", "SqlServerFixturesContext", "sqlserver", 2022)]
    [InlineData("MigrationGuard.Fixtures", "MySqlFixturesContext", "mysql", 8)]
    [InlineData("MigrationGuard.Fixtures", "UntypedFixturesContext", "sqlserver", 2022)]
    [InlineData(History, "MergedBranchContext", "postgresql", 16)]
    [InlineData(History, "MergedBranchContext", "sqlserver", 2022)]
    [InlineData(History, "MergedBranchContext", "mysql", 8)]
    [InlineData("MigrationGuard.ReleaseFixtures/Ef8", "ShopContext", "postgresql", 16)]
    [InlineData("MigrationGuard.ReleaseFixtures/Ef8", "ExpandContext", "postgresql", 16)]
    public void ReleaseRef_WithTheEarlierMigrations_FindsTheSameInTheOthers(
        string project, string context, string provider, int version)
    {
        string[] ids = MigrationIds(context, project);
        Finding[] full = Analyze(project, context, provider, version, []);

        for (int skipped = 1; skipped < ids.Length; skipped++)
        {
            string[] judged = ids[skipped..];
            CommitIds(ids[..skipped]);
            Assert.Equal(
                full.Where(f => judged.Contains(f.MigrationId)),
                Analyze(project, context, provider, version, [], releaseRef: "HEAD"));
        }
    }

    /// <summary>
    /// With a ref the migrations it does not have are one deployment, and on EF Core 9 one transaction. An online index can
    /// then wait behind a lock that an earlier migration holds. ColumnHistoryTests in the Core tests covers the other two
    /// rules that look at the transaction, MC0007 and MC0010.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GitRef_OnEfCore9_DiffersOnlyInTheRuleAboutOnlineIndexes(bool isRelease)
    {
        Assert.Equal(
            ["MC0003"],
            new[]
            {
                RulesThatDiffer("BoundariesContext", "postgresql", 16),
                RulesThatDiffer("NextMigrationContext", "postgresql", 16),
                RulesThatDiffer("SqlServerBoundariesContext", "sqlserver", 2022),
                RulesThatDiffer("SqlServerNextMigrationContext", "sqlserver", 2022),
            }.SelectMany(rules => rules).Distinct());

        IEnumerable<string> RulesThatDiffer(string context, string provider, int version)
        {
            const string project = "MigrationGuard.LockLab.Ef9";
            string[] ids = MigrationIds(context, project);
            Finding[] full = Analyze(project, context, provider, version, []);
            var rules = new List<string>();
            for (int skipped = 1; skipped < ids.Length; skipped++)
            {
                CommitIds(ids[..skipped]);
                Finding[] expected = [.. full.Where(f => ids[skipped..].Contains(f.MigrationId))];
                Finding[] actual = isRelease
                    ? Analyze(project, context, provider, version, [], releaseRef: "HEAD")
                    : Analyze(project, context, provider, version, [], gitRef: "HEAD");
                rules.AddRange(expected.Except(actual).Concat(actual.Except(expected)).Select(f => f.RuleId));
            }

            return rules;
        }
    }

    private sealed record Finding(string MigrationId, string RuleId, string Level, string Text, string Location);

    private Finding[] Analyze(
        string project, string context, string provider, int version, string[] baseline, string? gitRef = null, string? releaseRef = null)
    {
        string baselineFile = Repository.Write("baseline.json", JsonSerializer.Serialize(baseline));
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(new
        {
            provider,
            providerVersion = version,
            largeTables = new[] { "Orders", "Customers", "Widgets", "Readings", "Members", "Gadgets" },
            baseline = baselineFile,
        }));

        (int exit, string output, string error) = Run(
            gitRef, format: "sarif", assemblyPath: Net8AssemblyPath(project), contextName: context, releaseRef: releaseRef);

        Assert.True(exit is 0 or 1, error);
        using JsonDocument sarif = JsonDocument.Parse(output);
        return
        [
            .. sarif.RootElement.GetProperty("runs")[0].GetProperty("results").EnumerateArray().Select(result => new Finding(
                result.GetProperty("locations")[0].GetProperty("logicalLocations")[0].GetProperty("name").GetString()!,
                result.GetProperty("ruleId").GetString()!,
                result.GetProperty("level").GetString()!,
                result.GetProperty("message").GetProperty("text").GetString()!,
                result.GetProperty("locations")[0].GetRawText())),
        ];
    }

    private string[] MigrationIds(string context, string project = History)
    {
        string path = Path.Combine(Repository.Root, "ids.json");
        (int exit, _, string error) = Run(
            null, writeBaselinePath: path, assemblyPath: Net8AssemblyPath(project), contextName: context);

        Assert.True(exit == 0, error);
        return [.. BaselineLoader.Load(path).Order(StringComparer.Ordinal)];
    }

    private void CommitIds(string[] ids)
    {
        Repository.Write("src/Migrations.cs", string.Concat(ids.Select(id => $"[Migration(\"{id}\")]\n")));
        Repository.Commit();
    }
}
