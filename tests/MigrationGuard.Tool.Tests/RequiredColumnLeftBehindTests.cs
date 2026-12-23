using System.Text.Json;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// MC0019 with the migrations and models that <c>dotnet ef</c> of each EF Core version generated. Which column counts is
/// tested with plain data in <c>LeftBehindFinderTests</c>.
/// </summary>
public sealed class RequiredColumnLeftBehindTests : IDisposable
{
    private const string Expand = "Expand";

    private readonly TempGitRepository _repository = new();

    public static TheoryData<string> Versions => ReleaseFixture.Versions;

    public void Dispose() => _repository.Dispose();

    [Theory]
    [MemberData(nameof(Versions))]
    public void LeftAsItIs_IsAnError(string version)
    {
        var actual = Run(version, Expand, only: "StopUsingBio");

        Assert.Equal((1, ""), (actual.Exit, actual.Error));
        Assert.Contains(
            "MC0019 error: The new version no longer maps column \"Bio\" of \"Members\", which stays in the database as NOT NULL without a " +
            "default. Every INSERT of the new version into the table fails.",
            actual.Output);
        Assert.Contains("StopUsingBio.cs", actual.Output);
        Assert.Contains("1 error", actual.Output);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void MadeNullable_IsAnErrorForTheOldVersion(string version)
    {
        var actual = Run(version, Expand, only: "StopUsingMotto");

        Assert.Equal((1, ""), (actual.Exit, actual.Error));
        Assert.Contains("MC0019 error: The new version no longer maps column \"Motto\" of \"Members\", which now allows NULL.", actual.Output);
        Assert.Contains("1 error", actual.Output);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void DefaultSinceTheColumnWasAdded_IsFine(string version) => AssertClean(Run(version, Expand, only: "StopUsingPhone"));

    [Theory]
    [MemberData(nameof(Versions))]
    public void GivenADefault_IsFine(string version) => AssertClean(Run(version, "Shop", only: "StopUsingBio"));

    /// <summary>The model of AddRemarks does not have Phone, which the other branch added.</summary>
    [Theory]
    [MemberData(nameof(Versions))]
    public void MergedBranches_AreFine(string version) => AssertClean(Run(version, "Parallel", only: "AddRemarks"));

    [Theory]
    [MemberData(nameof(Versions))]
    public void WholeHistory_ReportsBothColumnsOnce(string version)
    {
        var actual = Run(version, Expand);

        Assert.Equal(1, actual.Exit);
        Assert.Equal(2, actual.Output.Split("MC0019 error:").Length - 1);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void WithARelease_WhatItDoesNotHaveIsJudged(string version)
    {
        ReleaseFixture.Release(_repository, version, Expand, last: "StopUsingBio");

        var actual = Run(version, Expand, releaseRef: "HEAD");

        Assert.Equal(1, actual.Exit);
        Assert.Contains("column \"Motto\" of \"Members\"", actual.Output);
        Assert.DoesNotContain("column \"Bio\" of \"Members\"", actual.Output);
    }

    [Fact]
    public void TurnedOff_IsNotLookedFor()
    {
        var actual = Run(ReleaseFixture.Ef8, Expand, only: "StopUsingBio", severity: "none", assemblyPath: WithoutEfCore());
        AssertClean(actual);
        Assert.DoesNotContain("MC0019", actual.Output);
    }

    [Fact]
    public void NoEfCoreNextToTheAssembly_IsANote()
    {
        var actual = Run(ReleaseFixture.Ef8, Expand, only: "StopUsingBio", assemblyPath: WithoutEfCore());

        AssertClean(actual);
        Assert.Contains("note: MC0019 did not run: the model snapshot could not be read:", actual.Output);
        Assert.Contains("Microsoft.EntityFrameworkCore", actual.Output);
    }

    private static void AssertClean((int Exit, string Output, string Error) actual)
    {
        Assert.Equal((0, ""), (actual.Exit, actual.Error));
        Assert.Contains("MigrationGuard: no issues found.", actual.Output);
    }

    /// <summary>The build output of a class library has no packages in it.</summary>
    private static string WithoutEfCore()
    {
        // Not in the temp directory: the assembly stays locked until this process ends.
        string directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"left-behind-{Guid.NewGuid():N}")).FullName;
        string source = ReleaseFixture.AssemblyPath(ReleaseFixture.Ef8);
        string path = Path.Combine(directory, Path.GetFileName(source));
        File.Copy(source, path);
        return path;
    }

    /// <param name="only">Name of the migration to judge; the others are in the baseline.</param>
    private (int Exit, string Output, string Error) Run(
        string version,
        string context,
        string? only = null,
        string? severity = null,
        string? releaseRef = null,
        string? assemblyPath = null)
    {
        string? baseline = only is null
            ? null
            : _repository.Write(".git/baseline.json", JsonSerializer.Serialize(
                ReleaseFixture.Ids(version, context).Where(id => id != ReleaseFixture.Id(version, context, only))));
        string config = _repository.Write(".git/config.json", JsonSerializer.Serialize(new
        {
            provider = "postgresql",
            providerVersion = 18,
            baseline,
            severity = severity is null ? [] : new Dictionary<string, string> { ["MC0019"] = severity },
        }));
        return ToolIntegrationTests.Run(new RunOptions
        {
            AssemblyPath = assemblyPath ?? ReleaseFixture.AssemblyPath(version),
            ContextName = $"{context}Context",
            ConfigPath = config,
            ReleaseRef = releaseRef,
            WorkingDirectory = _repository.Root,
            GitSearchPath = Environment.GetEnvironmentVariable("PATH"),
        });
    }
}
