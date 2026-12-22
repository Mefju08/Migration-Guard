using MigrationGuard.Tool;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// The CLI on migrations of the EF Core providers for MySQL. In each assembly one migration drops a table only when
/// <c>ActiveProvider</c> is the name of its own provider, so MC0001 shows which name the migration got.
/// </summary>
public class MySqlProviderTests
{
    public static TheoryData<string, string, bool> Assemblies => new()
    {
        { "MigrationGuard.FixturesPomelo", "net8.0", true },
        // Oracle's provider leaves STORED and, next to a default, AUTO_INCREMENT out of the SQL.
        { "MigrationGuard.FixturesOracle", "net8.0", false },
#if NET11_0_OR_GREATER
        { "MigrationGuard.FixturesMicroting", "net11.0", true },
#endif
    };

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void Run_WithoutConfiguration_DetectsMySqlAndTheNameOfTheProvider(string project, string framework, bool rebuildsTheTable)
    {
        (int exit, string output) = Run(project, framework, configPath: null);

        AssertFindings(exit, output, rebuildsTheTable);
        Assert.Contains("provider auto-detected as MySQL", output);
        Assert.Contains("not MariaDB", output);
    }

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void Run_ConfiguredAsMySql_GivesMigrationsTheNameOfTheProvider(string project, string framework, bool rebuildsTheTable)
    {
        string configPath = Path.Combine(Path.GetTempPath(), $"mg-{Guid.NewGuid():N}.json");
        File.WriteAllText(configPath, """{ "provider": "mysql", "providerVersion": 9 }""");
        try
        {
            (int exit, string output) = Run(project, framework, configPath);

            AssertFindings(exit, output, rebuildsTheTable);
            Assert.DoesNotContain("auto-detected", output);
            Assert.DoesNotContain("more than one MySQL provider", output);
        }
        finally
        {
            File.Delete(configPath);
        }
    }

    private static void AssertFindings(int exit, string output, bool rebuildsTheTable)
    {
        Assert.Equal(1, exit);
        Assert.Contains("0 not analyzed", output);
        Assert.Contains("MC0001 error: Drops table \"GadgetBackups\"", output);
        Assert.Equal(rebuildsTheTable, output.Contains("MC0013 error:"));
        Assert.Equal(rebuildsTheTable, output.Contains("MC0014 error:"));
    }

    private static (int Exit, string Output) Run(string project, string framework, string? configPath)
    {
        string testDir = Path.GetDirectoryName(typeof(MySqlProviderTests).Assembly.Location)!;
        string configuration = Directory.GetParent(testDir)!.Name; // Debug / Release
        var output = new StringWriter();
        int exit = ToolRunner.Run(
            new RunOptions
            {
                AssemblyPath = Path.GetFullPath(Path.Combine(
                    testDir, "..", "..", "..", "..", project, "bin", configuration, framework, $"{project}.dll")),
                ContextName = "GadgetContext",
                ConfigPath = configPath,
            },
            output,
            new StringWriter());
        return (exit, output.ToString());
    }
}
