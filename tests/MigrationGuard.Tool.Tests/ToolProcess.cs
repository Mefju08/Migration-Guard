using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MigrationGuard.Tool.Tests;

/// <summary>Launches a built Tool as a separate process, the way the tool host does.</summary>
internal static class ToolProcess
{
    public static async Task<(int Exit, string Output, string Error)> RunAsync(
        string toolFramework, string[] arguments, string? workingDirectory = null, int? codePage = null)
    {
        string testDir = Path.GetDirectoryName(typeof(ToolProcess).Assembly.Location)!;
        string configuration = Directory.GetParent(testDir)!.Name; // Debug / Release
        string toolDll = Path.GetFullPath(Path.Combine(
            testDir, "..", "..", "..", "..", "..",
            "src", "MigrationGuard.Tool", "bin", configuration, toolFramework, "MigrationGuard.Tool.dll"));

        // The muxer of the install this test runs on, so its runtime is guaranteed to be available to the
        // tool (a "dotnet" from PATH may be another install).
        string runtimeDir = RuntimeEnvironment.GetRuntimeDirectory(); // <root>/shared/Microsoft.NETCore.App/<version>/
        string muxer = Path.GetFullPath(Path.Combine(
            runtimeDir, "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
        Assert.True(File.Exists(muxer), $"dotnet host not found at {muxer}");

        string[] command = [muxer, toolDll, .. arguments];
        if (codePage is { } page)
            command = ["cmd.exe", "/d", "/c", "chcp", $"{page}", ">nul", "&", .. command];
        Encoding? encoding = codePage is { } number ? CodePagesEncodingProvider.Instance.GetEncoding(number) : null;
        var startInfo = new ProcessStartInfo(command[0], command[1..])
        {
            CreateNoWindow = codePage is not null, // a console of its own, because the code page belongs to the console
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
            WorkingDirectory = workingDirectory ?? string.Empty,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // The user's override would win over the runtimeconfig; the tests are about the tool's own setting.
        startInfo.Environment.Remove("DOTNET_ROLL_FORWARD");
        // Windows' opt-out from looking up executables in the current directory; it would hide a lookup
        // that is unsafe on a machine without it.
        startInfo.Environment.Remove("NoDefaultCurrentDirectoryInExePath");

        using Process process = Process.Start(startInfo)!;
        // A hung tool must fail the test, not stall the whole run.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            Task<string> errorRead = process.StandardError.ReadToEndAsync(timeout.Token);
            string output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            string error = await errorRead;
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, output, error);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }
}
