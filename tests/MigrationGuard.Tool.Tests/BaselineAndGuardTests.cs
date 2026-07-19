using MigrationGuard.Core;
using MigrationGuard.Tool;

namespace MigrationGuard.Tool.Tests;

/// <summary>CLI side of the adoption path: --write-baseline, and the zero-migrations guard.</summary>
public class BaselineAndGuardTests
{
    private static string FixturesAssemblyPath()
    {
        string testDir = Path.GetDirectoryName(typeof(BaselineAndGuardTests).Assembly.Location)!;
        string configuration = Directory.GetParent(testDir)!.Name; // Debug / Release
        return Path.GetFullPath(Path.Combine(
            testDir, "..", "..", "..", "..",
            "MigrationGuard.Fixtures", "bin", configuration, "net8.0", "MigrationGuard.Fixtures.dll"));
    }

    private static (int Exit, string Output, string Error) Run(string contextName, string? writeBaselinePath = null)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = ToolRunner.Run(
            new RunOptions
            {
                AssemblyPath = FixturesAssemblyPath(),
                ContextName = contextName,
                WriteBaselinePath = writeBaselinePath,
            },
            output,
            error);
        return (exit, output.ToString(), error.ToString());
    }

    [Fact]
    public void Run_WriteBaseline_WritesEveryMigrationIdAndExitsClean()
    {
        string path = Path.Combine(Path.GetTempPath(), $"mg-baseline-{Guid.NewGuid():N}.json");

        (int exit, string output, _) = Run("FixturesContext", writeBaselinePath: path);

        Assert.Equal(0, exit);
        Assert.Contains("wrote", output);
        IReadOnlySet<string> ids = BaselineLoader.Load(path);
        Assert.NotEmpty(ids);
        Assert.Contains($"{ids.Count} migration id(s)", output);
    }

    [Fact]
    public void Run_WriteBaselineToUnwritablePath_FailsWithExit2NotAnUnhandledException()
    {
        // The first-adoption run often targets a not-yet-created folder — that must be a tool failure
        // (exit 2), not an escaped exception the default handler turns into exit 1.
        string badPath = Path.Combine(Path.GetTempPath(), $"mg-no-such-{Guid.NewGuid():N}", "baseline.json");

        (int exit, _, string error) = Run("FixturesContext", writeBaselinePath: badPath);

        Assert.Equal(2, exit);
        Assert.Contains("failed to write baseline", error);
    }

    [Fact]
    public void Run_ContextWithoutMigrations_FailsInsteadOfReportingClean()
    {
        // NoMigrationsContext exists in the fixtures assembly but owns no migrations — the classic
        // "migrations live elsewhere" misconfiguration must exit 2, never 0.
        (int exit, _, string error) = Run("NoMigrationsContext");

        Assert.Equal(2, exit);
        Assert.Contains("no migrations found", error);
        Assert.Contains("MigrationsAssembly", error);
    }
}
