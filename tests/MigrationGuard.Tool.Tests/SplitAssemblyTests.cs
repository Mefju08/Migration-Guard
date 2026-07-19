using MigrationGuard.Tool;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// The split layout: the DbContext is declared in one assembly and its migrations in the one the tool
/// analyzes. ToolRunner has to resolve the context from a referenced assembly, through the same
/// AssemblyLoadContext (or DiscoverMigrationTypes' reference-equality check would silently find no
/// migrations). Exit 1 with a real finding pins that whole path.
/// </summary>
public class SplitAssemblyTests
{
    private static string SplitMigrationsAssemblyPath()
    {
        string testDir = Path.GetDirectoryName(typeof(SplitAssemblyTests).Assembly.Location)!;
        string configuration = Directory.GetParent(testDir)!.Name; // Debug / Release
        return Path.GetFullPath(Path.Combine(
            testDir, "..", "..", "..", "..",
            "MigrationGuard.SplitFixtures.Migrations", "bin", configuration, "net8.0",
            "MigrationGuard.SplitFixtures.Migrations.dll"));
    }

    private static string WritePostgresConfig()
    {
        string path = Path.Combine(Path.GetTempPath(), $"mg-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "provider": "postgresql", "providerVersion": 16 }""");
        return path;
    }

    private static (int Exit, string Output, string Error) Run(string contextName)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = ToolRunner.Run(
            new RunOptions
            {
                AssemblyPath = SplitMigrationsAssemblyPath(),
                ContextName = contextName,
                ConfigPath = WritePostgresConfig(),
            },
            output,
            error);
        return (exit, output.ToString(), error.ToString());
    }

    [Fact]
    public void Run_ContextInReferencedAssembly_ResolvesAndAnalyzes()
    {
        (int exit, string output, _) = Run("SplitContext");

        Assert.Equal(1, exit);
        Assert.DoesNotContain("could not analyze", output);
        Assert.Contains("0 not analyzed", output);
        Assert.Contains("MC0003", output);
    }

    [Fact]
    public void Run_ContextInReferencedAssembly_ByFullName_Resolves()
    {
        (int exit, string output, _) = Run("MigrationGuard.SplitFixtures.Domain.SplitContext");

        Assert.Equal(1, exit);
        Assert.Contains("MC0003", output);
    }

    [Fact]
    public void Run_UnknownContext_StillReportsNotFound()
    {
        (int exit, _, string errorText) = Run("NoSuchContext");

        // Resolution across referenced assemblies must still terminate in the not-found diagnostic when
        // the name genuinely does not exist — not hang or crash.
        Assert.Equal(2, exit);
        Assert.Contains("DbContext 'NoSuchContext' not found", errorText);
    }

    [Fact]
    public void Run_WithoutConfig_AutoDetectsNpgsqlAndReportsTheNote()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = ToolRunner.Run(
            new RunOptions { AssemblyPath = SplitMigrationsAssemblyPath(), ContextName = "SplitContext" },
            output,
            error);

        Assert.Equal(1, exit);
        Assert.Contains("auto-detected as PostgreSQL", output.ToString());
        Assert.Contains("MC0003", output.ToString());  // detected PG -> index build is an error
    }

    [Fact]
    public void Run_ConfigWithUnsupportedProvider_DoesNotAutoDetect()
    {
        string configPath = Path.Combine(Path.GetTempPath(), $"mg-{Guid.NewGuid():N}.json");
        File.WriteAllText(configPath, """{ "provider": "oracle" }""");

        var output = new StringWriter();
        var error = new StringWriter();
        int exit = ToolRunner.Run(
            new RunOptions
            {
                AssemblyPath = SplitMigrationsAssemblyPath(),
                ContextName = "SplitContext",
                ConfigPath = configPath,
            },
            output,
            error);

        // An unsupported provider string is a *named* Unknown, not "unconfigured" — no detection, and
        // the provider-specific MC0003 stays silent.
        Assert.Equal(0, exit);
        Assert.DoesNotContain("auto-detected", output.ToString());
        Assert.Contains("provider not configured", output.ToString());
        Assert.DoesNotContain("MC0003", output.ToString());
    }
}
