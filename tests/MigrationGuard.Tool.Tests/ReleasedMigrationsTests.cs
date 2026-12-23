using MigrationGuard.Core.Release;

namespace MigrationGuard.Tool.Tests;

/// <summary>When the model of the last released migration is taken for the model of the release.</summary>
public sealed class ReleasedMigrationsTests : IDisposable
{
    private const string Shop = "Shop";
    private const string Parallel = "Parallel";
    private const string Unreleased = "20991231235959_Next";

    private readonly TempGitRepository _repository = new();

    public static TheoryData<string> Versions => ReleaseFixture.Versions;

    public void Dispose() => _repository.Dispose();

    [Theory]
    [MemberData(nameof(Versions))]
    public void SnapshotEqualsTheLastMigration_IsCertain(string version)
    {
        ReleaseFixture.WriteMigrations(_repository, version, Shop);
        _repository.Commit();
        string[] released = ReleaseFixture.Ids(version, Shop);

        ReleasedMigrations actual = Read("ShopContext", [.. released, Unreleased]);

        Assert.Null(actual.Uncertainty);
        Assert.Equal(released, actual.Ids.Order(StringComparer.Ordinal));
        Assert.Equal(ReleaseFixture.Id(version, Shop, "DropLegacyAudits"), actual.LastId);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void MergedBranches_AreUncertainUntilAMigrationRealignsTheModel(string version)
    {
        string[] all = ReleaseFixture.Ids(version, Parallel);

        // Git merged the snapshots of both branches; the later migration has the model of its own branch.
        ReleaseFixture.Release(_repository, version, Parallel, last: "AddRemarks", snapshotOf: "Realign");
        ReleasedMigrations merged = Read("ParallelContext", all);
        ReleaseFixture.Release(_repository, version, Parallel, last: "Realign");
        ReleasedMigrations realigned = Read("ParallelContext", all);

        Assert.Equal(ReleaseFixture.Id(version, Parallel, "AddRemarks"), merged.LastId);
        Assert.StartsWith(
            $"the model snapshot of ParallelContext on the release differs from the model of its last migration, {merged.LastId}",
            merged.Uncertainty);
        Assert.Contains("empty migration", merged.Uncertainty);
        Assert.Equal(ReleaseFixture.Id(version, Parallel, "Realign"), realigned.LastId);
        Assert.Null(realigned.Uncertainty);
    }

    [Fact]
    public void LineEndingsIndentationAndEncodingDoNotCount()
    {
        WriteShop();
        _repository.Commit();
        _repository.Write(LastDesigner, "\uFEFF" + ReadFile(LastDesigner).TrimStart('\uFEFF').ReplaceLineEndings("\r\n").Replace("    ", "\t"));

        Assert.Null(ReadShop().Uncertainty);
    }

    [Fact]
    public void TheDesignerIsReadFromTheWorkingTree()
    {
        WriteShop();
        _repository.Commit();
        _repository.Write(LastDesigner, ReadFile(LastDesigner).Replace("\"Amount\"", "\"Total\""));

        Assert.Contains("differs from the model of its last migration", ReadShop().Uncertainty);
    }

    [Fact]
    public void NoReleasedMigration_IsUncertain()
    {
        _repository.Write("README.md", "empty");
        _repository.Commit();

        ReleasedMigrations actual = Read("ShopContext", [Unreleased]);

        Assert.Empty(actual.Ids);
        Assert.Null(actual.LastId);
        Assert.Equal("the release has no migration of ShopContext", actual.Uncertainty);
    }

    [Fact]
    public void NoSnapshotOnTheRelease_IsUncertain()
    {
        WriteShop();
        File.Delete(Path.Combine(_repository.Root, SnapshotPath));
        _repository.Commit();

        Assert.Equal("the release has no model snapshot of ShopContext", ReadShop().Uncertainty);
    }

    [Fact]
    public void NoDesignerInTheWorkingTree_IsUncertain()
    {
        WriteShop();
        _repository.Commit();
        File.Delete(Path.Combine(_repository.Root, LastDesigner));

        ReleasedMigrations actual = ReadShop();

        Assert.Equal($"the checkout has no file with the model of the migration {actual.LastId}", actual.Uncertainty);
    }

    [Fact]
    public void TwoFilesWithTheModelOfTheLastMigration_AreUncertain()
    {
        WriteShop();
        _repository.Commit();
        _repository.Write("copy/Copy.Designer.cs", ReadFile(LastDesigner));

        Assert.Contains("the checkout has 2 files with the model of the migration", ReadShop().Uncertainty);
    }

    [Fact]
    public void ReleasedMigrationWhoseIdCannotBeRead_IsUncertain()
    {
        // Taken for a new one, it would let the migration before it speak for the release.
        WriteShop();
        string last = ReleaseFixture.Id(ReleaseFixture.Ef8, Shop, "DropLegacyAudits");
        _repository.Write(LastDesigner, ReadFile(LastDesigner).Replace($"\"{last}\"", "Ids.Last"));
        _repository.Commit();

        ReleasedMigrations actual = ReadShop();

        Assert.DoesNotContain(last, actual.Ids);
        Assert.Equal(
            $"the release has the file {LastDesigner}, but no readable [Migration(\"{last}\")] attribute", actual.Uncertainty);
    }

    [Fact]
    public void ReleasedMigrationInUtf16_IsUncertain()
    {
        WriteShop();
        ReleaseFixture.WriteUtf16(_repository, LastDesigner, ReadFile(LastDesigner));
        _repository.Commit();

        Assert.Contains("no readable [Migration(", ReadShop().Uncertainty);
    }

    [Fact]
    public void AnotherContextWithTheSameName_IsToldApartByItsDirectory()
    {
        WriteShop();
        _repository.Write("other/ShopContextModelSnapshot.cs", ReadFile(SnapshotPath).Replace("\"Amount\"", "\"Total\""));
        _repository.Commit();

        Assert.Null(ReadShop().Uncertainty);
    }

    [Fact]
    public void TwoSnapshotsNextToTheLastMigration_AreUncertain()
    {
        WriteShop();
        _repository.Write(ReleaseFixture.PathOf(Shop, "Old.cs"), ReadFile(SnapshotPath));
        _repository.Commit();

        Assert.Equal("the release has 2 model snapshots of ShopContext", ReadShop().Uncertainty);
    }

    [Fact]
    public void AssemblyWithSeveralContexts_UsesTheSnapshotOfTheRequestedOne()
    {
        WriteShop();
        ReleaseFixture.WriteMigrations(_repository, ReleaseFixture.Ef8, Parallel);
        _repository.Commit();

        Assert.Null(ReadShop().Uncertainty);
        Assert.Null(Read("ParallelContext", ReleaseFixture.Ids(ReleaseFixture.Ef8, Parallel)).Uncertainty);
    }

    [Fact]
    public void SourceFiles_AreTheGeneratedFilesOfThisContextOnly()
    {
        WriteShop();
        ReleaseFixture.WriteMigrations(_repository, ReleaseFixture.Ef8, Parallel);
        _repository.Write("src/Customer.cs", "class Customer;");
        _repository.Commit();

        string[] expected =
        [
            .. ReleaseFixture.Ids(ReleaseFixture.Ef8, Shop)
                .SelectMany(id => new[] { $"{id}.Designer.cs", $"{id}.cs" })
                .Append("ShopContextModelSnapshot.cs")
                .Select(name => ReleaseFixture.PathOf(Shop, name)),
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), ReadShop().SourceFiles.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SourceFiles_LeaveOutFilesNotNamedAfterTheMigration()
    {
        // Such a file may also have code of the application, which has to be searched.
        _repository.Write("src/Data.cs", "[DbContext(typeof(ShopContext))] [Migration(\"1_A\")] class A; class Report;");
        _repository.Write("src/1_A.cs", "[DbContext(typeof(ShopContext))] [Migration(\"1_A\")] class A;");
        _repository.Commit();

        ReleasedMigrations actual = Read("ShopContext", ["1_A"]);

        Assert.Equal("1_A", actual.LastId);
        Assert.Equal(["src/1_A.cs"], actual.SourceFiles);
    }

    [Fact]
    public void PathWithALineBreak_IsReadWhole()
    {
        // Windows has no such names, but a commit made elsewhere can.
        string blob = _repository.Git("hash-object", "-w", _repository.Write("a.cs", "[Migration(\"1_A\")]")).Trim();
        _repository.Configure("[core]\n\tprotectNTFS = false\n");
        _repository.Git("update-index", "--add", "--cacheinfo", $"100644,{blob},odd\ndirectory/1_A.Designer.cs");
        _repository.Git("commit", "--quiet", "--message", "test");

        Assert.Contains("odd\ndirectory/1_A.Designer.cs", Read("ShopContext", ["1_A"]).SourceFiles);
    }

    [Fact]
    public void SettingsMeantForPeopleDoNotMatter()
    {
        WriteShop();
        _repository.Write(".gitattributes", "*.Designer.cs -diff");
        _repository.Commit();
        _repository.Configure(
            "[grep]\n\tlineNumber = true\n\tcolumn = true\n\tpatternType = fixed\n[color]\n\tui = always\n[submodule]\n\trecurse = true\n");

        Assert.Null(ReadShop("src/Migrations").Uncertainty);
    }

    private static string SnapshotPath => ReleaseFixture.PathOf(Shop, "ShopContextModelSnapshot.cs");

    private static string LastDesigner =>
        ReleaseFixture.PathOf(Shop, ReleaseFixture.Id(ReleaseFixture.Ef8, Shop, "DropLegacyAudits") + ".Designer.cs");

    private string ReadFile(string relativePath) => File.ReadAllText(Path.Combine(_repository.Root, relativePath));

    private void WriteShop() => ReleaseFixture.WriteMigrations(_repository, ReleaseFixture.Ef8, Shop);

    private ReleasedMigrations ReadShop(string subdirectory = "") =>
        Read("ShopContext", ReleaseFixture.Ids(ReleaseFixture.Ef8, Shop), subdirectory);

    private ReleasedMigrations Read(string contextName, string[] assemblyIds, string subdirectory = "") =>
        ReleasedMigrations.Read(GitCommitTests.Resolve(_repository, subdirectory), contextName, assemblyIds);
}
