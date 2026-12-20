#if NET11_0_OR_GREATER
using System.Diagnostics;
using System.Runtime.InteropServices;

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
        string testDir = Path.GetDirectoryName(typeof(RuntimeSelectionTests).Assembly.Location)!;
        string configuration = Directory.GetParent(testDir)!.Name; // Debug / Release
        string toolDll = Path.GetFullPath(Path.Combine(
            testDir, "..", "..", "..", "..", "..",
            "src", "MigrationGuard.Tool", "bin", configuration, toolFramework, "MigrationGuard.Tool.dll"));
        string targetDll = Ef11TargetTests.Ef11FixturesAssemblyPath();
        string configPath = Ef11TargetTests.WritePostgresConfig();

        // The muxer of the install this net11 test runs on, so a .NET 11 runtime is guaranteed to be
        // available to it (a "dotnet" from PATH may be another install).
        string runtimeDir = RuntimeEnvironment.GetRuntimeDirectory(); // <root>/shared/Microsoft.NETCore.App/<version>/
        string muxer = Path.GetFullPath(Path.Combine(
            runtimeDir, "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
        Assert.True(File.Exists(muxer), $"dotnet host not found at {muxer}");

        var startInfo = new ProcessStartInfo(
            muxer, [toolDll, "--assembly", targetDll, "--context", "Ef11Context", "--config", configPath])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // The user's override would win over the runtimeconfig; the test is about the tool's own setting.
        startInfo.Environment.Remove("DOTNET_ROLL_FORWARD");

        string output;
        string error;
        using Process process = Process.Start(startInfo)!;
        // A hung tool must fail the test, not stall the whole run.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            Task<string> errorRead = process.StandardError.ReadToEndAsync(timeout.Token);
            output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            error = await errorRead;
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        finally
        {
            File.Delete(configPath);
        }

        Assert.True(process.ExitCode == 1, $"exit {process.ExitCode}\nstdout:\n{output}\nstderr:\n{error}");
        Assert.Contains("0 not analyzed", output);
        Assert.Contains("MC0001", output);
    }
}
#endif
