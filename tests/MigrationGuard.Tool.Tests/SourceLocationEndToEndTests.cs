using System.Text.Json;
using MigrationGuard.Tool;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// File and line of the findings on the real fixtures assembly, with and without usable debug symbols.
/// Symbols decide only where a finding points, never what is found or the exit code (ADR-005).
/// </summary>
public sealed class SourceLocationEndToEndTests : IDisposable
{
    private const string EmailIndex = "tests/MigrationGuard.Fixtures/Migrations/20260716160205_CreateCustomerEmailIndex.cs";

    private readonly string _temp = Directory.CreateTempSubdirectory("mg-location-").FullName;

    public void Dispose()
    {
        // The tool's load context keeps the copied assemblies mapped until the process ends.
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string RepositoryRoot() => Path.GetFullPath(Path.Combine(TempGitRepository.TestsDirectory(), ".."));

    private static string FixturesDirectory() => Path.GetDirectoryName(BaselineRefTestBase.FixturesAssemblyPath())!;

    private (int Exit, string Output, string Error) Run(
        string? assemblyDirectory = null, string? workingDirectory = null, string format = "text")
    {
        string config = Path.Combine(_temp, "migrationguard.json");
        File.WriteAllText(config, """{ "provider": "postgresql", "providerVersion": 16 }""");
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = ToolRunner.Run(
            new RunOptions
            {
                AssemblyPath = Path.Combine(assemblyDirectory ?? FixturesDirectory(), "MigrationGuard.Fixtures.dll"),
                ContextName = "FixturesContext",
                ConfigPath = config,
                Format = format,
                WorkingDirectory = workingDirectory ?? RepositoryRoot(),
            },
            output,
            error);
        return (exit, output.ToString(), error.ToString());
    }

    /// <summary>The fixtures' build output in a new directory, with the symbols replaced or left out.</summary>
    private string CopyFixtures(byte[]? symbols)
    {
        string target = Directory.CreateDirectory(Path.Combine(_temp, "app")).FullName;
        foreach (string file in Directory.EnumerateFiles(FixturesDirectory())
                     .Where(file => Path.GetExtension(file) is ".dll" or ".json"))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        if (symbols is not null)
            File.WriteAllBytes(Path.Combine(target, "MigrationGuard.Fixtures.pdb"), symbols);
        return target;
    }

    private static string[] WithoutLocations(string report) =>
        report.Split(Environment.NewLine).Where(line => !line.TrimStart().StartsWith("at: ", StringComparison.Ordinal)).ToArray();

    [Theory]
    [InlineData(".")]
    [InlineData("tests/MigrationGuard.Fixtures")]
    public void Text_PointsAtTheStatementRelativeToTheRepository(string workingDirectory)
    {
        (int exit, string output, _) = Run(workingDirectory: Path.GetFullPath(Path.Combine(RepositoryRoot(), workingDirectory)));

        Assert.Equal(1, exit);
        Assert.Contains($"      at: {EmailIndex}:13{Environment.NewLine}", output);
    }

    [Fact]
    public void Sarif_EveryResultPointsAtAFileInTheRepository()
    {
        (int exit, string output, string error) = Run(format: "sarif");

        Assert.Equal(1, exit);
        using JsonDocument doc = JsonDocument.Parse(output);
        JsonElement[] results = doc.RootElement.GetProperty("runs")[0].GetProperty("results").EnumerateArray().ToArray();
        Assert.NotEmpty(results);
        foreach (JsonElement result in results)
        {
            JsonElement location = result.GetProperty("locations")[0];
            Assert.True(location.TryGetProperty("physicalLocation", out JsonElement physical), $"no physicalLocation: {result}");
            string uri = physical.GetProperty("artifactLocation").GetProperty("uri").GetString()!;
            Assert.True(File.Exists(Path.Combine(RepositoryRoot(), uri)), uri);
        }

        Assert.DoesNotContain("warning:", error);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("corrupt")]
    [InlineData("from another build")]
    public void UnusableSymbols_ChangeOnlyTheLocations(string symbols)
    {
        string app = CopyFixtures(symbols switch
        {
            "missing" => null,
            "corrupt" => [.. "BSJB"u8, .. new byte[200]],
            _ => File.ReadAllBytes(Path.Combine(FixturesDirectory(), "MigrationGuard.Annotations.pdb")),
        });
        (int expectedExit, string expected, _) = Run();

        (int exit, string output, _) = Run(app);
        (int sarifExit, _, string sarifError) = Run(app, format: "sarif");

        Assert.Equal(expectedExit, exit);
        Assert.Equal(expectedExit, sarifExit);
        Assert.Contains("      at: ", expected);
        Assert.DoesNotContain("      at: ", output);
        Assert.Equal(WithoutLocations(expected), WithoutLocations(output));
        Assert.Contains("have no source file", sarifError);
    }

    [Fact]
    public void OutsideTheRepository_ShowsTheRecordedPathAndSaysSo()
    {
        (int exit, string output, _) = Run(workingDirectory: _temp);

        Assert.Equal(1, exit);
        Assert.Contains("CreateCustomerEmailIndex.cs:13", output);
        Assert.DoesNotContain($"at: {EmailIndex}", output);
        Assert.Contains("note: 23 finding(s) point at source files that are not in this repository", output);
    }
}
