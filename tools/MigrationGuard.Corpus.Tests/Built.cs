using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MigrationGuard.Corpus.Tests;

/// <summary>Assemblies built next to the tests, and programs started the way corpus/run/project.sh starts them.</summary>
internal static class Built
{
    private static readonly string TestDirectory = Path.GetDirectoryName(typeof(Built).Assembly.Location)!;
    private static readonly string Configuration = Directory.GetParent(TestDirectory)!.Name;

    public static readonly string Repository = Path.GetFullPath(Path.Combine(TestDirectory, "..", "..", "..", "..", ".."));

    public static readonly string Fixtures = Path.Combine(
        Repository, "tests", "MigrationGuard.Fixtures", "bin", Configuration, "net8.0", "MigrationGuard.Fixtures.dll");

    public static readonly string WebFixture = Path.Combine(
        Repository, "tools", "MigrationGuard.Corpus.WebFixture", "bin", Configuration, "net10.0", "MigrationGuard.Corpus.WebFixture.dll");

    /// <summary>The dotnet of the runtime the tests run on; the process of the tests is a test host.</summary>
    private static readonly string Dotnet = Path.GetFullPath(Path.Combine(
        RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));

    public static (int Exit, string Output, string Error) Run(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(Dotnet, [Path.Combine(TestDirectory, program), .. arguments])
        {
            WorkingDirectory = Repository,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{program} did not end in 2 minutes");
        }

        return (process.ExitCode, output.Result, error.Result);
    }
}
