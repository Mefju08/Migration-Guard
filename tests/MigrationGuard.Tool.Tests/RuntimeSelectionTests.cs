#if NET11_0_OR_GREATER
namespace MigrationGuard.Tool.Tests;

/// <summary>
/// Pins RollForward=LatestMajor (ADR-002 § ALC vs EF Core 11 and runtime selection): the Tool's older
/// builds, launched the way the tool host launches them, must run on the newest installed runtime and
/// so analyze a net11 target. Under RollForward=Major they would stay on their own major (when
/// installed) and fail with exit 2. Lives in the net11 host only, where a .NET 11 runtime is present.
/// </summary>
public class RuntimeSelectionTests
{
    [Theory]
    [InlineData("net8.0")]
    [InlineData("net10.0")]
    public async Task OlderToolBuild_RollsForwardToTheNewestRuntime_AndAnalyzesTheEf11Target(string toolFramework)
    {
        string configPath = Ef11TargetTests.WritePostgresConfig();
        try
        {
            (int exit, string output, string error) = await ToolProcess.RunAsync(
                toolFramework,
                ["--assembly", Ef11TargetTests.Ef11FixturesAssemblyPath(), "--context", "Ef11Context", "--config", configPath]);

            Assert.True(exit == 1, $"exit {exit}\nstdout:\n{output}\nstderr:\n{error}");
            Assert.Contains("0 not analyzed", output);
            Assert.Contains("MC0001", output);
        }
        finally
        {
            File.Delete(configPath);
        }
    }
}
#endif
