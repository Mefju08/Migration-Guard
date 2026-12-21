using MigrationGuard.Tool;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// The EF Core 10 fixture pins both halves of the cross-version story (ADR-002 § Field validation):
/// a net10 tool host analyzes an EF 10 target through the version-agnostic ALC redirect (host EF 8),
/// while a net8 host cannot load a net10-targeted assembly at all and must fail safe — which is why
/// the Tool ships a build per runtime major and rolls forward to the newest installed runtime.
/// </summary>
public class Ef10TargetTests
{
    private static string Ef10FixturesAssemblyPath()
    {
        string testDir = Path.GetDirectoryName(typeof(Ef10TargetTests).Assembly.Location)!;
        string configuration = Directory.GetParent(testDir)!.Name; // Debug / Release
        return Path.GetFullPath(Path.Combine(
            testDir, "..", "..", "..", "..",
            "MigrationGuard.FixturesEf10", "bin", configuration, "net10.0", "MigrationGuard.FixturesEf10.dll"));
    }

    private static string WritePostgresConfig()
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
                    AssemblyPath = Ef10FixturesAssemblyPath(),
                    ContextName = "Ef10Context",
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

#if NET10_0_OR_GREATER
    [Fact]
    public void Run_OnNet10Host_AnalyzesTheEf10TargetThroughTheAlcRedirect()
    {
        (int exit, string output, _) = Run();

        // Exit 1 with nothing unanalyzed = the EF-8-compiled engine read EF Core 10 migrations
        // (Npgsql 10 resolved in the isolated context, EF trio redirected to the host's 8.0.10).
        // The drop migration fires MC0001; the InitialCreate index sits on a brand-new table, so it is
        // correctly not flagged (MC0003 new-table exemption).
        Assert.Equal(1, exit);
        Assert.DoesNotContain("could not analyze", output);
        Assert.Contains("0 not analyzed", output);
        Assert.Contains("MC0001", output);
        Assert.Contains("20260717115206_Ef10DropWidgetLegacy.cs:13", output); // the DropColumn statement (ADR-005)
    }
#else
    [Fact]
    public void Run_OnNet8Host_FailsSafeOnTheNet10Target()
    {
        (int exit, _, string error) = Run();

        // A net8 process cannot load a net10-targeted assembly (System.Runtime 10.0.0.0) — the run
        // must end as a tool failure, never as "clean", and the hint must point at the runtime
        // mismatch instead of the (wrong here) missing-dependencies advice.
        Assert.Equal(2, exit);
        Assert.Contains("migration-check error", error);
        Assert.Contains("newer .NET runtime", error);
    }
#endif
}
