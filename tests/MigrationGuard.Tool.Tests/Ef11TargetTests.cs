using MigrationGuard.Tool;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// The EF Core 11 fixture pins both halves of the .NET 11 story (ADR-002 § ALC vs EF Core 11 and runtime
/// selection): a net11 tool host analyzes an EF 11 target through the version-agnostic ALC redirect
/// (host EF 8), while net8 and net10 hosts cannot load a net11-targeted assembly at all and must fail
/// safe with the runtime hint.
/// </summary>
public class Ef11TargetTests
{
    internal static string Ef11FixturesAssemblyPath()
    {
        string testDir = Path.GetDirectoryName(typeof(Ef11TargetTests).Assembly.Location)!;
        string configuration = Directory.GetParent(testDir)!.Name; // Debug / Release
        return Path.GetFullPath(Path.Combine(
            testDir, "..", "..", "..", "..",
            "MigrationGuard.FixturesEf11", "bin", configuration, "net11.0", "MigrationGuard.FixturesEf11.dll"));
    }

    internal static string WritePostgresConfig()
    {
        string path = Path.Combine(Path.GetTempPath(), $"mg-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "provider": "postgresql", "providerVersion": 17 }""");
        return path;
    }

    private static (int Exit, string Output, string Error) Run()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        string configPath = WritePostgresConfig();
        try
        {
            int exit = ToolRunner.Run(
                new RunOptions
                {
                    AssemblyPath = Ef11FixturesAssemblyPath(),
                    ContextName = "Ef11Context",
                    ConfigPath = configPath,
                },
                output,
                error);
            return (exit, output.ToString(), error.ToString());
        }
        finally
        {
            File.Delete(configPath);
        }
    }

#if NET11_0_OR_GREATER
    [Fact]
    public void Run_OnNet11Host_AnalyzesTheEf11TargetThroughTheAlcRedirect()
    {
        (int exit, string output, _) = Run();

        // EF 11 scaffolds classes named "_<id>_<Name>"; the drop migration still fires MC0001 and the
        // InitialCreate index on a brand-new table stays unflagged (MC0003 new-table exemption).
        Assert.Equal(1, exit);
        Assert.DoesNotContain("could not analyze", output);
        Assert.Contains("0 not analyzed", output);
        Assert.Contains("MC0001", output);
    }
#else
    [Fact]
    public void Run_OnPreNet11Host_FailsSafeOnTheNet11Target()
    {
        (int exit, _, string error) = Run();

        // A net8/net10 process cannot load a net11-targeted assembly (System.Runtime 11.0.0.0): a tool
        // failure, never "clean", with the runtime hint rather than the missing-dependencies advice.
        Assert.Equal(2, exit);
        Assert.Contains("migration-check error", error);
        Assert.Contains("newer .NET runtime", error);
    }
#endif
}
