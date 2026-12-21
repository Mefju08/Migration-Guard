namespace MigrationGuard.Tool.Tests;

/// <summary>Whenever <c>--baseline-ref</c> cannot be answered, the run is a tool failure (exit 2), never
/// an analysis that quietly skipped or included the wrong migrations (ADR-004).</summary>
public sealed class BaselineRefFailureTests : BaselineRefTestBase
{
    [Theory]
    [InlineData("origin/main")]                              // never fetched, e.g. a shallow CI checkout
    [InlineData("0123456789012345678901234567890123456789")] // well-formed, but no such commit
    [InlineData("HEAD:readme.txt")]                          // a file, not a commit
    [InlineData("^HEAD")]                                    // an exclusion; git exits 0 on it
    public void Run_UnresolvableRef_FailsWithAFetchHint(string gitRef)
    {
        Repository.Write("readme.txt", "x");
        Repository.Commit();

        (int exit, string output, string error) = Run(gitRef, format: "sarif");

        Assert.Equal((2, ""), (exit, output));
        Assert.StartsWith($"migration-check error: git ref '{gitRef}' could not be resolved", error);
        Assert.Contains("fetch-depth: 0", error);
        Assert.Contains("git fetch", error);
    }

    [Fact]
    public void Run_RefThatLooksLikeAnOption_FailsBeforeStartingGit()
    {
        // With no git to be found, any other message would mean the ref got as far as git.
        (int exit, _, string error) = Run("--open-files-in-pager=x", gitSearchPath: "");

        Assert.Equal(2, exit);
        Assert.Contains("--open-files-in-pager=x", error);
        Assert.Contains("starts with '-'", error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Run_BlankRef_Fails(string gitRef)
    {
        (int exit, _, string error) = Run(gitRef);

        Assert.Equal(2, exit);
        Assert.Contains("--baseline-ref requires a non-empty git ref", error);
    }

    [Fact]
    public void Run_WithWriteBaseline_FailsInsteadOfIgnoringTheRef()
    {
        Repository.Commit();
        string target = Path.Combine(Repository.Root, "written.json");

        (int exit, _, string error) = Run("HEAD", writeBaselinePath: target);

        Assert.Equal(2, exit);
        Assert.Contains("--baseline-ref", error);
        Assert.Contains("--write-baseline", error);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void Run_OutsideARepository_FailsWithGitsOwnReason()
    {
        string directory = Directory.CreateTempSubdirectory("mg-no-repo-").FullName;
        try
        {
            (int exit, _, string error) = Run("HEAD", workingDirectory: directory);

            Assert.Equal(2, exit);
            Assert.StartsWith("migration-check error: git failed (exit 128): fatal:", error);
        }
        finally
        {
            Directory.Delete(directory);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")] // a relative entry would mean "whatever the analyzed checkout contains"
    public void Run_NoGitOnPath_Fails(string gitSearchPath)
    {
        (int exit, _, string error) = Run("HEAD", gitSearchPath: gitSearchPath);

        Assert.Equal(2, exit);
        Assert.Contains("--baseline-ref requires git on PATH", error);
    }

    [Fact]
    public void Run_FromADirectoryThatPosesAsARepository_FailsInsteadOfTrustingIt()
    {
        // A pull request can commit a directory laid out like a bare repository. Run from there, git would
        // resolve "main" to whatever that directory says.
        using var planted = new TempGitRepository();
        planted.WriteFixtureMigrations();
        planted.Commit();
        Repository.Commit();
        string directory = Path.Combine(Repository.Root, "deploy");
        planted.Git("clone", "--quiet", "--bare", planted.Root, directory);

        (int exit, _, string error) = Run("main", workingDirectory: directory);

        Assert.Equal(2, exit);
        Assert.Contains("git failed (exit 128)", error);
    }

    [Fact]
    public void Run_PartialClone_FailsInsteadOfFetchingFromTheServer()
    {
        Repository.WriteFixtureMigrations(only: InitialCreate);
        Repository.Commit();
        using TempGitRepository clone = Repository.PartialClone();

        (int exit, _, string error) = Run("HEAD", workingDirectory: clone.Root);

        Assert.Equal(2, exit);
        Assert.Contains("git failed (exit 128)", error);
    }
}
