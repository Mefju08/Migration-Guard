using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// <c>--release-ref</c> compares MC0001 and MC0002 with the release that runs on the database (ADR-007). The migrations
/// and their models are the ones <c>dotnet ef</c> of each EF Core version generated.
/// </summary>
public sealed class ReleaseRefTests : IDisposable
{
    private const string Ef8 = ReleaseFixture.Ef8;
    private const string Shop = "Shop";
    private const string Parallel = "Parallel";

    private readonly TempGitRepository _repository = new();
    private readonly string _configPath = Path.Combine(Path.GetTempPath(), $"mg-{Guid.NewGuid():N}.json");

    public static TheoryData<string> Versions => ReleaseFixture.Versions;

    public void Dispose()
    {
        _repository.Dispose();
        File.Delete(_configPath);
    }

    // The verdicts ---------------------------------------------------------

    [Theory]
    [MemberData(nameof(Versions))]
    public void ReleaseStoppedUsingTheColumn_IsNotAFinding(string version)
    {
        ReleaseFixture.Release(_repository, version, Shop, last: "StopUsingBio");

        var actual = Run(version, Shop, only: "DropBio");

        Assert.Equal((0, ""), (actual.Exit, actual.Error));
        Assert.Contains("MigrationGuard: no issues found.", actual.Output);
        Assert.Contains($"Checked against release HEAD ({Sha}):", actual.Output);
        Assert.Contains($"MC0001 {ReleaseFixture.Id(version, Shop, "DropBio")}: Drops column \"Bio\" from \"Customers\".", actual.Output);
        Assert.Contains($"has not mapped it since {ReleaseFixture.Id(version, Shop, "StopUsingBio")}", actual.Output);
        Assert.Contains("SELECT *", actual.Output);
        Assert.Contains($"note: release HEAD ({Sha}) has 2 of the migrations", actual.Output);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void StopUsingAndDropDeployedTogether_IsAnError(string version)
    {
        ReleaseFixture.Release(_repository, version, Shop, last: "InitialCreate");

        var actual = Run(version, Shop, only: "DropBio");

        Assert.Equal(1, actual.Exit);
        Assert.Contains("MC0001 error: Drops column \"Bio\" from \"Customers\".", actual.Output);
        Assert.Contains($"Release HEAD ({Sha}) still maps it.", actual.Output);
        Assert.DoesNotContain("Checked against release", actual.Output);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void ReleaseMapsTheTable_IsAnError(string version)
    {
        ReleaseFixture.Release(_repository, version, Shop, last: "RenameTotal");

        var actual = Run(version, Shop, only: "DropLegacyAudits");

        Assert.Equal(1, actual.Exit);
        Assert.Contains("MC0001 error: Drops table \"LegacyAudits\".", actual.Output);
        Assert.Contains("still maps it.", actual.Output);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void ReleaseMapsTheRenamedColumn_IsAnError(string version)
    {
        ReleaseFixture.Release(_repository, version, Shop, last: "DropNotes");

        var actual = Run(version, Shop, only: "RenameTotal");

        Assert.Equal(1, actual.Exit);
        Assert.Contains("MC0002 error: Renames column \"Total\" to \"Amount\" on \"Orders\".", actual.Output);
        Assert.Contains("still maps it.", actual.Output);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void SourcesOfTheReleaseMentionTheColumn_IsAWarningThatNoSettingRaises(string version)
    {
        // The property came back without a migration, so only the source of the entity shows it.
        ReleaseFixture.Release(_repository, version, Shop, last: "StopUsingBio", arrange: () => _repository.Write(
            "src/Customer.cs", "class Customer\n{\n    public string Bio { get; set; }\n}"));

        var actual = Run(version, Shop, only: "DropBio", severity: "error");

        Assert.Equal((0, ""), (actual.Exit, actual.Error));
        Assert.Contains("MC0001 warning: Drops column \"Bio\" from \"Customers\".", actual.Output);
        Assert.Contains("still mentions it: src/Customer.cs:3.", actual.Output);
        Assert.DoesNotContain("Checked against release", actual.Output);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void MergedBranches_AreNotComparedAndTheNoteSaysWhy(string version)
    {
        // The model of AddRemarks does not have Phone, although the release does.
        ReleaseFixture.Release(_repository, version, Parallel, last: "AddRemarks", snapshotOf: "Realign");

        var actual = Run(version, Parallel, only: "DropPhone");

        Assert.Equal(1, actual.Exit);
        Assert.Contains(
            "MC0001 error: Drops column \"Phone\" from \"Contacts\". During a rolling deploy, old app instances still read/write this column.",
            actual.Output);
        Assert.Contains($"note: MC0001 and MC0002 were not compared with release HEAD ({Sha}): the model snapshot of ParallelContext", actual.Output);
        Assert.Contains("empty migration", actual.Output);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void NoModelEverHadTheTable_IsAnError(string version)
    {
        ReleaseFixture.Release(_repository, version, Parallel, last: "Realign");

        var actual = Run(version, Parallel, only: "DropImports");

        Assert.Equal(1, actual.Exit);
        Assert.Contains("MC0001 error: Drops table \"ImportedRows\".", actual.Output);
        Assert.Contains($"No model up to release HEAD ({Sha}) maps it", actual.Output);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void ColumnAddedAfterTheRelease_IsNotAFinding(string version)
    {
        ReleaseFixture.Release(_repository, version, Parallel, last: "InitialCreate");

        var actual = Run(version, Parallel, only: "DropPhone");

        Assert.Equal((0, ""), (actual.Exit, actual.Error));
        Assert.Contains($"does not know it: {ReleaseFixture.Id(version, Parallel, "AddPhone")} adds it later", actual.Output);
    }

    // What the release may still use ----------------------------------------

    [Fact]
    public void ScriptInUtf16_IsSearched()
    {
        ReleaseFixture.Release(_repository, Ef8, Shop, last: "StopUsingBio", arrange: () =>
            ReleaseFixture.WriteUtf16(_repository, "db/report.sql", "select 1;\nselect \"Bio\" from \"Customers\";"));

        Assert.Contains("still mentions it: db/report.sql:2.", Run(Ef8, Shop, only: "DropBio").Output);
    }

    [Fact]
    public void ManyMentions_ShowThreeAndCountTheRest()
    {
        ReleaseFixture.Release(_repository, Ef8, Shop, last: "StopUsingBio", arrange: () =>
            _repository.Write("a.txt", "Bio\nbio\nBiology\n\"BIO\"\nBio\nBio"));

        Assert.Contains("still mentions it: a.txt:1, a.txt:2, a.txt:4 and 2 more places.", Run(Ef8, Shop, only: "DropBio").Output);
    }

    [Fact]
    public void ReleasedMigrationEditedSince_IsSearchedAsItWasReleased()
    {
        // The view is in the database, but the assembly no longer tells.
        string migration = ReleaseFixture.PathOf(Shop, ReleaseFixture.Id(Ef8, Shop, "StopUsingBio") + ".cs");
        ReleaseFixture.Release(_repository, Ef8, Shop, last: "StopUsingBio", arrange: () => File.AppendAllText(
            Path.Combine(_repository.Root, migration), "// migrationBuilder.Sql(\"CREATE VIEW v AS SELECT Bio FROM Customers\");"));

        var actual = Run(Ef8, Shop, only: "DropBio");

        Assert.Contains($"MC0001 warning: Drops column \"Bio\" from \"Customers\". The model of release HEAD ({Sha})", actual.Output);
        Assert.Contains($"still mentions it: {migration}:", actual.Output);
    }

    [Fact]
    public void ReleasedMigrationsMovedToAnotherDirectory_AreStillLeftOut()
    {
        ReleaseFixture.Release(_repository, Ef8, Shop, last: "StopUsingBio");
        _repository.Git("mv", "src/Migrations/Shop", "src/Migrations/Moved");

        Assert.Contains("Checked against release HEAD", Run(Ef8, Shop, only: "DropBio").Output);
    }

    [Theory]
    [InlineData("text")]
    [InlineData("github")]
    [InlineData("azure")]
    [InlineData("markdown")]
    [InlineData("sarif")]
    public void PathOfTheRelease_CannotAddACommandOrMarkupToAReport(string format)
    {
        // Windows has no such names, but a commit made elsewhere can.
        const string path = "x\n::error::a##[b]##vso[c]<img>@d/bio.txt";
        ReleaseFixture.Release(_repository, Ef8, Shop, last: "StopUsingBio");
        string blob = _repository.Git("hash-object", "-w", _repository.Write("a.txt", "Bio")).Trim();
        _repository.Configure("[core]\n\tprotectNTFS = false\n");
        _repository.Git("update-index", "--add", "--cacheinfo", $"100644,{blob},{path}");
        _repository.Git("commit", "--quiet", "--message", "test");

        var actual = Run(Ef8, Shop, only: "DropBio", format: format);

        Assert.Equal(0, actual.Exit);
        Assert.Contains("still mentions it", actual.Output);
        Assert.All(AgentLog.GitHub(actual.Output + actual.Error), command => Assert.Equal("warning", command.Name));
        Assert.All(AgentLog.Azure(actual.Output + actual.Error), command => Assert.Equal("task.logissue", command.Name));
        if (format == "markdown")
        {
            Assert.DoesNotContain("\n::", actual.Output);
            Assert.DoesNotContain("<img>", actual.Output);
        }
    }

    // When the comparison is not possible ----------------------------------

    [Fact]
    public void IdOfAReleasedMigrationIsAConstant_IsNotCompared()
    {
        // Taken for a new migration, it would let the one before it speak for the release.
        string designer = ReleaseFixture.PathOf(Shop, ReleaseFixture.Id(Ef8, Shop, "StopUsingBio") + ".Designer.cs");
        ReleaseFixture.Release(_repository, Ef8, Shop, last: "StopUsingBio", arrange: () =>
        {
            string path = Path.Combine(_repository.Root, designer);
            File.WriteAllText(path, File.ReadAllText(path).Replace($"\"{ReleaseFixture.Id(Ef8, Shop, "StopUsingBio")}\"", "Ids.Last"));
        });

        var actual = Run(Ef8, Shop, only: "DropBio");

        Assert.Equal(1, actual.Exit);
        Assert.Contains($"were not compared with release HEAD ({Sha}): the release has the file {designer}", actual.Output);
    }

    [Fact]
    public void ReleaseWithoutMigrationsOfTheContext_AnalyzesEverythingAndSaysWhy()
    {
        _repository.Commit();
        ReleaseFixture.WriteMigrations(_repository, Ef8, Shop);

        var actual = Run(Ef8, Shop);

        Assert.Equal(1, actual.Exit);
        Assert.Contains("of 6 migrations:", actual.Output);
        Assert.Contains($"were not compared with release HEAD ({Sha}): the release has no migration of ShopContext", actual.Output);
    }

    [Fact]
    public void SkippedMigrationCannotBeRead_IsNotComparedButDoesNotFailTheRun()
    {
        // It may have renamed the object, so the name in the release is not known.
        _repository.Commit();
        string baseline = _repository.Write("baseline.json", "[\"1_Broken\"]");
        File.WriteAllText(_configPath, JsonSerializer.Serialize(new { provider = "postgresql", baseline }));

        var actual = ToolIntegrationTests.Run(new RunOptions
        {
            AssemblyPath = typeof(BrokenHistoryContext).Assembly.Location,
            ContextName = nameof(BrokenHistoryContext),
            ConfigPath = _configPath,
            ReleaseRef = "HEAD",
            WorkingDirectory = _repository.Root,
        });

        Assert.Equal((1, ""), (actual.Exit, actual.Error));
        Assert.Contains("MC0001 error: Drops table \"Old\".", actual.Output);
        Assert.Contains("the migration 1_Broken, which the release does not have, could not be read", actual.Output);
    }

    [Fact]
    public void UnknownProvider_IsNotCompared()
    {
        // SQL that a released migration runs for one provider only would be missed.
        _repository.Commit();

        var actual = ToolIntegrationTests.Run(new RunOptions
        {
            AssemblyPath = typeof(SeveralProvidersContext).Assembly.Location,
            ContextName = nameof(SeveralProvidersContext),
            ReleaseRef = "HEAD",
            WorkingDirectory = _repository.Root,
        });

        Assert.Equal((1, ""), (actual.Exit, actual.Error));
        Assert.Contains($"were not compared with release HEAD ({Sha}): the database provider is not known", actual.Output);
    }

    [Fact]
    public void SearchTakesTooLong_KeepsTheErrorAndSaysWhy()
    {
        // The error stays for what depends on the search; a warning would hide that nothing was searched.
        ReleaseFixture.Release(_repository, Ef8, Shop, last: "StopUsingBio");

        var actual = Run(Ef8, Shop, searchTimeout: TimeSpan.Zero);

        Assert.Equal((1, ""), (actual.Exit, actual.Error));
        Assert.Contains(
            "MC0001 error: Drops column \"Bio\" from \"Customers\". During a rolling deploy, old app instances still read/write this column.",
            actual.Output);
        Assert.Contains("the sources of the release could not be searched", actual.Output);
        // What the model alone proves does not need the search.
        Assert.Contains($"Drops column \"Notes\" from \"Customers\". Release HEAD ({Sha}) still maps it.", actual.Output);
    }

    [Fact]
    public void ContentMissingFromAPartialClone_FailsTheRun()
    {
        ReleaseFixture.Release(
            _repository, Ef8, Shop, last: "StopUsingBio", arrange: () => _repository.Write("a.txt", "one"));
        string blob = _repository.Git("rev-parse", "HEAD:a.txt").Trim();
        string file = Path.Combine(_repository.Root, ".git", "objects", blob[..2], blob[2..]);
        File.SetAttributes(file, FileAttributes.Normal);
        File.Delete(file);

        var actual = Run(Ef8, Shop, only: "DropBio");

        Assert.Equal((2, ""), (actual.Exit, actual.Output));
        Assert.Contains("the content of 'a.txt' is not in this clone", actual.Error);
    }

    // The option -----------------------------------------------------------

    [Theory]
    [InlineData("", "--release-ref requires a non-empty git ref.")]
    [InlineData(" ", "--release-ref requires a non-empty git ref.")]
    [InlineData("v9.9", "git ref 'v9.9' could not be resolved")]
    [InlineData("--all", "is not a git ref")]
    public void RefThatNamesNoCommit_IsAToolFailure(string releaseRef, string message)
    {
        _repository.Commit();

        var actual = Run(Ef8, Shop, releaseRef: releaseRef);

        Assert.Equal((2, ""), (actual.Exit, actual.Output));
        Assert.Contains(message, actual.Error);
    }

    [Fact]
    public void WithWriteBaseline_IsAToolFailure()
    {
        string target = Path.Combine(_repository.Root, "baseline.json");

        var actual = Run(Ef8, Shop, writeBaselinePath: target);

        Assert.Equal(2, actual.Exit);
        Assert.Contains("--release-ref cannot be combined with --write-baseline", actual.Error);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void WithoutGit_IsAToolFailure()
    {
        var actual = Run(Ef8, Shop, gitSearchPath: "");

        Assert.Equal(2, actual.Exit);
        Assert.Contains("--release-ref requires git on PATH.", actual.Error);
    }

    [Fact]
    public void EveryMigrationReleased_AnalyzesNothing()
    {
        ReleaseFixture.Release(_repository, Ef8, Shop, last: "DropLegacyAudits");

        var actual = Run(Ef8, Shop);

        Assert.Equal((0, ""), (actual.Exit, actual.Error));
        Assert.Contains("0 analyzed, 6 baselined", actual.Output);
        Assert.Contains($"note: release HEAD ({Sha}) has 6 of the migrations", actual.Output);
    }

    [Fact]
    public void WithABaselineRef_AMergedMigrationIsSkippedButStillDeployedWithTheNewOnes()
    {
        // 1_AddColumn, which is merged already, locks the table on which 2_CreateIndexOnline builds an index.
        _repository.Write("src/0.cs", "// nothing is deployed yet");
        _repository.Commit();
        _repository.Write("src/1.cs", "[Migration(\"1_AddColumn\")]");
        _repository.Commit();
        File.WriteAllText(_configPath, """{ "provider": "sqlserver", "providerVersion": 2022, "edition": "enterprise" }""");

        (int exit, string output, string error) = ToolIntegrationTests.Run(new RunOptions
        {
            AssemblyPath = BaselineRefTestBase.Net8AssemblyPath("MigrationGuard.LockLab.Ef9"),
            ContextName = "SqlServerNextMigrationContext",
            ConfigPath = _configPath,
            BaselineRef = "HEAD",
            ReleaseRef = "HEAD~1",
            WorkingDirectory = _repository.Root,
        });

        Assert.Empty(error);
        Assert.Contains("MC0003 warning: ", output);
        Assert.Contains("1_AddColumn", output);
        Assert.Contains("1 baselined", output);
        Assert.NotEqual(2, exit);
    }

    [Fact]
    public void WithoutARelease_ANoteNamesTheOption()
    {
        Assert.Contains("--release-ref", Run(Ef8, Shop, releaseRef: null).Output);
        Assert.DoesNotContain("--release-ref", Run(Ef8, Shop, only: "StopUsingBio", releaseRef: null).Output);
    }

    [Fact]
    public void Sarif_CarriesWhatIsNotAFindingAsNotes()
    {
        ReleaseFixture.Release(_repository, Ef8, Shop, last: "StopUsingBio");

        var actual = Run(Ef8, Shop, only: "DropBio", format: "sarif");

        using JsonDocument sarif = JsonDocument.Parse(actual.Output);
        JsonElement run = sarif.RootElement.GetProperty("runs")[0];
        Assert.Empty(run.GetProperty("results").EnumerateArray());
        string[] notes =
        [
            .. run.GetProperty("invocations")[0].GetProperty("toolExecutionNotifications").EnumerateArray()
                .Where(notification => notification.GetProperty("level").GetString() == "note")
                .Select(notification => notification.GetProperty("message").GetProperty("text").GetString()!),
        ];
        Assert.Contains(notes, note =>
            note.StartsWith($"Checked against release HEAD ({Sha}): MC0001 ", StringComparison.Ordinal) && note.Contains("\"Bio\""));
        Assert.Contains(notes, note => note.Contains("SELECT *", StringComparison.Ordinal));
    }

    private string Sha => _repository.HeadSha()[..7];

    /// <param name="only">Name of the migration to judge. The others are in the baseline, so they are read but not
    /// judged.</param>
    /// <param name="severity">Severity configured for MC0001.</param>
    private (int Exit, string Output, string Error) Run(
        string version,
        string context,
        string? only = null,
        string? releaseRef = "HEAD",
        string? severity = null,
        string format = "text",
        string? writeBaselinePath = null,
        string? gitSearchPath = null,
        TimeSpan? searchTimeout = null) => ToolIntegrationTests.Run(new RunOptions
        {
            AssemblyPath = ReleaseFixture.AssemblyPath(version),
            ContextName = $"{context}Context",
            ConfigPath = WriteConfig(only, version, context, severity),
            Format = format,
            WriteBaselinePath = writeBaselinePath,
            ReleaseRef = releaseRef,
            SourceSearchTimeout = searchTimeout,
            WorkingDirectory = _repository.Root,
            GitSearchPath = gitSearchPath ?? Environment.GetEnvironmentVariable("PATH"),
        });

    private string WriteConfig(string? only, string version, string context, string? severity)
    {
        string? baseline = null;
        if (only is not null)
        {
            string judged = ReleaseFixture.Id(version, context, only);
            baseline = _repository.Write(
                ".git/baseline.json", JsonSerializer.Serialize(ReleaseFixture.Ids(version, context).Where(id => id != judged)));
        }

        File.WriteAllText(_configPath, JsonSerializer.Serialize(new
        {
            provider = "postgresql",
            providerVersion = 16,
            baseline,
            severity = severity is null ? null : new Dictionary<string, string> { ["MC0001"] = severity },
        }));
        return _configPath;
    }

    private sealed class SeveralProvidersContext : DbContext;

    [DbContext(typeof(SeveralProvidersContext)), Migration("1_DropOld")]
    private sealed class DropOldOnAnyProvider : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Old");
    }

    private sealed class BrokenHistoryContext : DbContext;

    [DbContext(typeof(BrokenHistoryContext)), Migration("1_Broken")]
    private sealed class Broken : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => throw new InvalidOperationException("boom");
    }

    [DbContext(typeof(BrokenHistoryContext)), Migration("2_DropOld")]
    private sealed class DropOld : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Old");
    }
}
