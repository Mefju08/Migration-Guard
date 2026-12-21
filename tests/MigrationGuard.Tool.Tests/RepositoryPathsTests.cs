using MigrationGuard.Tool;

namespace MigrationGuard.Tool.Tests;

/// <summary>Paths recorded by the compiler, mapped onto the checkout the tool runs in (ADR-005).</summary>
public sealed class RepositoryPathsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mg-paths-").CreateSubdirectory("repo").FullName;

    public RepositoryPathsTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        Write("src/App/Migrations/X.cs");
    }

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_root)!, recursive: true);

    private void Write(string relativePath)
    {
        string path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
    }

    [Theory]
    [InlineData("/_/src/App/Migrations/X.cs")]                   // ContinuousIntegrationBuild
    [InlineData(@"C:\agent\1\s\src\App\Migrations\X.cs")]        // built on a Windows agent
    [InlineData("/home/runner/work/a/a/src/App/Migrations/X.cs")] // built in another checkout
    [InlineData("src/App/Migrations/X.cs")]
    public void Relative_FindsTheLongestEndingThatExistsInTheRepository(string path) =>
        Assert.Equal("src/App/Migrations/X.cs", new RepositoryPaths(_root).Relative(path));

    [Fact]
    public void Relative_PrefersTheLongestEnding()
    {
        Write("App/Migrations/X.cs");

        Assert.Equal("src/App/Migrations/X.cs", new RepositoryPaths(_root).Relative("/_/src/App/Migrations/X.cs"));
        Assert.Equal("App/Migrations/X.cs", new RepositoryPaths(_root).Relative("/_/other/App/Migrations/X.cs"));
    }

    [Fact]
    public void Relative_PathUnderTheRoot_NeedsNoExistingFile() =>
        Assert.Equal(
            "src/Moved/Y.cs", new RepositoryPaths(_root).Relative(Path.Combine(_root, "src", "Moved", "Y.cs")));

    [Fact]
    public void Relative_FromASubdirectory_IsStillRelativeToTheDirectoryWithGit() =>
        Assert.Equal(
            "src/App/Migrations/X.cs",
            new RepositoryPaths(Path.Combine(_root, "src", "App")).Relative("/_/src/App/Migrations/X.cs"));

    [Fact]
    public void Relative_InAWorktree_WhereGitIsAFile()
    {
        string worktree = Directory.CreateDirectory(Path.Combine(_root, "worktree")).FullName;
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: elsewhere");
        Write("worktree/App/Y.cs");

        Assert.Equal("App/Y.cs", new RepositoryPaths(worktree).Relative("/_/App/Y.cs"));
    }

    [Theory]
    [InlineData("/app/App/Migrations/X.cs")]           // the container dropped the "src" folder
    [InlineData("/_/src/App/Migrations/Missing.cs")]
    [InlineData("")]
    [InlineData("/_/src/App/Migrations/X.cs\0")]
    public void Relative_NothingMatches_IsNull(string path) => Assert.Null(new RepositoryPaths(_root).Relative(path));

    [Fact]
    public void Relative_NeverLeavesTheRepository()
    {
        // The path comes from the analyzed assembly, so it must not become a way to probe the disk.
        string outside = Path.Combine(Path.GetDirectoryName(_root)!, "secret.cs");
        File.WriteAllText(outside, "");
        var paths = new RepositoryPaths(_root);

        Assert.Null(paths.Relative("/_/../secret.cs"));
        Assert.Null(paths.Relative("/_/src/../../secret.cs"));
        Assert.Null(paths.Relative(outside));
        Assert.Null(paths.Relative(Path.Combine(_root, "..", "secret.cs")));
    }
}
