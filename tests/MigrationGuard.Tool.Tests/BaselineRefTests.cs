using System.Text.Json;

namespace MigrationGuard.Tool.Tests;

/// <summary><c>--baseline-ref</c> narrows the run to the migrations the ref does not have (ADR-004).</summary>
public sealed class BaselineRefTests : BaselineRefTestBase
{
    [Fact]
    public void Run_EveryMigrationOnTheRef_AnalyzesNothingAndSaysSo()
    {
        Repository.WriteFixtureMigrations();
        Repository.Commit();

        (int exit, string output, string error) = Run("main");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains($"0 analyzed, {FixtureMigrationCount} baselined", output);
        Assert.Contains($"note: {FixtureMigrationCount} migration(s) present on main ({Repository.HeadSha()[..7]}) were skipped (--baseline-ref).", output);
    }

    [Fact]
    public void Run_MigrationMissingFromTheRef_AnalyzesOnlyThatOne()
    {
        Repository.WriteFixtureMigrations(except: DropCustomerBio);
        Repository.Commit();
        Repository.WriteFixtureMigrations();
        Repository.Commit();

        (int exit, string output, _) = Run("HEAD~1");

        Assert.Equal(1, exit);
        Assert.Contains("found 1 issue in 1 of 1 migration:", output);
        Assert.Contains(DropCustomerBio, output);
        Assert.Contains("MC0001 error:", output);
        Assert.Contains($"{FixtureMigrationCount - 1} migration(s) present on HEAD~1", output);
    }

    [Fact]
    public void Run_PendingMigrationsOnEfCore9_NamesTheOneThatSharesTheTransaction()
    {
        // 3_Backfill updates rows, and 4_CreateIndexConcurrently starts with a schema change.
        Repository.Commit();

        (_, string together, string error) = RunEfCore9("main");
        (_, string history, _) = RunEfCore9(gitRef: null);

        Assert.Empty(error);
        Assert.Contains("MC0007 warning: Runs a data change", together);
        Assert.Contains("4_CreateIndexConcurrently\"", together);
        Assert.Contains("MC0007 warning: Runs a data change", history);
        Assert.DoesNotContain("4_CreateIndexConcurrently\"", history);

        (int, string, string) RunEfCore9(string? gitRef) => Run(
            gitRef, assemblyPath: Net8AssemblyPath("MigrationGuard.LockLab.Ef9"), contextName: "BoundariesContext");
    }

    [Fact]
    public void Run_UncommittedMigration_IsAnalyzed()
    {
        Repository.WriteFixtureMigrations(except: DropCustomerBio);
        Repository.Commit();
        Repository.WriteFixtureMigrations();

        (int exit, string output, _) = Run("HEAD");

        Assert.Equal(1, exit);
        Assert.Contains("in 1 of 1 migration:", output);
    }

    [Fact]
    public void Run_RefBeforeTheFirstMigration_AnalyzesEverything()
    {
        Repository.Commit();
        Repository.WriteFixtureMigrations();
        Repository.Commit();

        (int exit, string output, _) = Run("HEAD~1");

        Assert.Equal(1, exit);
        Assert.Contains($"of {FixtureMigrationCount} migrations:", output);
        Assert.Contains("note: 0 migration(s) present on HEAD~1 (", output);
    }

    [Fact]
    public void Run_FromASubdirectory_SearchesTheWholeTree()
    {
        Repository.WriteFixtureMigrations();
        Repository.Commit();
        string subdirectory = Path.GetDirectoryName(Repository.Write("deploy/readme.txt", "x"))!;

        (int exit, string output, _) = Run("HEAD", workingDirectory: subdirectory);

        Assert.Equal(0, exit);
        Assert.Contains($"{FixtureMigrationCount} migration(s) present on HEAD", output);
    }

    [Fact]
    public void Run_WithABaselineFile_SkipsTheUnionAndCountsTheRefSeparately()
    {
        Repository.WriteFixtureMigrations(only: InitialCreate);
        Repository.Commit();
        string baseline = Repository.Write("baseline.json", $"""["{InitialCreate}", "{DropCustomerBio}"]""");
        WriteConfig(baseline);

        (int exit, string output, _) = Run("HEAD");

        Assert.Equal(1, exit);
        Assert.Contains($"of {FixtureMigrationCount - 2} migrations:", output);
        Assert.Contains("2 baselined.", output);
        Assert.Contains("1 migration(s) present on HEAD", output);
        Assert.DoesNotContain(DropCustomerBio, output);
    }

    [Fact]
    public void Run_Sarif_CarriesTheNote()
    {
        Repository.WriteFixtureMigrations();
        Repository.Commit();

        (int exit, string output, _) = Run("HEAD", format: "sarif");

        Assert.Equal(0, exit);
        using JsonDocument sarif = JsonDocument.Parse(output);
        JsonElement notification = Assert.Single(sarif.RootElement
            .GetProperty("runs")[0].GetProperty("invocations")[0]
            .GetProperty("toolExecutionNotifications").EnumerateArray());
        Assert.Equal("note", notification.GetProperty("level").GetString());
        Assert.StartsWith(
            $"{FixtureMigrationCount} migration(s) present on HEAD (", notification.GetProperty("message").GetProperty("text").GetString());
    }
}
