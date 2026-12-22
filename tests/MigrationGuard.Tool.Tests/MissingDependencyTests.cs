using System.Reflection;
using MigrationGuard.Tool;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// The most common CLI mistake in the field (seen in a production service): pointing --assembly at a class
/// library's bin folder, which has no NuGet dependencies in it. The raw failure ("Could not load file
/// or assembly 'X'") does not say that — these tests pin the actionable hint on top of it.
/// </summary>
public class MissingDependencyTests
{
    [Fact]
    public void Run_BareClassLibraryDll_FailsWithDependencyHint()
    {
        // A dll copied out of its build output = the classlib-bin scenario: the assembly itself loads,
        // but its provider (Npgsql) is nowhere to be found, so some migrations cannot be read.
        string bareDir = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"mg-bare-{Guid.NewGuid():N}")).FullName;
        string bareDll = Path.Combine(bareDir, "MigrationGuard.Fixtures.dll");
        File.Copy(FixturesAssemblyPath(), bareDll);

        string configPath = Path.Combine(Path.GetTempPath(), $"mg-{Guid.NewGuid():N}.json");
        File.WriteAllText(configPath, """{ "provider": "postgresql", "providerVersion": 17 }""");

        var output = new StringWriter();
        var error = new StringWriter();
        int exit = ToolRunner.Run(
            new RunOptions
            {
                AssemblyPath = bareDll,
                ContextName = "FixturesContext",
                ConfigPath = configPath,
            },
            output,
            error);

        Assert.Equal(2, exit);
        Assert.Contains("migration-check hint:", error.ToString());
        Assert.Contains("CopyLocalLockFileAssemblies", error.ToString());
    }

    [Fact]
    public void DescribeMissingDependency_TypeLoadWithMissingAssembly_NamesItAndTheEscapes()
    {
        var ex = new ReflectionTypeLoadException(
            [null],
            [new FileNotFoundException("could not load", "Contoso.Shared.Core, Version=1.0.0.0, Culture=neutral")]);

        string? hint = ToolRunner.DescribeMissingDependency(ex);

        Assert.NotNull(hint);
        Assert.Contains("'Contoso.Shared.Core'", hint);
        Assert.Contains("CopyLocalLockFileAssemblies", hint);
        Assert.Contains("dotnet publish", hint);
    }

    [Fact]
    public void DescribeMissingDependency_MissingSystemRuntime_PointsAtTheRuntimeNotTheDirectory()
    {
        // A net8 process refusing a net10-targeted assembly (ADR-002) — the classlib-bin advice would
        // be wrong here, so the hint must talk about the runtime instead.
        var ex = new FileNotFoundException("could not load", "System.Runtime, Version=10.0.0.0, Culture=neutral");

        string? hint = ToolRunner.DescribeMissingDependency(ex);

        Assert.NotNull(hint);
        Assert.Contains("newer .NET runtime", hint);
        Assert.DoesNotContain("CopyLocalLockFileAssemblies", hint);
    }

    [Fact]
    public void DescribeMissingDependency_MissingSystemRuntime_AdvisesInstallingARuntimeNotReinstallingTheTool()
    {
        // The tool rolls forward to the newest installed runtime (RollForward=LatestMajor, ADR-002), so
        // installing a matching runtime is enough — reinstalling the tool would change nothing.
        var ex = new FileNotFoundException("could not load", "System.Runtime, Version=11.0.0.0, Culture=neutral");

        string? hint = ToolRunner.DescribeMissingDependency(ex);

        Assert.NotNull(hint);
        Assert.Contains("newer .NET runtime", hint);
        Assert.Contains("Install a .NET runtime", hint);
        Assert.DoesNotContain("reinstall", hint, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Microsoft.AspNetCore.Mvc.Core, Version=10.0.0.0, Culture=neutral")]
    [InlineData("Microsoft.Extensions.Hosting, Version=10.0.0.0, Culture=neutral")]
    public void DescribeMissingDependency_MayComeWithAspNetCore_NamesBothWaysOut(string missing)
    {
        string? hint = ToolRunner.DescribeMissingDependency(new FileNotFoundException("missing", missing));

        Assert.NotNull(hint);
        Assert.Contains(missing, hint);
        Assert.Contains("ASP.NET Core Runtime", hint);
        Assert.Contains("CopyLocalLockFileAssemblies", hint);
    }

    [Fact]
    public void DescribeMissingDependency_UnrelatedFailure_ReturnsNull()
    {
        Assert.Null(ToolRunner.DescribeMissingDependency(new InvalidOperationException("boom")));
        Assert.Null(ToolRunner.DescribeMissingDependency(new FileNotFoundException("no file name")));
    }

    private static string FixturesAssemblyPath()
    {
        string testDir = Path.GetDirectoryName(typeof(MissingDependencyTests).Assembly.Location)!;
        string configuration = Directory.GetParent(testDir)!.Name; // Debug / Release
        return Path.GetFullPath(Path.Combine(
            testDir, "..", "..", "..", "..",
            "MigrationGuard.Fixtures", "bin", configuration, "net8.0", "MigrationGuard.Fixtures.dll"));
    }
}
