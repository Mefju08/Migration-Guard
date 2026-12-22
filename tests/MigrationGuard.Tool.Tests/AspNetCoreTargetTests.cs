using System.Runtime.InteropServices;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// An assembly with any type of ASP.NET Core cannot be read on the .NET runtime alone. The tool then runs itself
/// again on both frameworks (ADR-002 § Assemblies that need ASP.NET Core).
/// </summary>
public class AspNetCoreTargetTests
{
    private static readonly string ToolFramework =
        Path.GetFileName(Path.GetDirectoryName(typeof(AspNetCoreTargetTests).Assembly.Location)!);

    private static readonly string WebAssembly = BaselineRefTestBase.Net8AssemblyPath("MigrationGuard.FixturesWeb");

    [Fact]
    public async Task WebApplication_IsAnalyzedLikeAnyOtherAssembly()
    {
        (int exit, string output, string error) = await ToolProcess.RunAsync(
            ToolFramework,
            ["--assembly", WebAssembly, "--context", "WebContext"]);

        Assert.True(exit == 1, $"exit {exit}\nstdout:\n{output}\nstderr:\n{error}");
        Assert.Contains("MC0001", output);
        Assert.Contains("0 not analyzed", output);
        Assert.Empty(error);
    }

    [Fact]
    public async Task UnreadableDependencyFile_IsAToolFailureAndNotAViolation()
    {
        string directory = Directory.CreateTempSubdirectory("mg-").FullName;
        try
        {
            string assembly = Path.Combine(directory, "MigrationGuard.FixturesWeb.dll");
            File.Copy(WebAssembly, assembly);
            await File.WriteAllTextAsync(Path.Combine(directory, "MigrationGuard.FixturesWeb.deps.json"), "{ broken");

            (int exit, _, string error) = await ToolProcess.RunAsync(
                ToolFramework, ["--assembly", assembly, "--context", "WebContext"]);

            Assert.Equal(2, exit);
            Assert.Contains("failed to load assembly", error);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void IsNeededBy_WebApplication_OnlyWithoutAspNetCore()
    {
        string own = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        string framework = InstalledAspNetCore();

        Assert.True(AspNetCoreRuntime.IsNeededBy(WebAssembly, framework, own));
        // What the second run sees. Another "yes" would start processes without end.
        Assert.False(AspNetCoreRuntime.IsNeededBy(
            WebAssembly, framework, own + Path.PathSeparator + Path.Combine(framework, "Microsoft.AspNetCore.dll")));
    }

    [Fact]
    public void IsNeededBy_AssemblyThatDoesNotUseIt_IsFalse()
    {
        string assembly = BaselineRefTestBase.FixturesAssemblyPath();

        Assert.False(AspNetCoreRuntime.IsNeededBy(
            assembly, InstalledAspNetCore(), (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!));
    }

    [Fact]
    public async Task IsNeededBy_FileThatIsNotAnAssembly_IsFalse()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory("mg-").FullName, "NotAnAssembly.dll");
        await File.WriteAllTextAsync(file, "not an assembly");
        try
        {
            Assert.False(AspNetCoreRuntime.IsNeededBy(
                file, InstalledAspNetCore(), (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    private static string InstalledAspNetCore() => Directory
        .GetDirectories(Path.Combine(
            RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "Microsoft.AspNetCore.App"), $"{Environment.Version.Major}.*")
        .First();
}
