using System.Text.Json;

namespace MigrationGuard.Tool.Tests;

/// <summary>A temporary git repository, a PostgreSQL config and the fixtures assembly as the analyze target.</summary>
public abstract class BaselineRefTestBase : IDisposable
{
    protected const string InitialCreate = "20260716160115_InitialCreate";
    protected const string DropCustomerBio = "20260716160227_DropCustomerBio";

    /// <summary>Migrations of FixturesContext; grows with every fixture added to it.</summary>
    protected const int FixtureMigrationCount = 25;

    protected BaselineRefTestBase() => WriteConfig(baseline: null);

    private protected TempGitRepository Repository { get; } = new();

    protected string ConfigPath { get; } = Path.Combine(Path.GetTempPath(), $"mg-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        Repository.Dispose();
        File.Delete(ConfigPath);
        GC.SuppressFinalize(this);
    }

    protected (int Exit, string Output, string Error) Run(
        string? gitRef,
        string? workingDirectory = null,
        string? gitSearchPath = null,
        string? writeBaselinePath = null,
        string format = "text",
        string? assemblyPath = null,
        string contextName = "FixturesContext",
        string? releaseRef = null)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = ToolRunner.Run(
            new RunOptions
            {
                AssemblyPath = assemblyPath ?? FixturesAssemblyPath(),
                ContextName = contextName,
                ConfigPath = ConfigPath,
                Format = format,
                WriteBaselinePath = writeBaselinePath,
                BaselineRef = gitRef,
                ReleaseRef = releaseRef,
                WorkingDirectory = workingDirectory ?? Repository.Root,
                GitSearchPath = gitSearchPath ?? Environment.GetEnvironmentVariable("PATH"),
            },
            output,
            error);
        return (exit, output.ToString(), error.ToString());
    }

    protected void WriteConfig(string? baseline) =>
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(
            new { provider = "postgresql", providerVersion = 16, baseline }));

    internal static string FixturesAssemblyPath() => Net8AssemblyPath("MigrationGuard.Fixtures");

    internal static string Net8AssemblyPath(string project) => Path.Combine(
        TempGitRepository.TestsDirectory(), project, "bin",
        Directory.GetParent(Path.GetDirectoryName(typeof(BaselineRefTestBase).Assembly.Location)!)!.Name, // Debug / Release
        "net8.0", $"{project.Replace('/', '.')}.dll");
}
