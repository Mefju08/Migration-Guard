using System.Text.Json;
using System.Text.RegularExpressions;
using MigrationGuard.Core;
using MigrationGuard.Tool;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// Integration: drive <see cref="ToolRunner"/> against the real, compiled Fixtures assembly. This
/// exercises the Phase 0 AssemblyLoadContext path end-to-end — loading a migrations assembly (and its
/// Npgsql dependency) in isolation and reading the operation model as the host's own types.
/// </summary>
public class ToolIntegrationTests
{
    private static string FixturesAssemblyPath()
    {
        string testDir = Path.GetDirectoryName(typeof(ToolIntegrationTests).Assembly.Location)!;
        string configuration = Directory.GetParent(testDir)!.Name; // Debug / Release
        return Path.GetFullPath(Path.Combine(
            testDir, "..", "..", "..", "..",
            "MigrationGuard.Fixtures", "bin", configuration, "net8.0", "MigrationGuard.Fixtures.dll"));
    }

    private static string WritePostgresConfig()
    {
        string path = Path.Combine(Path.GetTempPath(), $"mg-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "provider": "postgresql", "providerVersion": 16 }""");
        return path;
    }

    private static string WriteSqlServerConfig(string json = """{ "provider": "sqlserver", "providerVersion": 2022 }""")
    {
        string path = Path.Combine(Path.GetTempPath(), $"mg-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        return path;
    }

    private static string WriteMySqlConfig()
    {
        string path = Path.Combine(Path.GetTempPath(), $"mg-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "provider": "mysql", "providerVersion": 8 }""");
        return path;
    }

    internal static (int Exit, string Output, string Error) Run(RunOptions options, MigrationAnalyzer? analyzer = null)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = ToolRunner.Run(options, output, error, analyzer);
        return (exit, output.ToString(), error.ToString());
    }

    /// <summary>A rule that blows up, standing in for any bug in a built-in or user-supplied rule.</summary>
    private sealed class ThrowingRule : IMigrationRule
    {
        public string Id => "MC9999";

        public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx) =>
            throw new InvalidOperationException("boom");
    }

    [Fact]
    public void Run_WhenARuleThrows_ReturnsToolFailureInsteadOfCrashing()
    {
        (int exit, _, string error) = Run(
            new RunOptions
            {
                AssemblyPath = FixturesAssemblyPath(),
                ContextName = "FixturesContext",
                ConfigPath = WritePostgresConfig(),
            },
            new MigrationAnalyzer([new ThrowingRule()]));

        Assert.Equal(2, exit);
        Assert.Contains("analysis failed", error);
        Assert.Contains("InvalidOperationException", error);
    }

    [Fact]
    public void Run_AgainstFixtures_AnalyzesEveryMigrationAndReportsErrors()
    {
        (int exit, string output, _) = Run(new RunOptions
        {
            AssemblyPath = FixturesAssemblyPath(),
            ContextName = "FixturesContext",
            ConfigPath = WritePostgresConfig(),
        });

        // Exit 1 (Error violations) proves nothing was "not analyzed" (that would force exit 2, ADR-002).
        Assert.Equal(1, exit);
        Assert.DoesNotContain("could not analyze", output);
        Assert.Contains("0 not analyzed", output);
        Assert.Contains("MC0001", output);
        Assert.Contains("MC0002", output);
        Assert.Contains("MC0003", output);
    }

    [Fact]
    public void Run_AgainstSqlServerContext_LoadsTheSqlServerProviderAndAnalyzesEveryMigration()
    {
        // The second context's migrations reference SQL Server provider types, so this proves the
        // isolated load context resolves a different provider from the same target assembly.
        (int exit, string output, _) = Run(new RunOptions
        {
            AssemblyPath = FixturesAssemblyPath(),
            ContextName = "SqlServerFixturesContext",
            ConfigPath = WriteSqlServerConfig(),
        });

        Assert.Equal(1, exit);
        Assert.DoesNotContain("could not analyze", output);
        Assert.Contains("0 not analyzed", output);
        Assert.Contains("MC0003 error:", output);
    }

    [Theory]
    [InlineData("standard", true)]
    [InlineData("enterprise", false)]
    public void Run_WithAnEdition_KnowsWhetherTheOnlineIndexFails(string edition, bool fails)
    {
        (int exit, string output, _) = RunOnSqlServer($$"""{ "provider": "sqlserver", "providerVersion": 2022, "edition": "{{edition}}" }""");

        Assert.Equal(1, exit);
        Assert.Equal(fails, output.Contains("Creates index \"IX_Products_Code\" on \"Products\". The migration fails with error 1712", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{ "edition": "standard" }""", "requires \"provider\": \"sqlserver\"")]
    [InlineData("""{ "provider": "postgresql", "edition": "standard" }""", "requires \"provider\": \"sqlserver\"")]
    [InlineData("""{ "provider": "sqlserver", "edition": "developer" }""", "Unknown edition \"developer\"")]
    public void Run_WithAnEditionThatCannotApply_IsAConfigurationError(string json, string message)
    {
        (int exit, string output, string error) = RunOnSqlServer(json);

        Assert.Equal(2, exit);
        Assert.Contains(message, error);
        Assert.Empty(output);
    }

    /// <summary>The types are only in the models next to the migrations.</summary>
    [Fact]
    public void Run_WhenTheOperationsNameNoType_TakesItFromTheModel()
    {
        (int exit, string output, _) = RunOnSqlServer("""{ "provider": "sqlserver", "providerVersion": 2022 }""", "UntypedFixturesContext");

        Assert.Equal(1, exit);
        Assert.Contains("MC0005 error: Changes the type of column \"Unit\" on \"Readings\".", output);
    }

    private static (int Exit, string Output, string Error) RunOnSqlServer(string config, string context = "SqlServerFixturesContext") =>
        Run(new RunOptions
        {
            AssemblyPath = FixturesAssemblyPath(),
            ContextName = context,
            ConfigPath = WriteSqlServerConfig(config),
        });

    [Fact]
    public void Run_AgainstMySqlContext_LoadsPomeloAndAnalyzesEveryMigration()
    {
        // The MySQL context's migrations reference Pomelo/MySqlConnector types, so this proves the
        // isolated load context resolves a third provider from the target directory.
        (int exit, string output, _) = Run(new RunOptions
        {
            AssemblyPath = FixturesAssemblyPath(),
            ContextName = "MySqlFixturesContext",
            ConfigPath = WriteMySqlConfig(),
        });

        Assert.Equal(1, exit);
        Assert.DoesNotContain("could not analyze", output);
        Assert.Contains("0 not analyzed", output);
        Assert.Contains("MC0005 error:", output);  // type change is COPY-only on MySQL
        Assert.DoesNotContain("MC0003", output);    // index creation is online -> silent
    }

    [Fact]
    public void Run_AgainstFixtures_ReadsTheOneWayMigrationNamesTheBlankSafeToRunAndShowsCoverage()
    {
        (_, string output, _) = Run(new RunOptions
        {
            AssemblyPath = FixturesAssemblyPath(),
            ContextName = "FixturesContext",
            ConfigPath = WritePostgresConfig(),
        });

        Assert.Contains("Drops column \"Summary\"", output);
        Assert.Contains("0 not analyzed", output);
        Assert.Contains("note: [SafeToRun] for MC0001 on 20261221224140_DropOrderPayloadBlankReason has no reason", output);
        Assert.Contains("Coverage: rules ran on 32 of 33 operations; 1 raw SQL operation(s) were not analyzed.", output);
    }

    /// <summary>The README shows abridged reports of these fixtures: "…" stands for what is left out, and the folder of a file is
    /// shortened. A new fixture, another severity or another version changes them.</summary>
    [Fact]
    public void Run_AgainstFixtures_PrintsWhatTheReadmeShows()
    {
        (_, string output, _) = Run(new RunOptions
        {
            AssemblyPath = FixturesAssemblyPath(),
            ContextName = "FixturesContext",
            ConfigPath = WritePostgresConfig(),
        });
        // MigrationCheck throws when a migration cannot be read, so its summary has no such number.
        string reports = output + output.Replace(" 0 not analyzed,", "", StringComparison.Ordinal);
        string readme = Path.Combine(Path.GetDirectoryName(FixturesAssemblyPath())!, "..", "..", "..", "..", "..", "README.md");

        string[] shown = [.. File.ReadLines(readme)
            .Select(line => line.Trim().TrimEnd('…').TrimEnd())
            .Where(line => Regex.IsMatch(line, @"^(MigrationGuard found|Summary:|Coverage:|MC\d{4} (error|warning|info):|at:|safe:|docs:) "))
            .Select(line => line.StartsWith("at:", StringComparison.Ordinal) ? line[(line.LastIndexOf('/') + 1)..] : line)];

        Assert.Equal(17, shown.Length);
        Assert.All(shown, line => Assert.Contains(line, reports, StringComparison.Ordinal));
    }

    [Fact]
    public void Run_SarifFormat_ProducesValidSarif()
    {
        (int exit, string output, _) = Run(new RunOptions
        {
            AssemblyPath = FixturesAssemblyPath(),
            ContextName = "FixturesContext",
            ConfigPath = WritePostgresConfig(),
            Format = "sarif",
        });

        Assert.Equal(1, exit);
        using JsonDocument doc = JsonDocument.Parse(output);
        Assert.Equal("2.1.0", doc.RootElement.GetProperty("version").GetString());
        JsonElement results = doc.RootElement.GetProperty("runs")[0].GetProperty("results");
        Assert.True(results.GetArrayLength() >= 3);
    }

    [Fact]
    public void Run_MissingAssembly_ReturnsToolFailure()
    {
        (int exit, _, string error) = Run(new RunOptions { AssemblyPath = null, ContextName = "FixturesContext" });

        Assert.Equal(2, exit);
        Assert.Contains("--assembly", error);
    }

    [Fact]
    public void Run_AssemblyNotFound_ReturnsToolFailure()
    {
        (int exit, _, string error) = Run(new RunOptions { AssemblyPath = "does-not-exist.dll", ContextName = "FixturesContext" });

        Assert.Equal(2, exit);
        Assert.Contains("not found", error);
    }

    [Fact]
    public void Run_ContextNotFound_ReturnsToolFailure()
    {
        (int exit, _, string error) = Run(new RunOptions
        {
            AssemblyPath = FixturesAssemblyPath(),
            ContextName = "NoSuchContext",
            ConfigPath = WritePostgresConfig(),
        });

        Assert.Equal(2, exit);
        Assert.Contains("not found", error);
    }

    [Fact]
    public void Run_UnknownFormat_ReturnsToolFailure()
    {
        (int exit, _, string error) = Run(new RunOptions
        {
            AssemblyPath = FixturesAssemblyPath(),
            ContextName = "FixturesContext",
            Format = "xml",
        });

        Assert.Equal(2, exit);
        Assert.Contains("format", error);
    }
}
