namespace MigrationGuard.Tool.Tests;

/// <summary><c>--baseline-ref</c> through the real command line, in a process of its own.</summary>
public sealed class BaselineRefProcessTests : BaselineRefTestBase
{
    [Fact]
    public async Task IgnoresAGitExecutableInTheCurrentDirectory()
    {
        // The current directory is the analyzed checkout, i.e. possibly somebody else's pull request.
        Repository.WriteFixtureMigrations();
        Repository.Commit();
        Repository.Write(OperatingSystem.IsWindows() ? "git.exe" : "git", "not the real git");

        (int exit, string output, string error) = await RunProcess("--baseline-ref", "HEAD");

        Assert.True(exit == 0, $"exit {exit}\nstdout:\n{output}\nstderr:\n{error}");
        Assert.Contains($"{FixtureMigrationCount} migration(s) present on HEAD", output);
    }

    [Theory]
    [InlineData("--open-files-in-pager=x", "it starts with '-'")]
    [InlineData("", "--baseline-ref requires a non-empty git ref")]
    public async Task BadRef_ExitsWithToolFailure(string gitRef, string reason)
    {
        (int exit, string output, string error) = await RunProcess("--baseline-ref", gitRef);

        Assert.True(exit == 2, $"exit {exit}\nstdout:\n{output}\nstderr:\n{error}");
        Assert.Contains(reason, error);
    }

    private Task<(int Exit, string Output, string Error)> RunProcess(params string[] arguments) =>
        ToolProcess.RunAsync(
            toolFramework: Path.GetFileName(Path.GetDirectoryName(typeof(BaselineRefProcessTests).Assembly.Location)!),
            ["--assembly", FixturesAssemblyPath(), "--context", "FixturesContext", "--config", ConfigPath, .. arguments],
            Repository.Root);
}
